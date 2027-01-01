using System.IO;
using System.Security.Cryptography;
using pk3DS.Core;
using pk3DS.Core.CTR;
using pk3DS.Core.Structures;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

/// <summary>Fixed-size XY/ORAS code.bin inventories from MartEditor6.</summary>
public sealed partial class GameMart6Service : IProjectEditor
{
    internal static readonly byte[] Vanilla=Convert.FromHexString("00726F6D3A2F446C6C53746172744D656E752E63726F00");
    internal static readonly byte[] Patched=Convert.FromHexString("00726F6D323A2F446C6C53746172744D656E752E63726F00FF");
    internal static readonly int[] CountsXY=[2,11,14,17,18,19,19,19,19,1,4,10,3,9,1,1,3,3,5,5,6,7,5,5,8,3];
    internal static readonly int[] CountsORAS=[3,10,14,17,18,19,19,19,19,1,9,6,4,3,8,8,3,3,4,3,6,8,7,4];
    private static readonly HashSet<int> Protected=[..Enumerable.Range(328,100),618,619,620,690,691,692,693,694,701,737];
    internal static bool IsProtectedItem(int id)=>Protected.Contains(id);
    private readonly GameProjectSession _project;
    private readonly string _codePath,_itemPath;
    private readonly GARCReference _itemRef;
    private byte[] _codeHash;
    private byte[]? _itemHash;
    private readonly int[] _counts,_offsets;
    private readonly IReadOnlyList<MoveChoice> _items;
    private readonly Guid _owner=Guid.NewGuid();
    internal bool Gen6MintInclusion {get;set;}
    public string Title=>"Tiendas · Gen6";
    public IReadOnlyList<RecordEntry> Entries {get;}
    public IReadOnlyList<EditorGroup> RandomOptions=>[new("Operación sobre el alcance elegido",[
        new("Operation","Operación",0,0,1,[new(0,"Randomizar inventarios"),new(1,"Caramelos Raros · última ranura regular y precio 10")]),
        new("SpecialOnly","Randomizar solo tiendas especiales",1,0,1),
        new("KeepX","Conservar objetos X al randomizar",1,0,1),
        new("UseChecks","Usar presets combinados",0,0,1),new("Randomize","Randomizar tiendas",0,0,1),
        new("Candies","Caramelos raros",0,0,1),new("EVItems","Objetos EV (efecto original)",0,0,1),new("BanCapsule","Prohibir Cápsula Habilidad",0,0,1),
        new("Guaranteed","Asegurar en las tiendas randomizadas",0,0,3,[new(0,"Ninguno"),new(1,"Objetos evolutivos"),new(2,"Objetos de combate (X)"),new(3,"Evolutivos y de combate")])])];
    public GameMart6Service(GameProjectSession project)
    {
        if(project.Generation!=6)throw new ArgumentException("El editor requiere XY u ORAS.");
        _project=project;var config=project.GameConfiguration;_counts=(int[])(config.ORAS?CountsORAS:CountsXY).Clone();
        _items=project.ItemNames.Take(ushort.MaxValue+1).Select((n,i)=>new MoveChoice(i,n)).ToArray();
        _codePath=new[]{".code.bin","code.bin"}.Select(n=>Path.Combine(config.ExeFS,n)).FirstOrDefault(File.Exists)
            ??throw new FileNotFoundException("Falta code.bin descomprimido.");
        byte[] source=File.ReadAllBytes(_codePath);_codeHash=SHA256.HashData(source);
        int offset=Find(source,_counts.Sum()*2);
        try{_structure=new Gen6MartTable(project,source,offset,_counts);_counts=_structure.Counts(source);offset=_structure.TableOffset(source);}
        catch(InvalidDataException ex) when(source.AsSpan().IndexOf("DRM6"u8)<0){ExpansionReason=ex.Message;}
        _offsets=new int[_counts.Length];
        for(int i=0;i<_counts.Length;i++){_offsets[i]=offset;offset+=2*_counts[i];}
        string[] common=["Sin medallas","1 medalla","2 medallas","3 medallas","4 medallas","5 medallas","6 medallas","7 medallas","8 medallas"];
        string[] special=config.ORAS?
            ["Antes de la Pokédex","Portual · inciensos","Portual · vitaminas","Portual · MT","Férrica · Poké Balls","Portual · objetos X","Malvalona · MT","Verdegal · Poké Balls","Pardal · Poké Balls","Lavacalda · hierbas","Calagua 2F · huida","Calagua 3F · vitaminas","Calagua 3F · objetos X","Calagua 4F · MT ofensivas","Calagua 4F · MT defensivas"]:
            ["Sin uso","Luminalia · hierbas","Luminalia · Poké Balls","Luminalia · piedras","Templin · inciensos","Acua · Poké Ball","Acua · Poción","Luminalia norte · Poké Balls","Relieve · Poké Balls","Yantra · MT","Luminalia sur · MT","Romantis · vitaminas","Fractal · Poké Balls","Batik · MT","Fluxus · MT","Novarte · objetos X","Templin · Poké Balls"];
        Entries=common.Concat(special).Select((n,i)=>new RecordEntry(i+1,n)).ToArray();
        for(int id=1;id<=Entries.Count;id++)_=Read(id,source);
        _itemRef=config.GetGARCReference("item");_itemPath=Path.Combine(config.RomFS,config.GetGARCFileName("item"));
        if(File.Exists(_itemPath))_itemHash=SHA256.HashData(File.ReadAllBytes(_itemPath));
    }
    internal static int Find(byte[] source,int bytes)
    {
        if(source.Length%512!=0||source.Length<0x400000)throw new InvalidDataException("code.bin comprimido o truncado.");
        var candidates=new List<int>();
        foreach(byte[] sig in new[]{Vanilla,Patched})
        {
            int start=0x400000;
            while(start<=source.Length-sig.Length)
            {int found=source.AsSpan(start).IndexOf(sig);if(found<0)break;int at=start+found;candidates.Add(at+sig.Length);start=at+1;}
        }
        if(candidates.Count!=1||(long)candidates[0]+bytes>source.Length)throw new InvalidDataException("Firma de tiendas ausente, duplicada o tabla incompleta.");
        return candidates[0];
    }
    private byte[] Source(){_structure?.ValidateHeader();return GarcTransaction.ReadUnchanged(_codePath,_codeHash);}
    private byte[] RebuildExisting(byte[] before,byte[] changed)=>_structure is null?changed:_structure.Build(before,Enumerable.Range(0,_counts.Length).Select(i=>Enumerable.Range(0,_counts[i]).Select(n=>(int)BitConverter.ToUInt16(changed,_offsets[i]+n*2)).ToArray()).ToArray());
    private IReadOnlyList<EditorGroup> Read(int id,byte[] bytes)
    {
        if(id<1||id>_counts.Length)throw new ArgumentOutOfRangeException(nameof(id));
        var fields=Enumerable.Range(0,_counts[id-1]).Select(i=>new EditorField($"Item{i}",$"Ranura {i+1:00}",BitConverter.ToUInt16(bytes,_offsets[id-1]+2*i),0,_items.Count-1,_items)).ToArray();
        if(fields.Any(f=>f.Value>=_items.Count))throw new InvalidDataException("La tabla contiene objetos fuera del catálogo.");
        return [new(Entries[id-1].Name+" · ranuras fijas",fields)];
    }
    public IReadOnlyList<EditorGroup> Read(int id)=>Read(id,Source());
    /// <summary>
    /// The inventory each shop really shows (ROM analysis): its own count and pointer, also when another tool shortened or moved the shops.
    /// The code of a clean game gives what this editor reads.
    /// </summary>
    internal static int[][] Inventories(GameProjectSession project)
    {
        int[] stock=project.GameConfiguration.ORAS?CountsORAS:CountsXY;
        byte[] code=File.ReadAllBytes(HistoryCapture.Code(project.GameConfiguration).Select(c=>c.Path).FirstOrDefault()??throw new FileNotFoundException("Falta code.bin descomprimido."));
        return Gen6MartTable.Inventories(project.GameConfiguration.ORAS,project.ProjectRoot,code,Find(code,stock.Sum()*2),stock.Length);
    }
    /// <summary>The files that leave the named shops with those inventories, whatever their size (ROM analysis). Nothing is written.</summary>
    internal IReadOnlyList<FileChange> PrepareInventories(IReadOnlyDictionary<int,int[]> edits)
    {
        byte[] before=Source();var rows=ReadAllItems();
        foreach(var (id,items) in edits)
        {
            if(id<1||id>rows.Length)throw new ArgumentException("No existe la tienda "+id+".");
            if(items.Length<1||items.Any(i=>i<0||i>=_items.Count))throw new InvalidDataException("Inventario vacío o con objetos fuera del catálogo.");
            rows[id-1]=items;
        }
        if(_structure is null)throw new InvalidDataException(ExpansionReason??"No se reconoce la estructura de tiendas.");
        return [new FileChange(_codePath,before,_structure.Build(before,rows))];
    }
    public void Save(int id,IReadOnlyDictionary<string,int> values)
    {
        using var manual=ManualOperationScope.Record(this,id,values);
        byte[] before=Source(),next=(byte[])before.Clone();EditorValues.Validate(Read(id,before),values);
        for(int i=0;i<_counts[id-1];i++)BitConverter.GetBytes((ushort)values[$"Item{i}"]).CopyTo(next,_offsets[id-1]+i*2);
        next=RebuildExisting(before,next);
        var changes=EditorValues.Diff(id,Entries[id-1].Name,Read(id,before),Read(id,next));
        Apply(new(_owner,"Editar tienda",0,[new FileChange(_codePath,before,next)],changes,new Dictionary<string,string>{{"ActionId","marts6.edit"}}));
    }
    public EditorProposal Preview(IReadOnlyDictionary<string,int> options,IReadOnlyList<int> scope) => Preview(options,scope,
        OperationSeeds.ForLocalEditor(options.GetValueOrDefault("UseChecks")==1?DraftDraws(options):options.GetValueOrDefault("Operation")==0));
    internal EditorProposal Preview(IReadOnlyDictionary<string,int> options,IReadOnlyList<int> scope,int seed)=>Preview(options,scope,RngContext.Legacy(seed,RngContext.LocalRandom));
    internal EditorProposal Preview(IReadOnlyDictionary<string,int> options,IReadOnlyList<int> scope,RngContext context)
    {
        options=LaterOptions.Complete(RandomOptions,new(options));EditorValues.Validate(RandomOptions,options);int[] ids=scope.Distinct().Order().ToArray();
        if(ids.Length==0||ids.Any(i=>i<1||i>Entries.Count))throw new ArgumentException("Alcance de tiendas inválido.");
        if(options["UseChecks"]==1)return PrepareDraft(ReadAllItems(),options,scope,context);
        using var isolated=OperationSeeds.Isolate(context);int seed=context.Seed32;
        byte[] source=Source(),next=(byte[])source.Clone();var rng=new Random(seed);Gen6MintInstallation? mintEvidence=null;
        var files=new List<FileChange>();var changes=new List<BatchChange>();bool candy=options["Operation"]==1;
        if(candy)
        {
            int regular=_project.GameConfiguration.ORAS?10:9;ids=ids.Where(id=>id<=regular).ToArray();
            if(ids.Length==0)throw new ArgumentException("Selecciona al menos una tienda regular para Caramelos Raros.");
            int item=_items.FirstOrDefault(i=>string.Equals(i.Name,"Rare Candy",StringComparison.OrdinalIgnoreCase)||string.Equals(i.Name,"Caramelo Raro",StringComparison.OrdinalIgnoreCase))?.Id??50;
            if(item<1||item>=_items.Count||_itemHash is null)throw new InvalidDataException("Falta el objeto Caramelo Raro o su GARC.");
            byte[] original=GarcTransaction.ReadUnchanged(_itemPath,_itemHash);byte[][] records=new GARC.MemGARC(original).Files;
            if(item>=records.Length||records[item].Length<System.Runtime.InteropServices.Marshal.SizeOf<Item>())throw new InvalidDataException("Registro de Caramelo Raro incompleto.");
            int price=BitConverter.ToUInt16(records[item],0)*10;
            // BuyPrice uses units of ten. Touch only this ushort, preserving opaque item fields.
            records[item]=(byte[])records[item].Clone();BitConverter.GetBytes((ushort)1).CopyTo(records[item],0);
            byte[] output=price==10?original:GarcTransaction.Build(original,_itemRef,records);
            files.Add(new FileChange(_itemPath,original,output));if(price!=10)changes.Add(new(item,"Caramelo Raro","Precio de compra",price.ToString(),"10"));
            foreach(int id in ids)BitConverter.GetBytes((ushort)item).CopyTo(next,_offsets[id-1]+2*(_counts[id-1]-1));
        }
        else
        {
            if(options["SpecialOnly"]==1)ids=ids.Where(id=>id>=11).ToArray();
            var admitted=Gen6MintItemPolicy.AdmitPool(_project,ItemPrices.OnlyBuyable(_project.GameConfiguration,ProgressiveLegacy.Randomizer.GetRandomItemList(_project.GameConfiguration)),Gen6MintInclusion);
            mintEvidence=admitted.Evidence;int[] pool=admitted.Pool.Where(i=>i>0&&i<_items.Count).Distinct().ToArray();
            if(pool.Length==0)throw new InvalidDataException("No hay objetos legales para las tiendas.");
            int cursor=pool.Length;
            foreach(int id in ids)for(int i=0;i<_counts[id-1];i++)
            {
                int at=_offsets[id-1]+i*2,current=BitConverter.ToUInt16(source,at);
                if(Protected.Contains(current)||(options["KeepX"]==1&&current is >=55 and <=62))continue;
                if(cursor==pool.Length){rng.Shuffle(pool);cursor=0;}
                // A shop does not sell the same item twice while others are left: neither one already drawn nor one that stays.
                int Slot(byte[] table,int slot)=>BitConverter.ToUInt16(table,_offsets[id-1]+slot*2);
                bool Stays(int item)=>Protected.Contains(item)||options["KeepX"]==1&&item is >=55 and <=62;
                var sold=Enumerable.Range(0,i).Select(n=>Slot(next,n)).Concat(Enumerable.Range(0,_counts[id-1]).Select(n=>Slot(source,n)).Where(Stays)).ToHashSet();
                if(pool.Any(item=>!sold.Contains(item)))while(sold.Contains(pool[cursor])){cursor++;if(cursor==pool.Length){rng.Shuffle(pool);cursor=0;}}
                BitConverter.GetBytes((ushort)pool[cursor++]).CopyTo(next,at);
            }
            if(options["Guaranteed"]>0)
            {
                bool Stays(int item)=>Protected.Contains(item)||options["KeepX"]==1&&item is >=55 and <=62;
                var slots=ids.SelectMany(id=>Enumerable.Range(0,_counts[id-1]).Select(n=>_offsets[id-1]+n*2)).ToArray();var drawn=slots.Where(at=>!Stays(BitConverter.ToUInt16(source,at))).ToArray();
                foreach(var (index,item) in Guarantee(options["Guaranteed"],[..drawn.Select(at=>(int)BitConverter.ToUInt16(next,at))],slots.Except(drawn).Select(at=>(int)BitConverter.ToUInt16(next,at)),null,rng))BitConverter.GetBytes((ushort)item).CopyTo(next,drawn[index]);
            }
        }
        next=RebuildExisting(source,next);
        foreach(int id in ids)changes.AddRange(EditorValues.Diff(id,Entries[id-1].Name,Read(id,source),Read(id,next)));
        files.Add(new FileChange(_codePath,source,next));var parameters=options.ToDictionary(p=>p.Key,p=>p.Value.ToString());
        parameters["Scope"]=string.Join(",",ids);
        if(candy)parameters["price"]="10";else {parameters["specialOnly"]=(options["SpecialOnly"]==1).ToString();parameters["keepXItems"]=(options["KeepX"]==1).ToString();}
        parameters["ActionId"]=candy?"marts.add-rare-candies":"marts.randomize";
        var proposal=new EditorProposal(_owner,candy?"Añadir Caramelos Raros":"Randomizar tiendas",seed,files,changes,parameters);
        if(mintEvidence is not null)proposal=Gen6MintRecipeBridge.WithEvidence(proposal,mintEvidence,"Gen6MintItems.IncludeMarts",true);
        var captured=new System.Text.Json.Nodes.JsonObject{["Options"]=HistoryCapture.Options(options,candy?["Operation","UseChecks"]:["Operation","UseChecks","SpecialOnly","KeepX","Guaranteed"]),
            ["Scope"]=HistoryCapture.Scope(ids,Entries.Count),["IncludeMints"]=mintEvidence is not null};
        return proposal.Captured(candy?new("shops.presets",captured){Reads=proposal.Dependencies}:HistoryCapture.Seeded("shops.randomize",captured,context,proposal.Dependencies));
    }
    private IReadOnlyDictionary<int,int> Guarantee(int mode,IReadOnlyList<int> drawn,IEnumerable<int> stay,IReadOnlySet<int>? banned,Random rng)=>
        pk3DS.Core.Randomizers.GuaranteedShopItems.Place(drawn,stay,ItemPrices.OnlyBuyable(_project.GameConfiguration,pk3DS.Core.Randomizers.GuaranteedShopItems.List(mode,6)).Where(i=>i<_items.Count&&banned?.Contains(i)!=true).ToArray(),rng.Next);
    public void Apply(EditorProposal proposal)
    {
        if(proposal.Owner!=_owner)throw new InvalidOperationException("La propuesta pertenece a otro editor.");
        _=Source();foreach(var file in proposal.Files)GarcTransaction.ReadUnchanged(file.Path,file.Fingerprint);
        using var held=MintItemDependency.Lock(_project,proposal.Dependencies,proposal.Files);
        _project.History.Commit(proposal.Files,Title,proposal.Action,proposal.Changes,proposal.Parameters,
            operation:HistoryCapture.Describe(_project.History.ProjectRoot,proposal.Capture,proposal.Files));
        byte[] saved=File.ReadAllBytes(_codePath);_codeHash=SHA256.HashData(saved);
        if(_structure is not null){int offset=_structure.TableOffset(saved);var counts=_structure.Counts(saved);for(int i=0;i<_counts.Length;i++){_counts[i]=counts[i];_offsets[i]=offset;offset+=2*_counts[i];}}
        if(proposal.Files.Any(f=>f.Path==_itemPath))_itemHash=SHA256.HashData(File.ReadAllBytes(_itemPath));
    }
}
