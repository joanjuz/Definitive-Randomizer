using System.IO;
using pk3DS.Core.CTR;
using ThreeDS.Progressive.Models;
namespace ThreeDS.Progressive.Services;
public sealed partial class GameMart6Service
{
    private readonly Gen6MartTable? _structure;
    internal string? ExpansionReason {get;}
    internal bool SupportsExpansion=>_structure is not null;
    internal int Capacity=>_structure?.Capacity??_counts.Sum();
    internal int MaxItemsPerShop=>_structure?.MaxItemsPerShop??64;
    internal bool NeedsPointerRepair=>_structure?.NeedsPointerUpgrade==true;
    internal EditorProposal PreparePointerRepair()
    {
        var options=EditorValues.Flatten(RandomOptions);options["UseChecks"]=1;
        foreach(string key in PresetKeys)options[key]=0;
        return PrepareDraft(ReadAllItems(),options,Entries.Select(e=>e.Id).ToArray(),0);
    }
    internal static readonly string[] PresetKeys=["Randomize","Candies","EVItems","BanCapsule"];
    internal int[][] ReadAllItems()=>Entries.Select(e=>Read(e.Id).SelectMany(g=>g.Fields).Select(f=>f.Value).ToArray()).ToArray();
    /// <summary>
    /// The draft edited by hand comes first and the rules run over it. Only changed slots are kept; when the change cannot
    /// be told apart from rows moving, nothing is invented and the operation is declared partial.
    /// </summary>
    private CapturedOperation? CaptureDraft(IReadOnlyList<int[]> before,IReadOnlyList<int[]> inventories,IReadOnlyDictionary<string,int> options,int[] ids,RngContext rng,bool random,
        bool mints,IReadOnlyList<int>? fixedPrices,IReadOnlyList<int>? customPool,IReadOnlySet<int>? banned,IReadOnlyDictionary<int,int[]>? exactShops,
        EditorProposal proposal,IReadOnlyList<FileChange> files)
    {
        var edits=new System.Text.Json.Nodes.JsonArray();string? problem=null;
        for(int shop=0;shop<inventories.Count;shop++)
        {
            int[] old=before[shop],next=inventories[shop];if(old.SequenceEqual(next))continue;
            System.Text.Json.Nodes.JsonObject Edit(string field,int slot)=>new(){["Shop"]=shop+1,["Slot"]=slot+1,["Field"]=field};
            int common=Math.Min(old.Length,next.Length);
            var changed=Enumerable.Range(0,common).Where(n=>old[n]!=next[n]).ToArray();
            bool moved=changed.Any(n=>changed.Any(m=>m!=n&&old[m]==next[n]))||old.Length!=next.Length&&changed.Length>0;
            if(moved){problem="El borrador de la tienda "+(shop+1)+" desplaza ranuras: no se puede saber qué valores se escribieron a mano.";var unknown=Edit("Unresolved",0);edits.Add(unknown);continue;}
            foreach(int n in changed){var edit=Edit("Item",n);edit["Value"]=next[n];edit["Previous"]=old[n];edits.Add(edit);}
            for(int n=common;n<next.Length;n++){var edit=Edit("AddSlot",n);edit["Value"]=next[n];edits.Add(edit);}
            for(int n=common;n<old.Length;n++){var edit=Edit("RemoveSlot",n);edit["Previous"]=old[n];edits.Add(edit);}
        }
        bool presets=options["Candies"]==1||options["EVItems"]==1;
        if(!random&&!presets&&edits.Count==0)return null;
        var root=_project.History.ProjectRoot;
        System.Text.Json.Nodes.JsonObject Shop(int index,IEnumerable<int> items)=>new(){["Id"]=index+1,["Items"]=HistoryCapture.Numbers(items)};
        var config=new System.Text.Json.Nodes.JsonObject{["Kind"]="shops6",["Options"]=HistoryCapture.Options(options),["Scope"]=HistoryCapture.Scope(ids,Entries.Count),["IncludeMints"]=mints};
        if(edits.Count>0)
        {
            var history=_project.History.ReadExtended();
            var earlier=HistoryManualCapture.EarlierRandom(history.Document,
                id=>history.Links.TryGetValue(id,out var link)&&link.Op is {Rng:not null} op?op.InstanceId:null,[HistoryCapture.Reference(root,_codePath)]);
            var step=new System.Text.Json.Nodes.JsonObject{["Action"]="manual",["Edits"]=edits};
            HistoryManualCapture.Classify(step,earlier.Any?HistoryManualCapture.AfterRandom:HistoryManualCapture.Relative,earlier.Instances);
            // Always first: the rules of this same operation run over the edited draft.
            config["ManualBeforeRules"]=step;
        }
        if(fixedPrices is not null)config["FixedPrices"]=HistoryCapture.Numbers(fixedPrices);
        if(customPool is not null)config["CustomPool"]=HistoryCapture.Numbers(customPool);
        if(banned is not null)config["Banned"]=HistoryCapture.Numbers(banned.Order());
        if(exactShops is not null)config["ExactShops"]=new System.Text.Json.Nodes.JsonArray(exactShops.OrderBy(p=>p.Key).Select(p=>(System.Text.Json.Nodes.JsonNode)Shop(p.Key-1,p.Value)).ToArray());
        if(problem is not null)config["Diagnostic"]=problem;
        var capture=random?HistoryCapture.Seeded("shops.randomize",config,rng,proposal.Dependencies)
            :presets?new("shops.presets",config){Reads=proposal.Dependencies}
            :new CapturedOperation("record.edit",config){Reads=proposal.Dependencies,Reason="La edición depende del contenido anterior de las tiendas."};
        capture=capture with{Preconditions=HistoryRecords.Before(root,files)};
        return problem is null?capture:capture with{Coverage="partial",Potential="rules",Reason=problem};
    }
    internal EditorProposal PrepareDraft(IReadOnlyList<int[]> inventories,IReadOnlyDictionary<string,int> options,IReadOnlyList<int> scope,int seed,IReadOnlyList<int>? fixedPrices=null,IReadOnlyList<int>? customPool=null,IReadOnlySet<int>? banned=null,IReadOnlyDictionary<int,int[]>? exactShops=null)=>
        PrepareDraft(inventories,options,scope,RngContext.Legacy(seed,RngContext.LocalRandom),fixedPrices,customPool,banned,exactShops);
    /// <summary>Whether the rules of a draft draw: randomizing, banning the Ability Capsule or replacing banned items.</summary>
    internal static bool DraftDraws(IReadOnlyDictionary<string,int> options,IReadOnlySet<int>? banned=null)=>
        options.GetValueOrDefault("Randomize")==1||options.GetValueOrDefault("BanCapsule")==1||banned is not null;
    internal EditorProposal PrepareDraft(IReadOnlyList<int[]> inventories,IReadOnlyDictionary<string,int> options,IReadOnlyList<int> scope,RngContext context,IReadOnlyList<int>? fixedPrices=null,IReadOnlyList<int>? customPool=null,IReadOnlySet<int>? banned=null,IReadOnlyDictionary<int,int[]>? exactShops=null)
    {
        using var isolated=OperationSeeds.Isolate(context);int seed=context.Seed32;
        options=LaterOptions.Complete(RandomOptions,new(options));EditorValues.Validate(RandomOptions,options);byte[] source=Source();var before=ReadAllItems();var rows=inventories.Select(r=>r.ToList()).ToArray();
        if(rows.Length!=Entries.Count||rows.Any(r=>r.Count<1||r.Count>MaxItemsPerShop||r.Any(i=>i<0||i>=_items.Count)))throw new InvalidDataException("Inventario Gen6 inválido.");
        int[] ids=scope.Distinct().Order().ToArray();if(ids.Length==0||ids.Any(i=>i<1||i>rows.Length))throw new ArgumentException("Alcance de tiendas inválido.");
        var admitted=Gen6MintItemPolicy.AdmitPool(_project,customPool??ItemPrices.OnlyBuyable(_project.GameConfiguration,ProgressiveLegacy.Randomizer.GetRandomItemList(_project.GameConfiguration)),Gen6MintInclusion,customPool?.ToHashSet(),banned);
        var rng=new Random(seed);int[] pool=admitted.Pool.Where(i=>i>0&&i<_items.Count&&(banned is null||!banned.Contains(i))&&(options["BanCapsule"]==0||i!=645)).Distinct().ToArray();
        if((options["Randomize"]==1||options["BanCapsule"]==1)&&pool.Length==0)throw new InvalidDataException("No hay reemplazos legales.");
        bool Stays(int item)=>Protected.Contains(item)||options["KeepX"]==1&&item is >=55 and <=62;
        // A shop does not sell the same item twice while others are left; «sold» is what it already has for sure.
        int Draw(HashSet<int> sold){int[] free=pool.Where(i=>!sold.Contains(i)).ToArray();if(free.Length==0)free=pool;int item=free[rng.Next(free.Length)];sold.Add(item);return item;}
        if(options["Randomize"]==1)
        {
            var drawn=new List<(int Shop,int Slot)>();var stay=new List<int>();
            foreach(int id in ids.Where(id=>options["SpecialOnly"]==0||id>=11))
            {
                var sold=rows[id-1].Where(Stays).ToHashSet();stay.AddRange(sold);
                for(int n=0;n<rows[id-1].Count;n++)if(!Stays(rows[id-1][n])){rows[id-1][n]=Draw(sold);drawn.Add((id-1,n));}
            }
            if(options["Guaranteed"]>0)foreach(var (index,item) in Guarantee(options["Guaranteed"],[..drawn.Select(d=>rows[d.Shop][d.Slot])],stay,banned,rng))rows[drawn[index].Shop][drawn[index].Slot]=item;
        }
        int regular=_project.GameConfiguration.ORAS?10:9;var prices=new HashSet<int>(fixedPrices??[]);
        if(options["Candies"]==1)foreach(int id in ids.Where(id=>id<=regular)){if(!rows[id-1].Contains(50))rows[id-1].Add(50);prices.Add(50);}
        // Wings have the native Gen6 EV effect up to 252; no USUM-only vitamin flag is installed.
        if(options["EVItems"]==1)foreach(int id in ids.Where(id=>id<=regular))foreach(int wing in Enumerable.Range(565,6))
        {if(wing>=_items.Count)throw new InvalidDataException("Faltan las seis plumas EV Gen6.");if(!rows[id-1].Contains(wing))rows[id-1].Add(wing);prices.Add(wing);}
        if(options["BanCapsule"]==1)foreach(int id in ids)for(int n=0;n<rows[id-1].Count;n++)if(rows[id-1][n]==645)rows[id-1][n]=Draw([..rows[id-1]]);
        if(exactShops is not null)foreach(var shop in exactShops)rows[shop.Key-1]=shop.Value.ToList();
        if(banned is not null)foreach(int id in ids)for(int n=0;n<rows[id-1].Count;n++)if(banned.Contains(rows[id-1][n]))rows[id-1][n]=pool.Length>0?Draw([..rows[id-1]]):throw new InvalidDataException("Catálogo de tiendas vacío por sus filtros.");
        byte[] output;
        if(_structure is not null)output=_structure.Build(source,rows.Select(r=>r.ToArray()).ToArray());
        else
        {
            if(rows.Where((r,i)=>r.Count!=_counts[i]).Any())throw new InvalidDataException(ExpansionReason??"No se puede ampliar este code.bin.");
            output=(byte[])source.Clone();for(int i=0;i<rows.Length;i++)for(int n=0;n<rows[i].Count;n++)BitConverter.GetBytes((ushort)rows[i][n]).CopyTo(output,_offsets[i]+n*2);
        }
        var changes=new List<BatchChange>();
        if(NeedsPointerRepair)changes.Add(new(0,"Tiendas X/Y","Referencias nativas","Solo el primer puntero actualizado","Un puntero verificado por tienda; inventarios conservados"));
        for(int i=0;i<rows.Length;i++)for(int n=0;n<Math.Max(before[i].Length,rows[i].Count);n++)
        {string old=n<before[i].Length?before[i][n].ToString():"—",next=n<rows[i].Count?rows[i][n].ToString():"—";if(old!=next)changes.Add(new(i+1,Entries[i].Name,$"Ranura {n+1}",old,next));}
        var files=new List<FileChange>{new(_codePath,source,output)};
        if(prices.Count>0)
        {
            if(_itemHash is null)throw new InvalidDataException("Falta el GARC de objetos Gen6.");byte[] raw=GarcTransaction.ReadUnchanged(_itemPath,_itemHash);var records=new GARC.MemGARC(raw).Files;
            foreach(int item in prices)
            {if(item>=records.Length||records[item].Length<2)throw new InvalidDataException("Registro de precio incompleto.");int old=BitConverter.ToUInt16(records[item],0)*10;records[item]=(byte[])records[item].Clone();BitConverter.GetBytes((ushort)1).CopyTo(records[item],0);if(old!=10)changes.Add(new(item,_items[item].Name,"Precio",old.ToString(),"10"));}
            files.Add(new(_itemPath,raw,GarcTransaction.Build(raw,_itemRef,records)));
        }
        var parameters=options.ToDictionary(p=>p.Key,p=>p.Value.ToString());
        if(Environment.GetEnvironmentVariable("DEFINITIVE_BATCH_REPLAY")!="1"&&inventories.Where((row,i)=>!row.SequenceEqual(before[i])).Any())parameters["ManualOperation"]=System.Text.Json.JsonSerializer.Serialize(new{Kind="shops6",Key="shops6",Payload=new{Shops=rows.Select((row,i)=>new{Id=i+1,Items=row.ToArray()}).Where(row=>!inventories[row.Id-1].SequenceEqual(before[row.Id-1])).ToArray(),Prices=prices.ToArray()}});
        var proposal=new EditorProposal(_owner,"Tiendas Gen6 y presets",seed,files,changes,parameters);
        if(admitted.Evidence is not null)proposal=Gen6MintRecipeBridge.WithEvidence(proposal,admitted.Evidence,"Gen6MintItems.IncludeMarts",true);
        bool random=DraftDraws(options,banned);
        return proposal.Captured(CaptureDraft(before,inventories,options,ids,context,random,admitted.Evidence is not null,fixedPrices,customPool,banned,exactShops,proposal,files));
    }
}
