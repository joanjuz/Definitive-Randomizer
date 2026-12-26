using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

public sealed record HistoryFile(string Path, string BeforeSha256, string AfterSha256);
/// <remarks>
/// <see cref="Section"/> (since 0.13) is the editor section the entry belongs to, decided once when it is committed.
/// It is omitted when null, so older entries serialize exactly as before (same history hashes) and older versions ignore it.
/// </remarks>
public sealed record HistoryEntry(Guid Id, DateTimeOffset Time, string Module, string Action,
    IReadOnlyList<BatchChange> Changes, IReadOnlyDictionary<string,string> Parameters,
    IReadOnlyList<HistoryFile> Files,string Kind="Edit",int ChangedValueCount=0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Section=null);
public sealed record HistoryDocument(int Version, string Game, string Project, IReadOnlyList<HistoryEntry> Entries);

/// <summary>The journal participates in the same verified commit as the edited game files.</summary>
public sealed partial class ProjectHistory
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string,object> Locks = new();
    private static readonly JsonSerializerOptions Json = new() { WriteIndented=true };
    private readonly string _root, _game, _path;
    private readonly object _gate;
    internal Func<int>? ActiveLanguage {get;set;}
    /// <summary>What every operation of this project requires besides what it declares (<c>null</c>: nothing, as in the original games).</summary>
    internal string? Requirement {get;init;}
    public ProjectHistory(string projectRoot, string game, string? storageRoot=null)
    {
        _root=Path.GetFullPath(projectRoot); _game=game;
        string key=OperatingSystem.IsWindows()?_root.ToUpperInvariant():_root;
        string id=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        storageRoot ??= Environment.GetEnvironmentVariable("PROGRESSIVE_STATE_DIR");
        // Portable metadata outside RomFS/ExeFS; opening the project never creates it.
        _path=storageRoot is null?Path.Combine(_root,"3ds-progressive-history.json"):
            Path.Combine(storageRoot,"history",id+".json");
        _gate=Locks.GetOrAdd(_path,_=>new object());
    }
    internal string StorageDirectory=>Path.GetDirectoryName(_path)!;
    /// <summary>The journal file (the canonical history).</summary>
    internal string JournalPath=>_path;
    internal string ProjectRoot=>_root;
    /// <summary>Size and write time of the history file, so readers can cache what they derive from it.</summary>
    internal (long Length,DateTime Written) Stamp(){var file=new FileInfo(_path);return file.Exists?(file.Length,file.LastWriteTimeUtc):(0,DateTime.MinValue);}
    public HistoryDocument Read()
    {
        lock(_gate){RecoverPending();return File.Exists(_path)
            ? Normalize(JsonSerializer.Deserialize<HistoryDocument>(File.ReadAllBytes(_path),Json)
                ?? throw new InvalidDataException("El historial no tiene un formato válido."))
            : new(1,_game,Path.GetFileName(_root),[]);}
    }
    internal void RecoverPending(){lock(_gate){StandaloneTransactions.RecoverPending(_root);RecoveryJournal.Recover(_path+".pending",_root,_path,ExtensionPath);}}
    /// <summary>Test seam: runs after each target of a commit is replaced.</summary>
    internal Action<int>? AfterReplace {get;set;}
    internal void RejectPending(){StandaloneTransactions.RecoverPending(_root,recover:false);if(Directory.Exists(_path+".pending"))throw new InterruptedSaveException("El proyecto tiene un guardado interrumpido. La lectura de diagnóstico no lo modifica; ábrelo en la aplicación para recuperarlo.",_path+".pending");}
    /// <summary>
    /// A commit an editor asked for while a profile executor diverted the project it saves (P1.4-D1): nothing was written. The
    /// manual scope and its evidence are those the editor opened; the executor writes the files on its stage and records it once.
    /// </summary>
    internal sealed record StagedCommit(IReadOnlyList<FileChange> Files,string Module,string Action,IReadOnlyList<BatchChange> Changes,
        IReadOnlyDictionary<string,string> Parameters,HistoryOperation? Operation,System.Text.Json.Nodes.JsonObject? Manual,System.Text.Json.Nodes.JsonObject? Evidence);
    private static readonly AsyncLocal<(string Root,Action<StagedCommit> Sink)?> DivertedSlot=new();
    private sealed class Diversion((string Root,Action<StagedCommit> Sink)? previous):IDisposable{public void Dispose()=>DivertedSlot.Value=previous;}
    /// <summary>
    /// Until disposed, the commits of the project at <paramref name="root"/> (a profile stage, never a user's project) go to
    /// <paramref name="sink"/> instead of being written: no game file, journal, extension or restore point is touched.
    /// </summary>
    internal static IDisposable Divert(string root,Action<StagedCommit> sink)
    {
        var previous=DivertedSlot.Value;DivertedSlot.Value=(Path.GetFullPath(root),sink);return new Diversion(previous);
    }
    private bool Diverted=>DivertedSlot.Value is {} d&&string.Equals(d.Root,_root,StringComparison.OrdinalIgnoreCase);
    internal void Commit(IReadOnlyList<FileChange> files,string module,string action,
        IEnumerable<BatchChange> changes,IReadOnlyDictionary<string,string>? parameters=null,string? section=null,HistoryOperation? operation=null)
    {
        if(Diverted)
        {
            DivertedSlot.Value!.Value.Sink(new(files.ToArray(),module,action,changes.ToArray(),new Dictionary<string,string>(parameters??new Dictionary<string,string>()),operation,
                ManualOperationScope.Current?.DeepClone().AsObject(),ManualOperationScope.Evidence?.DeepClone().AsObject()));
            return;
        }
        string? warning=null;
        lock(_gate)
        {
            RecoverPending();ExtensionNotice=null;
            if(operation is not null&&HistoryBlock.Current is null)RejectStale(operation,files);
            var described=operation is null?null:Describe(operation);
            var actual=files.Where(f=>f.Changed).ToArray();
            // A described operation that ran successfully is recorded even when it changed nothing: with another seed the same
            // rules may change something. Cancelled or failed operations never reach a verified commit, so they leave no entry.
            bool unchanged=actual.Length==0&&(operation is not null||UndoesUnchanged(parameters));
            if(actual.Length==0&&!unchanged&&parameters?.ContainsKey("RecordTemplateUse")!=true)return;
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            // The transaction requires a target. Initializing the empty journal changes no game data.
            if(!File.Exists(_path)) File.WriteAllBytes(_path,JsonSerializer.SerializeToUtf8Bytes(Read(),Json));
            byte[] source=File.ReadAllBytes(_path);
            var document=Normalize(JsonSerializer.Deserialize<HistoryDocument>(source,Json)
                ?? throw new InvalidDataException("No se puede leer el historial."));
            var values=changes.ToArray();
            var options=new Dictionary<string,string>(parameters??new Dictionary<string,string>());
            if(ManualOperationScope.Current?["Kind"]?.GetValue<string>()=="random-only"){options["ActionId"]=ManualOperationScope.Current["Payload"]!["ActionId"]!.GetValue<string>();options["Scope"]="All";}
            else if(ManualOperationScope.Current is {} manual)options["ManualOperation"]=manual.ToJsonString();
            else if(!unchanged&&ManualResourceReplay.ShouldCapture(action,options))
                options["ManualOperation"]=ManualResourceReplay.Capture(_root,Path.GetDirectoryName(_path)!,actual).ToJsonString();
            if(options.TryGetValue("ManualOperation",out string? command))
            {
                var snapshot=System.Text.Json.Nodes.JsonNode.Parse(command)!.AsObject();int language=snapshot["Language"]?.GetValue<int>()??ActiveLanguage?.Invoke()??-1;snapshot["Language"]=language;
                string key=snapshot["Key"]!.GetValue<string>(),suffix="@"+language;
                if(snapshot["Kind"]?.GetValue<string>()!="resources"&&!key.EndsWith(suffix,StringComparison.Ordinal))snapshot["Key"]=key+suffix;
                options["ManualOperation"]=snapshot.ToJsonString();
            }
            bool bulk=!options.ContainsKey("ManualOperation")&&(options.ContainsKey("Scope")||options.ContainsKey("Settings"));
            if(bulk)
            {
                options.Remove("Seed");
                options["SeedPolicy"]=action.StartsWith("Randomizar",StringComparison.Ordinal)?"FreshPerRun":"NotRandom";
                if(options.TryGetValue("Settings",out string? settings))
                {
                    var node=System.Text.Json.Nodes.JsonNode.Parse(settings)?.AsObject();
                    node?.Remove("Seed");if(node is not null)options["Settings"]=node.ToJsonString();
                }
            }
            if(unchanged)options[NoFileChanges]="true";
            var block=HistoryBlock.Current;
            if(block is not null)
            {
                // An application made of several commits is described once; its inner operations are not.
                operation=block.Describe(_root,actual,options.ContainsKey("RecordTemplateUse"),operation?.Dependencies);
                described=operation is null?null:Describe(operation);
            }
            // Everything that is not a data editor with its own description is described here, from the same data the journal records.
            else if(!unchanged&&operation is null&&!HistoryCapture.IsSuppressed)
            {
                var extended=ReadExtended();
                operation=HistoryManualCapture.Describe(_root,_game,module,action,options,values,ManualOperationScope.Evidence,document,
                    id=>extended.Links.TryGetValue(id,out var link)&&link.Op is {Rng:not null} random?random.InstanceId:null,actual,
                    id=>extended.Links.TryGetValue(id,out var link)?link.Op:null)
                    ??HistoryRegistryCapture.Describe(_root,_game,module,action,options,values,actual);
                if(operation is not null)described=Describe(operation);
            }
            var entry=new HistoryEntry(Guid.NewGuid(),DateTimeOffset.UtcNow,module,action,bulk?[]:values,options,
                actual.Select(f=>new HistoryFile(Path.GetRelativePath(_root,f.Path),Hash(f.OriginalBytes),Hash(f.ProposedBytes))).ToArray(),bulk?"Action":"Edit",values.Length);
            entry=entry with {Section=section??SectionProgress.RouteFor(entry)};
            byte[] proposed=JsonSerializer.SerializeToUtf8Bytes(document with {Version=2,Entries=document.Entries.Append(entry).ToArray()},Json);
            var extension=PrepareExtension(document,proposed,entry.Id,operation,described);
            FileChange[] commit=[..actual,new FileChange(_path,source,proposed),..extension is null?Array.Empty<FileChange>():[extension]];
            using var recovery=RecoveryJournal.Begin(_path+".pending",_root,_path,commit,ExtensionPath);
            FileTransaction.Commit(commit,AfterReplace,recovery);
            block?.Recorded(entry.Id);
            warning=Warning(entry,actual.Length,operation);
            // «Deshacer»: copy of the files as they were before this entry (best effort, never fails the commit).
            RestorePoints.Save(StorageDirectory,_root,entry,actual);
        }
        // Presentation only (sidebar marks, Inicio summary): raised after the verified commit; a listener can never undo or fail it.
        try{Committed?.Invoke();}catch(Exception){}
        if(warning is not null)try{Warned?.Invoke(warning);}catch(Exception){}
    }
    /// <summary>
    /// A proposal is frozen with the files it read (P1.3-D). If any of them changed or disappeared since, its result no longer
    /// follows from the credited inputs: the commit is rejected before anything is written. The files it replaces are checked by
    /// the transaction; a target left unchanged is not replaced, so it is checked here. Content embedded from outside the project
    /// travels with the entry.
    /// </summary>
    private void RejectStale(HistoryOperation operation,IReadOnlyList<FileChange> files)
    {
        var written=files.Where(f=>f.Changed).Select(f=>Path.GetFullPath(f.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var dependency in operation.Dependencies)
        {
            if(dependency.Kind!="file"||dependency.Sha256 is null||dependency.Ref.StartsWith("external:",StringComparison.Ordinal))continue;
            string path=Path.GetFullPath(Path.Combine(_root,dependency.Ref));
            if(written.Contains(path))continue;
            if(!File.Exists(path)||!string.Equals(Hash(File.ReadAllBytes(path)),dependency.Sha256,StringComparison.OrdinalIgnoreCase))
                throw new StaleProposalException(dependency.Ref);
        }
    }
    /// <summary>Marks the entry of a described operation (or of undoing one) that wrote no game file.</summary>
    internal const string NoFileChanges="NoFileChanges";
    private bool UndoesUnchanged(IReadOnlyDictionary<string,string>? parameters)=>
        parameters is not null&&parameters.TryGetValue("UndoOf",out var raw)&&Guid.TryParse(raw,out var target)&&
        Read().Entries.Any(e=>e.Id==target&&e.Parameters.ContainsKey(NoFileChanges));
    /// <summary>Raised after an entry was committed. It may be raised from a worker thread.</summary>
    internal event Action? Committed;
    /// <summary>Raised once per different cause when a saved change is not fully described. It may be raised from a worker thread.</summary>
    internal event Action<string>? Warned;
    private readonly HashSet<string> _warnings=[];
    /// <summary>The warning of the last commit that raised one.</summary>
    internal string? LastWarning {get;private set;}
    private static readonly string[] Games3ds=["XY","ORAS","SM","USUM"];
    private string? Warning(HistoryEntry entry,int files,HistoryOperation? operation)
    {
        if(!Games3ds.Contains(_game,StringComparer.OrdinalIgnoreCase)||HistoryCapture.IsSuppressed)return null;
        string? message=ExtensionNotice;
        if(message is null&&files>0&&!entry.Parameters.ContainsKey("UndoOf"))
        {
            if(operation is null){if(HistoryBlock.Current is null)message="El cambio se guardó, pero Historial V3 no registra esta operación: un perfil creado desde el historial no la incluirá.";}
            else if(operation.Coverage!="complete"&&!operation.Config.ContainsKey("Block"))
                message="El cambio se guardó, pero Historial V3 no lo registra por completo: "+operation.Reason;
        }
        if(message is null||!_warnings.Add(message))return null;
        return LastWarning=message;
    }
    internal void RecordTemplateUse(System.Text.Json.Nodes.JsonObject payload)
    {
        var operation=new System.Text.Json.Nodes.JsonObject{["Kind"]="authored-template",["Key"]="template:"+payload["Asset"]!["Sha256"]!.GetValue<string>(),["Payload"]=payload.DeepClone()};
        Commit([],"Templates","Usar template · "+(payload["TemplateKind"]!.GetValue<string>() switch{"Moves"=>"Movimientos","Evolutions"=>"Evoluciones","Stats"=>"Estadísticas Pokémon","FieldItems"=>"Objetos de campo","Shops"=>"Tiendas",_=>"Personalizado"}),[],new Dictionary<string,string>{{"ManualOperation",operation.ToJsonString()},{"RecordTemplateUse","true"}});
    }
    /// <summary>The history in <paramref name="json"/> when it is a history export (Entries without RandSettings or Actions); otherwise null.</summary>
    internal static HistoryDocument? TryParseExport(string json)
    {
        try
        {
            if(System.Text.Json.Nodes.JsonNode.Parse(json) is not System.Text.Json.Nodes.JsonObject root||root["Entries"] is not System.Text.Json.Nodes.JsonArray
                ||root.ContainsKey("RandSettings")||root.ContainsKey("Actions"))return null;
        }
        catch(JsonException){return null;}
        return Normalize(JsonSerializer.Deserialize<HistoryDocument>(json,Json)??throw new InvalidDataException("El historial no tiene un formato válido."));
    }
    private static HistoryDocument Normalize(HistoryDocument document)=>document with
    {
        Version=2,Entries=document.Entries.Select(entry=>
        {
            if(entry.Kind=="Action"||entry.Parameters.ContainsKey("ManualOperation")||!entry.Parameters.ContainsKey("Scope")&&!entry.Parameters.ContainsKey("Settings"))return entry;
            var parameters=new Dictionary<string,string>(entry.Parameters);parameters.Remove("Seed");
            parameters["SeedPolicy"]=entry.Action.StartsWith("Randomizar",StringComparison.Ordinal)?"FreshPerRun":"NotRandom";
            if(parameters.TryGetValue("Settings",out var settings))
            {var node=System.Text.Json.Nodes.JsonNode.Parse(settings)?.AsObject();node?.Remove("Seed");if(node is not null)parameters["Settings"]=node.ToJsonString();}
            return entry with {Kind="Action",ChangedValueCount=entry.Changes.Count,Changes=[],Parameters=parameters};
        }).ToArray()
    };
    internal byte[] CommitGarc(string path,pk3DS.Core.GARCReference reference,byte[] fingerprint,byte[][] records,
        string module,string action,IEnumerable<BatchChange> changes,IReadOnlyDictionary<string,string>? parameters=null,bool mini=false,CapturedOperation? capture=null)
    {
        byte[] source=GarcTransaction.ReadUnchanged(path,fingerprint);
        byte[] output=GarcTransaction.Build(source,reference,records,mini);
        FileChange[] files=[new FileChange(path,source,output)];
        Commit(files,module,action,changes,parameters,operation:HistoryCapture.Describe(_root,capture,files));
        return SHA256.HashData(output);
    }
    internal static IEnumerable<BatchChange> ValueChanges<T>(int id,string name,T before,T after)=>
        typeof(T).GetProperties().Where(p=>p.CanRead).Select(p=>new BatchChange(id,name,p.Name,
            Convert.ToString(p.GetValue(before),System.Globalization.CultureInfo.InvariantCulture)??"",
            Convert.ToString(p.GetValue(after),System.Globalization.CultureInfo.InvariantCulture)??""))
        .Where(c=>c.Before!=c.After);
    internal static string Hash(ReadOnlySpan<byte> bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    internal static string Hash(byte[] bytes)=>Hash(bytes.AsSpan());
    internal static Dictionary<string,string> Settings(BatchSettings settings,IEnumerable<int>? scope=null,
        IEnumerable<(string Path,byte[] Fingerprint)>? dependencies=null,int? total=null)
    {
        var result=new Dictionary<string,string> { ["Settings"]=JsonSerializer.Serialize(settings), ["Seed"]=settings.Seed.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        if(scope is not null)result["Scope"]=string.Join(",",scope);
        // Whether the action covered the whole table: only then can a recipe replay it with scope «Todos».
        if(scope is not null&&total is int all)result["ScopeAll"]=scope.Distinct().Count()==all?"true":"false";
        if(dependencies is not null)result["Dependencies"]=JsonSerializer.Serialize(dependencies.Select(d=>new {FileName=Path.GetFileName(d.Path),Sha256=Convert.ToHexString(d.Fingerprint)}));
        return result;
    }
}

/// <summary>A proposal whose inputs changed after it was prepared: nothing was written.</summary>
internal sealed class StaleProposalException(string dependency,string? message=null):InvalidOperationException(
    message??$"La propuesta quedó desactualizada: «{dependency}» cambió desde que se preparó. No se escribió nada; prepárala de nuevo.")
{
    internal string Dependency {get;}=dependency;
}
