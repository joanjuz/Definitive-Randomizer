using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

// Executors of the independent native mechanics of Profile V2 (P1.4-D4-A). Contract in docs/contracts/PROFILE_V2.md, «Mecánicas nativas».
// They add no patch engine: the installer's own preview runs on the stage with what the history recorded. A service whose capture exists
// only in its save (the mechanics described by HistoryRegistryCapture) saves on the stage under ProjectHistory.Divert: its files go to the
// stage and nothing reaches the project, its journal or its restore points; the run is recorded once, by the runner. What ran must be what
// was asked (ProfileEquivalence), and every byte it changed must be declared as a condition by the profile.

internal static class Profile3dsNative
{
    internal static readonly string[] Types=["patch.cro-integrity","trades.accept-any","patch.o-power","patch.shiny-rate","patch.gen7-adjustments"];
    internal static ProfileOperationExecutor[] All()=>[new ProfileCroIntegrityExecutor(),new ProfileAcceptAnyExecutor(),new ProfileOPowerExecutor(),
        new ProfileShinyRateExecutor(),new ProfileGen7AdjustmentsExecutor()];
}

/// <summary>
/// A mechanic recorded by <see cref="HistoryRegistryCapture"/>: <c>Instruction</c>, <c>State</c>, <c>Requires</c> (game and capability),
/// <c>Parameters</c> and, where the journal only summarizes them, <c>Settings</c>. Each executor accepts exactly the instructions it
/// integrates, with the fields their editor records; a known type never makes any instruction acceptable.
/// </summary>
internal abstract class ProfileNativeExecutor:ProfileSecondaryExecutor
{
    /// <summary>The instructions this executor integrates, and the check of the rest of their configuration.</summary>
    protected abstract IReadOnlyDictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>> Instructions {get;}
    protected static string Instruction(ProfileV2Operation op)=>op.Config["Instruction"] is JsonValue v&&v.TryGetValue(out string? i)?i:"";
    protected static JsonObject Parameters(ProfileV2Operation op)=>op.Config["Parameters"]!.AsObject();
    protected static JsonObject Settings(ProfileV2Operation op)=>op.Config["Settings"]!.AsObject();

    protected sealed override string? Validate(ProfileV2Operation op)
    {
        if(op.Rng.Mode!=ProfileOperationRegistry.RngNone)return "una mecánica nativa no sortea: no admite semilla.";
        string instruction=Instruction(op);
        if(!Instructions.TryGetValue(instruction,out var rest))
            return "instrucción no integrada: «"+op.Config["Instruction"]?.ToJsonString()+"». No se acepta por pertenecer a un tipo conocido.";
        var c=new ProfileConfigCheck(op.Config).Literal("Instruction",instruction).Object("Requires",r=>r
            .Value("Game",n=>n is JsonValue v&&v.TryGetValue(out string? g)&&ProfileOperationRegistry.Families3ds.Contains(g),"debe ser XY, ORAS, SM o USUM")
            .Literal("Capability",op.Type));
        rest(c,op);
        return c.Problem();
    }
    /// <summary>What depends on the project, beyond the recorded game. Asked when planning and again on the stage.</summary>
    protected virtual string? Native(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)=>null;
    protected sealed override string? Incompatible(ProfileV2Document d,ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        string game=Str(op.Config["Requires"]!["Game"]);
        if(!game.Equals(target.Family,StringComparison.OrdinalIgnoreCase))return "La mecánica se registró en "+game+" y el proyecto es "+target.Family+".";
        return Native(op,target,session);
    }

    // ---- configuration pieces --------------------------------------------------------------------------------------------

    /// <summary>A parameter recorded as text, with exactly this value.</summary>
    protected static Action<ProfileConfigCheck> Texts(params (string Key,string Value)[] values)=>p=>{foreach(var (key,value) in values)p.Literal(key,value);};
    protected static bool IsText(JsonNode n,Func<string,bool> valid)=>n is JsonValue v&&v.GetValueKind()==JsonValueKind.String&&valid(v.GetValue<string>());

    // ---- run ------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Runs <paramref name="save"/> (the installer's own save) with its commit diverted to the stage, and checks it as the editor records it:
    /// one save, the same type and configuration, and every changed byte declared by the profile. <paramref name="save"/> returns false when
    /// the service said there is nothing to change; then <paramref name="unchanged"/> confirms the state already asked and gives the effective
    /// configuration, or nothing is accepted. <paramref name="read"/> gathers, while <paramref name="save"/> runs, what the service read with the
    /// fingerprint it read it with (its proposal's originals): they are the run's read dependencies, with changes or without (R01).
    /// </summary>
    protected ProfileUnitResult Diverted(ProfileUnitContext context,GameProjectSession staged,Func<bool> save,Func<JsonObject?> unchanged,string already,
        List<(string Path,byte[] Fingerprint)> read)
    {
        var op=context.Operation;var commits=new List<ProjectHistory.StagedCommit>();
        void Sink(ProjectHistory.StagedCommit commit)
        {
            foreach(var file in commit.Files.Where(f=>f.Changed))
            {
                string relative=Path.GetRelativePath(context.Stage.Root,file.Path);
                if(!context.Stage.Read(relative).AsSpan().SequenceEqual(file.Original()))
                    throw new ProfileRunException("source-changed","El instalador guardó sobre un estado que no es el del staging. No se ha escrito nada.");
                context.Stage.Write(relative,file.Proposed());
            }
            commits.Add(commit);
        }
        bool saved;
        using(var isolated=Isolate(context))
        using(ProjectHistory.Divert(staged.ProjectRoot,Sink))
        {
            try{saved=save();}
            catch(Exception e)when(e is ArgumentException or InvalidDataException or InvalidOperationException or NotSupportedException or IOException)
            {throw new ProfileRunException("executor-incompatible","«"+op.Title+"» no se puede aplicar sobre el estado que dejan las operaciones anteriores: "+e.Message+" No se ha escrito nada.",e);}
        }
        var made=commits.Where(c=>c.Files.Any(f=>f.Changed)).ToArray();
        if(made.Length>1)throw new ProfileRunException("execution-mismatch","El instalador registró "+made.Length+" guardados para una operación. No se ha escrito nada.");
        if(made.Length==0)
        {
            if(saved)throw new ProfileRunException("execution-mismatch","«"+op.Title+"» propuso cambios y el instalador no los guardó. No se ha escrito nada.");
            var effective=unchanged()??throw new ProfileRunException("execution-mismatch","«"+op.Title+"» no escribió nada y el proyecto no está en el estado que declara. No se ha escrito nada.");
            return Unchanged(context,effective,already,Evidence(context,read,[]));
        }
        var commit=made[0];
        var parameters=new Dictionary<string,string>(commit.Parameters);
        if(commit.Manual is {} manual)parameters["ManualOperation"]=manual.ToJsonString();
        // P1.4-D4-D: the general refusal stays for every variant. Only an executor that accredits a repair the operation itself recorded (and only
        // that operation's) lets it through; the recorded details are then compared like the rest of the configuration.
        if(parameters.ContainsKey("IntegrityRepair")&&!RecordedRepair(op,parameters))
            throw new ProfileRunException("executor-incompatible","«"+op.Title+"» incluiría una reparación asistida de integridad CRO/CRR que la operación no registró como autorizada: no se reproduce desde un perfil. No se ha escrito nada.");
        var capture=HistoryRegistryCapture.Capture(staged.ProjectRoot,staged.GameName,commit.Module,commit.Action,parameters,commit.Changes,commit.Files);
        if(capture is null||capture.Type!=op.Type)throw new ProfileRunException("execution-mismatch","El instalador describió otra operación: "+capture?.Type+". No se ha escrito nada.");
        if(ProfileEquivalence.Difference(op.Type,op.Config,ProfilePortable.Comparable(op,capture.Config),new Dictionary<string,byte[]>(),new Dictionary<string,byte[]>(),op.Cro?.Mode) is {} difference)
            throw new ProfileRunException("config-mismatch","«"+op.Title+"» no puede ejecutarse como está declarada: el instalador registraría otra "+difference+". No se ha escrito nada.");
        // The bytes a mechanic changes are its conditions (HistoryRecords.Before): a profile that does not declare one cannot credit the run.
        if(!OfficialCatalog.InstallerChecks(op)&&capture.Preconditions.FirstOrDefault(p=>!op.Preconditions.Any(x=>ProfileRunner.SamePrecondition(x,p))) is {} absent)
            throw new ProfileRunException("precondition-missing","«"+op.Title+"» cambia bytes que el perfil no declara como precondición ("+absent.Kind+" "+absent.Ref+"). No se ha escrito nada.");
        // What the save read without changing it (the rest of a CRO inventory, a story text it left as it was) is evidence of the run. The
        // fingerprints are the save's originals; what it wrote is already checked through its original and recorded as written.
        var changed=commit.Files.Where(f=>f.Changed).Select(f=>f.Path).ToArray();
        var reads=Evidence(context,commit.Files.Where(f=>!f.Changed).Select(f=>(f.Path,f.Fingerprint)).Concat(read),changed);
        return new ProfileUnitResult{Config=capture.Config,Potential=capture.Potential,Reason=capture.Reason,Coverage=capture.Coverage,Preconditions=capture.Preconditions,Reads=reads};
    }

    /// <summary>
    /// Whether the run's assisted CRO/CRR repair is the one the operation recorded as authorized. False for every executor but the one that
    /// integrates such a variant (P1.4-D4-D): the presence of a stale integrity never authorizes anything.
    /// </summary>
    protected virtual bool RecordedRepair(ProfileV2Operation op,IReadOnlyDictionary<string,string> parameters)=>false;

    /// <summary>
    /// Nothing to write: the service found the state already asked. The run records what the engine was asked with, checked against the
    /// operation; it needs no condition because it changes no byte.
    /// </summary>
    internal static ProfileUnitResult Unchanged(ProfileUnitContext context,JsonObject effective,string already,IReadOnlyList<(string Relative,string Sha256)> reads)
    {
        var op=context.Operation;
        if(ProfileEquivalence.Difference(op.Type,op.Config,ProfilePortable.Comparable(op,effective),new Dictionary<string,byte[]>(),new Dictionary<string,byte[]>(),op.Cro?.Mode) is {} difference)
            throw new ProfileRunException("config-mismatch","«"+op.Title+"» no puede ejecutarse como está declarada: el estado del proyecto corresponde a otra "+difference+". No se ha escrito nada.");
        // Nothing written, yet the confirmation read the state the earlier operations left: those reads are its dependencies (R01), never conditions.
        return new ProfileUnitResult{Config=effective,Warnings=[already],Reads=reads};
    }
    /// <summary>
    /// The read dependencies of a run (R01): what the service read, with the fingerprint it read it with, checked on the stage with
    /// <c>ProfileMapExecutor.VerifiedReads</c> (<c>source-changed</c> otherwise), leaving out what it writes. They are recorded as
    /// dependencies in Historial V3 and never become conditions. Reusable by any executor that confirms a state without writing.
    /// </summary>
    internal static IReadOnlyList<(string Relative,string Sha256)> Evidence(ProfileUnitContext context,IEnumerable<(string Path,byte[] Fingerprint)> read,IEnumerable<string> writes)
    {
        // What the run wrote is checked through its original before the write and recorded as written: it is left out before checking the stage.
        var written=writes.Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // The title's headers are read-only context of the stage (ProfileStage.ContextFiles), not project files: the bytes read must be the
        // ones pinned with the snapshot.
        bool Header(string path)=>context.Stage.ContextSha256(Path.GetFileName(path)) is not null&&
            string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)),Path.GetFullPath(context.Stage.Root).TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase);
        var headers=read.Where(r=>Header(r.Path)).Select(r=>
        {
            string hex=Convert.ToHexString(r.Fingerprint);
            if(!string.Equals(context.Stage.ContextSha256(Path.GetFileName(r.Path)),hex,StringComparison.OrdinalIgnoreCase)||
               !System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(r.Path)).AsSpan().SequenceEqual(r.Fingerprint))
                throw new ProfileRunException("source-changed","La cabecera "+Path.GetFileName(r.Path)+" cambió durante la aplicación. No se ha escrito nada.");
            return (Relative:Path.GetFileName(r.Path),Sha256:hex);
        }).ToArray();
        return [..ProfileMapExecutor.VerifiedReads(context.Stage.Root,context.Stage.Read,read.Where(r=>!Header(r.Path)&&!written.Contains(Path.GetFullPath(r.Path))),written)
            .Select(r=>(Relative:context.Stage.NameOf(Path.GetRelativePath(context.Stage.Root,r.Path)),Sha256:Convert.ToHexString(r.Fingerprint))),..headers];
    }
    /// <summary>A file a service reads without returning its fingerprint (obedience, the hint), as it reads it: its current bytes on the stage.</summary>
    internal static (string Path,byte[] Fingerprint) ReadNow(string path)=>(path,System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
    /// <summary>The recorded configuration, rebuilt from the state the service read (never a value the profile alone says).</summary>
    protected static JsonObject Envelope(ProfileV2Operation op,GameProjectSession session,string state,JsonObject parameters,JsonObject? settings=null)
    {
        var config=new JsonObject{["Instruction"]=Instruction(op),["State"]=state,
            ["Requires"]=new JsonObject{["Game"]=session.GameName,["Capability"]=op.Type},["Parameters"]=parameters};
        if(settings is not null)config["Settings"]=settings;
        return config;
    }
}

/// <summary>
/// <c>patch.cro-integrity</c>: «Herramientas ROM · Integridad CRO/CRR» as an operation of its own. It rebuilds the inline hashes of every CRO
/// of RomFS and, when the recorded option says so, the static.crr table, with <see cref="GameCroIntegrityService"/>. It never changes the CRO
/// mode of later operations, and no other operation gains a repair from it.
/// </summary>
internal sealed class ProfileCroIntegrityExecutor:ProfileNativeExecutor
{
    internal const string Cro="Reconstruir hashes CRO",CroAndCrr="Reconstruir hashes CRO y CRR";
    internal override IReadOnlyCollection<string> Types=>["patch.cro-integrity"];
    protected override IReadOnlyDictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>> Instructions=>new Dictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>>
    {
        [Cro]=(c,o)=>Shape(c,false),[CroAndCrr]=(c,o)=>Shape(c,true),
    };
    /// <summary>The instruction names the option; the parameters and the settings must say the same.</summary>
    private static void Shape(ProfileConfigCheck c,bool crr)=>c.Literal("State","applied")
        .Object("Parameters",p=>p.Literal("UpdateCRR",crr.ToString()).Value("CROCount",n=>IsText(n,t=>int.TryParse(t,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out int count)&&
            count is >=1 and <=4096&&count.ToString(System.Globalization.CultureInfo.InvariantCulture)==t),"debe ser el número de CRO, como texto"))
        .Object("Settings",s=>s.Value("UpdateCRR",n=>n is JsonValue v&&v.GetValueKind()==(crr?JsonValueKind.True:JsonValueKind.False),"debe ser "+(crr?"verdadero":"falso")));
    private static bool UpdateCrr(ProfileV2Operation op)=>Instruction(op)==CroAndCrr;
    private static string[] Inventory(GameProjectSession session)=>Directory.GetFiles(session.GameConfiguration.RomFS)
        .Where(p=>Path.GetExtension(p).Equals(".cro",StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase).ToArray();
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>
        UpdateCrr(op)?[..Inventory(session),Crr(session)]:Inventory(session);
    protected override string? Native(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        int count=Inventory(session).Length,declared=int.Parse(Str(Parameters(op)["CROCount"]),System.Globalization.CultureInfo.InvariantCulture);
        if(count!=declared)return "La reparación se registró sobre "+declared+" CRO y el proyecto tiene "+count+": el inventario no es el mismo.";
        if(UpdateCrr(op)&&!File.Exists(Crr(session)))return "La reparación registrada reconstruye static.crr y el proyecto no lo tiene.";
        return null;
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;bool crr=UpdateCrr(op);
        var service=new GameCroIntegrityService(staged);
        int count=Inventory(staged).Length;var read=new List<(string Path,byte[] Fingerprint)>();
        return Diverted(context,staged,()=>
        {
            var preview=service.Preview(crr);
            // The whole inventory, and static.crr when the option rebuilds it: the files the repair hashed, with the fingerprints it read.
            read.AddRange(preview.Dependencies);
            if(preview.Changes.Count==0)return false;
            service.Apply(preview);return true;
        },()=>Envelope(op,staged,"applied",new JsonObject{["UpdateCRR"]=crr.ToString(),["CROCount"]=count.ToString(System.Globalization.CultureInfo.InvariantCulture)},new JsonObject{["UpdateCRR"]=crr}),
        "La integridad CRO"+(crr?"/CRR":"")+" ya era correcta: no se escribe nada.",read);
    }
}

/// <summary>
/// <c>trades.accept-any</c>. XY and ORAS: <see cref="GameTrade6Service"/> with «randomizar ofertas» off; it clears the requests (and patches the
/// ORAS PC selector) and keeps every offer. Ultra Sun and Ultra Moon (P1.4-D4-D): <see cref="GameStaticEncounterService.PreviewTradeAcceptAny"/>,
/// the hook of code.bin and the cleared requests of the static encounters, with the service's own signature checks. Each family keeps the
/// configuration its editor records (<c>Options.Offers</c> only in XY and ORAS); none draws.
/// </summary>
internal sealed class ProfileAcceptAnyExecutor:ProfileSecondaryExecutor
{
    internal const string Usum="Aceptar cualquier Pokémon solo existe en XY, ORAS, Ultra Sol y Ultra Luna.";
    internal const string Already="El proyecto ya acepta cualquier Pokémon: no se escribe nada.";
    internal override IReadOnlyCollection<string> Types=>["trades.accept-any"];
    /// <summary>The Gen6 editor records its options; the USUM one records only the scope.</summary>
    private static bool Gen6Shape(ProfileV2Operation op)=>Has(op.Config,"Options");
    /// <summary>The family the operation requires (<c>game:…</c>, which ProfileV2 checks against the target); without one, the shape decides.</summary>
    private static bool? Gen6Family(ProfileV2Operation op)=>
        op.Requires.Contains("game:usum")?false:op.Requires.Any(r=>r is "game:xy" or "game:oras")?true:null;
    protected override string? Validate(ProfileV2Operation op)=>op.Rng.Mode!=ProfileOperationRegistry.RngNone?"aceptar cualquier Pokémon no sortea: no admite semilla.":
        (Gen6Family(op)??Gen6Shape(op))?new ProfileConfigCheck(op.Config).Literal("Scope","All").Object("Options",o=>o.Number("Offers",0,0)).Problem():
            new ProfileConfigCheck(op.Config).Literal("Scope","All").Problem();
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>
        session.GameConfiguration.USUM?[..CodeFiles(session),TablePath(session,"encounterstatic")]:CodeFiles(session);
    protected override string? Incompatible(ProfileV2Document d,ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        if(session.Generation==6)
        {
            if(!Gen6Shape(op))return "La configuración es la de Ultra Sol y Ultra Luna (sin «Options») y el proyecto es "+target.Family+".";
            _=new GameTrade6Service(session);return null;
        }
        if(!session.GameConfiguration.USUM)return Usum;
        if(Gen6Shape(op))return "La configuración es la de XY u ORAS («Options») y el proyecto es "+target.Family+".";
        // The service's own checks of the hook and the code cave (original or installed); anything else is refused before running.
        _=new GameStaticEncounterService(session).PreviewTradeAcceptAny();return null;
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        if(staged.GameConfiguration.USUM)return RunUsum(context,staged);
        var editor=new GameTrade6Service(staged);var options=Integers(context.Operation.Config["Options"]);
        EditorProposal proposal;
        using(var isolated=Isolate(context))proposal=editor.Preview(options,[1],Unused);
        if(proposal.Files.All(f=>!f.Changed))
        {
            // The editor records nothing then; the run keeps the options it was asked with, which are its whole configuration.
            var effective=new JsonObject{["Options"]=HistoryCapture.Options(options),["Scope"]="All"};
            return ProfileNativeExecutor.Unchanged(context,effective,Already,
                ProfileNativeExecutor.Evidence(context,proposal.Files.Select(f=>(f.Path,f.Fingerprint)).Concat(proposal.Dependencies),[]));
        }
        return Result(context,proposal);
    }
    private static ProfileUnitResult RunUsum(ProfileUnitContext context,GameProjectSession staged)
    {
        EditorProposal proposal;
        using(var isolated=Isolate(context))
        {
            try{proposal=new GameStaticEncounterService(staged).PreviewTradeAcceptAny();}
            catch(Exception e)when(e is InvalidDataException or NotSupportedException or IOException)
            {throw new ProfileRunException("executor-incompatible","«"+context.Operation.Title+"» no se puede aplicar sobre el estado que dejan las operaciones anteriores: "+e.Message+" No se ha escrito nada.",e);}
        }
        if(proposal.Files.All(f=>!f.Changed))
            return ProfileNativeExecutor.Unchanged(context,new JsonObject{["Scope"]="All"},Already,
                ProfileNativeExecutor.Evidence(context,proposal.Files.Select(f=>(f.Path,f.Fingerprint)).Concat(proposal.Dependencies),[]));
        // The hook and the static records it read without changing them are evidence of the run (R01 of D4-A).
        var result=Result(context,proposal);
        var unchanged=ProfileNativeExecutor.Evidence(context,proposal.Files.Where(f=>!f.Changed).Select(f=>(f.Path,f.Fingerprint)),proposal.Files.Where(f=>f.Changed).Select(f=>f.Path));
        return result with {Reads=[..result.Reads,..unchanged.Where(u=>!result.Reads.Contains(u))]};
    }
}

/// <summary>
/// <c>patch.o-power</c>: the edit of one O-Power record (<see cref="GameOPowerService"/>) with only the fields it changed
/// (<c>Settings.Record</c>, <c>Settings.Values</c>). The fields it does not name keep what the earlier operations left; the table is never replaced.
/// </summary>
internal sealed class ProfileOPowerExecutor:ProfileNativeExecutor
{
    /// <summary>The editable fields of a record and their ranges (the read-only text references are not editable).</summary>
    private static readonly Dictionary<string,int> Fields=new(StringComparer.Ordinal)
    {["PlayerCost"]=255,["OtherCost"]=255,["Stage"]=255,["LevelUp"]=255,["Efficacy"]=65535,["Duration"]=255,["Usability"]=255};
    internal override IReadOnlyCollection<string> Types=>["patch.o-power"];
    protected override IReadOnlyDictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>> Instructions=>new Dictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>>
    {
        ["opower.edit"]=(c,o)=>c.Literal("State","applied").Object("Parameters",p=>{}).Object("Settings",s=>s.Number("Record",1,64).Value("Values",n=>n is JsonObject o&&o.Count>0&&
            o.All(p=>Fields.TryGetValue(p.Key,out int max)&&p.Value is JsonValue v&&v.GetValueKind()==JsonValueKind.Number&&v.TryGetValue(out int x)&&x>=0&&x<=max),
            "debe nombrar campos editables de O-Power con valores dentro de su rango")),
    };
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>CodeFiles(session);
    protected override string? Native(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        _=new GameOPowerService(session);return null;
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;var settings=Settings(op);int id=Int(settings["Record"]);
        var service=new GameOPowerService(staged);
        List<(string Path,byte[] Fingerprint)> read=[service.Code];
        var values=EditorValues.Flatten(service.Read(id));
        var asked=settings["Values"]!.AsObject().ToDictionary(p=>p.Key,p=>Int(p.Value),StringComparer.Ordinal);
        return Diverted(context,staged,()=>
        {
            if(asked.All(p=>values[p.Key]==p.Value))return false;
            foreach(var (field,value) in asked)values[field]=value;
            service.Save(id,values);return true;
        },()=>Envelope(op,staged,"applied",new JsonObject(),new JsonObject{["Record"]=id,["Values"]=new JsonObject(asked.Keys.Select(k=>KeyValuePair.Create(k,(JsonNode?)JsonValue.Create(values[k]))))}),"El registro de O-Power ya tiene esos valores: no se escribe nada.",read);
    }
}

/// <summary>
/// <c>patch.shiny-rate</c>: «Editar Shiny Rate» (the requested rerolls, optionally «Everything Shiny») and «Restaurar Shiny Rate», with
/// <see cref="GameShinyRateService"/>. The restoration writes the original instruction the service carries, never a backup.
/// </summary>
internal sealed class ProfileShinyRateExecutor:ProfileNativeExecutor
{
    internal const string Apply="shiny-rate.apply",Restore="shiny-rate.restore";
    internal override IReadOnlyCollection<string> Types=>["patch.shiny-rate"];
    protected override IReadOnlyDictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>> Instructions=>new Dictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>>
    {
        [Apply]=(c,o)=>c.Literal("State","applied").Object("Parameters",p=>{}).Object("Settings",s=>s.Number("Rerolls",1,9000).Flag("Everything")
            .Value("Restore",n=>n.GetValueKind()==JsonValueKind.False,"debe ser falso al aplicar")),
        // A restoration rewrites the original instruction and clears «Everything Shiny»: the settings say what the service read back.
        [Restore]=(c,o)=>c.Literal("State","removed").Object("Parameters",p=>{}).Object("Settings",s=>s.Number("Rerolls",1,9000)
            .Value("Everything",n=>n.GetValueKind()==JsonValueKind.False,"debe ser falso al restaurar").Value("Restore",n=>n.GetValueKind()==JsonValueKind.True,"debe ser verdadero al restaurar")),
    };
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>CodeFiles(session);
    protected override string? Native(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        var service=new GameShinyRateService(session);
        if(Bool(Settings(op)["Everything"])&&service.Read().AlwaysShinyOffset is null)return "El proyecto no tiene la firma de «Everything Shiny» que la operación activa.";
        return null;
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;var settings=Settings(op);
        int rerolls=Int(settings["Rerolls"]);bool everything=Bool(settings["Everything"]),restore=Instruction(op)==Restore;
        var service=new GameShinyRateService(staged);var read=new List<(string Path,byte[] Fingerprint)>();
        return Diverted(context,staged,()=>
        {
            var preview=service.Preview(rerolls,everything,restore);
            read.Add((preview.File.Path,preview.File.Fingerprint));
            if(preview.Changes.Count==0)return false;
            // R02: the profile records the mechanic as the editor does, whatever DEFINITIVE_BATCH_REPLAY says; the legacy replay keeps its behaviour.
            service.Apply(preview.File,preview.Changes,restore,recordManual:true);return true;
        },()=>
        {
            // The state the service reads back is the one asked: the original instruction, or the recorded rerolls and option.
            var state=service.Read();
            bool same=restore?state.Vanilla&&!state.AlwaysShiny:!state.Vanilla&&state.Rerolls==rerolls&&state.AlwaysShiny==everything;
            return same?Envelope(op,staged,restore?"removed":"applied",new JsonObject(),new JsonObject{["Rerolls"]=state.Rerolls,["Everything"]=state.AlwaysShiny,["Restore"]=restore}):null;
        },restore?"Shiny Rate ya tenía la instrucción original: no se escribe nada.":"Shiny Rate ya tenía esos rerolls: no se escribe nada.",read);
    }
}

/// <summary>
/// <c>patch.gen7-adjustments</c>: traded Pokémon always obey (Sun, Moon, Ultra Sun and Ultra Moon) and the Ultra Warp Ride hint (Ultra Sun and
/// Ultra Moon), with <see cref="Gen7Adjustments"/>. The hint's text is the application's own; no game text enters the profile.
/// «Quitar formas Mega obtenibles» is <c>records.without-megas</c> (P1.4-D1), not this type.
/// </summary>
internal sealed class ProfileGen7AdjustmentsExecutor:ProfileNativeExecutor
{
    internal const string Engine="pk3DS Progressive · Gen7Obedience";
    internal override IReadOnlyCollection<string> Types=>["patch.gen7-adjustments"];
    protected override IReadOnlyDictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>> Instructions=>new Dictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>>
    {
        [Gen7Adjustments.ObedienceActionId]=(c,o)=>c.Literal("State","applied").Object("Parameters",Texts(("Engine",Engine))),
        [Gen7Adjustments.UltraWarpHintActionId]=(c,o)=>c.Literal("State","applied").Object("Parameters",Texts(("Bank","storytext"),("Languages","2,6"))),
    };
    private static bool Hint(ProfileV2Operation op)=>Instruction(op)==Gen7Adjustments.UltraWarpHintActionId;
    private static readonly int[] Languages=[2,6];
    private static IEnumerable<string> StoryFiles(GameProjectSession session)
    {
        var reference=session.GameConfiguration.GetGARCReference("storytext");
        return Languages.Select(l=>Path.Combine(session.GameConfiguration.RomFS,reference.GetRelativeGARC(l).Reference));
    }
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>Hint(op)?StoryFiles(session):CodeFiles(session);
    protected override string? Native(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        if(session.Generation!=7)return "Los ajustes Gen7 solo existen en Sol, Luna, Ultra Sol y Ultra Luna.";
        if(!Hint(op))return null;
        if(!session.GameConfiguration.USUM)return "La pista del Ultraviaje solo existe en Ultra Sol y Ultra Luna.";
        return StoryFiles(session).FirstOrDefault(p=>!File.Exists(p)) is {} missing?"Falta el texto de la historia «"+Path.GetRelativePath(session.ProjectRoot,missing)+"».":null;
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;
        // Both services read their files and return no fingerprint when nothing changes: the files they read, as they read them.
        var read=Files(op,staged).Select(ReadNow).ToList();
        if(Hint(op))
            return Diverted(context,staged,()=>
            {
                var (files,changes)=Gen7Adjustments.PreviewUltraWarpHint(staged);
                if(changes.Count==0)return false;
                Gen7Adjustments.ApplyUltraWarpHint(staged,files,changes);return true;
            },()=>Gen7Adjustments.PreviewUltraWarpHint(staged).Changes.Count==0?Envelope(op,staged,"applied",new JsonObject{["Bank"]="storytext",["Languages"]="2,6"}):null,
            "El texto ya tenía la pista del Ultraviaje: no se escribe nada.",read);
        return Diverted(context,staged,()=>
        {
            var file=Gen7Adjustments.PreviewObedience(staged);
            if(file is null)return false;
            Gen7Adjustments.ApplyObedience(staged,file);return true;
        },()=>Gen7Adjustments.PreviewObedience(staged) is null?Envelope(op,staged,"applied",new JsonObject{["Engine"]=Engine}):null,
        "Los Pokémon intercambiados ya obedecían siempre: no se escribe nada.",read);
    }
}
