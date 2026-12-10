using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace ThreeDS.Progressive.Services;

internal sealed record GlobalPreviewFile(string RelativePath,string SourcePath,string ProposedPath,string BeforeSha256,string AfterSha256,long Bytes);
internal sealed class GlobalTemplatePreview:IDisposable
{
    internal string Workspace{get;}
    internal GlobalTemplateDocument Template{get;}
    internal IReadOnlyDictionary<string,string> SourceHashes{get;}
    internal string HistoryHash{get;}
    internal IReadOnlyList<GlobalPreviewFile> Files{get;}
    internal int Seed{get;}
    internal bool Applied{get;set;}
    /// <summary>Files used by the recipe whose SHA-256 differs from the one saved in it: the current file was used.</summary>
    internal IReadOnlyList<string> Warnings{get;set;}=[];
    internal GlobalTemplatePreview(string workspace,GlobalTemplateDocument template,IReadOnlyDictionary<string,string> sourceHashes,string historyHash,IReadOnlyList<GlobalPreviewFile> files,int seed)
        {Workspace=workspace;Template=template.Clone();SourceHashes=sourceHashes;HistoryHash=historyHash;Files=files;Seed=seed;}
    public void Dispose()
    {
        // Only our uniquely owned temporary workspace is removed; never the source project.
        string full=Path.GetFullPath(Workspace),prefix=Path.Combine(Path.GetTempPath(),"DR-global-preview-");
        if(!full.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))return;
        try{if(Directory.Exists(full))Directory.Delete(full,true);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
}

/// <summary>Preview is original Batch replay without assembly, applied once using frozen staged bytes.</summary>
internal sealed class GlobalTemplateApplication(GameProjectSession project)
{
    internal static string HashFile(string path)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,1024*1024,FileOptions.SequentialScan);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
    internal static Dictionary<string,string> Snapshot(GameProjectSession session)
    {
        var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(string folder in new[]{session.GameConfiguration.RomFS,session.GameConfiguration.ExeFS})
        {
            if(!Directory.Exists(folder))throw new DirectoryNotFoundException("Se necesitan RomFS y ExeFS.");
            void Scan(string directory)
            {
                if((File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("El proyecto contiene un enlace de directorio: "+directory);
                foreach(string file in Directory.EnumerateFiles(directory))
                {
                    if((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("El proyecto contiene un enlace de archivo.");
                    result.Add(Path.GetRelativePath(session.ProjectRoot,file),HashFile(file));
                }
                foreach(string child in Directory.EnumerateDirectories(directory))Scan(child);
            }
            Scan(folder);
        }
        foreach(string file in Directory.EnumerateFiles(session.ProjectRoot).Where(path=>Path.GetFileName(path).StartsWith("exheader",StringComparison.OrdinalIgnoreCase)||Path.GetFileName(path).StartsWith("decryptedexh",StringComparison.OrdinalIgnoreCase)||(session.GameConfiguration.USUM||session.GameConfiguration.XY)&&new[]{"ncchheader.bin","HeaderNCCH0.bin","HeaderNCCH.bin"}.Contains(Path.GetFileName(path),StringComparer.OrdinalIgnoreCase)))
        {
            if((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("ExHeader no puede ser un enlace.");
            result.Add(Path.GetRelativePath(session.ProjectRoot,file),HashFile(file));
        }
        return result;
    }
    private string HistoryHash()=>ProjectHistory.Hash(JsonSerializer.SerializeToUtf8Bytes(project.History.Read()));
    internal async Task<GlobalTemplatePreview> PreviewAsync(GlobalTemplateDocument document,Action<string>? report=null)
    {
        string workspace=Path.Combine(Path.GetTempPath(),"DR-global-preview-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(workspace);
        try
        {
            var frozen=document.Clone();
            var run=await RunEngineAsync(frozen,workspace,project.ProjectRoot,null,report,
                async()=>(await Task.Run(()=>Snapshot(project)),HistoryHash()));
            var preview=await Task.Run(()=>InspectStage(workspace,document,run.Hashes!,run.History!,run.Seed));preview.Warnings=run.Warnings;return preview;
        }
        catch{new GlobalTemplatePreview(workspace,document,new Dictionary<string,string>(),"",[],0).Dispose();throw;}
    }

    /// <summary>What one run of the original engine left: its seed, the copy it wrote (<c>preview-project</c>) and the dependency warnings.</summary>
    internal sealed record EngineRun(int Seed,string Stage,IReadOnlyList<string> Warnings,IReadOnlyDictionary<string,string>? Hashes,string? History);

    /// <summary>
    /// Runs a recipe with the original engine (headless Batch bridge) over a clean copy of <paramref name="sourceRoot"/> inside
    /// <paramref name="workspace"/>; nothing is assembled and the source is only read. <paramref name="seed"/> null keeps the preview's own
    /// seed (a draw, with the X/Y rng.seed series); a value is the exact seed of the shared stream (Profile V2 runner, P1.4-C2).
    /// <paramref name="beforeRun"/> captures the source state after the preflight and right before the engine starts.
    /// <paramref name="strict"/> (Profile V2 runner): assets only with their declared SHA-256, never another file, and no asset mismatch
    /// allowed to the engine. <paramref name="checkOn"/> is the session the preflight validates (the runner's stage); by default this one.
    /// </summary>
    internal async Task<EngineRun> RunEngineAsync(GlobalTemplateDocument frozen,string workspace,string sourceRoot,int? seed,Action<string>? report,
        Func<Task<(Dictionary<string,string> Hashes,string History)>>? beforeRun=null,CancellationToken token=default,bool strict=false,GameProjectSession? checkOn=null)
    {
        string recipe=Path.Combine(workspace,"recipe.json");
        // Save carries manual .assets while keeping their original verified hashes.
        frozen.Save(recipe);
        // Installation templates plus the recipe assets: same file on disk, or the copy embedded in the recipe.
        RecipeDependencies.Prepare(frozen,project,workspace,strict);
        var preflight=await new BatchRomExecution(checkOn??project).PreflightAsync(new(recipe,workspace,"preview",1,false,false,true));
        var localWarnings=frozen.CheckAssets([workspace]);
        if(strict&&localWarnings.Any())throw new InvalidDataException(string.Join(" | ",localWarnings));
        // A missing file stops the preview; a file with another SHA-256 only warns, and the current one is used.
        var missing=localWarnings.Where(warning=>!BatchRomExecution.IsHashMismatch(warning)).ToArray();
        if(missing.Length>0)throw new InvalidDataException(string.Join(" | ",missing));
        var changedAssets=localWarnings.Where(BatchRomExecution.IsHashMismatch).Select(warning=>warning.Replace(": no aplicar automáticamente.",": se usa el archivo actual.",StringComparison.Ordinal)).ToArray();
        // The generic Batch preflight prefers installed CSVs. This execution has a
        // dedicated frozen dependency root, verified above, so only those hash warnings differ.
        var blocking=preflight.Warnings.Where(warning=>!BatchRomExecution.IsHashMismatch(warning)).ToArray();
        if(blocking.Length>0)throw new InvalidDataException(string.Join(" | ",blocking));
        token.ThrowIfCancellationRequested();
        var state=beforeRun is null?((Dictionary<string,string>?)null,(string?)null):await beforeRun();
        await File.WriteAllTextAsync(Path.Combine(workspace,"request.json"),JsonSerializer.Serialize(new{ProjectRoot=sourceRoot,TemplatePath=recipe,OutputDirectory=workspace,BaseName="preview",Count=1,RestoreBackups=false,KeepEditableProjects=true,PreviewOnly=true,AllowAssetMismatch=!strict&&changedAssets.Length>0,Language=project.GameConfiguration.Language,Seed=seed}),token);
        report?.Invoke("Ejecutando la receta sobre una copia temporal…");
        using var process=new Process{StartInfo=new ProcessStartInfo(BatchRomExecution.RunnerPath){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=workspace}};
        process.StartInfo.ArgumentList.Add("--batch-bridge");process.StartInfo.ArgumentList.Add(Path.Combine(workspace,"request.json"));
        process.StartInfo.Environment["DEFINITIVE_GLOBAL_PREVIEW_ROOT"]=workspace;
        process.StartInfo.Environment["TEMP"]=workspace;process.StartInfo.Environment["TMP"]=workspace;
        if(!process.Start())throw new InvalidOperationException("No se pudo iniciar el ejecutor de templates.");
        try{await process.WaitForExitAsync(token);}
        catch(OperationCanceledException)
        {
            // The engine only writes its own copy inside the workspace: stopping it leaves the source untouched.
            try{process.Kill(true);await process.WaitForExitAsync(CancellationToken.None);}catch(InvalidOperationException){}
            throw;
        }
        string result=Path.Combine(workspace,"preview-result.json"),error=Path.Combine(workspace,"3ds-progressive-batch-error.txt");
        if(process.ExitCode!=0||!File.Exists(result))throw new InvalidDataException(File.Exists(error)?await File.ReadAllTextAsync(error,CancellationToken.None):"El ejecutor no completó la vista previa.");
        using var data=JsonDocument.Parse(await File.ReadAllTextAsync(result,CancellationToken.None));
        var actions=data.RootElement.GetProperty("Actions").EnumerateArray().Select(node=>node.GetString()!).ToArray();
        if(!actions.SequenceEqual(frozen.Actions))throw new InvalidDataException("Las acciones ejecutadas difieren de la receta.");
        int used=data.RootElement.GetProperty("Seed").GetInt32();
        if(seed is int expected&&used!=expected)throw new InvalidDataException("El motor no usó la semilla indicada.");
        return new(used,Path.Combine(workspace,"preview-project"),changedAssets,state.Item1,state.Item2);
    }
    internal GlobalTemplatePreview InspectStage(string workspace,GlobalTemplateDocument document,IReadOnlyDictionary<string,string> hashes,string historyHash,int seed)
    {
        string stage=Path.Combine(workspace,"preview-project");var changes=new List<GlobalPreviewFile>();var known=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var (relative,hash) in hashes)
        {
            string target=Path.Combine(stage,relative);
            if(!File.Exists(target)&&Path.GetFileName(target).Equals("code.bin",StringComparison.OrdinalIgnoreCase))target=Path.Combine(Path.GetDirectoryName(target)!,".code.bin");
            if(!File.Exists(target))throw new InvalidDataException("La receta eliminó un archivo: "+relative);
            known.Add(Path.GetFullPath(target));string after=HashFile(target);
            if(after!=hash)changes.Add(new(relative,Path.Combine(project.ProjectRoot,relative),target,hash,after,new FileInfo(target).Length));
        }
        foreach(string directory in new[]{project.GameConfiguration.RomFS,project.GameConfiguration.ExeFS})
        {
            string copy=Path.Combine(stage,Path.GetRelativePath(project.ProjectRoot,directory));
            foreach(string file in Directory.EnumerateFiles(copy,"*",SearchOption.AllDirectories))
                if(!known.Contains(Path.GetFullPath(file)))throw new InvalidDataException("La receta añadió un recurso que necesita un instalador específico: "+Path.GetRelativePath(stage,file));
        }
        EnsureSourceUnchanged(hashes,historyHash);
        return new(workspace,document,hashes,historyHash,changes,seed);
    }
    private void EnsureSourceUnchanged(IReadOnlyDictionary<string,string> expected,string history)
    {
        var actual=Snapshot(project);
        if(actual.Count!=expected.Count||expected.Any(pair=>actual.GetValueOrDefault(pair.Key)!=pair.Value)||HistoryHash()!=history)
            throw new IOException("El proyecto o su historial cambiaron desde la vista previa. Genera una vista previa nueva.");
    }
    internal void Apply(GlobalTemplatePreview preview)
    {
        if(preview.Applied)throw new InvalidOperationException("Esta propuesta ya fue aplicada.");
        EnsureSourceUnchanged(preview.SourceHashes,preview.HistoryHash);
        var files=new List<FileChange>();
        foreach(var file in preview.Files)
        {
            if(HashFile(file.ProposedPath)!=file.AfterSha256)throw new IOException("La copia de vista previa cambió. Vuelve a previsualizar.");
            byte[] source=File.ReadAllBytes(file.SourcePath);
            if(ProjectHistory.Hash(source)!=file.BeforeSha256)throw new IOException("El archivo de origen cambió: "+file.RelativePath);
            files.Add(new(file.SourcePath,source,File.ReadAllBytes(file.ProposedPath)));
        }
        project.History.CommitGlobalTemplate(files,preview.Template,preview.Seed,preview.HistoryHash);preview.Applied=true;
    }
}
