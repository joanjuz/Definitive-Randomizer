using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core;
using pk3DS.Core.CTR;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

// Executors of the secondary 3DS editors (P1.4-C4). Contract in docs/contracts/PROFILE_V2.md, «Editores secundarios».
// Same rules as the main randomizers: the editor's own service runs on the stage with the recorded configuration, draws and hand
// values, and its capture must say the same as the operation (ProfileEquivalence) before anything is written.

internal static class Profile3dsSecondary
{
    internal static readonly string[] Types=["machines.randomize","machines.presets","machines.compatibility","tutors.randomize","tutors.presets",
        "tutors.compatibility","shops.randomize","shops.presets","trades.randomize","statics.randomize","statics.totem-bst","statics.totem-level-caps",
        "statics.gift-baseline","field-items.randomize","pickup.randomize","type-chart.randomize"];
    internal static ProfileOperationExecutor[] All()=>[new ProfileMachinesExecutor(),new ProfileTutorsExecutor(),new ProfileShopsExecutor(),
        new ProfileTradesExecutor(),new ProfileStaticsExecutor(),new ProfileFieldItemsExecutor(),new ProfilePickupExecutor(),new ProfileTypeChartExecutor()];
}

/// <summary>What the secondary editors share: record preconditions, recorded draws, CRO integrity modes and hand edits.</summary>
internal abstract class ProfileSecondaryExecutor:Profile3dsExecutor
{
    // Not sealed since P1.4-D3 R01: the map executor reads its members as the map editor does. Every other secondary executor keeps this one.
    internal override bool? Precondition(IProfileFiles files,ProfileV2Operation op,HistoryReference precondition)=>HistoryRecords.Holds(files,precondition);

    protected static bool Has(JsonObject config,string key)=>config[key] is not null;
    protected static int Int(JsonNode? node)=>node!.GetValue<int>();
    protected static bool Bool(JsonNode? node)=>node!.GetValue<bool>();
    protected static string Str(JsonNode? node)=>node!.GetValue<string>();
    protected static int[] Ints(JsonNode? node)=>node!.AsArray().Select(Int).ToArray();
    protected static IEnumerable<JsonObject> Objects(JsonNode? node)=>(node as JsonArray??[]).Select(n=>n!.AsObject());
    /// <summary>A deterministic editor still takes a source for its signature: it draws nothing with it.</summary>
    protected static RngContext Unused=>RngContext.Legacy(0,RngContext.LocalRandom);

    protected static IEnumerable<string> CodeFiles(GameProjectSession session)=>HistoryCapture.Code(session.GameConfiguration).Select(f=>f.Path);
    protected static string RomFile(GameProjectSession session,string name)=>Path.Combine(session.GameConfiguration.RomFS,name);

    // ---- recorded draws (Gen7 TM and tutor drafts) ------------------------------------------------------------------------

    protected static HistoryRngRecord[] Draws(JsonObject config)=>config["Draws"]!.AsArray().Select(n=>
        n.Deserialize<HistoryRngRecord>()??throw new InvalidDataException("Sorteo vacío.")).ToArray();
    /// <summary>
    /// A draft that drew several times keeps every draw: they are its randomness, in order. The seed of the operation is the one
    /// of its last draw, so a profile cannot give it another: that would run seeds the recorded draft never had.
    /// </summary>
    protected static string? DrawsProblem(ProfileV2Operation op)
    {
        HistoryRngRecord[] draws;
        try{draws=Draws(op.Config);}
        catch(Exception e)when(e is JsonException or InvalidDataException or InvalidOperationException){return "«Draws» no es una lista de sorteos: "+e.Message;}
        // A profile made from the analysis of a ROM declares a draft without draws: it draws once, with the seed of each run.
        if(draws.Length==0)return Ints(op.Config["Seeds"]).Length>0?"«Seeds» no corresponde a las semillas de «Draws».":
            op.Rng.Mode==ProfileOperationRegistry.RngExplicit?"Un borrador sin sorteos registrados no admite una semilla registrada.":null;
        if(draws.Length>64)return "«Draws» debe tener de 1 a 64 sorteos.";
        if(draws.Select(RngContext.Problem).FirstOrDefault(p=>p is not null) is {} invalid)return "Sorteo no válido: "+invalid;
        if(!draws.Select(d=>d.Seed32).SequenceEqual(Ints(op.Config["Seeds"])))return "«Seeds» no corresponde a las semillas de «Draws».";
        return SameSeed(op,draws[^1])?null:"La semilla de la operación debe ser la de su último sorteo registrado: no admite una semilla nueva.";
    }
    protected static bool HasDraws(ProfileV2Operation op)=>op.Config["Draws"] is JsonArray {Count:>0};
    /// <summary>The random sources of a draft, in order: the recorded ones, or the one of this run when it declares none.</summary>
    protected static RngContext[] DrawsOf(ProfileUnitContext context)=>HasDraws(context.Operation)?Draws(context.Operation.Config).Select(RngContext.Reproduce).ToArray():[Rng(context)];
    /// <summary>What a draft without recorded draws asked for, with the draw of this run in its place: only that may differ from what ran.</summary>
    protected static JsonObject Drawn(ProfileV2Operation op,CapturedOperation? capture)
    {
        if(HasDraws(op)||capture is null)return op.Config;
        var declared=op.Config.DeepClone().AsObject();foreach(string key in new[]{"Seeds","Draws"})declared[key]=capture.Config[key]?.DeepClone();
        return declared;
    }
    /// <summary>
    /// A Gen7 draft with the same rules and a new draw in each run, instead of the recorded one it would repeat. Null when it cannot: hand
    /// edits made between draws, several draws or a rule that depends on what it drew.
    /// </summary>
    internal static ProfileV2Operation? Fresh(ProfileV2Operation op)
    {
        var config=op.Config.DeepClone().AsObject();
        if(op.Type is "machines.randomize" or "tutors.randomize"&&config["Draws"] is JsonArray draws)
        {
            if(draws.Count>1||config["ManualBefore"] is JsonArray {Count:>0})return null;
            config["Draws"]=new JsonArray();config["Seeds"]=new JsonArray();
        }
        else if(op.Type=="shops.randomize"&&config["Kind"]?.GetValue<string>()=="shops7")
        {
            var steps=Objects(config["Steps"]).ToArray();if(steps.Any(s=>Str(s["Action"])=="marts.ban-ability-capsule"))return null;
            foreach(var step in steps)step.Remove("Seed");
        }
        else return null;
        return op with {Config=config,Rng=new(ProfileOperationRegistry.RngDerived)};
    }
    protected static bool SameSeed(ProfileV2Operation op,HistoryRngRecord recorded)=>op.Rng.Seed is {} seed&&seed.Scheme==recorded.Scheme&&seed.Seed32==recorded.Seed32&&
        seed.Master==recorded.Master&&seed.Derivation?.Operation==recorded.Derivation?.Operation&&seed.Derivation?.Rom==recorded.Derivation?.Rom;

    // ---- CRO/CRR integrity ------------------------------------------------------------------------------------------------

    protected static ProfileConfigCheck CroMarker(ProfileConfigCheck check)=>check.Value(CroPreventiveIntegrity.Key,
        n=>n is JsonValue v&&v.TryGetValue(out string? mode)&&mode is CroPreventiveIntegrity.Legacy or CroPreventiveIntegrity.Preventive,"debe ser «legacy» o «preventive»",optional:true);
    private static string? Marker(JsonObject config)=>config[CroPreventiveIntegrity.Key] is JsonValue v&&v.TryGetValue(out string? mode)?mode:null;
    protected static string? CroProblem(ProfileV2Operation op)=>
        op.Cro?.Mode is {} declared&&Marker(op.Config) is {} marker&&declared!=marker?"La operación declara el modo CRO «"+declared+"» y su configuración «"+marker+"».":null;
    /// <summary>The declared mode, or null when the operation declares none (it ran, and runs, with the historical behaviour).</summary>
    protected static string? CroDeclared(ProfileV2Operation op)=>op.Cro?.Mode??Marker(op.Config);
    protected static CroIntegrityMode CroMode(ProfileV2Operation op)=>CroDeclared(op)==CroPreventiveIntegrity.Preventive?CroIntegrityMode.Preventive:CroIntegrityMode.Legacy;
    /// <summary>A preventive mode asked of a variant that writes no CRO would be ignored in silence: it is refused.</summary>
    protected static string? CroUnused(ProfileV2Operation op,string variant)=>CroDeclared(op)==CroPreventiveIntegrity.Preventive?
        variant+" no escribe ningún CRO: el modo preventivo no se puede aplicar.":null;
    protected static string Crr(GameProjectSession session)=>CroPreventiveIntegrity.CrrPath(session.GameConfiguration.RomFS);

    // ---- hand edits -------------------------------------------------------------------------------------------------------

    /// <summary>The block of hand edits of a draft; its classification is provenance of the history that captured it.</summary>
    protected static void Manual(ProfileConfigCheck check,Action<ProfileConfigCheck> edit,bool allowEmpty=true)=>check.Literal("Action","manual")
        .Rows("Edits",edit,min:allowEmpty?0:1)
        .Value("Classification",n=>n.GetValueKind()==JsonValueKind.String,"debe ser un texto",optional:true)
        .Flag("RequiresPreconditions",optional:true)
        .Value("AfterRandom",n=>n is JsonArray,"debe ser una lista",optional:true);
}

internal sealed class ProfileMachinesExecutor:ProfileSecondaryExecutor
{
    internal const string TextLanguage="Las descripciones de MT solo se sincronizan en el banco del idioma activo del proyecto; el historial no registra cuál era.";
    internal override IReadOnlyCollection<string> Types=>["machines.randomize","machines.presets","machines.compatibility"];
    /// <summary>The Gen7 draft: several draws and the rows edited by hand around them.</summary>
    private static bool Draft(ProfileV2Operation op)=>op.Type=="machines.randomize"&&Has(op.Config,"Draws");
    internal override bool RequiresRecordedSeed(ProfileV2Operation op)=>Draft(op)&&HasDraws(op);
    protected override string? Validate(ProfileV2Operation op)
    {
        var c=new ProfileConfigCheck(op.Config);
        if(op.Type=="machines.compatibility")
            return c.Flag("Sanity").Flag("FollowEvolutions").Problem()??
                (Bool(op.Config["Sanity"])||Bool(op.Config["FollowEvolutions"])?null:"Hace falta Sanity, FollowEvolutions o ambas.");
        if(!Draft(op))
        {
            int tms=op.Type=="machines.presets"?0:1;
            return c.Literal("Scope","All").Ids("Excluded").Ids("FieldMoves")
                .Object("Options",o=>o.Number("Tms",0,tms).Number("Hms",0,tms).Number("Field",0,1).Number("HmRestriction",0,2)).Problem()??
                (op.Type=="machines.randomize"&&Int(op.Config["Options"]!["Tms"])+Int(op.Config["Options"]!["Hms"])==0?"Sin MT ni MO que sortear es machines.presets.":null);
        }
        void Row(ProfileConfigCheck e)=>e.Number("Record",1,100).Literal("Field","MoveId").Number("Value",0,ushort.MaxValue).Number("Previous",0,ushort.MaxValue,optional:true);
        return c.List("Seeds",int.MinValue,int.MaxValue).Ids("Excluded").Flag("ExcludeZMoves").Flag("SynchronizeDescriptions")
            .Rows("ManualBefore",e=>{Row(e);e.Number("BeforeSeed",int.MinValue,int.MaxValue).Number("BeforeDraw",0,63);})
            .Object("ManualAfter",m=>Manual(m,Row))
            .Value("Draws",n=>n is JsonArray,"debe ser una lista").Problem()??DrawsProblem(op)??
            (Objects(op.Config["ManualBefore"]).Any(e=>Int(e["BeforeDraw"])>=op.Config["Draws"]!.AsArray().Count)?"Una edición manual nombra un sorteo que no existe.":null);
    }
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>
        op.Type=="machines.compatibility"?[TablePath(session,"personal")]:[..CodeFiles(session),TablePath(session,"gametext")];
    protected override string? Incompatible(ProfileV2Document d,ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        if(op.Type=="machines.compatibility"){_=new GameTmCompatibilityService(session);return null;}
        if(Draft(op)!=(session.Generation==7))
            return Draft(op)?"La configuración es de un borrador de MT de Gen7 y el proyecto es "+target.Family+".":
                "En Gen7 las MT se registran como borrador con sus sorteos; esta configuración es de XY u ORAS.";
        return null;
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;var config=op.Config;
        using var isolated=Isolate(context);
        if(op.Type=="machines.compatibility")
        {
            var preview=new GameTmCompatibilityService(staged).Preview(Bool(config["Sanity"]),Bool(config["FollowEvolutions"]));
            return Result(context,preview.Capture,[(TablePath(staged,"personal"),preview.PersonalOutput)]);
        }
        if(!Draft(op))
        {
            var editor=new GameMachine6Service(staged);
            var proposal=editor.Preview(Integers(config["Options"]),[1],op.Type=="machines.presets"?Unused:Rng(context));
            // The editor rewrites the descriptions of the active language when the moves change: that part is not accredited.
            bool described=proposal.Files.Any(f=>f.Changed&&ProjectFileNames.Same(Path.GetRelativePath(staged.ProjectRoot,f.Path),Path.GetRelativePath(staged.ProjectRoot,TablePath(staged,"gametext"))));
            var accredited=described&&proposal.Capture is {} c?c with {Potential=ProfileOperationRegistry.Min([c.Potential,"rules"]),Reason=TextLanguage}:proposal.Capture;
            return Result(context,accredited,proposal.Files.Select(f=>(f.Path,f.Proposed())),described?[TextLanguage]:null);
        }
        var machines=new GameMachineTutorService(staged);var draws=DrawsOf(context);
        void Set(JsonObject edit)=>machines.Machines[Int(edit["Record"])-1].MoveId=Int(edit["Value"]);
        for(int i=0;i<draws.Length;i++)
        {
            foreach(var edit in Objects(config["ManualBefore"]).Where(e=>Int(e["BeforeDraw"])==i))Set(edit);
            machines.RandomizeMachines(draws[i]);
        }
        foreach(var edit in Objects(config["ManualAfter"]!["Edits"]))Set(edit);
        bool synchronize=Bool(config["SynchronizeDescriptions"]);
        var (files,_)=machines.PrepareMachines(synchronize);
        // The preconditions the editor saves with it: the records its hand edits were made over.
        var capture=machines.CaptureMachines(synchronize) is {} made?made with {Preconditions=HistoryRecords.Before(staged.History.ProjectRoot,files)}:null;
        // The text bank is the one of the active language: the descriptions it rewrites are not accredited.
        bool text=files.Any(f=>f.Changed&&ProjectFileNames.Same(Path.GetRelativePath(staged.ProjectRoot,f.Path),Path.GetRelativePath(staged.ProjectRoot,TablePath(staged,"gametext"))));
        if(text&&capture is not null)capture=capture with {Potential=ProfileOperationRegistry.Min([capture.Potential,"rules"]),Reason=TextLanguage};
        return Result(context,capture,files.Select(f=>(f.Path,f.Proposed())),text?[TextLanguage]:null,Drawn(op,capture));
    }
}

internal sealed class ProfileTutorsExecutor:ProfileSecondaryExecutor
{
    internal override IReadOnlyCollection<string> Types=>["tutors.randomize","tutors.presets","tutors.compatibility"];
    private static bool Draft(ProfileV2Operation op)=>op.Type!="tutors.compatibility"&&Has(op.Config,"Draws");
    internal override bool RequiresRecordedSeed(ProfileV2Operation op)=>Draft(op)&&HasDraws(op);
    protected override string? Validate(ProfileV2Operation op)
    {
        var c=CroMarker(new ProfileConfigCheck(op.Config));
        if(op.Type=="tutors.compatibility")
            return c.Flag("Sanity").Flag("FollowEvolutions").Problem()??CroProblem(op)??
                (Bool(op.Config["Sanity"])||Bool(op.Config["FollowEvolutions"])?null:"Hace falta Sanity, FollowEvolutions o ambas.");
        if(!Draft(op))
        {
            int moves=op.Type=="tutors.randomize"?1:0;
            return c.Scope().Ids("Excluded").Ids("Hms").Object("Options",o=>o.Number("Moves",moves,moves).Number("Hms",0,1).Number("Prices",0,2).Number("Price",0,ushort.MaxValue)).Problem()??
                CroProblem(op)??
                // The draw follows the order of the scope, which «All» would not keep.
                (op.Config["Scope"] is JsonArray {Count:60} all&&!all.Select(Int).SequenceEqual(all.Select(Int).Order())?"Los 60 tutores se listan en orden o como «All».":null);
        }
        if(op.Type!="tutors.randomize")return "En USUM ningún editor registra tutors.presets: solo tutors.randomize.";
        return c.List("Seeds",int.MinValue,int.MaxValue).Ids("Excluded").Flag("ExcludeZMoves")
            .Object("ManualAfter",m=>Manual(m,e=>e.Number("Record",1,67).Value("Field",n=>n is JsonValue v&&v.TryGetValue(out string? f)&&f is "MoveId" or "Price","debe ser MoveId o Price")
                .Number("Value",0,ushort.MaxValue).Number("Previous",0,ushort.MaxValue,optional:true)))
            .Value("Draws",n=>n is JsonArray,"debe ser una lista").Problem()??DrawsProblem(op)??CroProblem(op);
    }
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>
        op.Type=="tutors.compatibility"?[TablePath(session,"personal")]:
        session.GameConfiguration.ORAS?CodeFiles(session):[..CodeFiles(session),RomFile(session,"Shop.cro"),Crr(session)];
    protected override string? Incompatible(ProfileV2Document d,ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        bool oras=session.GameConfiguration.ORAS;
        if(op.Type=="tutors.compatibility")
        {
            if(oras)_=new GameTutor6CompatibilityService(session);else _=new GameTutorCompatibilityService(session);
            return CroUnused(op,"La compatibilidad de tutores");
        }
        if(Draft(op)==oras)return oras?"La configuración es de un borrador de tutores de USUM y el proyecto es ORAS.":
            "En USUM los tutores se registran como borrador con sus sorteos; esta configuración es de ORAS.";
        return oras?CroUnused(op,"Los tutores de ORAS"):null;
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;var config=op.Config;
        using var isolated=Isolate(context);
        if(op.Type=="tutors.compatibility")
        {
            string personal=TablePath(staged,"personal");bool sanity=Bool(config["Sanity"]),follow=Bool(config["FollowEvolutions"]);
            if(staged.GameConfiguration.ORAS)
            {
                var gen6=new GameTutor6CompatibilityService(staged).Preview(sanity,follow);
                return Result(context,gen6.Capture,[(personal,gen6.File.Proposed())]);
            }
            var gen7=new GameTutorCompatibilityService(staged).Preview(sanity,follow);
            return Result(context,gen7.Capture,[(personal,gen7.PersonalOutput)]);
        }
        if(!Draft(op))
        {
            var editor=new GameTutor6Service(staged);
            return Result(context,editor.Preview(Integers(config["Options"]),Scope(config,editor.Entries.Select(e=>e.Id)),op.Type=="tutors.presets"?Unused:Rng(context)));
        }
        var tutors=new GameMachineTutorService(staged);
        foreach(var draw in DrawsOf(context))tutors.RandomizeTutorMoves(draw);
        foreach(var edit in Objects(config["ManualAfter"]!["Edits"]))
        {
            if(Int(edit["Record"])>tutors.Tutors.Count)throw new ProfileRunException("executor-incompatible","El proyecto no tiene el tutor "+Int(edit["Record"])+". No se ha escrito nada.");
            var row=tutors.Tutors[Int(edit["Record"])-1];
            if(Str(edit["Field"])=="MoveId")row.MoveId=Int(edit["Value"]);else row.Price=Int(edit["Value"]);
        }
        using var mode=CroPreventiveIntegrity.Use(CroMode(op));
        var preview=tutors.PreviewTutorEdits();
        return Result(context,preview.Capture,[(tutors.ShopPath,preview.ShopOutput),(tutors.CodePath,preview.CodeOutput),..preview.IntegrityFiles.Select(f=>(f.Path,f.Proposed()))],declared:Drawn(op,preview.Capture));
    }
}

internal sealed class ProfileShopsExecutor:ProfileSecondaryExecutor
{
    private const string Unfaithful="El borrador registrado no se puede reconstruir: ";
    private static readonly string[] Randoms=["marts.randomize","marts.randomize:special-only","marts.randomize-bp","marts.ban-ability-capsule"];
    private static readonly string[] Presets=["marts.add-rare-candies:expanded","marts.add-rare-candies:SM-fixed-slots","marts.add-ev-items:vitamins-252",
        "marts.add-ev-items:SM-fixed-slots","marts.free-mega-stones",UsumMintItemPolicy.AddGeneralAction,GameMartService.SinglePurchaseAction];
    internal override IReadOnlyCollection<string> Types=>["shops.randomize","shops.presets"];
    private static string? Kind(JsonObject config)=>config["Kind"] is JsonValue v&&v.TryGetValue(out string? kind)?kind:null;
    internal override bool RequiresRecordedSeed(ProfileV2Operation op)=>op.Type=="shops.randomize"&&Kind(op.Config)=="shops7"&&!Unseeded(op);
    /// <summary>A shop draft whose random steps carry no seed: each run draws them, every step from its own stream.</summary>
    private static bool Unseeded(ProfileV2Operation op)=>Objects(op.Config["Steps"]).Where(s=>Randoms.Contains(Action(s))).ToArray() is {Length:>0} random&&random.All(s=>s["Seed"] is null);
    private static string Action(JsonObject step)=>step["Action"] is JsonValue v&&v.TryGetValue(out string? action)?action:"";

    protected override string? Validate(ProfileV2Operation op)
    {
        var config=op.Config;
        if(config["Diagnostic"] is {} diagnostic)return Unfaithful+diagnostic;
        return CroProblem(op)??(Kind(config) switch
        {
            "shops7"=>Gen7(op),
            "shops6"=>Draft6(op),
            null when !Has(config,"Kind")=>Simple6(op),
            _=>"Clase de tiendas desconocida: «"+config["Kind"]+"»."
        });
    }
    private static string? Simple6(ProfileV2Operation op)
    {
        int operation=op.Type=="shops.presets"?1:0;
        return CroMarker(new ProfileConfigCheck(op.Config).Scope().Flag("IncludeMints")).Object("Options",o=>
        {
            o.Number("Operation",operation,operation).Number("UseChecks",0,0);
            if(operation==0)o.Number("SpecialOnly",0,1).Number("KeepX",0,1).Number("Guaranteed",0,3,optional:true);
        }).Problem();
    }
    private static string? Draft6(ProfileV2Operation op)
    {
        var c=CroMarker(new ProfileConfigCheck(op.Config).Literal("Kind","shops6").Scope().Flag("IncludeMints")).Object("Options",o=>
            o.Number("Operation",0,1).Number("SpecialOnly",0,1).Number("KeepX",0,1).Number("UseChecks",0,1).Number("Randomize",0,1).Number("Candies",0,1).Number("EVItems",0,1).Number("BanCapsule",0,1).Number("Guaranteed",0,3,optional:true));
        if(Has(op.Config,"ManualBeforeRules"))c.Object("ManualBeforeRules",m=>Manual(m,e=>e.Number("Shop",1,64).Number("Slot",1,256)
            .Value("Field",n=>n is JsonValue v&&v.TryGetValue(out string? f)&&f is "Item" or "AddSlot" or "RemoveSlot","debe ser Item, AddSlot o RemoveSlot")
            .Number("Value",0,ushort.MaxValue,optional:true).Number("Previous",0,ushort.MaxValue,optional:true),allowEmpty:false));
        c.List("FixedPrices",0,ushort.MaxValue,optional:true).List("CustomPool",0,ushort.MaxValue,optional:true).List("Banned",0,ushort.MaxValue,optional:true)
            .Rows("ExactShops",s=>s.Number("Id",1,64).List("Items",0,ushort.MaxValue),optional:true,min:1,max:64);
        if(c.Problem() is {} problem)return problem;
        var options=Integers(op.Config["Options"]);
        bool draws=GameMart6Service.DraftDraws(options,Has(op.Config,"Banned")?new HashSet<int>():null);
        // P1.4-D1: a draft with hand edits and no rule is the manual edit «record.edit».
        if(op.Type=="record.edit")return draws||options["Candies"]+options["EVItems"]>0?"Con reglas de tienda la operación no es una edición manual.":
            Has(op.Config,"ManualBeforeRules")?null:"Una edición manual de tiendas necesita sus ediciones.";
        if(draws!=(op.Type=="shops.randomize"))return "La configuración "+(draws?"sortea y es shops.randomize":"no sortea y es shops.presets")+".";
        if(!draws&&options["Candies"]+options["EVItems"]==0)return "No hay ninguna regla que aplicar.";
        if(Objects(op.Config["ExactShops"]).Select(s=>Int(s["Id"])).GroupBy(id=>id).Any(g=>g.Count()>1))return "«ExactShops» repite una tienda.";
        return Objects(op.Config["ManualBeforeRules"]?["Edits"]).Any(e=>Str(e["Field"])!="RemoveSlot"&&e["Value"] is null)?"Una edición manual no tiene valor.":null;
    }

    private static string? Gen7(ProfileV2Operation op)
    {
        var config=op.Config;
        // P1.4-D4-D: the white list alone (no step) is what the editor records when only the list changed; it needs the purchase limit.
        bool whiteListOnly=op.Type=="shops.presets"&&config["Steps"] is JsonArray {Count:0}&&config["SinglePurchase"] is JsonValue sp&&sp.GetValueKind()==JsonValueKind.True;
        var c=CroMarker(new ProfileConfigCheck(config).Literal("Kind","shops7").Flag("SinglePurchase").List("SinglePurchaseExempt",1,ushort.MaxValue))
            .Value("Steps",n=>n is JsonArray {Count:<=64} a&&(a.Count>0||whiteListOnly)&&a.All(s=>s is JsonObject),"debe ser una lista de 1 a 64 pasos");
        if(c.Problem() is {} problem)return problem;
        var steps=Objects(config["Steps"]).ToArray();
        // The list is the effective one the editor recorded: it only exists with the purchase limit, and the limit is enabled once.
        if(!Bool(config["SinglePurchase"])&&(config["SinglePurchaseExempt"]!.AsArray().Count>0||steps.Any(s=>Action(s)==GameMartService.SinglePurchaseAction)))
            return "La lista blanca y el paso de compra única solo existen con «SinglePurchase» activado.";
        if(steps.Count(s=>Action(s)==GameMartService.SinglePurchaseAction)>1)return "La compra única se activa una sola vez por operación.";
        if(whiteListOnly)return null;
        bool unseeded=op.Type=="shops.randomize"&&op.Rng.Mode!=ProfileOperationRegistry.RngExplicit&&Unseeded(op)&&steps.All(s=>Action(s)!="marts.ban-ability-capsule");
        for(int i=0;i<steps.Length;i++)
        {
            string action=Action(steps[i]);var step=new ProfileConfigCheck(steps[i],"Steps["+i+"].");
            if(action=="manual")
                Manual(step,e=>e.Number("Shop",0,63).Flag("Bp").Number("Slot",1,256)
                    .Value("Field",n=>n is JsonValue v&&v.TryGetValue(out string? f)&&f is "Item" or "Price" or "AddSlot" or "RemoveSlot","debe ser Item, Price, AddSlot o RemoveSlot")
                    .Number("Value",0,ushort.MaxValue,optional:true).Number("Previous",0,ushort.MaxValue,optional:true),allowEmpty:false);
            else if(Randoms.Contains(action))
            {
                step.Literal("Action",action).Number("Seed",int.MinValue,int.MaxValue,optional:unseeded).Flag("IncludeMints").List("CustomPool",0,ushort.MaxValue,optional:true).List("Banned",0,ushort.MaxValue,optional:true);
                if(action is "marts.randomize" or "marts.randomize:special-only")step.Flag("ProtectX").Number("Guaranteed",1,3,optional:true);
                if(action=="marts.ban-ability-capsule")step.Number("Draws",0,4096);
            }
            else if(Presets.Contains(action))
            {
                step.Literal("Action",action);
                if(action==UsumMintItemPolicy.AddGeneralAction)step.Flag("IncludeMints");
            }
            else return "Paso de tiendas desconocido: «"+action+"».";
            if(step.Problem() is {} invalid)return invalid;
        }
        var seeded=steps.Where(s=>Randoms.Contains(Action(s))).ToArray();
        // P1.4-D1: only hand steps is the manual edit «record.edit».
        if(op.Type=="record.edit")return steps.All(s=>Action(s)=="manual")?null:"Con pasos de reglas la operación no es una edición manual.";
        if(op.Type=="shops.presets")return seeded.Length>0?"Con pasos aleatorios la operación es shops.randomize.":
            steps.Any(s=>Presets.Contains(Action(s)))?null:"Solo hay ediciones manuales: eso es una edición, no un preset.";
        if(seeded.Length==0)return "Sin ningún paso aleatorio la operación es shops.presets.";
        if(unseeded)return null;
        // Each random step keeps the seed it drew with: they are never merged into one.
        if(op.Rng.Seed is not {} recorded)return "Cada paso aleatorio usa su semilla registrada: la operación no admite una semilla nueva.";
        if(recorded.Derivation is null)return Int(seeded[0]["Seed"])==recorded.Seed32?null:"La semilla de la operación debe ser la del primer paso aleatorio.";
        var rng=RngContext.Reproduce(recorded);
        return seeded.All(s=>Int(s["Seed"])==rng.Stream(Stream(Action(s))).Seed32)?null:"La semilla de un paso no corresponde a su flujo dr-seed-1.";
    }
    private static string Stream(string action)=>action switch
    {
        "marts.randomize-bp"=>NativeGen7MartBridge.BpStream,"marts.ban-ability-capsule"=>NativeGen7MartBridge.CapsuleStream,_=>NativeGen7MartBridge.RegularStream
    };
    private static bool Mints(JsonObject config)=>Kind(config)=="shops7"?Objects(config["Steps"]).Any(s=>s["IncludeMints"] is {} m&&Bool(m)):Bool(config["IncludeMints"]);

    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>
        session.Generation!=7?[..CodeFiles(session),TablePath(session,"item")]:
        // P1.4-D4-D: with the purchase limit, the message of an exhausted item is added once in every language of the shop text bank.
        Kind(op.Config)=="shops7"&&Bool(op.Config["SinglePurchase"])?[RomFile(session,"Shop.cro"),TablePath(session,"item"),Crr(session),..SinglePurchaseShopText.Paths(session)]:
        [RomFile(session,"Shop.cro"),TablePath(session,"item"),Crr(session)];
    protected override string? Incompatible(ProfileV2Document d,ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        bool gen7=session.Generation==7;
        if((Kind(op.Config)=="shops7")!=gen7)return gen7?"La configuración es de tiendas de XY u ORAS.":"La configuración es de tiendas de Gen7.";
        if(gen7)
        {
            _=new GameMartService(session);
        }
        else
        {
            _=new GameMart6Service(session);
            if(CroUnused(op,"Las tiendas de XY y ORAS") is {} unused)return unused;
        }
        // Mints are never installed here: the recipe needs them, or it does not run.
        if(Mints(op.Config)&&!ProfileMintRequirement.IsDeferred)
        {
            if(gen7)_=session.MintItems.Capture();else _=Gen6MintItemPolicy.AdmitPool(session,[],true);
        }
        return null;
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        using var isolated=Isolate(context);
        return Kind(context.Operation.Config)=="shops7"?Run7(context,staged):Run6(context,staged);
    }
    private ProfileUnitResult Run6(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;var config=op.Config;
        var editor=new GameMart6Service(staged){Gen6MintInclusion=Bool(config["IncludeMints"])};
        var ids=Scope(config,editor.Entries.Select(e=>e.Id));
        var rng=op.Type=="shops.randomize"?Rng(context):Unused;
        var options=EditorValues.Flatten(editor.RandomOptions);
        foreach(var (key,value) in Integers(config["Options"]))options[key]=value;
        if(Kind(config) is null)return Result(context,editor.Preview(options,ids,rng));
        var shops=editor.ReadAllItems().Select(r=>r.ToList()).ToArray();
        ProfileRunException Missing()=>new("executor-incompatible","El borrador manual no corresponde a las tiendas del proyecto. No se ha escrito nada.");
        foreach(var edit in Objects(config["ManualBeforeRules"]?["Edits"]))
        {
            int shop=Int(edit["Shop"])-1,slot=Int(edit["Slot"])-1;string field=Str(edit["Field"]);
            if(shop>=shops.Length||slot>shops[shop].Count||slot==shops[shop].Count&&field=="Item")throw Missing();
            if(field=="Item")shops[shop][slot]=Int(edit["Value"]);
            else if(field=="AddSlot")shops[shop].Add(Int(edit["Value"]));
            else if(slot<shops[shop].Count)shops[shop].RemoveRange(slot,shops[shop].Count-slot);
        }
        int[]? List(string key)=>config[key] is {} n?Ints(n):null;
        var exact=config["ExactShops"] is {} rows?Objects(rows).ToDictionary(s=>Int(s["Id"]),s=>Ints(s["Items"])):null;
        if(exact?.Keys.Any(id=>id>shops.Length)==true)throw Missing();
        var draft=editor.PrepareDraft(shops.Select(r=>r.ToArray()).ToArray(),Integers(config["Options"]),ids,rng,
            List("FixedPrices"),List("CustomPool"),List("Banned")?.ToHashSet(),exact);
        if(draft.Capture?.Config["ManualBeforeRules"] is JsonObject step)
            AfterEarlier(context,step,MayWrite(op,staged)!.Select(r=>context.Stage.NameOf(r).Replace('\\','/')));
        return Result(context,draft);
    }
    /// <summary>
    /// A hand step of a shop draft after a randomization run earlier by this same application (P1.4 closure): the editor only sees the
    /// history validated before the run, so it is classified here, named by OperationId as <c>record.edit</c> does. Provenance only: the
    /// potential, the reason and what is written stay the editor's.
    /// </summary>
    private static void AfterEarlier(ProfileUnitContext context,JsonObject step,IEnumerable<string> files)
    {
        var refs=files.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var named=(step["AfterRandom"] as JsonArray??[]).Select(n=>n!.GetValue<string>()).ToList();
        bool any=false;
        foreach(var (earlier,written) in context.Earlier)
        {
            if(earlier.Rng.Mode==ProfileOperationRegistry.RngNone||!written.Any(refs.Contains))continue;
            any=true;if(!named.Contains(earlier.Id))named.Add(earlier.Id);
        }
        if(!any)return;
        step.Remove("AfterRandom");HistoryManualCapture.Classify(step,HistoryManualCapture.AfterRandom,named);
    }
    private ProfileUnitResult Run7(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;var editor=new GameMartService(staged);
        if(op.Type=="shops.randomize"&&Rng(context).Scheme==RngContext.DerivedScheme)
        {
            editor.Rng=context.Rng;
            // Asked by name so the record lists the streams the steps used.
            foreach(var step in Objects(op.Config["Steps"]).Where(s=>Randoms.Contains(Action(s))))context.Rng!.Stream(Stream(Action(step)));
        }
        bool unseeded=op.Type=="shops.randomize"&&Unseeded(op);var steps=Objects(op.Config["Steps"]!.DeepClone()).ToArray();
        if(unseeded)foreach(var step in steps.Where(s=>Randoms.Contains(Action(s))))step["Seed"]=Rng(context).Scheme==RngContext.DerivedScheme?Rng(context).Stream(Stream(Action(step))).Seed32:Rng(context).Seed32;
        foreach(var step in steps)
        {
            string action=Action(step);
            if(step["IncludeMints"] is {} mints)editor.MintInclusion=Bool(mints);
            int[]? pool=step["CustomPool"] is {} p?Ints(p):null;var banned=step["Banned"] is {} b?Ints(b).ToHashSet():null;
            switch(action)
            {
                case "manual":Hand(editor,step);break;
                case "marts.randomize":
                case "marts.randomize:special-only":editor.RandomizeShops(false,action.EndsWith("special-only",StringComparison.Ordinal),Bool(step["ProtectX"]),Int(step["Seed"]),pool,banned,step["Guaranteed"] is {} sure?Int(sure):0);break;
                case "marts.randomize-bp":editor.RandomizeShops(true,seed:Int(step["Seed"]),customPool:pool,banned:banned);break;
                case "marts.ban-ability-capsule":editor.BanAbilityCapsule(Int(step["Seed"]),pool,banned);break;
                case "marts.free-mega-stones":editor.FreeMegaStoneBP();break;
                case GameMartService.SinglePurchaseAction:Installer(context,editor.SinglePurchaseSpecials);break;
                case UsumMintItemPolicy.AddGeneralAction:editor.AddNatureMints();break;
                // The two variants of each preset follow the game; the capture says which ran, and it must be the declared one.
                case "marts.add-rare-candies:expanded":
                case "marts.add-rare-candies:SM-fixed-slots":editor.AddRareCandies();break;
                default:editor.AddVitamins252();break;
            }
        }
        WhiteList(editor,op);
        using var mode=CroPreventiveIntegrity.Use(CroMode(op));
        // With the purchase limit, Prepare runs its installer (Shop.cro code and the text banks): its own checks refuse a project it cannot patch.
        var preview=Bool(op.Config["SinglePurchase"])?Installer(context,editor.Prepare):editor.Prepare();
        var files=new List<(string,byte[])>{(editor.ShopPath,preview.Output)};
        if(preview.ItemOutput is not null)files.Add((TablePath(staged,"item"),preview.ItemOutput));
        files.AddRange(preview.ExtraFiles.Select(f=>(f.Path,f.Proposed())));
        if(preview.Capture?.Config["Steps"] is JsonArray handSteps)
            foreach(var hand in handSteps.OfType<JsonObject>().Where(h=>h["Action"]?.GetValue<string>()=="manual"))
                AfterEarlier(context,hand,[context.Stage.NameOf(Path.GetRelativePath(staged.ProjectRoot,editor.ShopPath)).Replace('\\','/')]);
        var declared=op.Config;
        if(unseeded){declared=op.Config.DeepClone().AsObject();declared["Steps"]=new JsonArray(steps.Select(s=>(JsonNode)s.DeepClone()).ToArray());}
        var result=Result(context,preview.Capture,files,declared:declared);
        // What the purchase limit read without changing it (the text banks that already had the message; in legacy mode, the CRO inventory that
        // rebuilds static.crr) is evidence of the run, with the fingerprints it read.
        var kept=preview.ExtraFiles.Where(f=>!f.Changed).Select(f=>(f.Path,f.Fingerprint)).ToArray();
        if(kept.Length==0)return result;
        var evidence=ProfileNativeExecutor.Evidence(context,kept,preview.ExtraFiles.Where(f=>f.Changed).Select(f=>f.Path).Append(editor.ShopPath));
        return result with {Reads=[..result.Reads,..evidence.Where(e=>!result.Reads.Contains(e))]};
    }
    /// <summary>P1.4-D4-D: the single purchase installer's own refusals (unverified Shop.cro, missing text bank) are an incompatible project, before writing.</summary>
    private static T Installer<T>(ProfileUnitContext context,Func<T> run)
    {
        try{return run();}
        catch(Exception e)when(e is InvalidDataException or NotSupportedException)
        {throw new ProfileRunException("executor-incompatible","«"+context.Operation.Title+"» no se puede aplicar sobre este proyecto: "+e.Message+" No se ha escrito nada.",e);}
    }
    private static void Installer(ProfileUnitContext context,Action run)=>Installer(context,()=>{run();return 0;});
    /// <summary>
    /// The white list the editor recorded is the effective one after the operation: the pending list, or the one Shop.cro already had. It is set
    /// only when it differs from the one the stage holds (or the operation is the list alone): then the original operation set it, because without
    /// that the editor records the installed list. A hand edit alone (record.edit) never set it. The list is never recalculated from current values.
    /// </summary>
    private static void WhiteList(GameMartService editor,ProfileV2Operation op)
    {
        if(op.Type=="record.edit"||!Bool(op.Config["SinglePurchase"]))return;
        var recorded=Ints(op.Config["SinglePurchaseExempt"]).Select(i=>(ushort)i).ToArray();
        if(op.Config["Steps"] is JsonArray {Count:0}||!recorded.SequenceEqual(editor.SinglePurchaseExempt))
        {
            try{editor.SetSinglePurchaseExempt(recorded);}
            catch(ArgumentException e){throw new ProfileRunException("executor-incompatible","La lista blanca registrada no es válida en este proyecto: "+e.Message+" No se ha escrito nada.",e);}
        }
    }
    /// <summary>The values a hand step wrote, in the order the editor records them: removed slots first, then each row as it was left.</summary>
    private static void Hand(GameMartService editor,JsonObject step)
    {
        ProfileRunException Missing()=>new("executor-incompatible","Una edición manual no corresponde a las tiendas del proyecto. No se ha escrito nada.");
        foreach(var group in Objects(step["Edits"]).GroupBy(e=>(Bp:Bool(e["Bp"]),Shop:Int(e["Shop"]))))
        {
            var shops=group.Key.Bp?editor.BpShops:editor.RegularShops;
            if(group.Key.Shop>=shops.Count)throw Missing();
            var rows=shops[group.Key.Shop].Rows;
            foreach(var edit in group.Where(e=>Str(e["Field"])=="RemoveSlot").OrderByDescending(e=>Int(e["Slot"])))
            {
                if(group.Key.Bp||Int(edit["Slot"])>rows.Count)throw Missing();
                rows.RemoveAt(Int(edit["Slot"])-1);
            }
            foreach(var edit in group.Where(e=>Str(e["Field"])!="RemoveSlot"))
            {
                int at=Int(edit["Slot"])-1;string field=Str(edit["Field"]);
                if(edit["Value"] is not {} value)throw Missing();
                if(field=="AddSlot")
                {
                    if(group.Key.Bp||at>rows.Count)throw Missing();
                    rows.Insert(at,new MartSlotRow(at+1,Int(value)));
                    continue;
                }
                if(at>=rows.Count)throw Missing();
                if(field=="Item")rows[at].ItemId=Int(value);else rows[at].Price=Int(value);
            }
            for(int i=0;i<rows.Count;i++)rows[i].Number=i+1;
        }
    }
}

internal sealed class ProfileTradesExecutor:ProfileSecondaryExecutor
{
    /// <summary>The editor's action is «enable and randomize»: the two are one change and cannot be run apart.</summary>
    internal const string AcceptsAny="Randomizar ofertas en XY y ORAS incluye, como en el editor, aceptar cualquier Pokémon.";
    internal override IReadOnlyCollection<string> Types=>["trades.randomize"];
    protected override string? Validate(ProfileV2Operation op)=>new ProfileConfigCheck(op.Config).Literal("Scope","All").Object("Options",o=>o.Number("Offers",1,1)).Problem();
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>CodeFiles(session);
    protected override string? Incompatible(ProfileV2Document d,ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        _=new GameTrade6Service(session);return null;
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var editor=new GameTrade6Service(staged);
        using var isolated=Isolate(context);
        return Result(context,editor.Preview(Integers(context.Operation.Config["Options"]),[1],Rng(context)),[AcceptsAny]);
    }
}

internal sealed class ProfileStaticsExecutor:ProfileSecondaryExecutor
{
    internal override IReadOnlyCollection<string> Types=>["statics.randomize","statics.totem-bst","statics.totem-level-caps","statics.gift-baseline"];
    protected override string? Validate(ProfileV2Operation op)
    {
        var c=CroMarker(new ProfileConfigCheck(op.Config));
        switch(op.Type)
        {
            case "statics.gift-baseline":return c.Literal("Scope","GiftsFrom3").Problem()??CroProblem(op);
            case "statics.totem-bst":
            case "statics.totem-level-caps":
                bool bst=op.Type=="statics.totem-bst";
                return c.Rows("Rules",r=>
                {
                    r.Number("Id",0,4095).Number("RecordId",1,int.MaxValue);
                    if(bst)r.Number("MinBST",1,1530).Number("MaxBST",1,1530);else r.Number("LevelCap",0,100);
                },min:1,max:64).Problem()??CroProblem(op)??
                    (Objects(op.Config["Rules"]).GroupBy(r=>Int(r["Id"])).Any(g=>g.Count()>1)?"Las reglas Totem repiten un índice.":
                     bst&&Objects(op.Config["Rules"]).Any(r=>Int(r["MaxBST"])<Int(r["MinBST"]))?"Intervalo BST invertido.":null);
            default:
                c.Scope().Integers("Options");
                if(Has(op.Config,"Profiles"))c.Value("Profiles",n=>n is JsonObject o&&o.All(p=>p.Value is JsonObject),"debe ser un objeto de perfiles");
                return c.Problem()??CroProblem(op);
        }
    }
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)
    {
        if(session.Generation==6)return [RomFile(session,"DllField.cro"),RomFile(session,"DllPoke3Select.cro"),Crr(session)];
        var files=new List<string>{TablePath(session,"encounterstatic")};
        // Changing a starter rewrites its selection text in every language of the game.
        if(op.Type=="statics.randomize")
        {
            var story=session.GameConfiguration.GetGARCReference("storytext");var names=session.GameConfiguration.GetGARCReference("gametext");
            for(int language=0;language<10;language++)
            {
                files.Add(RomFile(session,(story.LanguageVariant?story.GetRelativeGARC(language):story).Reference));
                files.Add(RomFile(session,(names.LanguageVariant?names.GetRelativeGARC(language):names).Reference));
                if(!story.LanguageVariant)break;
            }
        }
        return files.Where(File.Exists);
    }
    protected override string? Incompatible(ProfileV2Document d,ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        if(session.Generation==6)
        {
            if(!Has(op.Config,"Profiles"))return "La configuración no es de estáticos de XY u ORAS.";
            return ProfileControls.CatalogProblem(Integers(op.Config["Options"]),new GameStaticEncounter6Service(session).RandomOptions.SelectMany(g=>g.Fields),[]);
        }
        var editor=new GameStaticEncounterService(session);
        if(CroUnused(op,"Los estáticos de Gen7") is {} unused)return unused;
        if(op.Type=="statics.randomize")
            return Has(op.Config,"Profiles")?"La configuración es de estáticos de XY u ORAS.":
                ProfileControls.CatalogProblem(Integers(op.Config["Options"]),editor.RandomOptions.SelectMany(g=>g.Fields),["G8","G9"]);
        if(op.Type=="statics.gift-baseline")return null;
        if(!editor.SupportsTotemRules)return "Las reglas Totem requieren USUM.";
        var rows=editor.TotemRules().ToDictionary(r=>r.Id,r=>r.RecordId);
        var unknown=Objects(op.Config["Rules"]).FirstOrDefault(r=>!rows.TryGetValue(Int(r["Id"]),out int record)||record!=Int(r["RecordId"]));
        return unknown is null?null:"El Totem "+Int(unknown["Id"])+" no es de este juego.";
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;var config=op.Config;
        using var isolated=Isolate(context);
        if(staged.Generation==6)
        {
            var gen6=new GameStaticEncounter6Service(staged);
            using var mode=CroPreventiveIntegrity.Use(CroMode(op));
            return Result(context,gen6.Preview(Integers(config["Options"]),Scope(config,gen6.Entries.Select(e=>e.Id)),Rng(context)));
        }
        var editor=new GameStaticEncounterService(staged);
        switch(op.Type)
        {
            case "statics.randomize":return Result(context,editor.PreviewRecords(Integers(config["Options"]),Scope(config,editor.Entries.Select(e=>e.Id)),Rng(context)));
            case "statics.gift-baseline":return Result(context,editor.PreviewGiftBstBaseline());
        }
        bool bst=op.Type=="statics.totem-bst";
        var rows=editor.TotemRules().ToDictionary(r=>r.Id);
        // The declared order is the order of the draws.
        var rules=Objects(config["Rules"]).Select(r=>
        {
            var row=rows[Int(r["Id"])];row.Use=true;
            if(bst){row.MinBST=Int(r["MinBST"]);row.MaxBST=Int(r["MaxBST"]);}else row.LevelCap=Int(r["LevelCap"]);
            return row;
        }).ToArray();
        return Result(context,editor.PreviewTotemRules(rules,bst,bst?Rng(context):Unused));
    }
}

internal sealed class ProfileFieldItemsExecutor:ProfileSecondaryExecutor
{
    internal override IReadOnlyCollection<string> Types=>["field-items.randomize"];
    protected override string? Validate(ProfileV2Operation op)=>
        new ProfileConfigCheck(op.Config).Scope().Integers("Options").Flag("IncludeMints").Sha("TemplateSha256",op.Embedded).Problem();
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>
        session.Generation==7?[TablePath(session,"encdata")]:
        [RomFile(session,GameFieldItems6Service.ScriptsReference(session.GameConfiguration).Reference),..CodeFiles(session),TablePath(session,"item")];
    /// <summary>The editor with the recorded template (never an installed one) and mint policy, and its options checked against it.</summary>
    private static (IProjectEditor Editor,string? Problem) Prepare(GameProjectSession session,JsonObject config,byte[] template)
    {
        string json=System.Text.Encoding.UTF8.GetString(template);bool mints=Bool(config["IncludeMints"]);
        IProjectEditor editor=session.Generation==7?new GameFieldItemsService(session){MintInclusion=mints}:new GameFieldItems6Service(session){Gen6MintInclusion=mints};
        ((IOptionTemplateProjectEditor)editor).RestoreOptions(json);
        return (editor,ProfileControls.CatalogProblem(Integers(config["Options"]),editor.RandomOptions.SelectMany(g=>g.Fields),[]));
    }
    protected override string? Incompatible(ProfileV2Document d,ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        var (editor,problem)=Prepare(session,op.Config,ProfileV2Legacy.Bytes(d.Embedded[op.Config["TemplateSha256"]!.GetValue<string>()]));
        if(problem is not null)return problem;
        if(op.Config["Scope"] is JsonArray scope&&scope.Select(Int).Any(id=>!editor.Entries.Any(e=>e.Id==id)))return "El alcance nombra objetos de campo que el juego no tiene.";
        if(Bool(op.Config["IncludeMints"])&&!ProfileMintRequirement.IsDeferred)
        {
            if(session.Generation==7)_=session.MintItems.Capture();else _=Gen6MintItemPolicy.AdmitPool(session,[],true);
        }
        return null;
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var config=context.Operation.Config;
        var (editor,problem)=Prepare(staged,config,context.Content(config["TemplateSha256"]!.GetValue<string>()));
        if(problem is not null)throw new ProfileRunException("executor-incompatible",problem+" No se ha escrito nada.");
        var ids=Scope(config,editor.Entries.Select(e=>e.Id));
        // In the editor's own order, so the template it captures again is byte for byte the recorded one.
        var options=EditorValues.Flatten(editor.RandomOptions);
        foreach(var (key,value) in Integers(config["Options"]))options[key]=value;
        using var isolated=Isolate(context);
        var rng=Rng(context);
        return Result(context,editor is GameFieldItemsService gen7?gen7.Preview(options,ids,rng):((GameFieldItems6Service)editor).Preview(options,ids,rng));
    }
}

internal sealed class ProfileTypeChartExecutor:ProfileSecondaryExecutor
{
    internal override IReadOnlyCollection<string> Types=>["type-chart.randomize"];
    private static pk3DS.Core.NDS.NdsTypeChartMode Mode(JsonObject config)=>Enum.Parse<pk3DS.Core.NDS.NdsTypeChartMode>(Str(config["Mode"]));
    protected override string? Validate(ProfileV2Operation op)=>
        new ProfileConfigCheck(op.Config).Value("Mode",n=>n is JsonValue v&&v.TryGetValue(out string? m)&&m is "Inverse" or "Random" or "Balanced" or "KeepIdentities","debe ser Inverse, Random, Balanced o KeepIdentities").Flag("RandomImmunities").Problem()??
        (Bool(op.Config["RandomImmunities"])!=(Str(op.Config["Mode"])=="Inverse")?"Las inmunidades al azar son de la tabla inversa.":null);
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>ProfileRecordEditExecutor.TypeChartFiles(session);
    protected override string? Incompatible(ProfileV2Document d,ProfileV2Operation op,ProfileTarget target,GameProjectSession session){_=new GameTypeChartService(session);return null;}
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var chart=new GameTypeChartService(staged);var config=context.Operation.Config;
        byte[] table=chart.Randomize(Mode(config),Bool(config["RandomImmunities"]),Rng(context));
        return Result(context,chart.Drawn,chart.PrepareValues(table).Select(f=>(f.Path,f.Proposed())));
    }
}

internal sealed class ProfilePickupExecutor:ProfileSecondaryExecutor
{
    internal override IReadOnlyCollection<string> Types=>["pickup.randomize"];
    protected override string? Validate(ProfileV2Operation op)
    {
        // P2.2-C: «Rates» and «Rows» are optional together. Without them the project keeps its rows and probabilities and only the items are drawn.
        bool table=Has(op.Config,"Rates");
        var c=new ProfileConfigCheck(op.Config).Flag("IncludeMints").Number("Rows",1,4096,optional:!table)
            .Rows("ManualItems",e=>e.Number("Row",0,4095).Number("Item",0,ushort.MaxValue).Number("Previous",0,ushort.MaxValue,optional:true))
            .Value("Rates",n=>n is JsonArray a&&a.All(r=>r is JsonArray {Count:10} rates&&rates.All(v=>v is JsonValue x&&x.TryGetValue(out int rate)&&rate is >=0 and <=100)),
                "debe tener diez probabilidades de 0 a 100 por fila",optional:true);
        if(c.Problem() is {} problem)return problem;
        if(!table)return Has(op.Config,"Rows")?"«Rows» solo acompaña a «Rates»: sin ellas se conservan las filas del proyecto.":null;
        int rows=Int(op.Config["Rows"]);
        return op.Config["Rates"]!.AsArray().Count!=rows?"«Rates» no tiene una entrada por fila.":
            Objects(op.Config["ManualItems"]).Any(e=>Int(e["Row"])>=rows)?"Un objeto manual nombra una fila que no existe.":null;
    }
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>
        session.Generation==7?[TablePath(session,"pickup")]:CodeFiles(session);
    protected override string? Incompatible(ProfileV2Document d,ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        var editor=new GamePickupService(session);
        if(!Has(op.Config,"Rates"))
        {
            // The project's own rows: a manual item must name one of them.
            int rows=editor.Read().Count;
            if(Objects(op.Config["ManualItems"]).Any(e=>Int(e["Row"])>=rows))return "Un objeto manual nombra una fila que el proyecto no tiene.";
        }
        else if(session.Generation==6)
        {
            // XY and ORAS have 29 fixed rows without probabilities: any other value would be ignored.
            if(Int(op.Config["Rows"])!=29)return "Pickup de XY y ORAS tiene 29 filas.";
            if(op.Config["Rates"]!.AsArray().Any(r=>r!.AsArray().Any(v=>Int(v)!=0)))return "Pickup de XY y ORAS no tiene probabilidades que escribir.";
        }
        if(Bool(op.Config["IncludeMints"])&&!ProfileMintRequirement.IsDeferred)_=session.MintItems.Capture();
        return null;
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var config=context.Operation.Config;
        var editor=new GamePickupService(staged){MintInclusion=Bool(config["IncludeMints"])};
        // The draft the recorded run had: its row count and probabilities; without them, the project's own. The draw then gives every row its item.
        var draft=editor.Read();
        if(Has(config,"Rates"))
        {
            int count=Int(config["Rows"]);
            while(draft.Count>count)draft.RemoveAt(draft.Count-1);
            while(draft.Count<count)draft.Add(new PickupRow());
            for(int i=0;i<count;i++)draft[i].Rates=Ints(config["Rates"]![i]);
        }
        using var isolated=Isolate(context);
        var drawn=editor.Randomize(draft,Rng(context));
        foreach(var edit in Objects(config["ManualItems"]))drawn[Int(edit["Row"])].Item=Int(edit["Item"]);
        var proposal=editor.Preview(drawn);
        if(Has(config,"Rates"))return Result(context,proposal);
        // Without them the run used the project's rows and probabilities: the comparison declares those, never other values.
        var declared=(JsonObject)config.DeepClone();
        declared["Rows"]=draft.Count;
        declared["Rates"]=new JsonArray(draft.Select(r=>(JsonNode)new JsonArray(r.Rates.Select(v=>(JsonNode)v).ToArray())).ToArray());
        return Result(context,proposal.Capture,proposal.Files.Select(f=>(f.Path,f.Proposed())),declared:declared);
    }
}
