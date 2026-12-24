using System.IO;
using pk3DS.Core;
using pk3DS.Core.Structures;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

/// <summary>Original pk3DS Item format, preserving undocumented bytes and using transactional history.</summary>
public sealed class GameItemService : ArchiveProjectEditor, IEconomyEditor
{
    public GameItemService(GameProjectSession project):base(project,"item")
    {
        var records=Records()["item"];
        var names=Config.GetText(TextName.ItemNames);
        Entries=Enumerable.Range(1,Math.Min(records.Length,names.Length)-1)
            .Select(id=>new RecordEntry(id,string.IsNullOrWhiteSpace(names[id])?$"Objeto #{id:000}":names[id])).ToArray();
    }
    public override string Title=>"Objetos";
    public override IReadOnlyList<EditorGroup> RandomOptions=>[
        new("Economía",[
            Field("PriceScale","Multiplicador de precios (%)",100,10,500),
            Field("OnlyPaid","Modificar solo objetos con precio mayor que cero",1,0,1)
        ])
    ];
    protected override IReadOnlyList<EditorGroup> ReadRecord(int id,Dictionary<string,byte[][]> records)
    {
        var item=new Item(records["item"][id]);
        return [
            new("Economía y bolsas",[
                Field("Price","Precio de compra",item.BuyPrice,0,655350),
                Field("Pocket","Bolsillo / pocket",item.PocketField,0,15),
                Field("PocketBattle","Bolsillo de batalla",(int)item.PocketBattle,0,31),
                Field("Sort","Orden",item.SortIndex,0,255)
            ]),
            new("Efectos en combate",[
                Field("HeldEffect","Efecto equipado",item.HeldEffect,0,255),
                Field("HeldArg","Argumento efecto",item.HeldArgument,0,255),
                Field("Fling","Potencia Lanzamiento",item.FlingPower,0,255),
                Field("GiftPower","Potencia Don Natural",item.NaturalGiftPower,0,255),
                Field("EffectBattle","Efecto de uso en combate",item.EffectBattle,0,255),
                Field("EffectField","Efecto de uso fuera de combate",item.EffectField,0,255),
                Field("UseConsume","Se consume al usar",item.UseConsume?1:0,0,1),
                Field("UseKeep","Conservar tras uso",item.UseKeep?1:0,0,1)
            ],false),
            new("EV y otros atributos",[
                Field("EVHP","EV PS",item.EVHP,-128,127),
                Field("EVATK","EV Ataque",item.EVATK,-128,127),
                Field("EVDEF","EV Defensa",item.EVDEF,-128,127),
                Field("EVSPA","EV At. Especial",item.EVSPA,-128,127),
                Field("EVSPD","EV Def. Especial",item.EVSPD,-128,127),
                Field("EVSPE","EV Velocidad",item.EVSPE,-128,127),
                Field("BoostATK","Bonus ataque",item.BoostATK,0,15),
                Field("BoostDEF","Bonus defensa",item.BoostDEF,0,15),
                Field("BoostSPA","Bonus At. Esp.",item.BoostSPA,0,15),
                Field("BoostSPD","Bonus Def. Esp.",item.BoostSPD,0,15),
                Field("BoostSPE","Bonus velocidad",item.BoostSPE,0,15),
                Field("LevelUp","Subir nivel",item.LevelUp?1:0,0,1),
                Field("EvoStone","Piedra evolutiva",item.EvoStone?1:0,0,1)
            ],false)
        ];
    }
    protected override void WriteRecord(int id,IReadOnlyDictionary<string,int> values,Dictionary<string,byte[][]> records)
    {
        byte[] original=records["item"][id];
        var item=new Item(original);
        if(values["Price"]%10!=0)throw new ArgumentException("Los precios de objetos deben ser múltiplos de 10.");
        // Set fields only when changed. Some vanilla setters do not preserve unused bit flags.
        if(item.BuyPrice!=values["Price"])item.BuyPrice=values["Price"];
        if(item.PocketField!=values["Pocket"])item.PocketField=values["Pocket"];
        if((int)item.PocketBattle!=values["PocketBattle"])item.PocketBattle=(BattlePocket)values["PocketBattle"];
        if(item.SortIndex!=values["Sort"])item.SortIndex=(byte)values["Sort"];
        if(item.HeldEffect!=values["HeldEffect"])item.HeldEffect=(byte)values["HeldEffect"];
        if(item.HeldArgument!=values["HeldArg"])item.HeldArgument=(byte)values["HeldArg"];
        if(item.FlingPower!=values["Fling"])item.FlingPower=(byte)values["Fling"];
        if(item.NaturalGiftPower!=values["GiftPower"])item.NaturalGiftPower=(byte)values["GiftPower"];
        if(item.EffectBattle!=values["EffectBattle"])item.EffectBattle=(byte)values["EffectBattle"];
        if(item.EffectField!=values["EffectField"])item.EffectField=(byte)values["EffectField"];
        if(item.UseConsume!=(values["UseConsume"]==1))item.UseConsume=values["UseConsume"]==1;
        if(item.UseKeep!=(values["UseKeep"]==1))item.UseKeep=values["UseKeep"]==1;
        if(item.EVHP!=values["EVHP"])item.EVHP=(sbyte)values["EVHP"];
        if(item.EVATK!=values["EVATK"])item.EVATK=(sbyte)values["EVATK"];
        if(item.EVDEF!=values["EVDEF"])item.EVDEF=(sbyte)values["EVDEF"];
        if(item.EVSPA!=values["EVSPA"])item.EVSPA=(sbyte)values["EVSPA"];
        if(item.EVSPD!=values["EVSPD"])item.EVSPD=(sbyte)values["EVSPD"];
        if(item.EVSPE!=values["EVSPE"])item.EVSPE=(sbyte)values["EVSPE"];
        if(item.BoostATK!=values["BoostATK"])item.BoostATK=values["BoostATK"];
        if(item.BoostDEF!=values["BoostDEF"])item.BoostDEF=values["BoostDEF"];
        if(item.BoostSPA!=values["BoostSPA"])item.BoostSPA=values["BoostSPA"];
        if(item.BoostSPD!=values["BoostSPD"])item.BoostSPD=values["BoostSPD"];
        if(item.BoostSPE!=values["BoostSPE"])item.BoostSPE=values["BoostSPE"];
        if(item.LevelUp!=(values["LevelUp"]==1))item.LevelUp=values["LevelUp"]==1;
        if(item.EvoStone!=(values["EvoStone"]==1))item.EvoStone=values["EvoStone"]==1;
        byte[] written=item.Write();
        if(written.Length!=original.Length)throw new InvalidDataException("La longitud del objeto no coincide. No se guardó.");
        records["item"][id]=written;
    }
    public string EconomyPreset=>Config.Generation==6?Gen6Preset:Gen7Preset;
    public IReadOnlyList<ItemPriceRow> PriceRows()
    {
        var records=Records();
        return Entries.Select(entry=>
        {
            int current=new Item(records["item"][entry.Id]).BuyPrice;
            int? preset=Config.Generation==6?GameEconomy6Defaults.TargetPrice(entry.Id):GameEconomyDefaults.TargetPrice(entry.Id);
            return new ItemPriceRow
            {
                Id=entry.Id,Name=entry.Name,CurrentBuy=current,TargetBuy=preset??current,
                Included=preset.HasValue,
                Source=preset.HasValue
                    ?(Config.Generation==6?EconomyPreset:GameEconomyDefaults.Source(entry.Id)):"Actual"
            };
        }).ToArray();
    }
    public EditorProposal PreviewEconomy(IReadOnlyList<ItemPriceRow> rows)
    {
        var records=Records();var changes=new List<BatchChange>();
        if(rows.Select(r=>r.Id).Distinct().Count()!=rows.Count)
            throw new ArgumentException("La tabla contiene elementos duplicados.");
        foreach(var row in rows.Where(r=>r.Included))
        {
            if(!Entries.Any(e=>e.Id==row.Id))
                throw new ArgumentException($"Objeto #{row.Id} desconocido.");
            if(row.TargetBuy<0||row.TargetBuy>655350||row.TargetBuy%10!=0)
                throw new ArgumentException($"Precio inválido de {row.Name}. Debe ser múltiplo de 10.");
            var before=ReadRecord(row.Id,records);
            var values=EditorValues.Flatten(before);
            values["Price"]=row.TargetBuy;
            EditorValues.Validate(before,values);
            WriteRecord(row.Id,values,records);
            changes.AddRange(EditorValues.Diff(row.Id,row.Name,before,ReadRecord(row.Id,records)));
        }
        return new EditorProposal(ProposalOwner,EconomyAction,0,Build(records),changes,
            new Dictionary<string,string>{{"Scope",string.Join(",",rows.Where(r=>r.Included).Select(r=>r.Id))},
                {"Preset",EconomyPreset},{Prices,string.Join(",",rows.Where(r=>r.Included).Select(r=>r.Id+"="+r.TargetBuy))}});
    }
    internal const string EconomyAction="Aplicar economía",Prices="Prices",PriceKind="item-prices";
    /// <summary>
    /// The price edit a commit of this editor made, as absolute values: every price «Aplicar economía» asked for, also those the items
    /// already had, or the ones a price multiplier left. Null when the commit wrote anything else.
    /// </summary>
    internal static System.Text.Json.Nodes.JsonObject? PriceEdit(string module,string action,IReadOnlyDictionary<string,string> parameters,IReadOnlyList<BatchChange> changes)
    {
        if(module!="Objetos"||action is not (EconomyAction or "Randomizar Objetos"))return null;
        var prices=parameters.TryGetValue(Prices,out string? listed)
            ?listed.Split(',',StringSplitOptions.RemoveEmptyEntries).Select(p=>p.Split('=')).Select(p=>(Id:int.Parse(p[0]),Price:int.Parse(p[1]))).ToArray()
            :changes.All(c=>c.Key=="Price"&&int.TryParse(c.After,out _))?changes.Select(c=>(c.Id,Price:int.Parse(c.After))).ToArray():[];
        return PriceEdit(prices);
    }
    /// <summary>
    /// The same edit from an entry older than its description: it kept the preset and the items, not the prices. Null when an item is not
    /// one of the preset, because its price is not recorded anywhere.
    /// </summary>
    internal static System.Text.Json.Nodes.JsonObject? PresetEdit(HistoryEntry entry)
    {
        if(entry.Module!="Objetos"||entry.Action!=EconomyAction||!entry.Parameters.TryGetValue("Scope",out string? scope))return null;
        Func<int,int?>? preset=entry.Parameters.GetValueOrDefault("Preset") switch{Gen6Preset=>GameEconomy6Defaults.TargetPrice,Gen7Preset=>GameEconomyDefaults.TargetPrice,_=>null};
        if(preset is null)return null;
        var prices=new List<(int,int)>();
        foreach(string text in scope.Split(',',StringSplitOptions.RemoveEmptyEntries))
        {
            if(!int.TryParse(text,out int id)||preset(id) is not {} price)return null;
            prices.Add((id,price));
        }
        return PriceEdit(prices);
    }
    private static System.Text.Json.Nodes.JsonObject? PriceEdit(IReadOnlyCollection<(int Id,int Price)> prices)=>prices.Count==0?null:new()
    {
        ["Kind"]=PriceKind,
        ["Edits"]=new System.Text.Json.Nodes.JsonArray(prices.OrderBy(p=>p.Id).Select(p=>(System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject{["Record"]=p.Id,["Field"]="Price",["Value"]=p.Price}).ToArray()),
    };
    private const string Gen6Preset="Progressive Gen6 histórico",Gen7Preset="UPR-ZX Gen7 + Progressive";

    protected override Dictionary<string,int> Randomize(int id,IReadOnlyDictionary<string,int> options,
        Dictionary<string,byte[][]> records,Random random)
    {
        var values=EditorValues.Flatten(ReadRecord(id,records));
        if(values["Price"]>0||options["OnlyPaid"]==0)
            values["Price"]=Math.Clamp((int)Math.Round(values["Price"]*options["PriceScale"]/100.0/10)*10,0,655350);
        return values;
    }
}

public sealed class ItemPriceRow : System.ComponentModel.INotifyPropertyChanged
{
    public int Id {get;init;}
    public string Name {get;init;}="";
    public int CurrentBuy {get;init;}
    public string Source {get;init;}="";
    private int _targetBuy;
    public int TargetBuy{get=>_targetBuy;set{_targetBuy=value;PropertyChanged?.Invoke(this,new(nameof(TargetBuy)));PropertyChanged?.Invoke(this,new(nameof(TargetSell)));}}
    public int TargetSell=>TargetBuy/2;
    private bool _included;
    public bool Included{get=>_included;set{_included=value;PropertyChanged?.Invoke(this,new(nameof(Included)));}}
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
}
