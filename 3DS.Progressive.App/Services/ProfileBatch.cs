using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core.Randomizers;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// How a profile-based Batch uses seeds. <see cref="Profile"/>: the profile's own seeds; derived operations change per ROM through
/// <c>S_i = Derive(S, "rom", i)</c>, recorded seeds and embedded streams stay the same in every ROM. <see cref="Regenerate"/>: «Nuevas semillas,
/// mismas reglas» (P1.5) applied to each ROM's copy of the profile, deterministically from <c>S_i</c>; the saved profile never changes.
/// </summary>
internal enum ProfileBatchSeeds{Profile,Regenerate}

/// <summary>A profile-based Batch: which profile, which of its operations, how many ROMs, which seeds and where the results go.</summary>
internal sealed record ProfileBatchRequest(ProfileV2Document Profile,IReadOnlyCollection<string>? Selection,int Count,string? Master,
    ProfileBatchSeeds Seeds,string OutputDirectory,string BaseName,bool Trimmed,bool KeepProjects)
{
    /// <summary>ROM numbers (1-based) to build; null builds all of them. The others keep their seeds and are simply not built.</summary>
    internal IReadOnlyList<int>? Only {get;init;}
    /// <summary>
    /// P2.2-J: the official selection (profile, document, add-ons) this batch runs, with its catalog version, for the level guide of each ROM.
    /// The batch itself runs <see cref="Profile"/> with <see cref="Selection"/> like any profile; null for a user profile.
    /// </summary>
    internal (OfficialSelection Selection,string Catalog)? Official {get;init;}
}

/// <summary>How one operation draws in one ROM: <c>registered</c>, <c>derived</c>, <c>embedded-stream</c>, <c>legacy-stream</c> or <c>none</c>.</summary>
internal sealed record ProfileBatchSeedLine(string Operation,string Title,string Kind,int? Seed32,bool VariesPerRom);
internal sealed record ProfileBatchRomPlan(int Number,int Rom,string? RomSeed,int LegacyDraw,ProfileV2Document Document,ProfilePlan Plan,
    IReadOnlyList<ProfileBatchSeedLine> Seeds)
{
    internal string File(ProfileBatchRequest r)=>Path.Combine(Path.GetFullPath(r.OutputDirectory),$"{r.BaseName}_{Number:00}.3ds");
    internal string ProjectFolder(ProfileBatchRequest r)=>Path.Combine(Path.GetFullPath(r.OutputDirectory),$"{r.BaseName}_{Number:00}_Project");
}
internal sealed record ProfileBatchPlan(ProfileBatchRequest Request,ulong Master,string MasterSource,IReadOnlyList<ProfileBatchRomPlan> Roms,
    IReadOnlyList<ProfileRunDiagnostic> Problems,IReadOnlyList<string> Warnings,IReadOnlyList<string> Notes)
{
    internal bool Executable=>Problems.Count==0&&Roms.Count>0;
    internal ProfileBatchRomPlan[] Building=>Roms.Where(r=>Request.Only is null||Request.Only.Contains(r.Number)).ToArray();
    internal string Manifest=>Path.Combine(Path.GetFullPath(Request.OutputDirectory),Request.BaseName+ProfileBatch.ManifestSuffix);
    internal string ProfileCopy=>Path.Combine(Path.GetFullPath(Request.OutputDirectory),Request.BaseName+"_batch-profile"+ProfileV2.Extension);
}

internal sealed record ProfileBatchProgress(int Number,int Index,int Total,int Done,string Stage,string Detail,double RomPercent,double OverallPercent);

/// <summary>The outcome of one ROM: <c>completed</c>, <c>failed</c>, <c>cancelled</c> or <c>skipped</c> (not reached).</summary>
internal sealed record ProfileBatchRomResult(int Number,string Status,string? Error,string? File,string? Sha256,long? Bytes,string? InputContentSha256,
    string? ContentSha256,ProfileRunReport? Report,string? Project)
{
    /// <summary>
    /// The ROM's working copy, kept instead of deleted: an engine whose end was not confirmed may still use it, or the extracted project the
    /// user asked to keep could not be moved to its final folder. Null when nothing was kept.
    /// </summary>
    internal string? Retained {get;init;}
    /// <summary>A completed ROM whose extracted project could not be kept: the ROM is valid and published, the project is not.</summary>
    internal string? ProjectError {get;init;}
    /// <summary>P2.2-G: the level guide written beside the ROM (<c>&lt;rom&gt;_level-caps.txt</c>), or why it was not. Not part of the manifest.</summary>
    internal string? LevelGuide {get;init;}
    internal string? LevelGuideError {get;init;}
}

internal sealed record ProfileBatchResult(ProfileBatchPlan Plan,IReadOnlyList<ProfileBatchRomResult> Roms,bool Cancelled,string Manifest)
{
    internal int Completed=>Roms.Count(r=>r.Status==ProfileBatch.Completed);
    /// <summary>Every folder the batch kept (working copies), never deleted by any level of cleanup.</summary>
    internal IReadOnlyList<string> Retained=>Roms.Where(r=>r.Retained is not null).Select(r=>r.Retained!).ToArray();
    /// <summary>Why the manifest could not be updated (it stopped being this batch's): the batch stopped there. Null when it is complete.</summary>
    internal string? ManifestError {get;init;}
}

/// <summary>
/// The batch's common inputs as it starts: <see cref="Content"/>, the project files of the content manifest (<see cref="GlobalTemplateApplication.Snapshot"/>),
/// and <see cref="Files"/>, every file a ROM's copy is made of (those, plus the title's headers the snapshot leaves out, such as ORAS's NCCH
/// header, and the history with its contents), keyed by their path in the copy. Every ROM must start from exactly these bytes.
/// </summary>
internal sealed record ProfileBatchOrigin(IReadOnlyDictionary<string,string> Content,IReadOnlyDictionary<string,string> Files);

/// <summary>
/// Profile-based Batch (P1.6). There is no second engine: every ROM is an isolated copy of the project where <see cref="ProfileRunner"/>
/// plans and executes the profile exactly as the profile manager does on the project, with <c>Rom = i</c>; the copy is then rebuilt with
/// the existing rebuild service. The source project is only read. A failure or a cancellation never leaves a result presented as valid:
/// a ROM is written to its final name only after it was built and hashed, and the manifest records every ROM's status and seeds.
/// </summary>
internal sealed class ProfileBatch
{
    internal const string Format="definitive-randomizer-profile-batch",ManifestSuffix="_profile-batch.json",Completed="completed",Failed="failed",
        Cancelled="cancelled",Skipped="skipped",ContentScheme="content-manifest-v1";
    internal const int Version=1,MaxRoms=50;
    /// <summary>Named <c>dr-seed-1</c> streams of a ROM seed that the Batch draws from (documented in the manifest).</summary>
    internal const string LegacyDrawStream="batch.legacy-draw",RegenerateStream="batch.regenerate.";

    internal delegate Task RebuildRom(GameProjectSession stage,string target,bool trimmed,Action<string,int>? progress);

    private readonly GameProjectSession _source;
    private readonly ProfileExecutorRegistry? _executors;
    private readonly ProfileOperationRegistry? _types;
    private readonly RebuildRom _rebuild;
    private readonly ExeFsBuildCache _exeFs=new();
    /// <summary>Test seam: runs after a ROM's stage is ready and before its plan (the number of the ROM).</summary>
    internal Action<int>? AfterStage {get;init;}

    internal ProfileBatch(GameProjectSession source,ProfileExecutorRegistry? executors=null,ProfileOperationRegistry? types=null,RebuildRom? rebuild=null)
    {
        _source=source;_executors=executors;_types=types;
        _rebuild=rebuild??((stage,target,trimmed,progress)=>new GameRomRebuildService(stage,_exeFs)
            .BuildAsync(trimmed?RomRebuildKind.Trimmed3DS:RomRebuildKind.Full3DS,target,progress is null?null:(t,v,_)=>progress(t,v)));
    }

    // ---- plan ------------------------------------------------------------------------------------------------------------

    /// <summary>The ROM seed <c>S_i</c> and the stream draw of ROM <paramref name="rom"/> (0-based) of a batch with master <paramref name="master"/>.</summary>
    internal static (ulong RomSeed,int LegacyDraw) RomSeeds(ulong master,int rom)
    {
        ulong romSeed=DrSeed.ForRom(master,rom);
        return (romSeed,DrSeed.ToSeed32(DrSeed.ForStream(romSeed,LegacyDrawStream)));
    }

    /// <summary>
    /// The profile a ROM runs. In <see cref="ProfileBatchSeeds.Regenerate"/> mode it is <see cref="ProfileEditing.Regenerate"/> with every
    /// embedded stream drawing from the ROM seed (<c>batch.regenerate.&lt;k&gt;</c>), so the same batch master always gives the same profiles.
    /// </summary>
    internal static ProfileV2Document RomDocument(ProfileV2Document d,ProfileBatchSeeds seeds,ulong romSeed,ProfileOperationRegistry? types=null,ProfileExecutorRegistry? executors=null)
    {
        if(seeds==ProfileBatchSeeds.Profile)return d;
        int k=0;
        var modified=DateTime.Parse(d.ModifiedUtc,System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.AdjustToUniversal|System.Globalization.DateTimeStyles.AssumeUniversal);
        return ProfileEditing.Regenerate(d,modified,()=>DrSeed.ToSeed32(DrSeed.ForStream(romSeed,RegenerateStream+(k++).ToString(System.Globalization.CultureInfo.InvariantCulture))),types,executors);
    }

    /// <summary>Validates the whole batch on the source project (read only) and resolves every ROM's seeds. Writes nothing.</summary>
    internal ProfileBatchPlan Plan(ProfileBatchRequest r)
    {
        var problems=new List<ProfileRunDiagnostic>();var warnings=new List<string>();var notes=new List<string>();
        void Problem(string code,string message)=>problems.Add(new(code,null,message));
        var d=r.Profile;
        ProfileBatchPlan Result(ulong master,string source,IReadOnlyList<ProfileBatchRomPlan> roms)=>new(r,master,source,roms,problems,warnings,notes);

        if(r.Count is <1 or >MaxRoms)Problem("count-invalid",$"Se admiten de 1 a {MaxRoms} ROMs por lote.");
        if(r.Only is {} only&&(only.Count==0||only.Any(n=>n<1||n>r.Count)||only.Distinct().Count()!=only.Count))Problem("only-invalid","Las ROMs a generar deben ser números distintos entre 1 y "+r.Count+".");
        if(r.BaseName.Length==0||r.BaseName.Contains("..")||r.BaseName.IndexOfAny(Path.GetInvalidFileNameChars())>=0)Problem("name-invalid","Nombre de salida no válido.");
        if(string.IsNullOrWhiteSpace(r.OutputDirectory))Problem("output-invalid","Elige una carpeta de salida.");
        else
        {
            string target=Path.GetFullPath(r.OutputDirectory),root=Path.GetFullPath(_source.ProjectRoot).TrimEnd(Path.DirectorySeparatorChar);
            if(target.TrimEnd(Path.DirectorySeparatorChar).Equals(root,StringComparison.OrdinalIgnoreCase)||target.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                Problem("output-inside-project","El destino no puede estar dentro del proyecto de origen.");
        }
        if(_source.Generation is not (6 or 7))Problem("platform-unsupported","Batch por perfil requiere un proyecto 3DS de Gen6 o Gen7.");
        // A history kept outside the project (PROGRESSIVE_STATE_DIR) is copied inside each working copy; a kept project could not find it again.
        if(r.KeepProjects&&HistoryOutside(_source))
            Problem("keep-external","El historial de este proyecto se guarda fuera de su carpeta: un proyecto conservado no podría encontrarlo. Desmarca «Conservar también el proyecto extraído».");

        // The batch master S: the profile's fixed one, the one asked for, or a new one recorded in the manifest.
        ulong master=0;string source="drawn";
        bool fixedDr=d.Seed.Scheme==DrSeed.Scheme&&d.Seed.Policy==ProfileV2.Fixed;
        if(fixedDr)
        {
            master=DrSeed.Parse(d.Seed.Master!);source="profile";
            if(r.Master is {Length:>0} asked&&(!DrSeed.TryParse(asked.Trim(),out var other)||other!=master))
                Problem("seed-fixed","El perfil tiene semilla fija ("+d.Seed.Master+"): el lote usa esa semilla. Para otra, cambia la política de semilla en el gestor o usa «Nuevas semillas, mismas reglas».");
        }
        else if(r.Master is {Length:>0} text)
        {
            if(DrSeed.TryParse(text.Trim(),out master))source="requested";
            else Problem("seed-invalid","La semilla del lote debe ser un entero decimal entre 0 y 18446744073709551615.");
        }
        else master=DrSeed.NewMaster();
        if(r.Seeds==ProfileBatchSeeds.Regenerate&&d.Seed.Scheme!=DrSeed.Scheme)
            Problem("regenerate-unsupported","Este perfil es una receta convertida de un único flujo: ya sortea su semilla en cada ROM; «Nuevas semillas, mismas reglas» no se aplica.");
        if(problems.Count>0)return Result(master,source,[]);

        var roms=new List<ProfileBatchRomPlan>();
        for(int i=0;i<r.Count;i++)
        {
            var (romSeed,draw)=RomSeeds(master,i);
            ProfileV2Document doc;
            try{doc=RomDocument(d,r.Seeds,romSeed,_types,_executors);}
            catch(ProfileV2Exception e){Problem("profile-invalid",e.Message);break;}
            var options=Options(doc,r,master,i,draw);
            var plan=ProfileRunner.Plan(doc,_source,options,_executors,_types);
            foreach(var p in plan.Problems)
                if(!problems.Any(x=>x.Code==p.Code&&x.Operation==p.Operation&&x.Message==p.Message))problems.Add(p);
            if(!plan.Executable)
            {
                if(plan.Problems.Count==0)Problem("selection-empty","La selección no tiene operaciones.");
                break;
            }
            roms.Add(new(i+1,i,d.Seed.Scheme==DrSeed.Scheme?DrSeed.Format(romSeed):null,draw,doc,plan,SeedLines(plan,r.Seeds)));
        }
        if(problems.Count>0)return Result(master,source,[]);
        var first=roms[0];
        notes.AddRange(first.Plan.Notes.Distinct());

        // Outputs are never replaced.
        var plannedBatch=Result(master,source,roms);
        foreach(var rom in plannedBatch.Building)
        {
            if(System.IO.File.Exists(rom.File(r))||Directory.Exists(rom.File(r)))Problem("output-exists","Ya existe "+Path.GetFileName(rom.File(r))+": elige otro nombre o carpeta.");
            if(r.KeepProjects&&(Directory.Exists(rom.ProjectFolder(r))||System.IO.File.Exists(rom.ProjectFolder(r))))Problem("output-exists","Ya existe la carpeta "+Path.GetFileName(rom.ProjectFolder(r))+".");
        }
        if(System.IO.File.Exists(plannedBatch.Manifest))Problem("output-exists","Ya existe el informe "+Path.GetFileName(plannedBatch.Manifest)+": elige otro nombre de salida.");
        if(System.IO.File.Exists(plannedBatch.ProfileCopy))Problem("output-exists","Ya existe "+Path.GetFileName(plannedBatch.ProfileCopy)+": elige otro nombre de salida.");
        if(problems.Count>0)return Result(master,source,[]);

        // What the user must know about variety: recorded seeds are never changed to make ROMs differ.
        var same=first.Seeds.Where(s=>!s.VariesPerRom&&s.Kind!="none").ToArray();
        if(r.Count>1&&same.Length>0)
        {
            // P2.2-H01: an operation whose executor needs its recorded seed keeps it under «Nuevas semillas» and repeats in every ROM.
            var executors=_executors??ProfileExecutorRegistry.Default;
            int pinned=same.Count(s=>d.Operations.FirstOrDefault(o=>o.Id==s.Operation) is {} op&&executors.RequiresRecordedSeed(op)),variable=same.Length-pinned;
            string count=same.Length==1?"1 operación usa una semilla registrada y dará":$"{same.Length} operaciones usan semillas registradas y darán";
            if(variable==0)
                warnings.Add(count+" el mismo resultado en todas las ROMs: necesitan su semilla registrada y «Nuevas semillas, mismas reglas» no la cambia.");
            else if(pinned==0)
                warnings.Add(count+" el mismo resultado en todas las ROMs. Para variarlas sin tocar el perfil, usa «Nuevas semillas, mismas reglas».");
            else
                warnings.Add(count+" el mismo resultado en todas las ROMs. «Nuevas semillas, mismas reglas» varía "+variable+" de ellas; "+(pinned==1?"la otra necesita su semilla registrada y repetirá":"las otras "+pinned+" necesitan su semilla registrada y repetirán")+" su resultado.");
        }
        if(r.Count>1&&first.Seeds.All(s=>!s.VariesPerRom))
            warnings.Add("Ninguna operación cambia de una ROM a otra: todas las ROMs tendrán el mismo contenido.");
        return plannedBatch;
    }

    private static ProfileRunOptions Options(ProfileV2Document doc,ProfileBatchRequest r,ulong master,int rom,int draw)=>new()
    {
        Selection=r.Selection,Rom=rom,LegacyDraw=draw,
        // Only a dr-seed-1 profile has a run master; a converted recipe's stream is the per-ROM draw.
        Master=doc.Seed.Scheme==DrSeed.Scheme?master:null,
    };

    private static IReadOnlyList<ProfileBatchSeedLine> SeedLines(ProfilePlan plan,ProfileBatchSeeds seeds)
    {
        var lines=new List<ProfileBatchSeedLine>();
        foreach(var unit in plan.Units)
            foreach(var op in unit.Operations)
            {
                (string kind,bool varies)=op.Rng.Mode switch
                {
                    ProfileOperationRegistry.RngNone=>("none",false),
                    ProfileOperationRegistry.RngDerived=>("derived",true),
                    ProfileOperationRegistry.RngExplicit=>("registered",false),
                    _ when op.Rng.Stream is not null=>("embedded-stream",seeds==ProfileBatchSeeds.Regenerate),
                    // The single stream of a converted recipe: per run, or xy-v1 fixed with its index stride; never the same unless it is one ROM.
                    _=>("legacy-stream",true),
                };
                lines.Add(new(op.Id,op.Title,kind,unit.LegacySeed??unit.Rng?.Seed32,varies));
            }
        return lines;
    }

    // ---- execute ---------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Builds every planned ROM in order, each on its own copy. A failed ROM is reported and the batch goes on with the next one; a
    /// cancellation stops at the next safe point (a rebuild already started finishes and is verified). The manifest is rewritten after
    /// every ROM, so an interrupted batch still says what it produced.
    /// </summary>
    internal async Task<ProfileBatchResult> ExecuteAsync(ProfileBatchPlan plan,Action<ProfileBatchProgress>? progress=null,CancellationToken token=default)
    {
        if(!plan.Executable)throw new ProfileRunException("plan-blocked","El lote no se puede ejecutar: "+string.Join(" · ",plan.Problems.Select(p=>p.Message)));
        var r=plan.Request;var building=plan.Building;
        string output=Path.GetFullPath(r.OutputDirectory);Directory.CreateDirectory(output);
        var results=building.Select(rom=>new ProfileBatchRomResult(rom.Number,Skipped,null,null,null,null,null,null,null,null)).ToArray();
        bool cancelled=false;string? manifestError=null;
        var created=DateTimeOffset.UtcNow;
        // The manifest is created only if it still does not exist (one may have appeared since the plan); from then on it belongs to this batch.
        var manifest=new ManifestFile(plan.Manifest);
        manifest.Create(Manifest(plan,results,created,cancelled,output));
        // The exact profile of the batch, beside its manifest: the batch can be repeated without the library.
        try{WriteNew(plan.ProfileCopy,ProfileV2.Write(r.Profile,_types));}
        catch{manifest.Abandon();throw;}
        // The project as the batch starts: every ROM is copied from exactly these bytes.
        ProfileBatchOrigin origin=new(new Dictionary<string,string>(),new Dictionary<string,string>());
        string? startError=null;
        try{origin=await Task.Run(()=>Origin(_source,token),token).ConfigureAwait(false);}
        catch(OperationCanceledException){cancelled=true;}
        // An interrupted save or an unreadable project: no ROM starts, and the manifest says why.
        catch(Exception e)when(e is IOException or InvalidDataException or UnauthorizedAccessException)
        {startError="No se pudo fijar el estado inicial del proyecto: "+e.Message;for(int k=0;k<results.Length;k++)results[k]=results[k] with {Status=Failed,Error=startError};}
        string scratch=Path.Combine(output,".definitive-temp-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
            for(int k=0;k<building.Length&&!cancelled&&startError is null;k++)
            {
                var rom=building[k];
                void Report(string stage,string detail,double percent)=>progress?.Invoke(new(rom.Number,k+1,building.Length,results.Count(x=>x.Status==Completed),stage,detail,percent,
                    Math.Clamp((k+percent/100)/building.Length*100,0,100)));
                if(token.IsCancellationRequested){cancelled=true;break;}
                results[k]=await BuildRomAsync(plan,rom,origin,scratch,Report,token).ConfigureAwait(false);
                if(results[k].Status==Cancelled)cancelled=true;
                manifestError=manifest.Update(Manifest(plan,results,created,cancelled,output));
                if(manifestError is not null)break;
                if(cancelled)break;
            }
            if(manifestError is not null)
            {
                for(int k=0;k<results.Length;k++)if(results[k].Status==Skipped)results[k]=results[k] with {Status=Cancelled,Error="El lote se detuvo antes de esta ROM: su informe ya no se podía actualizar."};
            }
            else
            {
                if(cancelled)for(int k=0;k<results.Length;k++)if(results[k].Status==Skipped)results[k]=results[k] with {Status=Cancelled,Error="Lote cancelado antes de empezar esta ROM."};
                manifestError=manifest.Update(Manifest(plan,results,created,cancelled,output));
            }
        }
        finally{CleanScratch(scratch,results.Where(x=>x.Retained is not null).Select(x=>x.Retained!).ToArray());}
        return new(plan,results,cancelled||manifestError is not null,plan.Manifest){ManifestError=manifestError};
    }

    /// <summary>
    /// Removes the batch's scratch folder, except the working copies kept on purpose (an engine that may still use one, or a project that
    /// could not be moved): no level of cleanup deletes them, nor the folder that holds them.
    /// </summary>
    private static void CleanScratch(string scratch,IReadOnlyCollection<string> retained)
    {
        if(retained.Count==0){DeleteBestEffort(scratch);return;}
        var keep=retained.Select(p=>Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach(string folder in Directory.EnumerateDirectories(scratch))if(!keep.Contains(Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar)))DeleteBestEffort(folder);
            foreach(string file in Directory.EnumerateFiles(scratch))try{System.IO.File.Delete(file);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        catch(IOException){}catch(UnauthorizedAccessException){}
    }

    private async Task<ProfileBatchRomResult> BuildRomAsync(ProfileBatchPlan plan,ProfileBatchRomPlan rom,ProfileBatchOrigin origin,string scratch,Action<string,string,double> report,CancellationToken token)
    {
        var r=plan.Request;
        string stage=Path.Combine(scratch,$"rom-{rom.Number:00}");
        bool keepStage=false;string? input=null,content=null;ProfileRunReport? run=null;
        // Once the ROM has its final name it is published: nothing after that may present it as failed.
        ProfileBatchRomResult? published=null;
        ProfileBatchRomResult Result(string status,string? error)=>published??new(rom.Number,status,error,null,null,null,input,content,run,null);
        try
        {
            report("Copia aislada","Copiando RomFS, ExeFS e historial del proyecto…",2);
            input=await Task.Run(()=>CopyProject(_source,stage,origin,token),token).ConfigureAwait(false);
            AfterStage?.Invoke(rom.Number);
            token.ThrowIfCancellationRequested();
            report("Planificación","Comprobando el perfil sobre la copia…",12);
            var session=await Task.Run(()=>OpenCopy(_source,stage),token).ConfigureAwait(false);
            var options=Options(rom.Document,r,plan.Master,rom.Rom,rom.LegacyDraw);
            var staged=ProfileRunner.Plan(rom.Document,session,options,_executors,_types);
            if(!staged.Executable)return Result(Failed,"El perfil no se puede aplicar en la copia: "+string.Join(" · ",staged.Problems.Select(p=>p.Message)));
            // The copy must draw exactly what the batch planned and recorded.
            if(SeedKey(staged)!=SeedKey(rom.Plan))return Result(Failed,"Las semillas de la copia no coinciden con las planificadas. No se ha generado la ROM.");
            report("Aplicación",staged.Units.Count+" pasos del perfil…",18);
            int done=0;
            var counted=staged with {Options=staged.Options with {Probe=step=>{if(step=="unit")report("Aplicación",$"{++done}/{staged.Units.Count} pasos del perfil",18+50.0*done/Math.Max(1,staged.Units.Count));}}};
            // The probe is part of the options, not of the fingerprint: the plan keeps its identity.
            run=await ProfileRunner.ExecuteAsync(counted,session,token).ConfigureAwait(false);
            report("Verificación","Huella del contenido generado…",70);
            content=await Task.Run(()=>ContentSha256(GlobalTemplateApplication.Snapshot(session)),token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            // P2.2-G: the level guide is read from the copy now (it is deleted after the rebuild) and written beside the ROM once it is
            // published. Read-only; a guide that cannot be made never fails the ROM.
            string? guideText=null,guideError=null;
            try{var header=(plan.Request.Official is {} official?LevelGuideHeader.ForOfficial($"Batch por perfil · ROM {rom.Number:00}",official.Selection,official.Catalog,run.Master):
                    new LevelGuideHeader($"Batch por perfil · ROM {rom.Number:00}",rom.Document.Name,null,run.Master)) with {RomSeed=rom.RomSeed};guideText=await Task.Run(()=>LevelGuide.Build(session,header),token).ConfigureAwait(false);}
            catch(Exception e)when(e is not OperationCanceledException and not OutOfMemoryException){guideError=e.Message;}
            token.ThrowIfCancellationRequested();
            report("Reconstrucción",r.Trimmed?"Trimmed .3DS":".3DS completo",72);
            string temporary=Path.Combine(scratch,$"{r.BaseName}_{rom.Number:00}.3ds");
            await _rebuild(session,temporary,r.Trimmed,(text,value)=>report("Reconstrucción",text,72+value*0.26)).ConfigureAwait(false);
            if(!System.IO.File.Exists(temporary)||new FileInfo(temporary).Length<512)return Result(Failed,"La reconstrucción no produjo una ROM válida.");
            string sha;long bytes=new FileInfo(temporary).Length;
            using(var stream=new FileStream(temporary,FileMode.Open,FileAccess.Read,FileShare.Read,1<<20,FileOptions.SequentialScan))
                sha=Convert.ToHexString(await SHA256.HashDataAsync(stream,CancellationToken.None).ConfigureAwait(false));
            // Final name only now, and never over an existing file.
            string final=rom.File(r);
            System.IO.File.Move(temporary,final,false);
            published=new(rom.Number,Completed,null,final,sha,bytes,input,content,run,null);
            if(guideText is not null)
            {
                string guide=LevelGuide.BatchPath(final);
                try
                {
                    // Never over an existing file, as the ROM itself.
                    using(var stream=new FileStream(guide,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    using(var writer=new StreamWriter(stream,new System.Text.UTF8Encoding(false)))writer.Write(guideText);
                    published=published with {LevelGuide=guide};
                }
                catch(Exception e)when(e is IOException or UnauthorizedAccessException){guideError=e.Message;}
            }
            if(guideError is not null)published=published with {LevelGuideError="La ROM es válida; no se pudo generar su guía de niveles: "+guideError};
            if(r.KeepProjects)
            {
                // The ROM is already valid and published; keeping its project is a second, separate result. A move that fails leaves the
                // copy whole (same volume: a rename), so it is kept where it is and reported, never deleted.
                string folder=rom.ProjectFolder(r);
                try
                {
                    if(Directory.Exists(folder)||System.IO.File.Exists(folder))throw new IOException("ya existe "+Path.GetFileName(folder)+".");
                    Directory.Move(stage,folder);
                    published=published with {Project=folder};
                }
                catch(Exception e)when(e is IOException or UnauthorizedAccessException)
                {
                    keepStage=true;
                    published=published with {Retained=stage,ProjectError="La ROM es válida, pero no se pudo conservar su proyecto extraído en "+Path.GetFileName(folder)+": "+e.Message+
                        " Su copia de trabajo se conserva en la carpeta temporal del lote."};
                }
            }
            report("Completada",Path.GetFileName(final),100);
            return published;
        }
        catch(OperationCanceledException){return Result(Cancelled,"Cancelada por el usuario: esta ROM no se generó.");}
        catch(ProfileRunException e)when(e.InnerException is EngineTerminationException)
        {
            // An engine that may still use its stage: the copy is kept, never deleted under it, by this level or by the batch's cleanup.
            keepStage=true;return Result(Failed,e.Message+" Se conserva la copia de trabajo de esta ROM en la carpeta temporal del lote.") with {Retained=stage};
        }
        catch(Exception e)when(e is ProfileRunException or IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {return Result(Failed,e.Message);}
        finally{if(!keepStage&&Directory.Exists(stage))DeleteBestEffort(stage);}
    }

    private static string SeedKey(ProfilePlan p)=>string.Join("|",p.Units.Select(u=>u.LegacySeed+":"+(u.Rng is null?"":JsonSerializer.Serialize(u.Rng.Describe()))));

    // ---- isolated copy ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// A file of a ROM's copy: where it comes from and its key. A project file's key is its path in the copy; a history file's key is logical
    /// (<c>history/journal</c>, <c>history/extension</c>, <c>history/&lt;folder&gt;/…</c>), because the history's file names depend on the
    /// project's folder: the copy's own history places it (<see cref="Destination"/>).
    /// </summary>
    private sealed record Input(string From,string Key,string? State=null);
    private const string HistoryKey="history/";
    private static string Destination(Input input,string target,ProjectHistory history)=>input.Key switch
    {
        HistoryKey+"journal"=>history.JournalPath,
        HistoryKey+"extension"=>history.ExtensionPath,
        _ when input.State is not null=>Path.Combine(history.StorageDirectory,input.State),
        _=>Path.Combine(target,input.Key),
    };

    /// <summary>
    /// What a ROM's copy is made of, as the project is now: RomFS, ExeFS, the ExHeader and NCCH headers (as the classic Batch), the project's
    /// history (journal, V3 extension and its contents) and the originals the map restorers keep, each with its path in the copy (the history
    /// goes where <see cref="OpenCopy"/> reads it). Restore points and the project's other files are not part of it.
    /// </summary>
    private static List<Input> Inputs(GameProjectSession source)
    {
        string root=Path.GetFullPath(source.ProjectRoot);
        var inputs=new List<Input>();
        void Tree(string from,string to)
        {
            if(!Directory.Exists(from))return;
            if((System.IO.File.GetAttributes(from)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("El proyecto contiene un enlace de directorio: "+from);
            foreach(string file in Directory.EnumerateFiles(from))inputs.Add(new(file,Path.Combine(to,Path.GetFileName(file))));
            foreach(string child in Directory.EnumerateDirectories(from))Tree(child,Path.Combine(to,Path.GetFileName(child)));
        }
        Tree(source.GameConfiguration.RomFS,Path.GetRelativePath(root,source.GameConfiguration.RomFS));
        Tree(source.GameConfiguration.ExeFS,Path.GetRelativePath(root,source.GameConfiguration.ExeFS));
        foreach(string file in Directory.EnumerateFiles(root))
        {
            string name=Path.GetFileName(file);
            bool header=name.Contains("exheader",StringComparison.OrdinalIgnoreCase)||name.StartsWith("decryptedexh",StringComparison.OrdinalIgnoreCase)||
                Path.GetExtension(name).Equals(".exh",StringComparison.OrdinalIgnoreCase)||ProfileStage.ContextFiles.Contains(name,StringComparer.OrdinalIgnoreCase);
            if(header)inputs.Add(new(file,name));
        }
        Tree(Path.Combine(root,"custom_balance_templates"),"custom_balance_templates");
        // The history goes where the copy's session reads it (see Destination).
        if(System.IO.File.Exists(source.History.JournalPath))inputs.Add(new(source.History.JournalPath,HistoryKey+"journal"));
        if(System.IO.File.Exists(source.History.ExtensionPath))inputs.Add(new(source.History.ExtensionPath,HistoryKey+"extension"));
        string from=source.History.StorageDirectory;
        foreach(string folder in new[]{ProjectHistory.BlobFolder,"map3ds-originales"})
        {
            int first=inputs.Count;
            Tree(Path.Combine(from,folder),folder);
            for(int i=first;i<inputs.Count;i++)inputs[i]=new(inputs[i].From,HistoryKey+inputs[i].Key.Replace('\\','/'),inputs[i].Key);
        }
        return inputs;
    }

    /// <summary>
    /// Pins the batch's common inputs (<see cref="ProfileBatchOrigin"/>): the snapshot of the content manifest, plus the fingerprint of every
    /// other file a copy is made of (title headers the snapshot leaves out and the history). As in the profile runner (P1.4), an interrupted
    /// save is refused, never recovered, and a header or history that changes afterwards is never taken as the new original.
    /// </summary>
    internal static ProfileBatchOrigin Origin(GameProjectSession source,CancellationToken token=default)
    {
        source.History.RejectPending();
        var content=GlobalTemplateApplication.Snapshot(source);
        var files=new Dictionary<string,string>(content,StringComparer.OrdinalIgnoreCase);
        foreach(var input in Inputs(source))
        {
            token.ThrowIfCancellationRequested();
            if(!files.ContainsKey(input.Key))files[input.Key]=GlobalTemplateApplication.HashFile(input.From);
        }
        return new(content,files);
    }

    /// <summary>
    /// Copies a ROM's inputs (<see cref="Inputs"/>) into <paramref name="target"/>. Full copies, never links. Every file is hashed while it is
    /// copied and the whole copy (which files and their bytes: project, title headers and history) must be exactly <paramref name="origin"/>,
    /// the project as the batch started: a project, header or history changed since then is refused. Returns the content manifest SHA-256.
    /// </summary>
    internal static string CopyProject(GameProjectSession source,string target,ProfileBatchOrigin origin,CancellationToken token=default)
    {
        if(Directory.Exists(target))throw new IOException("La copia de trabajo ya existe: "+target);
        source.History.RejectPending();
        var copied=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        Directory.CreateDirectory(target);
        // The copy's history: in the copy, or in its own state folder when the source keeps it outside.
        var history=new ProjectHistory(target,string.Empty,StageStorage(source,target));
        byte[] buffer=new byte[1<<20];
        foreach(var input in Inputs(source))
        {
            token.ThrowIfCancellationRequested();
            if((System.IO.File.GetAttributes(input.From)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("El proyecto contiene un enlace: "+input.From);
            string to=Destination(input,target,history);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using(var stream=new FileStream(input.From,FileMode.Open,FileAccess.Read,FileShare.Read,1<<16,FileOptions.SequentialScan))
            using(var output=new FileStream(to,FileMode.CreateNew,FileAccess.Write,FileShare.None,1<<16))
            {
                int read;
                while((read=stream.Read(buffer,0,buffer.Length))>0){hash.AppendData(buffer,0,read);output.Write(buffer,0,read);}
            }
            copied[input.Key]=Convert.ToHexString(hash.GetHashAndReset());
        }
        // The copy is the batch's starting point: the same title, content and initial history, byte for byte, and nothing else.
        var origins=origin.Files;
        if(copied.Count!=origins.Count||origins.Any(p=>!string.Equals(copied.GetValueOrDefault(p.Key),p.Value,StringComparison.OrdinalIgnoreCase)))
        {
            string? what=origins.Keys.Concat(copied.Keys).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(k=>!string.Equals(copied.GetValueOrDefault(k),origins.GetValueOrDefault(k),StringComparison.OrdinalIgnoreCase));
            throw new IOException("El proyecto de origen cambió desde que empezó el lote"+(what is null?"":" ("+what.Replace('\\','/')+")")+": la copia no coincide con él. No se ha generado esta ROM.");
        }
        return ContentSha256(copied.Where(p=>origin.Content.ContainsKey(p.Key)).ToDictionary(p=>p.Key,p=>p.Value,StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>True when the project's history lives outside its folder (PROGRESSIVE_STATE_DIR, development and tests).</summary>
    internal static bool HistoryOutside(GameProjectSession source)=>
        !Path.GetFullPath(source.History.StorageDirectory).TrimEnd(Path.DirectorySeparatorChar).Equals(Path.GetFullPath(source.ProjectRoot).TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase);
    /// <summary>Where a working copy keeps its history: in the copy itself (null, the default) or, when the source keeps it outside, in a state folder inside the copy.</summary>
    internal static string? StageStorage(GameProjectSession source,string stage)=>HistoryOutside(source)?Path.Combine(Path.GetFullPath(stage),".batch-state"):null;
    /// <summary>Opens a working copy made by <see cref="CopyProject"/>, with its history where the copy keeps it.</summary>
    internal static GameProjectSession OpenCopy(GameProjectSession source,string stage)=>GameProjectSession.Open(stage,false,StageStorage(source,stage));

    /// <summary>
    /// SHA-256 of the content manifest (<c>content-manifest-v1</c>): one «path=SHA-256» line per RomFS, ExeFS and header file, paths relative to
    /// the project with «/», sorted ordinally. The container's own SHA-256 is not a content comparison (NCSD metadata is not deterministic).
    /// </summary>
    internal static string ContentSha256(IReadOnlyDictionary<string,string> snapshot)
    {
        var text=new StringBuilder();
        foreach(var (path,sha) in snapshot.Select(p=>(p.Key.Replace('\\','/'),p.Value.ToUpperInvariant())).OrderBy(p=>p.Item1,StringComparer.Ordinal))
            text.Append(path).Append('=').Append(sha).Append('\n');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    // ---- manifest --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The batch's manifest file. <see cref="Create"/> never replaces a file (one may have appeared since the plan); <see cref="Update"/> replaces
    /// it only while it is still the last version this batch wrote, otherwise it leaves it alone and says why.
    /// </summary>
    private sealed class ManifestFile(string path)
    {
        private string? _last;
        private string Temporary()=>path+"."+Guid.NewGuid().ToString("N")+".tmp";
        private static string Write(string temporary,byte[] bytes)
        {
            using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))stream.Write(bytes);
            return Convert.ToHexString(SHA256.HashData(bytes));
        }
        internal void Create(byte[] bytes)
        {
            string temporary=Temporary();
            try{string sha=Write(temporary,bytes);System.IO.File.Move(temporary,path,false);_last=sha;}
            catch(IOException)when(System.IO.File.Exists(path))
            {throw new IOException("Apareció el informe "+Path.GetFileName(path)+" después de planificar: no se reemplaza. Planifica de nuevo con otro nombre.");}
            finally{try{System.IO.File.Delete(temporary);}catch(IOException){}catch(UnauthorizedAccessException){}}
        }
        /// <summary>Replaces the manifest; null on success, or why it was not replaced (it is no longer this batch's, or it cannot be written).</summary>
        internal string? Update(byte[] bytes)
        {
            string temporary=Temporary();
            try
            {
                string now=System.IO.File.Exists(path)?Convert.ToHexString(SHA256.HashData(System.IO.File.ReadAllBytes(path))):"";
                if(!string.Equals(now,_last,StringComparison.OrdinalIgnoreCase))
                    return "El informe "+Path.GetFileName(path)+" ya no es el que escribió este lote (se modificó, se reemplazó o se eliminó): no se sobrescribe y el lote se detuvo.";
                string sha=Write(temporary,bytes);System.IO.File.Move(temporary,path,true);_last=sha;return null;
            }
            catch(Exception e)when(e is IOException or UnauthorizedAccessException)
            {return "No se pudo actualizar el informe "+Path.GetFileName(path)+": "+e.Message+" El lote se detuvo.";}
            finally{try{System.IO.File.Delete(temporary);}catch(IOException){}catch(UnauthorizedAccessException){}}
        }
        /// <summary>Removes the manifest just created, while it is still this batch's (the batch could not start).</summary>
        internal void Abandon()
        {
            try{if(System.IO.File.Exists(path)&&string.Equals(Convert.ToHexString(SHA256.HashData(System.IO.File.ReadAllBytes(path))),_last,StringComparison.OrdinalIgnoreCase))System.IO.File.Delete(path);}
            catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

    /// <summary>A text of the manifest without local paths: the batch's folder becomes relative and the temporary folder is named generically.</summary>
    private static string Scrub(string text,string output)
    {
        text=text.Replace(output.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,"",StringComparison.OrdinalIgnoreCase);
        return text.Replace(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,"%TEMP%"+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
    }

    private static byte[] Manifest(ProfileBatchPlan plan,IReadOnlyList<ProfileBatchRomResult> results,DateTimeOffset created,bool cancelled,string output)
    {
        var r=plan.Request;var d=r.Profile;
        var byNumber=results.ToDictionary(x=>x.Number);
        var roms=new JsonArray();
        foreach(var rom in plan.Roms)
        {
            byNumber.TryGetValue(rom.Number,out var result);
            var seeds=new JsonArray();
            foreach(var s in rom.Seeds)seeds.Add(new JsonObject{["operation"]=s.Operation,["title"]=s.Title,["kind"]=s.Kind,["seed32"]=s.Seed32,["variesPerRom"]=s.VariesPerRom});
            var entry=new JsonObject
            {
                ["number"]=rom.Number,["rom"]=rom.Rom,["romSeed"]=rom.RomSeed,["legacyDraw"]=rom.LegacyDraw,
                ["documentSha256"]=rom.Document.Integrity.DocumentSha256,["operationsSha256"]=rom.Document.Integrity.OperationsSha256,
                ["status"]=result?.Status??"not-requested",["seeds"]=seeds,
            };
            if(result is not null)
            {
                if(result.Error is not null)entry["error"]=Scrub(result.Error,output);
                if(result.File is not null){entry["file"]=Path.GetFileName(result.File);entry["sha256"]=result.Sha256;entry["bytes"]=result.Bytes;}
                if(result.InputContentSha256 is not null)entry["inputContentSha256"]=result.InputContentSha256;
                if(result.ContentSha256 is not null)entry["contentSha256"]=result.ContentSha256;
                if(result.Project is not null)entry["project"]=Path.GetFileName(result.Project);
                if(result.ProjectError is not null)entry["projectError"]=Scrub(result.ProjectError,output);
                // A kept working copy, relative to the manifest's folder.
                if(result.Retained is not null)entry["retained"]=Path.GetRelativePath(output,result.Retained).Replace('\\','/');
                if(result.Report is {} rep)
                {
                    entry["applicationId"]=rep.ApplicationId;entry["coverage"]=rep.Coverage;entry["potential"]=rep.Potential;entry["verified"]=rep.Verified;
                    if(rep.Notes.Count>0)entry["notes"]=new JsonArray(rep.Notes.Select(n=>(JsonNode?)n).ToArray());
                }
            }
            roms.Add(entry);
        }
        var selection=r.Selection is null?null:new JsonArray(d.Operations.Where(o=>r.Selection.Contains(o.Id)).Select(o=>(JsonNode?)o.Id).ToArray());
        var manifest=new JsonObject
        {
            ["format"]=Format,["version"]=Version,["createdUtc"]=created.ToString("yyyy-MM-ddTHH:mm:ssZ",System.Globalization.CultureInfo.InvariantCulture),
            ["engine"]=HistoryApplication.CurrentEngine,
            ["profile"]=new JsonObject{["id"]=d.Id,["name"]=d.Name,["documentSha256"]=d.Integrity.DocumentSha256,["operationsSha256"]=d.Integrity.OperationsSha256,
                ["file"]=Path.GetFileName(plan.ProfileCopy),["coverage"]=d.Coverage.Level},
            ["target"]=new JsonObject{["family"]=d.Target.Family,["generation"]=d.Target.Generation},
            ["selection"]=selection,
            ["operations"]=new JsonArray(d.Operations.Where(o=>r.Selection is null||r.Selection.Contains(o.Id)).Select(o=>(JsonNode?)new JsonObject{["id"]=o.Id,["type"]=o.Type,["title"]=o.Title}).ToArray()),
            ["seeds"]=new JsonObject{["scheme"]=DrSeed.Scheme,["profileScheme"]=d.Seed.Scheme,["profilePolicy"]=d.Seed.Policy,["mode"]=r.Seeds==ProfileBatchSeeds.Regenerate?"regenerate":"profile",
                ["master"]=DrSeed.Format(plan.Master),["masterSource"]=plan.MasterSource,
                ["romSeed"]="Derive(master, \"rom\", i); ROM 1 is i = 0 and uses the master itself",
                ["legacyDraw"]="ToSeed32(Derive(romSeed, \"stream\", \""+LegacyDrawStream+"\"))",
                ["regenerate"]="ToSeed32(Derive(romSeed, \"stream\", \""+RegenerateStream+"<k>\")) for the k-th embedded stream"},
            ["count"]=r.Count,["only"]=r.Only is null?null:new JsonArray(r.Only.Select(n=>(JsonNode?)n).ToArray()),
            ["output"]=new JsonObject{["baseName"]=r.BaseName,["trimmed"]=r.Trimmed,["keepProjects"]=r.KeepProjects},
            ["contentScheme"]=ContentScheme,
            ["cancelled"]=cancelled,
            ["roms"]=roms,
        };
        return Encoding.UTF8.GetBytes(manifest.ToJsonString(new JsonSerializerOptions{WriteIndented=true}));
    }

    /// <summary>A recorded batch, to repeat it: the same profile (checked by its hash), selection, count, master, seed mode and format.</summary>
    internal sealed record Recorded(ProfileBatchRequest Request,IReadOnlyDictionary<int,string> Contents);

    /// <summary>
    /// Reads a batch manifest and the profile copy beside it into a request that repeats it with another output (the manifest's master is
    /// requested explicitly). The profile must have the recorded hash. <see cref="Recorded.Contents"/> are the content manifests of the
    /// completed ROMs, to compare a repetition with.
    /// </summary>
    internal static Recorded ReadManifest(string path,string outputDirectory,string baseName,ProfileOperationRegistry? types=null)
    {
        try{return Read(path,outputDirectory,baseName,types);}
        // A missing or mistyped node is a damaged manifest, never a partial request.
        catch(Exception e)when(e is NullReferenceException or InvalidOperationException or FormatException or JsonException or KeyNotFoundException)
        {throw new InvalidDataException("El informe del lote está incompleto o dañado: "+e.Message,e);}
    }
    private static Recorded Read(string path,string outputDirectory,string baseName,ProfileOperationRegistry? types)
    {
        var m=JsonNode.Parse(System.IO.File.ReadAllBytes(path)) as JsonObject??throw new InvalidDataException("El informe no es un objeto JSON.");
        if(m["format"]?.GetValue<string>()!=Format||m["version"]?.GetValue<int>()!=Version)throw new InvalidDataException("No es un informe de Batch por perfil compatible.");
        var p=m["profile"]!.AsObject();
        string profilePath=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!,p["file"]!.GetValue<string>());
        if(Path.GetFileName(profilePath)!=p["file"]!.GetValue<string>())throw new InvalidDataException("El informe nombra un perfil fuera de su carpeta.");
        var d=ProfileV2.Read(System.IO.File.ReadAllBytes(profilePath),types);
        if(d.Integrity.DocumentSha256!=p["documentSha256"]!.GetValue<string>())throw new InvalidDataException("El perfil junto al informe no es el que usó el lote.");
        var s=m["seeds"]!.AsObject();var o=m["output"]!.AsObject();
        string[]? selection=m["selection"] is JsonArray a?a.Select(x=>x!.GetValue<string>()).ToArray():null;
        int[]? only=m["only"] is JsonArray b?b.Select(x=>x!.GetValue<int>()).ToArray():null;
        var request=new ProfileBatchRequest(d,selection,m["count"]!.GetValue<int>(),s["master"]!.GetValue<string>(),
            s["mode"]!.GetValue<string>()=="regenerate"?ProfileBatchSeeds.Regenerate:ProfileBatchSeeds.Profile,outputDirectory,baseName,o["trimmed"]!.GetValue<bool>(),
            o["keepProjects"]!.GetValue<bool>()){Only=only};
        var contents=new Dictionary<int,string>();
        foreach(var rom in m["roms"]!.AsArray().OfType<JsonObject>())
            if(rom["status"]?.GetValue<string>()==Completed&&rom["contentSha256"] is JsonValue c)contents[rom["number"]!.GetValue<int>()]=c.GetValue<string>();
        return new(request,contents);
    }

    private static void WriteNew(string path,byte[] bytes)
    {
        using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        stream.Write(bytes);
    }
    private static void DeleteBestEffort(string folder)
    {
        try{if(Directory.Exists(folder))Directory.Delete(folder,true);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
