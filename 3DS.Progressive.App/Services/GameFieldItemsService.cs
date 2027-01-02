using System.IO;
using System.Security.Cryptography;
using pk3DS.Core;
using pk3DS.Core.CTR;
using pk3DS.Core.Structures;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// USUM/SM Field Items based on the original Progressive EI / EB detection.
/// Only touched area files are serialized; a frozen preview always precedes bulk edits.
/// </summary>
public sealed partial class GameFieldItemsService : IProjectEditor,IOptionTemplateProjectEditor,IFieldItemPresentation
{
    private sealed record FieldSlot(int Area,int SubFile,int Offset,string Source,int OriginalItem);
    private readonly GameProjectSession _project;
    private readonly GameConfig _config;
    private readonly string _path;
    private readonly Guid _owner=Guid.NewGuid();
    private readonly Dictionary<int,FieldSlot> _locations=[];
    private byte[] _sha;
    private DisplayFileStamp _displayStamp;
    private readonly IReadOnlyList<MoveChoice> _itemChoices;
    internal bool? MintInclusion {get;set;}
    internal GameProjectSession Project=>_project;
    private bool IncludeMints=>MintInclusion??_project.MintItems.Include;
    public string Title=>"Field Items";
    public IReadOnlyList<RecordEntry> Entries {get;}
    private IReadOnlyList<EditorGroup> BaseRandomOptions=>[
        new("Shuffle seguro de objetos recogibles",[
            new("IncludeEI","Incluir pickups EI",1,0,1),
            new("IncludeEB","Incluir pickups ocultos EB",1,0,1),
            new("ExcludeMachines","Excluir MT",1,0,1),
            new("ExcludeKey","Excluir objetos clave",1,0,1)
        ])
    ];
    public GameFieldItemsService(GameProjectSession project):this(project,default){}
    public GameFieldItemsService(GameProjectSession project,CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _project=project;_config=project.GameConfiguration;
        if(_config.Generation!=7)throw new NotSupportedException("Field Items de Gen6 requiere parsear los scripts y code.bin.");
        _path=Path.Combine(_config.RomFS,_config.GetGARCFileName("encdata"));
        byte[] source=File.ReadAllBytes(_path);_sha=SHA256.HashData(source);
        var lazy=new GARC.LazyGARC(source);
        _itemChoices=Array.AsReadOnly(_project.ItemNames.Select((name,index)=>new MoveChoice(index,string.IsNullOrWhiteSpace(name)?$"Objeto {index:000}":name)).ToArray());
        lazy.Preload(Enumerable.Range(0,lazy.FileCount/11).Select(area=>area*11),cancellationToken);
        var entries=new List<RecordEntry>();
        for(int area=0;area<lazy.FileCount/11;area++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int file=area*11;
            byte[][] ed;
            try {ed=Mini.UnpackMini(lazy[file],"ED");}
            catch {continue;}
            if(ed is null||ed.Length<=11)continue;
            for(int kind=0;kind<2;kind++)
            {
                string type=kind==0?"EI":"EB";
                byte[][] nested;
                try {nested=Mini.UnpackMini(ed[kind+10],type);}
                catch {continue;}
                if(nested is null)continue;
                for(int sub=0;sub<nested.Length;sub++)
                {
                    byte[] data=nested[sub];if(data.Length==0)continue;
                    int count=data[0];
                    for(int i=0;i<count;i++)
                        for(int slot=0;slot<(kind==0?1:7);slot++)
                        {
                            int offset=kind==0?(i*64)+52:4+i*68+54+slot*2;
                            if(offset+2>data.Length)continue;
                            int item=BitConverter.ToUInt16(data,offset);
                            if(item<=0)continue;
                            int id=_locations.Count+1;
                            _locations.Add(id,new(area,sub,offset,type,item));
                            string name=GetItemName(item);
                            entries.Add(new RecordEntry(id,$"Área {area:000} · {type} · {name}"));
                        }
                }
            }
        }
        Entries=entries;
        _displayStamp=DisplayFileStamp.Capture(_path);
    }
    // The same machine and key-item rules as the shuffle filters, so the overview counts what the options exclude.
    private bool IsMachine(int item){string name=GetItemName(item).ToLowerInvariant();return item is >=328 and <=434||name.StartsWith("tm")||name.StartsWith("mt")||name.StartsWith("mo")||name.StartsWith("hm");}
    private bool IsKey(int item){string name=GetItemName(item).ToLowerInvariant();return new[]{"ticket","key","llave","pase","tarjeta","fósil","fosil","bicicleta","scanner","card"}.Any(name.Contains);}
    public FieldItemInfo Info(int id)
    {
        var slot=_locations[id];int item=slot.OriginalItem;
        return new(id,slot.Area,slot.Source=="EB",item,GetItemName(item),IsMachine(item),IsKey(item));
    }
    private string GetItemName(int item)=>
        item>=0&&item<_project.ItemNames.Count&&!string.IsNullOrWhiteSpace(_project.ItemNames[item])
            ?_project.ItemNames[item]:$"Objeto #{item}";
    private byte[] Original()=>GarcTransaction.ReadUnchanged(_path,_sha);
    private int ReadValue(int id,GARC.LazyGARC lazy)
    {
        var slot=_locations[id];
        var ed=Mini.UnpackMini(lazy[slot.Area*11],"ED");
        var nested=Mini.UnpackMini(ed[slot.Source=="EI"?10:11],slot.Source);
        return BitConverter.ToUInt16(nested[slot.SubFile],slot.Offset);
    }
    public IReadOnlyList<EditorGroup> Read(int id)
    {
        if(!_locations.ContainsKey(id))throw new ArgumentOutOfRangeException(nameof(id));
        _displayStamp.EnsureCurrent(_path);
        int value=_locations[id].OriginalItem;
        IReadOnlyList<MoveChoice> options=value<_itemChoices.Count?_itemChoices:
            Array.AsReadOnly(_itemChoices.Append(new MoveChoice(value,$"Objeto personalizado ID {value}")).ToArray());
        return [new("Recogible de la zona",[
            new EditorField("Item","Objeto",value,0,65535,options)
        ])];
    }
    private void Change(GARC.LazyGARC lazy,int id,int item)=>ChangeMany(lazy,new Dictionary<int,int>{{id,item}});
    private void ChangeMany(GARC.LazyGARC lazy,IReadOnlyDictionary<int,int> edits)
    {
        foreach(var area in edits.GroupBy(edit=>_locations[edit.Key].Area))
        {
            int file=area.Key*11;var ed=Mini.UnpackMini(lazy[file],"ED");
            foreach(var kind in area.GroupBy(edit=>_locations[edit.Key].Source))
            {
                int part=kind.Key=="EI"?10:11;var nested=Mini.UnpackMini(ed[part],kind.Key);
                foreach(var edit in kind){var slot=_locations[edit.Key];BitConverter.GetBytes((ushort)edit.Value).CopyTo(nested[slot.SubFile],slot.Offset);}
                ed[part]=Mini.PackMini(nested,kind.Key);
            }
            lazy[file]=Mini.PackMini(ed,"ED");
        }
    }
    /// <summary>Where an item is stored: its position in the list moves when a ROM empties or adds one (ROM analysis).</summary>
    internal int PlaceOf(int id)
    {
        var s=_locations[id];if(s.SubFile>=64||s.Offset>=32768)throw new InvalidDataException("Recogible fuera del formato conocido.");
        return checked(((s.Area*2+(s.Source=="EB"?1:0))*64+s.SubFile)*32768+s.Offset);
    }
    /// <summary>The file that leaves the given items with those values, in one rewrite (ROM analysis). Nothing is written.</summary>
    internal IReadOnlyList<FileChange> PrepareValues(IReadOnlyDictionary<int,int> edits)
    {
        foreach(var (id,item) in edits)
        {
            if(!_locations.ContainsKey(id))throw new ArgumentException("No existe el recogible "+id+".");
            if(item<1||item>=_project.ItemNames.Count)throw new InvalidDataException("El objeto "+item+" no existe en el juego.");
        }
        byte[] source=Original();var lazy=new GARC.LazyGARC(source);ChangeMany(lazy,edits);byte[] output=lazy.Save();var verify=new GARC.LazyGARC(output);
        if(edits.Any(e=>ReadValue(e.Key,verify)!=e.Value))throw new InvalidDataException("La relectura de los recogibles no coincide.");
        return [new FileChange(_path,source,output)];
    }
    public void Save(int id,IReadOnlyDictionary<string,int> values)
    {
        using var manual=ManualOperationScope.Record(this,id,values);
        EditorValues.Validate(Read(id),values);
        byte[] source=Original();var lazy=new GARC.LazyGARC(source);
        int before=ReadValue(id,lazy),after=values["Item"];
        if(before==after)return;
        Change(lazy,id,after);
        byte[] proposed=lazy.Save();
        var verify=new GARC.LazyGARC(proposed);
        if(ReadValue(id,verify)!=after)throw new InvalidDataException("La relectura del recogible no coincide.");
        var files=new[]{new FileChange(_path,source,proposed)};
        var dependency=_config.Generation==7&&UsumMintItemPolicy.Ids.Contains(after)?_project.MintItems.Capture():null;
        using var mintLocks=dependency?.Lock(files);
        _project.History.Commit(files,Title,"Editar Field Item",
            [new BatchChange(id,Entries[id-1].Name,"Objeto",GetItemName(before),GetItemName(after))]);
        _sha=SHA256.HashData(proposed);
        _locations[id]=_locations[id] with {OriginalItem=after};
        _displayStamp=DisplayFileStamp.Capture(_path);
    }
    private bool Eligible(int id,IReadOnlyDictionary<string,int> settings)
    {
        var s=_locations[id];
        if(s.Source=="EI"&&settings["IncludeEI"]==0||s.Source=="EB"&&settings["IncludeEB"]==0)return false;
        int item=s.OriginalItem;string name=GetItemName(item).ToLowerInvariant();
        if(_config.Generation==7&&UsumMintItemPolicy.Ids.Contains(item))return IncludeMints;
        if(settings["ExcludeMachines"]==1&&(item is >=328 and <=434||
            name.StartsWith("tm")||name.StartsWith("mt")||name.StartsWith("mo")||name.StartsWith("hm")))return false;
        if(settings["ExcludeKey"]==1)
        {
            string[] words=["ticket","key","llave","pase","tarjeta","fósil","fosil","bicicleta","scanner","card"];
            if(words.Any(name.Contains))return false;
        }
        return true;
    }
    public EditorProposal Preview(IReadOnlyDictionary<string,int> options,IReadOnlyList<int> scope)=>Preview(options,scope,OperationSeeds.ForLocalEditor());
    internal EditorProposal Preview(IReadOnlyDictionary<string,int> options,IReadOnlyList<int> scope,int seed)=>Preview(options,scope,RngContext.Legacy(seed,RngContext.LocalRandom));
    internal EditorProposal Preview(IReadOnlyDictionary<string,int> options,IReadOnlyList<int> scope,RngContext rng)
    {
        using var isolated=OperationSeeds.Isolate(rng);int seed=rng.Seed32;
        EditorValues.Validate(RandomOptions,options);
        var mintDependency=IncludeMints?_project.MintItems.Capture():null;
        if(scope.Any(id=>!_locations.ContainsKey(id)))throw new ArgumentException("La selección contiene Field Items inválidos.");
        var ids=scope.Distinct().Where(id=>Eligible(id,options)).ToArray();
        if(ids.Length<2)throw new ArgumentException("Selecciona al menos dos Field Items seguros para mezclar.");
        byte[] source=Original();var lazy=new GARC.LazyGARC(source);
        int[] original=ids.Select(id=>ReadValue(id,lazy)).ToArray();
        int[] shuffled=(int[])original.Clone();
        var random=new Random(seed);
        int[] candidates=_project.MintItems.Pool(_itemTemplate.AllowedItems.Length>0?_itemTemplate.AllowedItems:original,IncludeMints,_itemTemplate.Allows);
        int[] eligible=candidates.Where(_itemTemplate.Allows).Distinct().Where(item=>
        {
            if(_config.Generation==7&&UsumMintItemPolicy.Ids.Contains(item))return IncludeMints;
            string name=GetItemName(item).ToLowerInvariant();
            if(options["ExcludeMachines"]==1&&(item is >=328 and <=434||name.StartsWith("tm")||name.StartsWith("mt")))return false;
            if(options["ExcludeKey"]==1&&new[]{"ticket","key","llave","pase","tarjeta","fósil","fosil","bicicleta","scanner","card"}.Any(name.Contains))return false;
            return true;
        }).ToArray();
        if(eligible.Length==0)throw new InvalidDataException("La plantilla y los filtros dejan el catálogo vacío.");
        for(int i=0;i<shuffled.Length;i++)if(IncludeMints||_itemTemplate.AllowedItems.Length>0||!_itemTemplate.Allows(shuffled[i]))shuffled[i]=eligible[random.Next(eligible.Length)];
        for(int i=shuffled.Length-1;i>0;i--){int j=random.Next(i+1);(shuffled[i],shuffled[j])=(shuffled[j],shuffled[i]);}
        var changes=new List<BatchChange>();
        var edits=new Dictionary<int,int>();
        for(int i=0;i<ids.Length;i++)
        {
            if(original[i]==shuffled[i])continue;
            edits[ids[i]]=shuffled[i];
            changes.Add(new BatchChange(ids[i],Entries[ids[i]-1].Name,"Objeto",
                GetItemName(original[i]),GetItemName(shuffled[i])));
        }
        ChangeMany(lazy,edits);
        byte[] output=lazy.Save();
        // Complete configuration: the journal of this editor only keeps identifier, scope and seed.
        byte[] template=HistoryCapture.Text(CaptureOptions(options));
        var captured=new System.Text.Json.Nodes.JsonObject{["Options"]=HistoryCapture.Options(options),["Scope"]=HistoryCapture.Scope(ids,Entries.Count),
            ["IncludeMints"]=IncludeMints,["TemplateSha256"]=ProjectHistory.Hash(template)};
        var capture=HistoryCapture.Seeded("field-items.randomize",captured,rng,mintDependency?.Files.Select(f=>(f.Path,f.Fingerprint)).ToArray(),[template]);
        return new EditorProposal(_owner,"Randomizar Field Items",seed,
            [FileChange.Own(_path,source,output)],changes,
            UsumMintItemPolicy.Parameters(new Dictionary<string,string> {["ActionId"]="field-items.randomize",["Scope"]=ids.Length==Entries.Count?"All":string.Join(",",ids),["Seed"]=seed.ToString()},IncludeMints),mintDependency?.Files){Capture=capture};
    }
    public void Apply(EditorProposal proposal)
    {
        if(proposal.Owner!=_owner)throw new InvalidOperationException("La propuesta pertenece a otra sesión.");
        _=Original();
        foreach(var file in proposal.Files)GarcTransaction.ReadUnchanged(file.Path,file.Fingerprint);
        using var mintLocks=MintItemDependency.Lock(_project,proposal.Dependencies,proposal.Files);
        _project.History.Commit(proposal.Files,Title,proposal.Action,proposal.Changes,proposal.Parameters,
            operation:HistoryCapture.Describe(_project.History.ProjectRoot,proposal.Capture,proposal.Files));
        byte[] bytes=File.ReadAllBytes(_path);
        _sha=SHA256.HashData(bytes);
        var source=new GARC.LazyGARC(bytes);
        _displayStamp=DisplayFileStamp.Capture(_path);
        source.Preload(_locations.Values.Select(slot=>slot.Area*11));
        foreach(int id in _locations.Keys.ToArray())
        {
            var slot=_locations[id];
            _locations[id]=slot with {OriginalItem=ReadValue(id,source)};
        }
    }
    public string ExportCsv()
    {
        var lines=new List<string>{"ID,Area,Source,SubFile,Offset,ItemID,Item"};
        foreach(var (id,slot) in _locations)
        {
            string item="\"" + GetItemName(slot.OriginalItem).Replace("\"","\"\"") + "\"";
            lines.Add($"{id},{slot.Area},{slot.Source},{slot.SubFile},{slot.Offset},{slot.OriginalItem},{item}");
        }
        return string.Join(Environment.NewLine,lines);
    }
}
