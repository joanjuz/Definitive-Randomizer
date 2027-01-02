using System.IO;
using System.Text.Json.Nodes;
namespace ThreeDS.Progressive.Services;

// Exempt: white list of the single purchase (items with no limit); null keeps the one already in Shop.cro.
internal sealed record Gen7MartState(bool RandomRegular=false,bool RandomBP=false,bool Candies=false,bool Vitamins=false,bool FreeMega=false,bool BanCapsule=false,bool SpecialsOnly=false,bool ProtectX=true,bool SinglePurchase=false,IReadOnlyList<ushort>? Exempt=null,bool AddMints=false,int Guaranteed=0);
public static class NativeGen7MartBridge
{
    internal static readonly string[] ActionIds=["marts.randomize","marts.randomize-bp","marts.add-rare-candies","marts.add-ev-items","marts.free-mega-stones","marts.ban-ability-capsule",GameMartService.SinglePurchaseAction,UsumMintItemPolicy.AddGeneralAction];
    private static readonly string[] Keys=[..ActionIds,"SpecialsOnly","ProtectX"];
    /// <summary>Written only when used.</summary>
    private const string GuaranteedKey="Guaranteed";
    private static bool[] Flags(Gen7MartState s)=>[s.RandomRegular,s.RandomBP,s.Candies,s.Vitamins,s.FreeMega,s.BanCapsule,s.SinglePurchase,s.AddMints,s.SpecialsOnly,s.ProtectX];
    internal static Gen7MartState? Read(GlobalTemplateDocument doc)
    {
        var node=doc.Section("ProgressiveApp")?["Gen7Marts"];if(node is null)return null;
        if(doc.Generation!=7||node is not JsonObject obj||obj["Scope"]?.GetValue<int>()!=0||obj["Options"] is not JsonObject options||(options.Any(p=>!Keys.Contains(p.Key)&&p.Key!=GuaranteedKey)||Keys.Where(k=>k!=GameMartService.SinglePurchaseAction&&k!=UsumMintItemPolicy.AddGeneralAction).Any(k=>!options.ContainsKey(k))))throw new InvalidDataException("La receta de tiendas requiere Gen7, alcance Todos y opciones completas.");
        int[] f=Keys.Select(id=>options[id]?.GetValue<int>()??(id==GameMartService.SinglePurchaseAction||id==UsumMintItemPolicy.AddGeneralAction?0:-1)).ToArray();if(f.Any(n=>n is <0 or >1))throw new InvalidDataException("Las opciones de tiendas deben ser 0 o 1.");
        int guaranteed=options[GuaranteedKey]?.GetValue<int>()??0;if(guaranteed is <0 or >3)throw new InvalidDataException("«Asegurar en las tiendas randomizadas» debe estar entre 0 y 3.");
        IReadOnlyList<ushort>? exempt=null;
        if(obj["SinglePurchaseExempt"] is JsonNode list)
        {
            if(list is not JsonArray items||items.Any(n=>n is not JsonValue v||!v.TryGetValue(out int id)||id is <=0 or >ushort.MaxValue))throw new InvalidDataException("La lista blanca de compras únicas debe ser una lista de IDs de objeto.");
            exempt=items.Select(n=>(ushort)n!.GetValue<int>()).ToArray();
        }
        if(f[7]==1&&!doc.Game.Equals("USUM",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Las mentas requieren USUM.");
        return new(f[0]==1,f[1]==1,f[2]==1,f[3]==1,f[4]==1,f[5]==1,f[8]==1,f[9]==1,f[6]==1,exempt,f[7]==1,guaranteed);
    }
    internal static void Capture(GlobalTemplateDocument doc,Gen7MartState state)
    {
        if(doc.Generation!=7)throw new InvalidDataException("La receta requiere Gen7.");
        if(state.AddMints&&!doc.Game.Equals("USUM",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Añadir las 21 mentas a todas las tiendas requiere Ultra Sol o Ultra Luna. En Sol y Luna, véndelas desde Mecánicas → Tienda por medallas.");
        var native=doc.Section("ProgressiveApp") as JsonObject??new();var options=new JsonObject();var flags=Flags(state);for(int i=0;i<Keys.Length;i++){if(Keys[i]==UsumMintItemPolicy.AddGeneralAction&&!state.AddMints)continue;options[Keys[i]]=flags[i]?1:0;}if(state.Guaranteed>0)options[GuaranteedKey]=state.Guaranteed;
        var snapshot=native["Gen7Marts"] as JsonObject??new();snapshot["Scope"]=0;snapshot["Options"]=options;
        if(state.Exempt is {Count:>0} exempt)snapshot["SinglePurchaseExempt"]=new JsonArray(exempt.Select(i=>(JsonNode)(int)i).ToArray());else snapshot.Remove("SinglePurchaseExempt");
        native["Gen7Marts"]=snapshot;doc.SetSection("ProgressiveApp",native);
        var actions=new JsonArray((doc.Section("Actions") as JsonArray??new()).Where(row=>!ActionIds.Contains(row?["Id"]?.GetValue<string>()??"",StringComparer.OrdinalIgnoreCase)).Select(row=>row?.DeepClone()).ToArray());
        for(int i=0;i<ActionIds.Length;i++)if(flags[i])actions.Add(new JsonObject{["Id"]=ActionIds[i],["Parameters"]=new JsonObject()});doc.SetSection("Actions",actions);
    }
    internal static bool Selected(GlobalTemplateDocument doc)=>doc.Generation==7&&Read(doc) is not null&&doc.Actions.Any(id=>id.StartsWith("marts.",StringComparison.OrdinalIgnoreCase));
    internal static bool HasAllSelectedSnapshots(GlobalTemplateDocument doc)=>doc.Generation!=7||!doc.Actions.Any(id=>ActionIds.Contains(id,StringComparer.OrdinalIgnoreCase))||Read(doc) is not null;
    internal static void ValidateDocument(GlobalTemplateDocument doc)
    {
        var state=Read(doc);if(state is null)return;var flags=Flags(state);
        if(!ActionIds.Where((id,i)=>flags[i]).ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(doc.Actions.Where(id=>id.StartsWith("marts.",StringComparison.OrdinalIgnoreCase))))throw new InvalidDataException("Las acciones de tiendas no coinciden con sus opciones nativas.");
    }
    internal static MartShopPreview? ValidateSession(GameProjectSession project,GlobalTemplateDocument doc,int seed=1,bool forReplay=true)
    {
        UsumMintItemPolicy.ValidateSession(project,doc);if(forReplay)ValidateDocument(doc);var state=Read(doc);if(state is null)return null;
        if(project.Generation!=7)throw new InvalidDataException("Las tiendas requieren SM o USUM.");
        if(!forReplay)return null; // Importing shop options must not build a ROM modification.
        // INTEG-CRO-04: recipes and Batch replay shops with the legacy CRO/CRR behaviour until P1.4 records the mode.
        using var croMode=CroPreventiveIntegrity.Use(CroIntegrityMode.Legacy);
        return Prepare(new GameMartService(project){MintInclusion=UsumMintItemPolicy.Read(doc)},state,seed);
    }
    /// <summary>
    /// Internal streams of a <c>dr-seed-1</c> shop operation: each random step draws from its own generator, so enabling or
    /// disabling one step never changes the seeds of the others. The names are stable identities, recorded only when used.
    /// </summary>
    internal const string RegularStream="shops.regular",BpStream="shops.bp",CapsuleStream="shops.ban-ability-capsule";
    /// <summary>A replay or an explicit int seed: every random step gets the same legacy seed, as it always did.</summary>
    internal static MartShopPreview Prepare(GameMartService editor,Gen7MartState s,int seed)=>Prepare(editor,s,RngContext.Legacy(seed,RngContext.LocalRandom));
    internal static MartShopPreview Prepare(GameMartService editor,Gen7MartState s,RngContext rng)
    {
        using var isolated=OperationSeeds.Isolate(rng);
        int Seed(string stream)=>rng.Scheme==RngContext.LegacyScheme?rng.Seed32:rng.Stream(stream).Seed32;
        editor.RecipeState=s;editor.Rng=rng;
        if(s.RandomRegular)editor.RandomizeShops(false,s.SpecialsOnly,s.ProtectX,Seed(RegularStream),guaranteed:s.Guaranteed);
        if(s.RandomBP)editor.RandomizeShops(true,seed:Seed(BpStream));
        if(s.Candies)editor.AddRareCandies();if(s.Vitamins)editor.AddVitamins252();
        if(s.BanCapsule)editor.BanAbilityCapsule(Seed(CapsuleStream));if(s.FreeMega)editor.FreeMegaStoneBP();if(s.SinglePurchase)editor.SinglePurchaseSpecials();if(s.Exempt is not null)editor.SetSinglePurchaseExempt(s.Exempt);if(s.AddMints)editor.AddNatureMints();return editor.Prepare();
    }
    // Runs after legacy randomization and every manual override, including authored shop templates.
    public static void FinalizeMints(string root,string json)
    {
        var project=GameProjectSession.Open(root,recoverInterruptedSave:false);
        FinalizeMintsSession(project,GlobalTemplateDocument.Parse(json,project.GameName,project.Generation));
    }
    internal static void FinalizeMintsSession(GameProjectSession project,GlobalTemplateDocument document)
    {
        if(!document.Actions.Contains(UsumMintItemPolicy.AddGeneralAction,StringComparer.OrdinalIgnoreCase))return;
        UsumMintItemPolicy.ValidateSession(project,document);
        using var croMode=CroPreventiveIntegrity.Use(CroIntegrityMode.Legacy);
        var editor=new GameMartService(project){MintInclusion=UsumMintItemPolicy.Read(document),RecipeState=Read(document)};
        if(editor.AddNatureMints()==0)return;
        editor.Apply(editor.Prepare());
    }
    // Runs after the mint distribution too, so the final stock registry stays consistent.
    // The recipe's white list (if any) is applied here too: a recipe with only the single purchase never runs the native shop path.
    public static void FinalizeSinglePurchase(string root,bool requested,string json)
    {
        var project=GameProjectSession.Open(root,recoverInterruptedSave:false);
        if(project.Generation!=7){if(requested)throw new InvalidDataException("Las compras únicas por esta vía requieren Sol, Luna, Ultra Sol o Ultra Luna.");return;}
        using var croMode=CroPreventiveIntegrity.Use(CroIntegrityMode.Legacy);
        var editor=new GameMartService(project);
        if(!requested&&!editor.HasSinglePurchase)return;
        if(requested)editor.SinglePurchaseSpecials();
        if(Read(GlobalTemplateDocument.Parse(json,project.GameName,project.Generation))?.Exempt is {} exempt)editor.SetSinglePurchaseExempt(exempt);
        var preview=editor.Prepare();if(preview.Changes.Count>0)editor.Apply(preview);
    }
    public static void Execute(string root,string json,int seed)=>ExecuteSession(GameProjectSession.Open(root,recoverInterruptedSave:false),json,seed);
    public static void ExecuteSession(GameProjectSession project,string json,int seed)
    {
        using var replay=HistoryCapture.Suppress();
        var doc=GlobalTemplateDocument.Parse(json,project.GameName,project.Generation);_=ValidateSession(project,doc,seed);if(!Selected(doc))throw new InvalidDataException("No hay acciones nativas de tiendas seleccionadas.");
        var editor=new GameMartService(project){MintInclusion=UsumMintItemPolicy.Read(doc)};var preview=Prepare(editor,Read(doc)!,seed);if(preview.Changes.Count>0)editor.Apply(preview);
    }
}
