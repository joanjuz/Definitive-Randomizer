using System.IO;
using System.Security.Cryptography;
using pk3DS.Core;
using pk3DS.Core.CTR;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

public abstract class ArchiveProjectEditor : IProjectEditor
{
    protected readonly GameProjectSession Project;
    protected readonly GameConfig Config;
    protected readonly Guid ProposalOwner=Guid.NewGuid();
    private int _lastSeed=-1;
    private readonly Dictionary<TextName,IReadOnlyList<MoveChoice>> _choices=[];
    private IReadOnlyList<MoveChoice>? _speciesChoices;
    private readonly Dictionary<string,(string Path,GARCReference Ref,byte[] Hash)> _archives=[];
    protected virtual bool CacheDisplayRecords=>false;
    private readonly Dictionary<string,byte[][]> _displayRecords=[];
    private readonly Dictionary<string,DisplayFileStamp> _displayStamps=[];
    private readonly Dictionary<string,byte[]> _initialSources=[];
    protected LazyGARCFile InitialArchive(string name)=>new(new GARC.LazyGARC(_initialSources[name]),_archives[name].Ref,_archives[name].Path);
    protected void ReleaseInitialSources()=>_initialSources.Clear();
    protected Dictionary<string,byte[][]> DisplayRecords()
    {
        if(!CacheDisplayRecords)return Records();
        foreach(var (name,stamp) in _displayStamps)stamp.EnsureCurrent(_archives[name].Path);
        return _displayRecords;
    }
    private byte[][] DecodeRecords(string name,byte[] source,GARCReference reference,string path,CancellationToken cancellationToken=default)
    {
        if(name!="encdata")return new GARC.MemGARC(source).Files;
        var lazy=new LazyGARCFile(new GARC.LazyGARC(source),reference,path);
        var decoded=new byte[lazy.FileCount][];
        int[] needed=Enumerable.Range(0,decoded.Length).Where(i=>NeedsArchiveRecord(name,i)).ToArray();
        lazy.Preload(needed,cancellationToken);
        foreach(int i in needed)decoded[i]=lazy[i];
        return Config.Generation==6?Gen6EncounterArchiveOrder.EditorOrder(source,decoded):decoded;
    }
    protected ArchiveProjectEditor(GameProjectSession project,params string[] archives):this(project,default,archives){}
    protected ArchiveProjectEditor(GameProjectSession project,CancellationToken cancellationToken,params string[] archives)
    {
        Project=project;Config=project.GameConfiguration;
        foreach(string name in archives)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var reference=Config.GetGARCReference(name);string path=Path.Combine(Config.RomFS,reference.Reference);
            if(!File.Exists(path))throw new FileNotFoundException($"Falta el archivo {name} requerido por este editor.",path);
            byte[] bytes=File.ReadAllBytes(path);_ = new GARC.LazyGARC(bytes);
            _archives.Add(name,(path,reference,SHA256.HashData(bytes)));
            if(CacheDisplayRecords)
            {
                _displayRecords[name]=DecodeRecords(name,bytes,reference,path,cancellationToken);
                _displayStamps[name]=DisplayFileStamp.Capture(path);
                _initialSources[name]=bytes;
            }
        }
    }
    public abstract string Title {get;}
    public IReadOnlyList<RecordEntry> Entries {get;protected set;}=[];
    public abstract IReadOnlyList<EditorGroup> RandomOptions {get;}
    protected virtual bool NeedsArchiveRecord(string archive,int index)=>true;
    protected Dictionary<string,byte[][]> Records()=>_archives.ToDictionary(p=>p.Key,p=>
    {
        byte[] source=GarcTransaction.ReadUnchanged(p.Value.Path,p.Value.Hash);
        return DecodeRecords(p.Key,source,p.Value.Ref,p.Value.Path);
    });
    protected abstract IReadOnlyList<EditorGroup> ReadRecord(int id,Dictionary<string,byte[][]> records);
    protected abstract void WriteRecord(int id,IReadOnlyDictionary<string,int> values,Dictionary<string,byte[][]> records);
    protected abstract Dictionary<string,int> Randomize(int id,IReadOnlyDictionary<string,int> options,
        Dictionary<string,byte[][]> records,Random random);
    public IReadOnlyList<EditorGroup> Read(int id)=>ReadRecord(id,DisplayRecords());
    /// <summary>
    /// Every record from one read of the tables (ROM analysis). A record the editor cannot decode comes back in <paramref name="unreadable"/>
    /// with its reason instead of stopping the others.
    /// </summary>
    internal IReadOnlyDictionary<int,Dictionary<string,int>> ReadAll(out IReadOnlyDictionary<int,string> unreadable)
    {
        var records=Records();var all=new Dictionary<int,Dictionary<string,int>>();var bad=new Dictionary<int,string>();
        foreach(var entry in Entries)
        {
            try{all[entry.Id]=EditorValues.Flatten(ReadRecord(entry.Id,records));}
            catch(Exception e)when(e is InvalidDataException or ArgumentException or IndexOutOfRangeException){bad[entry.Id]=e.Message;}
        }
        unreadable=bad;return all;
    }
    /// <summary>
    /// The files that leave the named fields of the given records with those values: one rewrite of the tables, whatever the number of
    /// records. A value out of the editor's range is refused unless the record already had it. Nothing is written.
    /// </summary>
    internal IReadOnlyList<FileChange> PrepareValues(IReadOnlyDictionary<int,IReadOnlyDictionary<string,int>> edits)
    {
        var records=Records();
        foreach(var (id,fields) in edits)
        {
            if(!Entries.Any(e=>e.Id==id))throw new ArgumentException($"{Title}: no existe el registro {id}.");
            var before=ReadRecord(id,records);var values=EditorValues.Flatten(before);
            foreach(var (key,value) in fields){if(!values.ContainsKey(key))throw new InvalidDataException($"{Title}: el registro {id} no tiene el campo «{key}».");values[key]=value;}
            EditorValues.Validate(before.Select(g=>g with {Fields=g.Fields.Select(f=>f with {Min=Math.Min(f.Min,f.Value),Max=Math.Max(f.Max,f.Value)}).ToArray()}),values);
            WriteRecord(id,values,records);
            var after=EditorValues.Flatten(ReadRecord(id,records));
            if(fields.FirstOrDefault(p=>after[p.Key]!=p.Value) is {Key:not null} lost)throw new InvalidDataException($"{Title}: el registro {id} no conserva «{lost.Key}».");
        }
        return Build(records);
    }
    public void Save(int id,IReadOnlyDictionary<string,int> values)
    {
        var records=Records();var before=ReadRecord(id,records);
        using var manual=ManualOperationScope.Record(this,id,values,EditorValues.Flatten(before));EditorValues.Validate(before,values);
        WriteRecord(id,values,records);var after=ReadRecord(id,records);
        var changes=EditorValues.Diff(id,Entries.First(e=>e.Id==id).Name,before,after);
        if(changes.Count==0)return;
        Commit(new(ProposalOwner,"Editar "+Title,0,Build(records),changes,new Dictionary<string,string>()));
    }
    /// <summary>
    /// Whether a direct randomization of this editor is a <c>dr-seed-1</c> operation (<see cref="OperationSeeds"/>). The editors
    /// that do not opt in keep their legacy seed until their own integration.
    /// </summary>
    private protected virtual bool UsesOperationSeeds=>false;
    public virtual EditorProposal Preview(IReadOnlyDictionary<string,int> options,IReadOnlyList<int> scope)
    {
        if(UsesOperationSeeds&&OperationSeeds.ForEditor() is {} rng)return PreviewRecords(options,scope,rng);
        int seed;do{seed=RandomNumberGenerator.GetInt32(int.MaxValue);}while(seed==_lastSeed);_lastSeed=seed;
        return Preview(options,scope,seed);
    }
    /// <summary>The legacy local generator: any <see cref="int"/> seed, negative ones included, outside any scope.</summary>
    internal EditorProposal Preview(IReadOnlyDictionary<string,int> options,IReadOnlyList<int> scope,int seed)=>
        PreviewRecords(options,scope,RngContext.Legacy(seed,RngContext.LocalRandom));
    /// <summary>
    /// Randomizes with <paramref name="rng"/>. A <c>dr-seed-1</c> operation runs inside its scope (the global generator and the
    /// static states of the engines are isolated and restored afterwards, also after an exception); a legacy one as before.
    /// </summary>
    internal EditorProposal PreviewRecords(IReadOnlyDictionary<string,int> options,IReadOnlyList<int> scope,RngContext rng)
    {
        if(rng.Scheme==RngContext.LegacyScheme)return Draw(options,scope,rng);
        using var isolated=rng.Scope();
        return Draw(options,scope,rng);
    }
    /// <summary>The options of an earlier recipe with the ones added since, off.</summary>
    internal virtual IReadOnlyDictionary<string,int> Complete(IReadOnlyDictionary<string,int> options)=>options;
    private EditorProposal Draw(IReadOnlyDictionary<string,int> options,IReadOnlyList<int> scope,RngContext rng)
    {
        options=Complete(options);
        EditorValues.Validate(RandomOptions,options);
        int[] ids=scope.Distinct().Order().ToArray();
        if(ids.Length==0||ids.Any(id=>!Entries.Any(e=>e.Id==id)))throw new ArgumentException("El alcance no contiene entradas válidas.");
        int seed=rng.Seed32;
        var capture=CaptureRandomization(options,ids,rng);
        var random=new Random(seed);
        var records=Records();var changes=new List<BatchChange>();
        foreach(int id in ids)
        {
            var before=ReadRecord(id,records);var values=Randomize(id,options,records,random);
            // Unknown Gen6 encounter slots remain opaque, including their levels.
            // Active slots still use the ordinary catalog/range checks.
            IReadOnlyList<EditorGroup> validation=before;
            if(this is GameEncounterService&&Config.Generation==6)
            {
                var fields=before.SelectMany(group=>group.Fields).ToArray();var preserved=new HashSet<string>();
                foreach(var field in fields.Where(field=>(field.Key.EndsWith("Species",StringComparison.Ordinal)||field.Key.EndsWith("Form",StringComparison.Ordinal))&&(field.Value<field.Min||field.Value>field.Max)))
                {
                    string prefix=field.Key[..(field.Key.LastIndexOf('.')+1)];
                    foreach(var peer in fields.Where(peer=>peer.Key.StartsWith(prefix,StringComparison.Ordinal))){values[peer.Key]=peer.Value;preserved.Add(peer.Key);}
                }
                validation=before.Select(group=>group with {Fields=group.Fields.Select(field=>preserved.Contains(field.Key)?
                    field with {Min=Math.Min(field.Min,field.Value),Max=Math.Max(field.Max,field.Value)}:field).ToArray()}).ToArray();
            }
            EditorValues.Validate(validation,values);WriteRecord(id,values,records);
            changes.AddRange(EditorValues.Diff(id,Entries.First(e=>e.Id==id).Name,before,ReadRecord(id,records)));
        }
        var parameters=options.ToDictionary(p=>p.Key,p=>p.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        parameters["Seed"]=seed.ToString();parameters["Scope"]=string.Join(",",ids);
        return new(ProposalOwner,"Randomizar "+Title,seed,Build(records),changes,parameters){Capture=capture};
    }
    /// <summary>What a randomization of this editor ran with, frozen before it draws; null when the editor is not described.</summary>
    private protected virtual CapturedOperation? CaptureRandomization(IReadOnlyDictionary<string,int> options,int[] ids,RngContext rng)=>null;
    /// <summary>Whether this editor may leave the tables with more or fewer records than they had.</summary>
    private protected virtual bool Resizes=>false;
    private protected virtual IReadOnlyList<FileChange> Build(Dictionary<string,byte[][]> records)=>_archives.Select(p=>
    {
        byte[] source=GarcTransaction.ReadUnchanged(p.Value.Path,p.Value.Hash);
        if(p.Key!="encdata")return new FileChange(p.Value.Path,source,GarcTransaction.Build(source,p.Value.Ref,records[p.Key],preserveRecordSize:false,resize:Resizes));
        var lazy=new GARC.LazyGARC(source);
        var physical=Config.Generation==6?Gen6EncounterArchiveOrder.PhysicalOrder(source,records[p.Key]):records[p.Key];
        int[] present=Enumerable.Range(0,physical.Length).Where(i=>physical[i] is not null).ToArray();
        lazy.Preload(present);
        for(int i=0;i<physical.Length;i++)
            if(physical[i] is not null&&!lazy[i].AsSpan().SequenceEqual(physical[i]))lazy[i]=physical[i];
        byte[] output=lazy.Save();
        var verify=new GARC.LazyGARC(output);verify.Preload(present);
        for(int i=0;i<physical.Length;i++)
            if(physical[i] is not null&&!verify[i].AsSpan().SequenceEqual(physical[i]))throw new InvalidDataException("Falló la verificación de encuentros comprimidos.");
        return FileChange.Own(p.Value.Path,source,output);
    }).ToArray();
    public void Apply(EditorProposal proposal)
    {
        if(proposal.Owner!=ProposalOwner)throw new InvalidOperationException("La propuesta pertenece a otra sesión.");
        foreach(var dependency in proposal.Dependencies)GarcTransaction.ReadUnchanged(dependency.Path,dependency.Fingerprint);
        Commit(proposal);
    }
    private void Commit(EditorProposal proposal)
    {
        foreach(var file in proposal.Files)GarcTransaction.ReadUnchanged(file.Path,file.Fingerprint);
        Project.History.Commit(proposal.Files,Title,proposal.Action,proposal.Changes,proposal.Parameters,
            operation:HistoryCapture.Describe(Project.History.ProjectRoot,proposal.Capture,proposal.Files));
        foreach(string name in _archives.Keys.ToArray())
        {
            var value=_archives[name];byte[] bytes=File.ReadAllBytes(value.Path);
            _archives[name]=(value.Path,value.Ref,SHA256.HashData(bytes));
            if(CacheDisplayRecords){_displayRecords[name]=DecodeRecords(name,bytes,value.Ref,value.Path);_displayStamps[name]=DisplayFileStamp.Capture(value.Path);}
        }
        AfterCommit();
    }
    protected virtual void AfterCommit(){}
    internal const string NoMegasActionId="pokemon.no-obtainable-megas";
    /// <summary>Records that are not obtainable by the player (Totem battles) keep their forms.</summary>
    protected virtual bool ObtainableRecord(int id)=>true;
    /// <summary>Every Species/Form pair with a Mega form (or Primal, Ultra Necrozma) goes back to its base form. Other battle forms stay.</summary>
    internal EditorProposal PreviewWithoutMegas()
    {
        var records=Records();var changes=new List<BatchChange>();
        foreach(var entry in Entries.Where(e=>ObtainableRecord(e.Id)))
        {
            var before=ReadRecord(entry.Id,records);var values=EditorValues.Flatten(before);bool changed=false;
            foreach(string key in values.Keys.Where(k=>k.EndsWith("Form",StringComparison.Ordinal)).ToArray())
                if(values.TryGetValue(key[..^4]+"Species",out int species)&&ExpandedSpecies.IsMegaForm(Config,species,values[key])){values[key]=0;changed=true;}
            if(!changed)continue;
            WriteRecord(entry.Id,values,records);
            changes.AddRange(EditorValues.Diff(entry.Id,entry.Name,before,ReadRecord(entry.Id,records)));
        }
        var captured=new System.Text.Json.Nodes.JsonObject{["Editor"]=GetType().Name,["Scope"]="Obtainable"};
        return new(ProposalOwner,"Quitar formas Mega obtenibles",0,Build(records),changes,new Dictionary<string,string>{["ActionId"]=NoMegasActionId})
        {Capture=new("records.without-megas",captured)};
    }
    protected IReadOnlyList<MoveChoice> Choices(TextName text)
    {if(!_choices.TryGetValue(text,out var choices))_choices[text]=choices=Config.GetText(text).Select((n,i)=>new MoveChoice(i,n)).ToArray();return choices;}
    protected IReadOnlyList<MoveChoice> SpeciesChoices=>_speciesChoices??=Choices(TextName.SpeciesNames).Take(Config.MaxSpeciesID+1).ToArray();
    protected EditorField Field(string key,string label,int value,int min=0,int max=255,IReadOnlyList<MoveChoice>? choices=null)=>new(key,label,value,min,max,choices);
    /// <summary>Switches of the species an enlarged project adds; none in the original games.</summary>
    protected IEnumerable<EditorField> NewGenerations()=>Config.Limits.Expanded?[Field("G8","Generación 8",1,0,1),Field("G9","Generación 9",1,0,1)]:[];
    /// <param name="exclude">A species that is no valid result, such as the one that evolves.</param>
    protected int PickSpecies(int original,Random random,int tolerance,int exclude=0)
    {
        int[] pool=Enumerable.Range(1,Math.Min(Config.MaxSpeciesID,Config.Personal.Table.Length-1)).Where(i=>i!=exclude).ToArray();
        if(tolerance>0 && original>0 && original<Config.Personal.Table.Length)
        {
            int bst=Config.Personal[original].BST;
            var close=pool.Where(i=>Math.Abs(Config.Personal[i].BST-bst)*100<=bst*tolerance).ToArray();
            // Without the excluded one a narrow range may be empty: then the nearest species.
            pool=close.Length>0||exclude==0?close:[pool.MinBy(i=>Math.Abs(Config.Personal[i].BST-bst))];
        }
        if(pool.Length==0)throw new InvalidDataException("No hay especies en el intervalo de BST elegido.");
        return pool[random.Next(pool.Length)];
    }
}
