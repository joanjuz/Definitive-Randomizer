using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

// Executors of the main 3DS randomizers (P1.4-C3). Contract in docs/contracts/PROFILE_V2.md, «Ejecutores principales».
// They add no engine: each one opens the stage as a project, calls the preview of the editor's own service with the recorded
// configuration and seed, and writes the proposed bytes on the stage. Nothing is read from the interface and nothing is applied
// through the services, so the history is recorded once, by the runner.

/// <summary>The executors of production, and the types they cover (the registry marks those as executable).</summary>
internal static class Profile3dsExecutors
{
    internal static readonly string[] Types=["moves.randomize","moves.metronome","personal.randomize","personal.modify","personal.ban-traps",
        "evolutions.customize","evolutions.randomize","evolutions.every-level","evolutions.remove-trade","egg-moves.randomize",
        "level-up-moves.randomize","level-up-moves.metronome","trainers.randomize","encounters.randomize"];
    internal static ProfileOperationExecutor[] All()=>[new ProfileMovesExecutor(),new ProfilePersonalExecutor(),new ProfileEvolutionsExecutor(),
        new ProfileEggMovesExecutor(),new ProfileLevelUpExecutor(),new ProfileTrainersExecutor(),new ProfileEncountersExecutor()];
}

/// <summary>
/// The configuration an executor accepts: exactly the fields the editor records, with their kinds and ranges. A missing field is
/// never filled with the interface's value, and an unknown one is refused instead of ignored. Returns the first problem, or null.
/// </summary>
internal sealed class ProfileConfigCheck(JsonObject config,string where="")
{
    private readonly HashSet<string> _seen=new(StringComparer.Ordinal);
    private string? _problem;
    private void Fail(string key,string what)=>_problem??="«"+where+key+"» "+what+".";
    private JsonNode? Get(string key,bool optional)
    {
        _seen.Add(key);
        if(config[key] is {} node)return node;
        if(!optional)Fail(key,"falta en la configuración de la operación");
        return null;
    }
    private static bool Int(JsonNode? node,out int value)
    {
        value=0;
        return node is JsonValue v&&v.GetValueKind()==JsonValueKind.Number&&int.TryParse(v.ToJsonString(),System.Globalization.NumberStyles.AllowLeadingSign,System.Globalization.CultureInfo.InvariantCulture,out value);
    }
    internal ProfileConfigCheck Flag(string key,bool optional=false)
    {
        if(Get(key,optional) is {} n&&(n is not JsonValue v||v.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False)))Fail(key,"debe ser verdadero o falso");
        return this;
    }
    internal ProfileConfigCheck Number(string key,int min,int max,bool optional=false)
    {
        if(Get(key,optional) is {} n&&(!Int(n,out int value)||value<min||value>max))Fail(key,"debe ser un entero entre "+min+" y "+max);
        return this;
    }
    internal ProfileConfigCheck Percent(string key,decimal max=100)
    {
        if(Get(key,false) is {} n&&(n is not JsonValue v||v.GetValueKind()!=JsonValueKind.Number||!decimal.TryParse(v.ToJsonString(),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out decimal d)||d<0||d>max))
            Fail(key,"debe estar entre 0 y "+max);
        return this;
    }
    internal ProfileConfigCheck Literal(string key,string expected)
    {
        if(Get(key,false) is {} n&&!(n is JsonValue v&&v.GetValueKind()==JsonValueKind.String&&v.GetValue<string>()==expected))Fail(key,"debe ser «"+expected+"»");
        return this;
    }
    internal ProfileConfigCheck Text(string key)
    {
        if(Get(key,false) is {} n&&!(n is JsonValue v&&v.GetValueKind()==JsonValueKind.String&&v.GetValue<string>().Length>0))Fail(key,"debe ser un texto");
        return this;
    }
    internal ProfileConfigCheck Flags(string key,int count)
    {
        if(Get(key,false) is {} n&&!(n is JsonArray a&&a.Count==count&&a.All(x=>x is JsonValue v&&v.GetValueKind() is JsonValueKind.True or JsonValueKind.False)))
            Fail(key,"debe tener "+count+" valores verdadero o falso");
        return this;
    }
    internal ProfileConfigCheck Ids(string key)
    {
        if(Get(key,false) is {} n&&!(n is JsonArray a&&a.All(x=>Int(x,out int id)&&id>=0)))Fail(key,"debe ser una lista de identificadores");
        return this;
    }
    /// <summary><c>All</c>, or a non-empty list of distinct records.</summary>
    internal ProfileConfigCheck Scope()
    {
        if(Get("Scope",false) is not {} n)return this;
        if(n is JsonValue v&&v.GetValueKind()==JsonValueKind.String&&v.GetValue<string>()=="All")return this;
        var ids=n is JsonArray a?a.Select(x=>Int(x,out int id)&&id>=0?id:-1).ToArray():[];
        if(ids.Length==0||ids.Any(id=>id<0)||ids.Distinct().Count()!=ids.Length)Fail("Scope","debe ser «All» o una lista de registros sin repetir");
        return this;
    }
    internal ProfileConfigCheck Object(string key,Action<ProfileConfigCheck> fields)
    {
        if(Get(key,false) is not {} n)return this;
        if(n is not JsonObject o){Fail(key,"debe ser un objeto");return this;}
        var inner=new ProfileConfigCheck(o,where+key+".");fields(inner);
        _problem??=inner.Problem();
        return this;
    }
    /// <summary>An object of integer controls, whatever their names (the editor's engine validates them).</summary>
    internal ProfileConfigCheck Integers(string key)
    {
        if(Get(key,false) is {} n&&!(n is JsonObject o&&o.Count>0&&o.All(p=>Int(p.Value,out _))))Fail(key,"debe ser un objeto de valores enteros");
        return this;
    }
    internal ProfileConfigCheck Sha(string key,IReadOnlyCollection<string> embedded,bool optional=false)
    {
        if(Get(key,optional) is {} n&&!(n is JsonValue v&&v.GetValueKind()==JsonValueKind.String&&embedded.Contains(v.GetValue<string>(),StringComparer.Ordinal)))
            Fail(key,"debe nombrar un contenido incorporado de la operación");
        return this;
    }
    internal string? Problem()=>_problem??(config.Select(p=>p.Key).FirstOrDefault(k=>!_seen.Contains(k)) is {} unknown?"Opción no reconocida: «"+where+unknown+"». No se ignora.":null);
}

/// <summary>
/// Common run of a main randomizer. The whole run is isolated: canonical static states and its own generator, restored afterwards,
/// so neither an earlier operation nor a previous run of the process changes what it draws.
/// </summary>
internal abstract class Profile3dsExecutor:ProfileOperationExecutor
{
    /// <summary>The tables of the game the randomization writes.</summary>
    protected abstract IReadOnlyList<string> Writes {get;}
    protected abstract string? Validate(ProfileV2Operation op);
    protected virtual string? Incompatible(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)=>null;
    protected abstract ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged);

    internal sealed override bool IsolatesItself=>true;
    internal sealed override string? ConfigProblem(ProfileV2Operation op)=>Validate(op) is {} problem?"La configuración de "+op.Type+" no se puede ejecutar: "+problem:null;
    private static string TablePath(GameProjectSession session,string table)=>Path.Combine(session.GameConfiguration.RomFS,session.GameConfiguration.GetGARCFileName(table));
    internal sealed override IReadOnlyCollection<string>? MayWrite(ProfileV2Operation op,GameProjectSession session)=>
        Writes.Select(t=>Path.GetRelativePath(session.ProjectRoot,TablePath(session,t))).ToArray();
    internal sealed override string? Compatibility(ProfileV2Document d,IReadOnlyList<ProfileV2Operation> unit,ProfileTarget target,GameProjectSession session)
    {
        if(Writes.FirstOrDefault(t=>!File.Exists(TablePath(session,t))) is {} missing)return "Falta la tabla «"+missing+"» del proyecto.";
        return Incompatible(unit[0],target,session);
    }
    internal sealed override ProfileUnitResult Execute(ProfileUnitContext context)
    {
        // The services read the state the earlier units left: the stage, as a private copy opened as a project.
        context.Stage.Materialize();
        GameProjectSession staged;
        try{staged=GameProjectSession.Open(context.Stage.Root,recoverInterruptedSave:false);}
        catch(Exception e)when(e is not OperationCanceledException)
        {throw new ProfileRunException("engine-preflight","El estado que dejan las operaciones anteriores no se puede abrir como proyecto: "+e.Message+" No se ha escrito nada.",e);}
        return Run(context,staged);
    }
    /// <summary>
    /// Isolates a run on this thread. A recorded <c>legacy-int32</c> seed inherits the canonical states of this scope, not whatever the
    /// process ran before. A run without a seed draws nothing that reaches its output; the scope only keeps the outer generator.
    /// </summary>
    protected static RngScope Isolate(ProfileUnitContext context)=>RngScope.Enter(context.Rng?.Seed32??0);
    protected static RngContext Rng(ProfileUnitContext context)=>context.Rng??throw new ProfileRunException("seed-invalid","La operación aleatoria no tiene semilla.");

    protected static int[] Scope(JsonObject config,IEnumerable<int> all)=>config["Scope"] is JsonArray ids?ids.Select(n=>n!.GetValue<int>()).ToArray():all.ToArray();
    protected static Dictionary<string,int> Integers(JsonNode? node)=>node!.AsObject().ToDictionary(p=>p.Key,p=>p.Value!.GetValue<int>(),StringComparer.Ordinal);

    private static void Put(ProfileUnitContext context,string path,byte[] bytes)
    {
        string relative=Path.GetRelativePath(context.Stage.Root,path);
        if(!context.Stage.Read(relative).AsSpan().SequenceEqual(bytes))context.Stage.Write(relative,bytes);
    }
    /// <summary>Writes the proposal on the stage and reports what it really ran with.</summary>
    protected static ProfileUnitResult Result(ProfileUnitContext context,CapturedOperation? capture,IEnumerable<(string Path,byte[] Bytes)> files,IReadOnlyList<string>? warnings=null)
    {
        if(capture is null||capture.Type!=context.Operation.Type)throw new ProfileRunException("execution-mismatch","El motor describió otra operación: "+capture?.Type+". No se ha escrito nada.");
        foreach(var (path,bytes) in files)Put(context,path,bytes);
        var notes=new List<string>(warnings??[]);
        if(HistoryCanonical.JsonSha256(capture.Config)!=HistoryCanonical.JsonSha256(context.Operation.Config))
            notes.Add("La configuración efectiva difiere de la declarada; el historial registra la efectiva.");
        // Files outside the stage (a CSV written for the run) are contents of the operation, already embedded.
        var reads=capture.Reads.Select(r=>(Relative:Path.GetRelativePath(context.Stage.Root,r.Path),Sha256:Convert.ToHexString(r.Fingerprint)))
            .Where(r=>!Path.IsPathRooted(r.Relative)&&!r.Relative.StartsWith("..",StringComparison.Ordinal)).ToArray();
        return new(){Potential=capture.Potential,Reason=capture.Reason,Reads=reads,Config=capture.Config,Embedded=capture.Embedded,Warnings=notes};
    }
    protected static ProfileUnitResult Result(ProfileUnitContext context,EditorProposal proposal,IReadOnlyList<string>? warnings=null)=>
        Result(context,proposal.Capture,proposal.Files.Select(f=>(f.Path,f.Proposed())),warnings);
}

internal sealed class ProfileMovesExecutor:Profile3dsExecutor
{
    internal override IReadOnlyCollection<string> Types=>["moves.randomize","moves.metronome"];
    protected override IReadOnlyList<string> Writes=>["move"];
    protected override string? Validate(ProfileV2Operation op)
    {
        var c=new ProfileConfigCheck(op.Config).Scope();
        return op.Type=="moves.metronome"?c.Literal("Action",nameof(BatchAction.Metronome)).Problem():
            c.Literal("Action",nameof(BatchAction.MoveRandomize)).Flag("MoveTypes").Flag("MoveCategories").Number("TypeCount",1,ushort.MaxValue).Problem();
    }
    protected override string? Incompatible(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)=>
        op.Type=="moves.randomize"&&op.Config["TypeCount"]!.GetValue<int>()!=session.Types.Count?
            "La operación sorteó entre "+op.Config["TypeCount"]+" tipos y el proyecto tiene "+session.Types.Count+".":null;
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var config=context.Operation.Config;bool metronome=context.Operation.Type=="moves.metronome";
        var moves=new GameMoveService(staged);
        var settings=metronome?new BatchSettings():new BatchSettings{MoveTypes=config["MoveTypes"]!.GetValue<bool>(),MoveCategories=config["MoveCategories"]!.GetValue<bool>()};
        using var isolated=Isolate(context);
        var preview=moves.PreviewMoves(metronome?BatchAction.Metronome:BatchAction.MoveRandomize,settings,Scope(config,moves.Entries.Select(e=>e.Id)),metronome?null:Rng(context));
        var game=staged.GameConfiguration;string path=Path.Combine(game.RomFS,game.GetGARCFileName("move"));
        return Result(context,preview.Capture,[(path,GarcTransaction.Build(File.ReadAllBytes(path),game.GetGARCReference("move"),preview.CopyRecords(),!game.XY))]);
    }
}

internal sealed class ProfilePersonalExecutor:Profile3dsExecutor
{
    private static readonly string[] RandomFlags=["Stats","Shuffle","Types","Abilities","WonderGuard","Items","Catch","Eggs","Tms","Hms","TypeTutors","SpecialTutors","BanTraps"];
    private static readonly string[] ModifyFlags=["PersonalTemplate","RemoveEvs","SlowGrowth","ScaleExperience","ClearCompatibility","FullTms","FullHms","FullTypeTutors",
        "FullSpecialTutors","QuickHatch","SetCatch","SetCall","BanTraps"];
    internal override IReadOnlyCollection<string> Types=>["personal.randomize","personal.modify","personal.ban-traps"];
    protected override IReadOnlyList<string> Writes=>["personal"];
    private static BatchAction Action(string type)=>type switch{"personal.randomize"=>BatchAction.PersonalRandomize,"personal.modify"=>BatchAction.PersonalModify,_=>BatchAction.BanTrappingAbilities};
    protected override string? Validate(ProfileV2Operation op)
    {
        var c=new ProfileConfigCheck(op.Config).Scope().Literal("Action",Action(op.Type).ToString());
        if(op.Type=="personal.ban-traps")return c.Problem();
        if(op.Type=="personal.randomize")
        {
            foreach(string flag in RandomFlags)c.Flag(flag);
            return c.Flags("StatSlots",6).Percent("Deviation").Percent("SingleTypeChance").Percent("SameEggChance").Problem();
        }
        foreach(string flag in ModifyFlags)c.Flag(flag);
        c.Percent("ExperiencePercent",10000).Number("CatchValue",0,255).Number("CallValue",0,255);
        // The stats CSV travels with the operation: never the one installed with the application.
        if(op.Config["PersonalTemplate"] is JsonValue v&&v.GetValueKind()==JsonValueKind.True||op.Config["Template"] is not null)
            c.Object("Template",t=>t.Text("FileName").Sha("Sha256",op.Embedded));
        return c.Problem();
    }
    protected override string? Incompatible(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        bool On(string key)=>op.Config[key] is JsonValue v&&v.GetValueKind()==JsonValueKind.True;
        if(!session.SupportsHms&&(On("Hms")||On("FullHms"))||!session.SupportsSpecialTutors&&(On("SpecialTutors")||On("FullSpecialTutors"))||session.Generation!=7&&On("SetCall"))
            return "La configuración usa opciones que "+target.Family+" no tiene (MO, tutores especiales o llamadas SOS).";
        return null;
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var config=context.Operation.Config;var action=Action(context.Operation.Type);
        var options=(JsonObject)config.DeepClone();
        foreach(string key in new[]{"Action","Scope","Template"})options.Remove(key);
        var settings=options.Deserialize<BatchSettings>()??throw new ProfileRunException("config-invalid","Ajustes vacíos.");
        if(config["Template"] is JsonObject template)
        {
            string name=Path.GetFileName(template["FileName"]!.GetValue<string>());
            if(name.Length==0||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)throw new ProfileRunException("config-invalid","Nombre de CSV no válido.");
            string path=Path.Combine(context.Stage.NewWorkspace(),name);File.WriteAllBytes(path,context.Content(template["Sha256"]!.GetValue<string>()));
            settings=settings with {TemplatePath=path};
        }
        var ids=Scope(config,staged.Entries.Select(e=>e.Index));
        using var isolated=Isolate(context);
        var preview=staged.PreviewPersonal(action,settings,ids,action==BatchAction.PersonalRandomize?Rng(context):null);
        var game=staged.GameConfiguration;string table=Path.Combine(game.RomFS,game.GetGARCFileName("personal"));
        return Result(context,preview.Capture,[(table,GarcTransaction.Build(File.ReadAllBytes(table),game.GetGARCReference("personal"),preview.CopyRecords(),false))]);
    }
}

internal sealed class ProfileEvolutionsExecutor:Profile3dsExecutor
{
    internal override IReadOnlyCollection<string> Types=>["evolutions.customize","evolutions.randomize","evolutions.every-level","evolutions.remove-trade"];
    protected override IReadOnlyList<string> Writes=>["evolution"];
    private static int Operation(string type)=>type switch{"evolutions.customize"=>0,"evolutions.randomize"=>1,"evolutions.every-level"=>2,_=>3};
    protected override string? Validate(ProfileV2Operation op)=>new ProfileConfigCheck(op.Config).Scope().Object("Options",o=>
    {
        int operation=Operation(op.Type);o.Number("Operation",operation,operation);
        if(operation==0)o.Number("Species",0,1).Number("BST",0,100).Number("Trade",0,1).Number("TradeLevel",1,100);
        else if(operation!=3)foreach(string filter in new[]{"OriginalBST","Experience","Type","Legends","Events"})o.Number(filter,0,1);
    }).Problem();
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var editor=new GameEvolutionService(staged);var config=context.Operation.Config;
        // The editor asks for every field of both engines; the ones the recorded engine never reads keep its neutral defaults.
        var options=EditorValues.Flatten(editor.RandomOptions);
        foreach(var (key,value) in Integers(config["Options"]))options[key]=value;
        var ids=Scope(config,editor.Entries.Select(e=>e.Id));
        using var isolated=Isolate(context);
        return Result(context,editor.Preview(options,ids,context.Operation.Type=="evolutions.remove-trade"?null:Rng(context)));
    }
}

internal sealed class ProfileEggMovesExecutor:Profile3dsExecutor
{
    internal override IReadOnlyCollection<string> Types=>["egg-moves.randomize"];
    protected override IReadOnlyList<string> Writes=>["eggmove"];
    protected override string? Validate(ProfileV2Operation op)=>new ProfileConfigCheck(op.Config).Scope().Ids("BannedMoves")
        .Object("Options",o=>o.Number("Expand",0,1).Number("Count",1,24).Number("STAB",0,1).Number("STABPercent",0,100).Number("Hms",0,1,optional:true)).Problem();
    protected override string? Incompatible(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)=>
        (session.Generation==6)!=(op.Config["Options"]!["Hms"] is not null)?"La opción de MO como movimientos huevo solo existe, y es obligatoria, en Gen6.":null;
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var editor=new GameEggMoveService(staged);var config=context.Operation.Config;
        var banned=config["BannedMoves"]!.AsArray().Select(n=>n!.GetValue<int>()).ToArray();
        var ids=Scope(config,editor.Entries.Select(e=>e.Id));
        using var isolated=Isolate(context);
        return Result(context,editor.Preview(Integers(config["Options"]),ids,Rng(context),banned));
    }
}

internal sealed class ProfileLevelUpExecutor:Profile3dsExecutor
{
    internal override IReadOnlyCollection<string> Types=>["level-up-moves.randomize","level-up-moves.metronome"];
    protected override IReadOnlyList<string> Writes=>["levelup"];
    protected override string? Validate(ProfileV2Operation op)
    {
        var c=new ProfileConfigCheck(op.Config).Literal("Scope","All");
        if(op.Type=="level-up-moves.metronome")return c.Problem();
        return c.Ids("Exclusions").Object("Settings",s=>
        {
            foreach(string flag in new[]{"AllowHms","BiasByType","Expand","StartWithFour","Spread","ExcludeFixedDamage"})s.Flag(flag);
            // Records older than the power order lack it: the fully random order they always had.
            s.Number("StabPercent",0,100).Number("ExpandTo",1,100).Number("SpreadTo",1,100).Flag("ScalePowerByLevel",optional:true);
        }).Problem();
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var service=new GameLevelUpService(staged);var config=context.Operation.Config;
        using var isolated=Isolate(context);
        LevelUpBatchPreview preview;
        if(context.Operation.Type=="level-up-moves.metronome")
            // Metronome reads no option: any valid set only satisfies the shared entry point.
            preview=service.PrepareRandomization(new(false,false,0,false,1,false,false,1,false),metronome:true);
        else
        {
            var s=config["Settings"]!.AsObject();
            bool B(string key)=>s[key]?.GetValue<bool>()??false;
            var settings=new LevelUpRandomSettings(B("AllowHms"),B("BiasByType"),s["StabPercent"]!.GetValue<int>(),B("Expand"),s["ExpandTo"]!.GetValue<int>(),
                B("StartWithFour"),B("Spread"),s["SpreadTo"]!.GetValue<int>(),B("ExcludeFixedDamage"),B("ScalePowerByLevel"))
                {Exclusions=config["Exclusions"]!.AsArray().Select(n=>n!.GetValue<int>()).ToArray()};
            preview=service.PrepareSeededRandomization(settings,Rng(context));
        }
        var game=staged.GameConfiguration;
        return Result(context,preview.Capture,[(Path.Combine(game.RomFS,game.GetGARCFileName("levelup")),preview.Output)]);
    }
}

internal sealed class ProfileTrainersExecutor:Profile3dsExecutor
{
    /// <summary>What the history does not carry: the engine reads these tables from the installation.</summary>
    internal const string InstalledTables="Los objetos equipados inteligentes y los movesets mejorados leen las tablas instaladas con la aplicación; el historial no registra su huella.";
    internal override IReadOnlyCollection<string> Types=>["trainers.randomize"];
    protected override IReadOnlyList<string> Writes=>["trdata","trpoke"];
    protected override string? Validate(ProfileV2Operation op)=>new ProfileConfigCheck(op.Config).Scope().Integers("Controls").Sha("TemplateSha256",op.Embedded).Problem();
    protected override string? Incompatible(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)=>
        OperatingSystem.IsWindows()?null:"El motor de entrenadores requiere Windows.";
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var editor=new GameTrainerService(staged);var config=context.Operation.Config;
        // The recorded template holds rules, caps, scaling, move power, items and exclusions; the recorded controls go on top.
        editor.RestoreOptions(System.Text.Encoding.UTF8.GetString(context.Content(config["TemplateSha256"]!.GetValue<string>())));
        var rng=Rng(context);
        // The engine runs on its own thread: the isolation is opened there, never held here.
        RngScope Open()
        {
            var outer=RngScope.Enter(rng.Seed32);
            // Disposing the outer scope also ends this one, which a legacy seed needs to start its shared flow.
            rng.Scope();
            return outer;
        }
        return Result(context,editor.Preview(Integers(config["Controls"]),Scope(config,editor.Entries.Select(e=>e.Id)),rng,Open),[InstalledTables]);
    }
}

internal sealed class ProfileEncountersExecutor:Profile3dsExecutor
{
    internal override IReadOnlyCollection<string> Types=>["encounters.randomize"];
    protected override IReadOnlyList<string> Writes=>["encdata"];
    protected override string? Validate(ProfileV2Operation op)=>new ProfileConfigCheck(op.Config).Scope().Integers("Options").Sha("TemplateSha256",op.Embedded,optional:true).Problem();
    protected override string? Incompatible(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)=>
        (session.Generation==7)!=(op.Config["TemplateSha256"] is not null)?"El template Wild existe, y es obligatorio, en Sol/Luna y Ultra Sol/Ultra Luna; XY y ORAS no lo tienen.":null;
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var editor=new GameEncounterService(staged);var config=context.Operation.Config;var options=Integers(config["Options"]);
        if(config["TemplateSha256"] is {} template)editor.RestoreOptions(System.Text.Encoding.UTF8.GetString(context.Content(template.GetValue<string>())));
        editor.RestoreRangeOptions(options);
        var ids=Scope(config,editor.Entries.Select(e=>e.Id));
        using var isolated=Isolate(context);
        return Result(context,editor.PreviewSeeded(options,ids,Rng(context)));
    }
}
