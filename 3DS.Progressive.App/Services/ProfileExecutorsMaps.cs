using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core;
using pk3DS.Core.CTR;
using pk3DS.Core.Maps;
using pk3DS.Core.Maps.Gen6;
using pk3DS.Core.Maps.Gen7;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

// Executors of the map edits of Profile V2 (P1.4-D3). Contract in docs/contracts/PROFILE_V2.md, «Mapas».
// They add no map engine: the staged project is opened, its map adapter is built from the staged files as the editor builds it, and the
// editor's own service prepares the proposal (Preview) with the inputs the instruction recorded. Apply is never called: it would keep
// originals next to the history (map3ds-originales) and commit on its own. What the service says it would write must be what the operation
// declares (ProfileEquivalence), and every record the proposal stands on must be a precondition the profile declares.

internal static class Profile3dsMaps
{
    internal static readonly string[] Types=["map.npc-view","map.npc-move","map.nurse","map.catch-zone","map.trainer-facing","map.move-reminder","map.visible-grass"];
    internal static ProfileOperationExecutor[] All()=>[new ProfileMapExecutor()];
}

/// <summary>
/// One variant an editor really records: its type, its instruction, its generation and the exact parameters and details it writes.
/// The registry's families say where a type may exist; only these variants exist (Gen6 never records <c>map.trainer-facing</c>, Gen7
/// never <c>map.npc-view</c>, SM none).
/// </summary>
internal sealed record ProfileMapVariant(string Type,string Instruction,int Generation,string[] Parameters,string[] Details,string[] OptionalParameters,string[] OptionalDetails);

/// <summary>
/// The map edits, dispatched by their recorded <c>Instruction</c>. Inputs are taken from the parameters the editor recorded (zone or area,
/// identity, cells, facing, table source, template block); everything else the editor records (previous position, assigned NPC index or
/// event, model, script, blocks, masks, boxes, grass header, levels, result fingerprint) is derived, and must come out the same.
/// </summary>
internal sealed class ProfileMapExecutor:ProfileSecondaryExecutor
{
    internal const string ReminderIntegrity="El recordador de este proyecto necesita regenerar la integridad nativa CRO/CRR (code.bin o DllField.cro con un complemento instalado). El editor la regenera sin una autorización que el historial registre, así que no se reproduce desde un perfil (P1.4-D4-D): no se deduce de una integridad desactualizada. No se ha escrito nada.";
    internal const string Experimental="La zona de captura se registró en modo experimental (suelo sin precedente acreditado): no se reproduce.";
    internal const string WithoutSlots="El perfil no lleva la hierba que registró el editor: se genera con la semilla declarada y el historial registra la efectiva.";
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private static readonly string[] Grass=["Grass","GrassHeader","GrassSeed","GrassLevels","GrassFilter"];

    internal static readonly ProfileMapVariant[] Variants=
    [
        new("map.npc-move",Map3dsNpcMoveService.ActionId,6,["Game","Zone","Npc","From","To"],[],[],[]),
        new("map.npc-view",Map3dsNpcMoveService.ViewActionId,6,["Game","Zone","Npc","Facing","Sight"],[],[],[]),
        new("map.nurse",Map3dsNpcMoveService.NurseActionId,6,["Game","Zone","Npc","X","Y","Facing","Script","Model","TemplateZone","TemplateNpc","Area","AreaModelAdded"],[],[],[]),
        new("map.move-reminder",Map3dsNpcMoveService.ReminderActionId,6,["Game","Zone","Npc","X","Y","Facing","Script","Model","TemplateZone","TemplateNpc","Area","AreaModelAdded"],[],[],[]),
        new("map.catch-zone",Map3dsCatchZoneService.ActionId,6,["Game","Zone","Cells","Blocks","Value","TableSource"],["CellList"],Grass,["GrassSlots"]),
        new("map.npc-move",Map3dsGen7NpcMoveService.ActionId,7,["Game","Area","LocalZone","Row","From","To"],["ResultKey","Cell"],[],[]),
        new("map.trainer-facing",Map3dsGen7NpcMoveService.ViewActionId,7,["Game","Area","LocalZone","Row","From","To"],["ResultKey"],[],[]),
        new("map.nurse",Map3dsGen7NurseService.ActionId,7,["Game","Area","Cell","Facing","EventId","Model","Script","AddsModel"],["ResultKey"],[],[]),
        new("map.catch-zone",Map3dsGen7CatchZoneService.ActionId,7,["Game","Area","Cells","Table","SourceArea","SourceTable","Mask","Box","Experimental"],["ResultKey","CellList"],[],[]),
        new("map.visible-grass",Map3dsGen7VisibleGrassService.ActionId,7,["Game","Area","Block","Template","Centre","Offset","Cells"],[],[],[]),
    ];
    internal override IReadOnlyCollection<string> Types=>Profile3dsMaps.Types;

    internal static ProfileMapVariant? Variant(ProfileV2Operation op)=>op.Config["Instruction"] is JsonValue v&&v.TryGetValue(out string? instruction)?
        Variants.FirstOrDefault(x=>x.Type==op.Type&&x.Instruction==instruction):null;
    private static string P(ProfileV2Operation op,string key)=>op.Config["Parameters"]![key]!.GetValue<string>();
    private static int N(ProfileV2Operation op,string key)=>int.Parse(P(op,key),NumberStyles.AllowLeadingSign,Inv);
    private static bool Integer(string s,int min,int max)=>int.TryParse(s,NumberStyles.AllowLeadingSign,Inv,out int v)&&v>=min&&v<=max&&v.ToString(Inv)==s;
    private static bool Angle(string s)=>double.TryParse(s,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,Inv,out double d)&&double.IsFinite(d)&&d>=-360&&d<=720;
    private static (int X,int Y)? Pair(string s,string separator)
    {
        var parts=s.Split(separator);
        return parts.Length==2&&Integer(parts[0],0,65535)&&Integer(parts[1],0,65535)?(int.Parse(parts[0],Inv),int.Parse(parts[1],Inv)):null;
    }
    private static (int X,int Y)[] Cells(JsonNode? node)=>node!.AsArray().Select(c=>(c![0]!.GetValue<int>(),c[1]!.GetValue<int>())).ToArray();
    private static bool IsCell(JsonNode? n)=>n is JsonArray {Count:2} a&&a.All(x=>x is JsonValue v&&v.GetValueKind()==JsonValueKind.Number&&v.TryGetValue(out int i)&&i is >=0 and <=65535);
    /// <summary>The source of a table of its own, from the levels the editor recorded; null when they are not a valid range.</summary>
    private static int? NewLevels(ProfileV2Operation op)
    {
        const string prefix="range:";string text=op.Config["Parameters"]?["GrassLevels"] is JsonValue v&&v.TryGetValue(out string? s)?s:"";
        return text.StartsWith(prefix,StringComparison.Ordinal)&&Pair(text[prefix.Length..],"-") is var (min,max)&&min is >=1 and <=100&&max>=min&&max<=100?Gen6CatchZones.NewTable(min,max):null;
    }
    private static bool Generated(ProfileV2Operation op)=>op.Config["Parameters"]?["Grass"] is JsonValue g&&g.TryGetValue(out string? s)&&s=="generated";

    // ---- configuration ------------------------------------------------------------------------------------------------------

    protected override string? Validate(ProfileV2Operation op)
    {
        if(Variant(op) is not {} variant)
            return "La instrucción «"+op.Config["Instruction"]+"» no es una variante que el editor registre como "+op.Type+": no se adapta otra.";
        var c=new ProfileConfigCheck(op.Config).Text("Instruction").Value("Parameters",n=>n is JsonObject o&&o.All(p=>p.Value is JsonValue v&&v.GetValueKind()==JsonValueKind.String),"debe ser un objeto de textos");
        foreach(string detail in variant.Details)c.Value(detail,_=>true,"",optional:false);
        foreach(string detail in variant.OptionalDetails)c.Value(detail,_=>true,"",optional:true);
        if(c.Problem() is {} problem)return problem;
        var parameters=op.Config["Parameters"]!.AsObject();
        if(variant.Parameters.FirstOrDefault(k=>!parameters.ContainsKey(k)) is {} missing)return "Falta el parámetro «"+missing+"» que el editor registra: no se completa.";
        if(parameters.Select(p=>p.Key).FirstOrDefault(k=>!variant.Parameters.Contains(k)&&!variant.OptionalParameters.Contains(k)) is {} unknown)return "Parámetro no reconocido: «"+unknown+"». No se ignora.";
        string game=P(op,"Game");
        if(variant.Generation==7?game is not ("USUM" or "SM"):op.Type=="map.move-reminder"?game is not ("X" or "Y"):game is not ("XY" or "ORAS"))return "«Game» no es un juego en el que el editor registre esta variante.";
        string[] numbers=variant.Parameters.Where(k=>k is "Zone" or "Npc" or "X" or "Y" or "Sight" or "Script" or "Model" or "TemplateZone" or "TemplateNpc" or "Area" or "LocalZone" or "Row" or "Cells" or "Block" or "Template" or "EventId" or "Table" or "SourceArea" or "SourceTable").ToArray();
        if(numbers.FirstOrDefault(k=>!Integer(P(op,k),0,int.MaxValue)) is {} bad)return "«"+bad+"» debe ser un entero sin signo escrito como el editor lo escribe.";
        if(variant.Generation==6&&variant.Parameters.Contains("Facing")&&!Integer(P(op,"Facing"),0,3))return "«Facing» debe ser una de las cuatro direcciones verificadas (0–3).";
        if(op.Type=="map.npc-view"&&!Integer(P(op,"Sight"),0,Gen6MapBackend.MaxSight))return "«Sight» debe estar entre 0 y "+Gen6MapBackend.MaxSight+".";
        if(variant.Generation==7&&op.Type is "map.trainer-facing"&&(!Angle(P(op,"To"))||!Angle(P(op,"From"))))return "«From» y «To» deben ser ángulos.";
        if(variant.Generation==7&&op.Type=="map.nurse"&&(!Angle(P(op,"Facing"))||Pair(P(op,"Cell"),", ") is null))return "«Facing» debe ser un ángulo y «Cell» una casilla.";
        if(op.Type=="map.npc-move"&&variant.Generation==6&&Pair(P(op,"To"),", ") is null)return "«To» debe ser una casilla.";
        if(op.Type=="map.visible-grass"&&Pair(P(op,"Centre"),",") is null)return "«Centre» debe ser una casilla.";
        if(op.Config["ResultKey"] is {} key&&!(key is JsonValue k&&k.TryGetValue(out string? hex)&&hex.Length==64&&hex.All(Uri.IsHexDigit)))return "«ResultKey» debe ser la huella SHA-256 del resultado.";
        if(op.Config["Cell"] is {} cell&&!IsCell(cell))return "«Cell» debe ser una casilla [x, y].";
        if(op.Type=="map.catch-zone")
        {
            if(op.Config["CellList"] is not JsonArray list||list.Count is 0 or >1600||!list.All(IsCell))return "«CellList» debe ser una lista de 1 a 1600 casillas [x, y].";
            var cells=Cells(list);
            if(cells.Distinct().Count()!=cells.Length)return "«CellList» repite casillas.";
            if(cells.Length.ToString(Inv)!=P(op,"Cells"))return "«Cells» no es el número de casillas de «CellList».";
            if(variant.Generation==7)
            {
                if(P(op,"Experimental")!="no")return Experimental;
            }
            else if(P(op,"TableSource")==Map3dsCatchZoneService.NewTable){if(!Generated(op)||NewLevels(op) is null)return "Una tabla nueva necesita su hierba generada y sus niveles («GrassLevels»: range:mínimo-máximo).";}
            else if(P(op,"TableSource")!="existing"&&!Integer(P(op,"TableSource"),0,int.MaxValue))return "«TableSource» debe ser «existing», «new» o una zona.";
            if(variant.Generation==6&&GrassProblem(op) is {} grass)return grass;
        }
        // Only a variant that draws carries a seed, and the seed it carries is the one of the operation.
        if(!Generated(op))return op.Rng.Mode==ProfileOperationRegistry.RngNone?null:"Esta variante no sortea nada: no admite semilla.";
        if(op.Rng.Mode!=ProfileOperationRegistry.RngExplicit||op.Rng.Seed is not {} seed)return "La hierba generada necesita su semilla explícita (dr-seed-1 o legacy-int32).";
        return seed.Seed32.ToString(Inv)==P(op,"GrassSeed")?null:"«GrassSeed» no corresponde a la semilla de la operación: se sustituyen las dos o ninguna.";
    }
    /// <summary>The grass repair of an X/Y catch zone: nothing, the header alone, or generated grass with its seed and rules.</summary>
    private static string? GrassProblem(ProfileV2Operation op)
    {
        var parameters=op.Config["Parameters"]!.AsObject();var present=Grass.Where(parameters.ContainsKey).ToArray();
        bool slots=op.Config["GrassSlots"] is not null;
        if(present.Length==0)return slots?"«GrassSlots» sin hierba generada.":null;
        if(P(op,"Game")!="XY")return "Solo X/Y repara la hierba normal de una zona de captura.";
        string mode=parameters["Grass"] is JsonValue g&&g.TryGetValue(out string? s)?s:"";
        string[] expected=mode switch{"header-enabled"=>["Grass","GrassHeader"],"generated"=>Grass,_=>[]};
        if(expected.Length==0)return "«Grass» debe ser header-enabled o generated.";
        if(!present.Order(StringComparer.Ordinal).SequenceEqual(expected.Order(StringComparer.Ordinal)))return "Los parámetros de la hierba no son los que el editor registra para «"+mode+"».";
        if(mode=="generated"&&!Integer(P(op,"GrassSeed"),int.MinValue,int.MaxValue))return "«GrassSeed» debe ser un entero.";
        if(slots&&(mode!="generated"||op.Config["GrassSlots"] is not JsonArray {Count:Gen6CatchZones.XYGrassSlots} rows||
            !rows.All(r=>r is JsonArray {Count:3} t&&t.All(x=>x is JsonValue v&&v.GetValueKind()==JsonValueKind.Number&&v.TryGetValue(out int i)&&i is >=0 and <=65535))))
            return "«GrassSlots» debe tener las "+Gen6CatchZones.XYGrassSlots+" plazas [especie, mínimo, máximo] de la hierba generada.";
        return null;
    }

    // ---- preconditions: the member as the map editor read it (P1.4-D3 R01) -------------------------------------------------------

    /// <summary>
    /// The archives a variant's editor fingerprints (RomFS paths) and how its adapter reads their members: <c>true</c> through
    /// <see cref="GARC.LazyGARC"/> (a member that starts with 0x11 and decompresses as LZ11 is read decompressed: zones, map blocks,
    /// USUM worlds and chunks), <c>false</c> as stored (<see cref="GARC.MemGARC"/>: the Gen6 model lists, which may start with 0x11).
    /// Null for an operation that is not one of the variants.
    /// </summary>
    internal static IReadOnlyDictionary<string,bool>? MemberForms(ProfileV2Operation op)
    {
        if(Variant(op) is not {} variant||op.Config["Parameters"]?["Game"] is not JsonValue game||!game.TryGetValue(out string? name))return null;
        // The game's own archive tables (a GameConfig only has them once opened on a RomFS). USUM has one encounter archive per revision
        // (Ultra Sun and Ultra Moon); each is the zone archive of its own game and is read the same way.
        static string Rel(GARCReference r)=>r.Reference.Replace('\\','/');
        static GARCReference Named(GARCReference[] table,string garc)=>table.Single(r=>r.Name==garc);
        var forms=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
        if(variant.Generation==6)
        {
            bool xy=name!="ORAS";var table=xy?GARCReference.GARCReference_XY:GARCReference.GARCReference_AO;
            forms[Rel(Named(table,"encdata"))]=true;
            forms[Rel(Named(table,"mapGR"))]=true;
            forms[Gen6MapBackend.ModelListArchive(xy)]=false;
        }
        else
        {
            foreach(var table in name=="SM"?new[]{GARCReference.GARCReference_SN,GARCReference.GARCReference_MN}:[GARCReference.GARCReference_US,GARCReference.GARCReference_UM])
            {
                var encdata=Named(table,"encdata");
                forms[Rel(encdata)]=true;
                forms[Rel(encdata.GetRelativeGARC(Map3dsGen7VisibleGrassService.MapArchive-encdata.FileNumber,"map"))]=true;
            }
        }
        return forms;
    }

    /// <summary>
    /// A record precondition of a map edit (<c>file#member</c>), read with the representation its variant's editor fingerprinted. Nothing
    /// is accepted in both forms: an archive the variant does not read, a packed part or a byte range is not readable here (null).
    /// </summary>
    internal override bool? Precondition(IProfileFiles files,ProfileV2Operation op,HistoryReference p)
    {
        if(p.Kind!="record"||p.Sha256 is null)return null;
        int hash=p.Ref.LastIndexOf('#');
        if(hash<0||p.Ref.Contains("@0x",StringComparison.Ordinal)||!int.TryParse(p.Ref.AsSpan(hash+1),NumberStyles.None,Inv,out int member))return null;
        string file=p.Ref[..hash],identity=ProjectFileNames.Identity(file);
        if(MemberForms(op) is not {} forms)return null;
        var form=forms.Where(f=>identity.EndsWith("/"+f.Key,StringComparison.OrdinalIgnoreCase)).Select(f=>(bool?)f.Value).SingleOrDefault();
        if(form is not bool decompressed)return null;
        string path=file.Replace('/',Path.DirectorySeparatorChar);
        if(!files.Exists(path))return false;
        byte[] bytes=files.Read(path),found;
        try
        {
            if(decompressed){var lazy=new GARC.LazyGARC(bytes);if(member>=lazy.FileCount)return false;found=lazy[member];}
            else{var stored=new GARC.MemGARC(bytes).Files;if(member>=stored.Length)return false;found=stored[member];}
        }
        catch(Exception e)when(e is InvalidDataException or ArgumentException or IndexOutOfRangeException or IOException){return null;}
        return string.Equals(ProjectHistory.Hash(found),p.Sha256,StringComparison.OrdinalIgnoreCase);
    }

    // ---- files and compatibility ---------------------------------------------------------------------------------------------

    private static string Zones(GameProjectSession s)=>TablePath(s,"encdata");
    private static string Models(GameProjectSession s)=>RomFile(s,Gen6MapBackend.ModelListArchive(s.GameConfiguration.XY));
    private static string GrassBlocks(GameProjectSession s)
    {
        var encdata=s.GameConfiguration.GetGARCReference("encdata");
        return RomFile(s,encdata.GetRelativeGARC(Map3dsGen7VisibleGrassService.MapArchive-encdata.FileNumber,"map").Reference);
    }
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>(Variant(op)?.Generation,op.Type) switch
    {
        (6,"map.nurse" or "map.move-reminder")=>[Zones(session),Models(session)],
        (6,"map.catch-zone")=>[TablePath(session,"mapGR"),Zones(session)],
        (7,"map.visible-grass")=>[GrassBlocks(session)],
        _=>[Zones(session)],
    };
    protected override string? Incompatible(ProfileV2Document d,ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        var variant=Variant(op)!;var config=session.GameConfiguration;
        if(variant.Generation==7)return config.Generation!=7?"Esta variante es del editor de mapas de séptima generación.":P(op,"Game")==(config.USUM?"USUM":"SM")?null:"La instrucción se registró en "+P(op,"Game")+" y el proyecto es "+(config.USUM?"USUM":"SM")+".";
        if(!config.XY&&!config.ORAS)return "Esta variante es del editor de mapas de X/Y y Rubí Omega/Zafiro Alfa.";
        if(op.Type=="map.move-reminder")return config.XY?null:"El recordador de mapas solo está acreditado en X/Y.";
        return P(op,"Game")==(config.XY?"XY":"ORAS")?null:"La instrucción se registró en "+P(op,"Game")+" y el proyecto es "+(config.XY?"XY":"ORAS")+".";
    }

    // ---- run ----------------------------------------------------------------------------------------------------------------

    /// <summary>The map adapter of the staged project, built as the editor builds it (never the one of the original project).</summary>
    private static IMapEditorBackend Backend(GameProjectSession staged)=>staged.Generation==7?Gen7MapBackend.FromConfig(staged.GameConfiguration):
        Gen6MoveReminderProfile.CreateBackend(staged.GameConfiguration);

    /// <summary>The view index of a Gen7 event today, from the identity the instruction recorded (local zone and row of its part).</summary>
    private static int Index(Gen7MapBackend backend,int area,int pack,int zone,int row)
    {
        var found=backend.ZoneEvents(area).Select(e=>e.Index).Distinct().Where(i=>backend.EventRef(area,i) is {} r&&r.Pack==pack&&r.Zone==zone&&r.Row==row).ToArray();
        return found.Length==1?found[0]:throw new ProfileRunException("executor-incompatible","El área "+area+" no tiene "+(found.Length==0?"el":"un único")+" evento de la zona "+zone+", fila "+row+
            ". No se ha escrito nada.");
    }

    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;var variant=Variant(op)!;bool generated=Generated(op);
        if(op.Type=="map.move-reminder"&&Gen6MoveReminderProfile.Inspect(staged.GameConfiguration) is {Allowed:true,NeedsIntegrityRepair:true})
            throw new ProfileRunException("native-mechanic-unsupported",ReminderIntegrity);
        EditorProposal proposal;
        using(var isolated=Isolate(context))
        {
            try{proposal=Prepare(context,staged,op,variant,generated);}
            catch(Exception e)when(e is InvalidOperationException and not ProfileRunException or InvalidDataException or ArgumentException or NotSupportedException or IOException or
                MapFormatException or IndexOutOfRangeException or FormatException or KeyNotFoundException)
            {throw new ProfileRunException("executor-incompatible","«"+op.Title+"» no se puede preparar sobre el estado que dejan las operaciones anteriores: "+e.Message+" No se ha escrito nada.",e);}
        }
        if(proposal.Files.Any(f=>Path.GetExtension(f.Path) is ".cro" or ".crr"))throw new ProfileRunException("native-mechanic-unsupported",ReminderIntegrity);
        foreach(var file in proposal.Files.Where(f=>f.Changed))
            if(!context.Stage.Read(Path.GetRelativePath(context.Stage.Root,file.Path)).AsSpan().SequenceEqual(file.Original()))
                throw new ProfileRunException("source-changed","El editor preparó el cambio sobre un estado que no es el del staging. No se ha escrito nada.");
        var capture=proposal.Capture??throw new ProfileRunException("execution-mismatch","El editor no describió la edición. No se ha escrito nada.");
        // R03: what the editor read to accredit the edit (the reminder's evidence) is checked on the stage and recorded as read dependencies.
        capture=capture with {Reads=[..capture.Reads,..VerifiedReads(context.Stage.Root,context.Stage.Read,proposal)]};
        // The seed that drew is the operation's: its parameter says the same, or the proposal is not this operation.
        if(generated&&(capture.Rng?.Seed32!=Rng(context).Seed32||capture.Config["Parameters"]?["GrassSeed"]?.GetValue<string>()!=Rng(context).Seed32.ToString(Inv)))
            throw new ProfileRunException("config-mismatch","La hierba se generó con otra semilla que la de la operación. No se ha escrito nada.");
        if(!generated&&capture.Rng is not null)
            throw new ProfileRunException("config-mismatch","«"+op.Title+"» declara que no sortea y el editor generaría hierba con una semilla. No se ha escrito nada.");
        // Every record the proposal stands on (target, copied zone or area, model list, shared tables, blocks) must be a declared condition.
        if(capture.Preconditions.FirstOrDefault(p=>!op.Preconditions.Any(x=>ProfileRunner.SamePrecondition(x,p))) is {} absent)
            throw new ProfileRunException("precondition-missing","«"+op.Title+"» depende de "+absent.Kind+" "+absent.Ref+" con su huella actual y el perfil no lo declara como precondición. No se ha escrito nada.");
        // Generated grass the profile does not carry (a profile that changed the seed drops the old evidence): regenerated and recorded.
        JsonObject? declared=null;var warnings=new List<string>();
        if(generated&&op.Config["GrassSlots"] is null&&capture.Config["GrassSlots"] is not null)
        {
            declared=(JsonObject)op.Config.DeepClone();declared["GrassSlots"]=capture.Config["GrassSlots"]!.DeepClone();
            warnings.Add(WithoutSlots);
        }
        var result=Result(context,capture,proposal.Files.Where(f=>f.Changed).Select(f=>(f.Path,f.Proposed())),warnings,declared);
        return result with {Preconditions=capture.Preconditions.ToArray()};
    }

    /// <summary>
    /// The read dependencies of a proposal (P1.4-D3 R03), each with the fingerprint it has on the stage: a file the proposal writes is
    /// already checked through its original; one that changed since the editor read it fails (<c>source-changed</c>). They are evidence of
    /// what the run used, recorded as dependencies in Historial V3, never turned into preconditions. Only the reminder returns them today.
    /// </summary>
    internal static IReadOnlyList<(string Path,byte[] Fingerprint)> VerifiedReads(string root,Func<string,byte[]> read,EditorProposal proposal)=>
        VerifiedReads(root,read,proposal.Dependencies,proposal.Files.Select(f=>f.Path));
    /// <summary>The same check for any reads a service reports with the fingerprint it read them with (P1.4-D4-A R01); files in <paramref name="writes"/> are left out.</summary>
    internal static IReadOnlyList<(string Path,byte[] Fingerprint)> VerifiedReads(string root,Func<string,byte[]> read,IEnumerable<(string Path,byte[] Fingerprint)> dependencies,IEnumerable<string> writes)
    {
        var written=writes.Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var reads=new List<(string Path,byte[] Fingerprint)>();
        foreach(var (path,fingerprint) in dependencies)
        {
            string full=Path.GetFullPath(path),relative=Path.GetRelativePath(root,full);
            if(Path.IsPathRooted(relative)||relative.StartsWith("..",StringComparison.Ordinal))
                throw new ProfileRunException("source-changed","El editor leyó «"+Path.GetFileName(path)+"» fuera del proyecto en preparación. No se ha escrito nada.");
            if(!System.Security.Cryptography.SHA256.HashData(read(relative)).AsSpan().SequenceEqual(fingerprint))
                throw new ProfileRunException("source-changed","«"+relative.Replace('\\','/')+"» no tiene en el staging la huella con la que el editor lo leyó. No se ha escrito nada.");
            if(!written.Contains(full)&&reads.All(r=>!string.Equals(r.Path,full,StringComparison.OrdinalIgnoreCase)))reads.Add((full,fingerprint));
        }
        return reads;
    }

    private static EditorProposal Prepare(ProfileUnitContext context,GameProjectSession staged,ProfileV2Operation op,ProfileMapVariant variant,bool generated)
    {
        var backend=Backend(staged);
        if(variant.Generation==6)
        {
            var gen6=(Gen6MapBackend)backend;
            switch(op.Type)
            {
                case "map.catch-zone":
                {
                    int? source=P(op,"TableSource") switch{"existing"=>null,Map3dsCatchZoneService.NewTable=>NewLevels(op),_=>N(op,"TableSource")};
                    RngContext Draw()=>generated?Rng(context):throw new ProfileRunException("config-mismatch","«"+op.Title+"» declara que no sortea y el editor tendría que generar hierba. No se ha escrito nada.");
                    return new Map3dsCatchZoneService(staged).Preview(gen6,N(op,"Zone"),Cells(op.Config["CellList"]),source,Draw);
                }
                case "map.npc-move":
                {
                    var (x,y)=Pair(P(op,"To"),", ")!.Value;
                    return new Map3dsNpcMoveService(staged).Preview(gen6,N(op,"Zone"),N(op,"Npc"),x,y);
                }
                case "map.npc-view":
                    return new Map3dsNpcMoveService(staged).PreviewView(gen6,N(op,"Zone"),N(op,"Npc"),Gen6MapBackend.FacingDegrees(N(op,"Facing"))!.Value,N(op,"Sight"));
                case "map.nurse":
                    return new Map3dsNpcMoveService(staged).PreviewAddNurse(gen6,N(op,"Zone"),N(op,"X"),N(op,"Y"),Gen6MapBackend.FacingDegrees(N(op,"Facing"))!.Value);
                default: // map.move-reminder: the accredited native profile is revalidated by the service itself.
                    return new Map3dsNpcMoveService(staged).PreviewAddReminder(gen6,N(op,"Zone"),N(op,"X"),N(op,"Y"),Gen6MapBackend.FacingDegrees(N(op,"Facing"))!.Value);
            }
        }
        var gen7=(Gen7MapBackend)backend;int area=N(op,"Area");
        switch(op.Type)
        {
            case "map.npc-move":
            {
                var cell=op.Config["Cell"]!.AsArray();
                int index=Index(gen7,area,Gen7Events.NpcPack,N(op,"LocalZone"),N(op,"Row"));
                return new Map3dsGen7NpcMoveService(staged).Preview(gen7,area,index,cell[0]!.GetValue<int>(),cell[1]!.GetValue<int>());
            }
            case "map.trainer-facing":
            {
                int index=Index(gen7,area,Gen7Events.TrainerPack,N(op,"LocalZone"),N(op,"Row"));
                return new Map3dsGen7NpcMoveService(staged).PreviewView(gen7,area,index,double.Parse(P(op,"To"),Inv));
            }
            case "map.nurse":
            {
                var (x,y)=Pair(P(op,"Cell"),", ")!.Value;
                return new Map3dsGen7NurseService(staged).Preview(gen7,area,x,y,double.Parse(P(op,"Facing"),Inv));
            }
            case "map.catch-zone":
                // The editor never passes an experimental soil: neither does the profile.
                return new Map3dsGen7CatchZoneService(staged).Preview(gen7,area,Cells(op.Config["CellList"]),(N(op,"SourceArea")*Gen7MapBackend.SourceStride)+N(op,"SourceTable"));
            default: // map.visible-grass
            {
                var (x,y)=Pair(P(op,"Centre"),",")!.Value;
                return new Map3dsGen7VisibleGrassService(staged).Preview(gen7,area,(x,y),N(op,"Template"));
            }
        }
    }
}
