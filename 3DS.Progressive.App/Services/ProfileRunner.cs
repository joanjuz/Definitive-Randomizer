using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core.Randomizers;

namespace ThreeDS.Progressive.Services;

// Profile V2 runner (P1.4-C2): Plan → Stage → Execute → Verify → Commit → Report. Contract in docs/contracts/PROFILE_V2.md, «Ejecución».

/// <summary>The project a profile is planned against: platform, family and generation. A family does not tell its games apart.</summary>
internal sealed record ProfileTarget(string Platform,string Family,int Generation)
{
    internal static ProfileTarget Of(GameProjectSession s)=>new("3ds",s.GameName,s.Generation);
}

/// <summary>Why a plan or a run cannot go on. <see cref="Operation"/> names the operation when there is one.</summary>
internal sealed record ProfileRunDiagnostic(string Code,string? Operation,string Message);

internal sealed class ProfileRunException(string code,string message,Exception? inner=null):InvalidOperationException(message,inner)
{
    internal string Code=>code;
}

/// <summary>
/// How a run is asked for. <see cref="Selection"/> null applies the whole profile; otherwise exactly those operations, in the profile's
/// order. <see cref="Master"/> is the master of a per-run <c>dr-seed-1</c> profile (drawn when absent); <see cref="LegacyDraw"/> the draw
/// of a per-run converted recipe (drawn from 0 when absent, as the editor's Global Template does). <see cref="Rom"/> is only for Batch.
/// <see cref="Capabilities"/> answers <c>patch:</c> and <c>capability:</c> requirements of non-legacy operations (null: unknown).
/// </summary>
internal sealed record ProfileRunOptions
{
    internal IReadOnlyCollection<string>? Selection {get;init;}
    internal ulong? Master {get;init;}
    internal int? LegacyDraw {get;init;}
    internal int? Rom {get;init;}
    internal Func<string,bool?>? Capabilities {get;init;}
    internal Action<string>? Report {get;init;}
    /// <summary>
    /// Test seam: called with <c>"replanned"</c>, <c>"staged"</c> (stage taken), <c>"unit"</c> (after each unit) and <c>"verified"</c> (after the
    /// source check and before the final changes are taken).
    /// </summary>
    internal Action<string>? Probe {get;init;}
}

/// <summary>Read access to the files of a project or of a stage, by project-relative path.</summary>
internal interface IProfileFiles
{
    bool Exists(string relative);
    byte[] Read(string relative);
    string? Sha256(string relative);
}

/// <summary>The project as it is, read only.</summary>
internal sealed class ProfileProjectFiles(string root):IProfileFiles
{
    private string Physical(string relative)=>Path.Combine(root,ProjectFileNames.Resolve(relative,r=>File.Exists(Path.Combine(root,r))));
    public bool Exists(string relative)=>File.Exists(Physical(relative));
    public byte[] Read(string relative)=>File.ReadAllBytes(Physical(relative));
    public string? Sha256(string relative)=>Exists(relative)?ProjectHistory.Hash(Read(relative)):null;
}

/// <summary>
/// The mints that pickup, field items and shops with <c>IncludeMints</c> need. Planning defers their check when an earlier selected unit is
/// <see cref="Installer"/>: the unit then checks them right before it runs, on the state the earlier units leave, and fails with
/// <c>executor-incompatible</c> without writing anything. Without that installer earlier in the plan they are checked when planning.
/// </summary>
internal static class ProfileMintRequirement
{
    internal const string Installer="patch.nature-mints";
    private static readonly AsyncLocal<bool> Deferred=new();
    internal static bool IsDeferred=>Deferred.Value;
    internal static IDisposable Defer(){bool before=Deferred.Value;Deferred.Value=true;return new Restore(before);}
    private sealed class Restore(bool before):IDisposable{public void Dispose()=>Deferred.Value=before;}
}

/// <summary>When a precondition is checked: before running anything, or right before its unit, on the state the earlier units leave.</summary>
internal enum ProfilePreconditionTime{Plan,BeforeUnit}
internal sealed record ProfilePlannedPrecondition(string Operation,HistoryReference Reference,ProfilePreconditionTime When);

/// <summary>
/// One execution unit: a single operation, or one whole legacy shared stream (a converted recipe, or an embedded stream), which the
/// legacy engine runs at once and records as one Global Template application. <see cref="Rng"/> is what the unit runs with.
/// </summary>
internal sealed record ProfileUnit(int Index,ProfileOperationExecutor Executor,ProfileV2Operation[] Operations,string? Stream,RngContext? Rng,int? LegacySeed,
    IReadOnlyList<ProfilePlannedPrecondition> Preconditions);

/// <summary>
/// The validated plan. Nothing was written to make it. <see cref="Problems"/> empty and units present means it can run; a problem never
/// drops, reorders or completes operations.
/// </summary>
internal sealed record ProfilePlan(ProfileV2Document Document,ProfileRunOptions Options,ProfileTarget Target,IReadOnlyList<ProfileUnit> Units,
    IReadOnlyList<ProfileRunDiagnostic> Problems,IReadOnlyList<string> Notes,ulong? Master,string HistorySha256,IReadOnlyDictionary<string,string> CheckedFiles,
    IReadOnlyDictionary<string,bool?> InputsMatch)
{
    internal bool Executable=>Problems.Count==0&&Units.Count>0;
    /// <summary>The project part of <see cref="InputsMatch"/> (files and records, without the external inputs): what the report keeps when it credits the effective external reads instead.</summary>
    internal IReadOnlyDictionary<string,bool?> ProjectInputsMatch {get;init;}=new Dictionary<string,bool?>();
    internal IEnumerable<ProfileV2Operation> Operations=>Units.SelectMany(u=>u.Operations);
    /// <summary>The project the plan was made for, and the registries it used; execution plans again with them.</summary>
    internal string ProjectRoot {get;init;}="";
    internal ProfileExecutorRegistry Executors {get;init;}=ProfileExecutorRegistry.Default;
    internal ProfileOperationRegistry Types {get;init;}=ProfileOperationRegistry.Default;
    /// <summary>
    /// What was planned, as one hash: document, target, project, history, seeds, units and every static check. Execution refuses a plan
    /// whose fields no longer give this value (altered) or whose project no longer plans to it (stale or another project).
    /// </summary>
    internal string Fingerprint {get;init;}="";
}

/// <summary>What one executor run produced, beyond the files it wrote on the stage.</summary>
internal sealed record ProfileUnitResult
{
    /// <summary>The potential the run supports (never above the operation's); null keeps the operation's.</summary>
    internal string? Potential {get;init;}
    internal string? Reason {get;init;}
    /// <summary>Other project files it read, with the fingerprint they had (exact reproduction evidence).</summary>
    internal IReadOnlyList<(string Relative,string Sha256)> Reads {get;init;}=[];
    /// <summary>Legacy unit: the recipe that ran and the seed the engine used.</summary>
    internal GlobalTemplateDocument? Template {get;init;}
    internal int Seed {get;init;}
    internal IReadOnlyList<string> Warnings {get;init;}=[];
    /// <summary>The coverage the editor itself gave the run (<c>partial</c> when it could not describe all of it); null keeps the operation's.</summary>
    internal string? Coverage {get;init;}
    /// <summary>The preconditions the run really needed (record fingerprints of hand edits that depend on the content), never reads.</summary>
    internal IReadOnlyList<HistoryReference> Preconditions {get;init;}=[];
    /// <summary>The configuration and contents the engine really ran with; null keeps the operation's.</summary>
    internal JsonObject? Config {get;init;}
    /// <summary>
    /// The inputs from outside the project the engine really read (<c>external:&lt;name&gt;</c>, P1.4-E R03.1), with their hash or null when
    /// the read could not be accredited. Null: the executor does not report them, and the plan's evidence stands.
    /// </summary>
    internal IReadOnlyList<(string Ref,string? Sha256)>? ExternalReads {get;init;}
    internal IReadOnlyList<byte[]>? Embedded {get;init;}
}

/// <summary>Everything an executor may use. It writes only through <see cref="Stage"/>; the project and its history are never its business.</summary>
internal sealed class ProfileUnitContext(ProfileV2Document document,ProfileUnit unit,ProfileStage stage,GameProjectSession session,Action<string>? report)
{
    internal ProfileV2Document Document=>document;
    internal ProfileV2Operation[] Operations=>unit.Operations;
    internal ProfileV2Operation Operation=>unit.Operations[0];
    internal ProfileStage Stage=>stage;
    internal RngContext? Rng=>unit.Rng;
    internal int? LegacySeed=>unit.LegacySeed;
    internal string? Stream=>unit.Stream;
    internal GameProjectSession Session=>session;
    internal Action<string>? Report=>report;
    /// <summary>
    /// The application's cancellation, for a unit that waits on an external process (P1.4-D4-B: the USUM relearner engine). The runner still
    /// checks it between units; a unit that uses it throws <see cref="OperationCanceledException"/> and nothing is committed.
    /// </summary>
    internal CancellationToken Cancellation {get;init;}
    /// <summary>
    /// The operations this application already ran, in order, with the project files their unit changed (P1.4-D1: a manual edit names
    /// the randomizations of its own application it was applied after).
    /// </summary>
    internal IReadOnlyList<(ProfileV2Operation Operation,string[] Files)> Earlier {get;init;}=[];
    /// <summary>
    /// The project's history as this run validated it, read once without recovering anything (P1.4-D1): executors read it from here,
    /// never from the project, so a run cannot recover or write a pending save.
    /// </summary>
    internal HistoryExtensionSnapshot? History {get;init;}
    /// <summary>An embedded content of the operation, verified against its key.</summary>
    internal byte[] Content(string sha)
    {
        if(!document.Embedded.TryGetValue(sha,out var content))throw new ProfileRunException("content-missing","Falta el contenido incorporado "+sha[..12]+"….");
        byte[] bytes=ProfileV2Legacy.Bytes(content);
        if(ProjectHistory.Hash(bytes)!=sha)throw new ProfileRunException("content-altered","El contenido incorporado "+sha[..12]+"… no coincide con su huella.");
        return bytes;
    }
}

/// <summary>
/// The executor of one or several operation types (P1.4-C2). The runner asks it separate questions: does it execute this type and
/// algorithm, is the configuration valid for it, is it compatible with the project, what may it write, can it check a precondition, and
/// finally the run itself. A type without an executor is never declared executable. <see cref="Grouped"/> executors (the legacy engine)
/// run a whole shared stream as one unit, asynchronously and out of process; the others run one operation synchronously inside the
/// <see cref="RngScope"/> of its seed, which the runner opens and always closes.
/// </summary>
internal abstract class ProfileOperationExecutor
{
    internal abstract IReadOnlyCollection<string> Types {get;}
    internal virtual bool Grouped=>false;
    internal virtual bool Supports(ProfileV2Operation op)=>true;
    /// <summary>
    /// True when the operation only runs with the seed it recorded (its executor refuses <c>derived</c>): P2.2-H01. «Nuevas semillas, mismas reglas»
    /// keeps that seed and counts the operation as kept, so the result repeats in every ROM.
    /// </summary>
    internal virtual bool RequiresRecordedSeed(ProfileV2Operation op)=>false;
    internal virtual string? ConfigProblem(ProfileV2Operation op)=>null;
    /// <summary>Static compatibility of a unit with the project (backend available, game…), or null.</summary>
    internal virtual string? Compatibility(ProfileV2Document d,IReadOnlyList<ProfileV2Operation> unit,ProfileTarget target,GameProjectSession session)=>null;
    /// <summary>
    /// Project-relative files the operation may write, or null when unknown (then later preconditions wait for the real state). A
    /// declared list is binding: a unit that changes another file is refused.
    /// </summary>
    internal virtual IReadOnlyCollection<string>? MayWrite(ProfileV2Operation op,GameProjectSession session)=>null;
    /// <summary>
    /// True when the executor isolates the random state itself (its engine opens the scope, possibly on its own thread): the runner
    /// then opens none, which would make that thread wait forever.
    /// </summary>
    internal virtual bool IsolatesItself=>false;
    /// <summary>A <c>record</c> or <c>patch</c> precondition over <paramref name="files"/>: true, false, or null when this executor cannot check it.</summary>
    internal virtual bool? Precondition(IProfileFiles files,ProfileV2Operation op,HistoryReference precondition)=>null;
    /// <summary>
    /// An input read from outside the project (<c>external:&lt;name&gt;</c>, P1.4-E): true or false when this executor can tell what it
    /// would read now, null otherwise. Evidence only, never a condition.
    /// </summary>
    internal virtual bool? External(ProfileV2Operation op,HistoryReference input)=>null;
    /// <summary>False when the operation reads contextual inputs its profile does not record (made before they were): its inputs can then never be credited as the same.</summary>
    internal virtual bool InputsComplete(ProfileV2Operation op,GameProjectSession session)=>true;
    /// <summary>The <c>external:</c> inputs this executor reports in <see cref="ProfileUnitResult.ExternalReads"/> when its engine reads them (by name only).</summary>
    internal virtual IReadOnlySet<string> ManagedExternals=>EmptyExternals;
    private static readonly IReadOnlySet<string> EmptyExternals=new HashSet<string>();
    internal virtual ProfileUnitResult Execute(ProfileUnitContext context)=>throw new NotSupportedException("Este ejecutor no tiene una ejecución síncrona.");
    internal virtual Task<ProfileUnitResult> ExecuteAsync(ProfileUnitContext context,CancellationToken token)=>Task.FromResult(Execute(context));
}

/// <summary>
/// Executor registry. <see cref="Default"/> is what production runs: the legacy engine, the main randomizers (P1.4-C3) and the secondary editors (P1.4-C4). New executors (D) are added here
/// without touching the runner; test executors are passed explicitly and never reach <see cref="Default"/>.
/// </summary>
internal sealed class ProfileExecutorRegistry
{
    private readonly Dictionary<string,ProfileOperationExecutor> _byType=new(StringComparer.Ordinal);
    internal ProfileExecutorRegistry(IEnumerable<ProfileOperationExecutor> executors)
    {
        foreach(var executor in executors)
            foreach(string type in executor.Types)
                if(!_byType.TryAdd(type,executor))throw new InvalidOperationException("Dos ejecutores para el tipo "+type+".");
    }
    internal static ProfileExecutorRegistry Default{get;}=new([new ProfileLegacyExecutor(),..Profile3dsExecutors.All()]);
    internal ProfileOperationExecutor? Find(string type)=>_byType.GetValueOrDefault(type);
    /// <summary>True when the executor of the operation's type needs the seed the operation recorded.</summary>
    internal bool RequiresRecordedSeed(ProfileV2Operation op)=>Find(op.Type)?.RequiresRecordedSeed(op)==true;
    internal IReadOnlyCollection<string> Types=>_byType.Keys;
    internal ProfileExecutorRegistry With(params ProfileOperationExecutor[] more)=>new(_byType.Values.Distinct().Concat(more));
}

/// <summary>What one unit did in a run, as recorded.</summary>
internal sealed record ProfileUnitReport(string[] Operations,string Type,string? Stream,string EntryId,string? InstanceId,HistoryRngRecord? Seed,
    string Potential,string[] Files,IReadOnlyList<string> Warnings);
/// <summary>
/// The report of a run, reusable by the profile manager and Batch. Coverage, potential reproduction and verification are separate:
/// <see cref="Verified"/> is always false here (a run never credits itself); <see cref="InputsMatch"/> only says whether the recorded
/// input fingerprints were the same, which an exact reproduction needs.
/// </summary>
internal sealed record ProfileRunReport(string ApplicationId,string ProfileId,string ProfileOperationsSha256,string? Master,int? Rom,
    IReadOnlyList<ProfileUnitReport> Units,string Coverage,IReadOnlyList<string> CoverageReasons,string Potential,bool Verified,
    IReadOnlyList<string> Limitations,IReadOnlyDictionary<string,bool?> InputsMatch,IReadOnlyList<string> Notes)
{
    /// <summary>Null when the whole application can be undone at once; otherwise why not (a restore point could not be kept).</summary>
    internal string? Irreversible {get;init;}
    internal bool Reversible=>Irreversible is null;
}

internal static class ProfileRunner
{
    /// <summary>Configuration node of a Global Template record applied by the runner: the profile identities it ran with.</summary>
    internal const string ProfileIdentitiesKey="Profile",DeclaredKey="Declared";
    internal const string Module="Perfil",ActionPrefix="Aplicar perfil · ";

    // ---- plan ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Validates everything that can be known before running and resolves the seeds. Reads the project and its history; writes nothing.
    /// </summary>
    internal static ProfilePlan Plan(ProfileV2Document d,GameProjectSession session,ProfileRunOptions? options=null,ProfileExecutorRegistry? executors=null,
        ProfileOperationRegistry? types=null)
    {
        options??=new();executors??=ProfileExecutorRegistry.Default;types??=ProfileOperationRegistry.Default;
        var target=ProfileTarget.Of(session);
        var problems=new List<ProfileRunDiagnostic>();var notes=new List<string>();
        void Problem(string code,string? op,string message)=>problems.Add(new(code,op,message));
        // Read only: an interrupted save is refused, never recovered, while planning.
        HistoryExtensionSnapshot? history=null;string historySha="";
        try{history=session.History.ReadExtendedWithoutRecovery().Snapshot;historySha=ProjectHistory.Hash(JsonSerializer.SerializeToUtf8Bytes(history.Document));}
        catch(Exception e)when(e is IOException or InvalidDataException or JsonException)
        {Problem("history-unavailable",null,"No se puede leer el historial sin modificarlo: "+e.Message);}
        ProfilePlan Result(IReadOnlyList<ProfileUnit> units,ulong? master,Dictionary<string,string>? files=null,Dictionary<string,bool?>? inputs=null,Dictionary<string,bool?>? projectInputs=null)
        {
            var plan=new ProfilePlan(d,options,target,units,problems,notes,master,historySha,files??[],inputs??[])
                {ProjectRoot=Path.GetFullPath(session.ProjectRoot),Executors=executors,Types=types,ProjectInputsMatch=projectInputs??[]};
            return plan with {Fingerprint=Fingerprint(plan)};
        }
        if(history is null)return Result([],null);

        // Integrity: the document as it is now (also an edited copy in memory) must read back strictly.
        try{ProfileV2.Read(JsonSerializer.SerializeToUtf8Bytes(d,ProfileV2.Options),types);}
        catch(ProfileV2Exception e){Problem("profile-invalid",null,"El perfil no es válido ("+e.Code+"): "+e.Message);return Result([],null);}
        if(d.Target.Platform!=target.Platform||!d.Target.Family.Equals(target.Family,StringComparison.OrdinalIgnoreCase)||d.Target.Generation!=target.Generation)
        {
            Problem("target-incompatible",null,"El perfil es de "+d.Target.Family+" y el proyecto es "+target.Family+".");
            return Result([],null);
        }
        // The project tells its family, not which of its games it is: a profile limited to some of them cannot be checked.
        var familyGames=ProfileV2.Platforms[d.Target.Platform][d.Target.Family].Games;
        if(!familyGames.All(g=>d.Target.Games.Contains(g,StringComparer.OrdinalIgnoreCase)))
        {
            Problem("target-unverifiable",null,"El perfil se limita a "+string.Join(", ",d.Target.Games)+" y el proyecto solo se identifica como "+target.Family+": no se puede comprobar el juego concreto.");
            return Result([],null);
        }

        // Selection: exactly what was asked, in the profile's order; never completed, never reordered.
        var selected=options.Selection is null?d.Operations.Select(o=>o.Id).ToHashSet(StringComparer.Ordinal):options.Selection.ToHashSet(StringComparer.Ordinal);
        if(selected.Count==0){Problem("selection-empty",null,"La selección está vacía.");return Result([],null);}
        if(selected.Count!=(options.Selection?.Count??selected.Count))Problem("selection-invalid",null,"La selección repite operaciones.");
        if(ProfileV2.SelectionProblem(d,selected,types) is {} why)Problem("selection-invalid",null,why);
        var ops=d.Operations.Where(o=>selected.Contains(o.Id)).ToArray();
        if(ProfileV2Legacy.IsLegacyStream(d.Seed)&&ops.Length!=d.Operations.Length)
            Problem("legacy-stream-partial",null,"Una receta convertida es un único flujo heredado: se aplica entera o nada (quitar una parte cambiaría lo que sortea el resto).");
        if(problems.Count>0)return Result([],null);

        // What each legacy stream's recipe enforces by itself (P1.4-B export rule); anything else is checked here.
        var streamRecipes=new Dictionary<string,(GlobalTemplateDocument Template,ProfileV2Operation? Block)?>(StringComparer.Ordinal);
        IReadOnlySet<string>? Enforced(ProfileV2Operation op)
        {
            string key=op.Rng.Stream??"";
            if(!streamRecipes.TryGetValue(key,out var built))
            {
                var members=ops.Where(o=>ProfileV2Legacy.IsLegacyType(o.Type)&&(o.Rng.Stream??"")==key).ToArray();
                try{built=(ProfileV2Converter.Recipe(d,members).Template,members.FirstOrDefault(o=>o.Type==ProfileOperationRegistry.LegacyBlock));}
                catch(ProfileV2Exception){built=null;}
                streamRecipes[key]=built;
            }
            return built is {} b?ProfileV2Converter.EngineRequirements(op,op==b.Block,b.Template,target.Family):null;
        }

        // Each operation: type, algorithm, configuration, family, executor, requirements, contents.
        foreach(var op in ops)
        {
            var c=types.Find(op.Type);var status=ProfileV2.Status(op,types);
            if(c is null||!status.Known){Problem("type-unknown",op.Id,"Tipo o algoritmo desconocido: "+op.Algo+".");continue;}
            if(ProfileV2.ConfigProblem(c,op.Config,op.Embedded) is {} invalid){Problem("config-invalid",op.Id,"La configuración de "+op.Type+" no es válida: "+invalid);continue;}
            if(!c.Families.Contains(target.Family)){Problem("family-incompatible",op.Id,op.Type+" no existe en "+target.Family+".");continue;}
            var executor=executors.Find(op.Type);
            if(executor is null){Problem("executor-missing",op.Id,op.Type+" es un tipo reconocido, pero todavía no tiene ejecutor: la selección que lo incluye no se puede aplicar.");continue;}
            if(!executor.Supports(op)){Problem("algo-unsupported",op.Id,"El ejecutor de "+op.Type+" no admite "+op.Algo+".");continue;}
            if(executor.ConfigProblem(op) is {} config){Problem("config-invalid",op.Id,config);continue;}
            foreach(string requirement in op.Requires)
            {
                if(requirement.StartsWith("game:",StringComparison.Ordinal))
                {
                    string game=requirement[5..];
                    if(game.Equals(target.Family,StringComparison.OrdinalIgnoreCase))continue;
                    if(familyGames.Contains(game,StringComparer.OrdinalIgnoreCase))Problem("requirement-unverifiable",op.Id,"Requiere "+requirement+": el proyecto solo se identifica como "+target.Family+".");
                    else Problem("requirement-unmet",op.Id,"Requiere "+requirement+".");
                    continue;
                }
                if(requirement==GameProjectSession.ExpandedSpeciesCapability)
                {
                    if(!session.GameConfiguration.Limits.Expanded)Problem("requirement-unmet",op.Id,"El perfil se creó en un juego ampliado con USUM Expansion (especies 808 a 1025) y este proyecto no la tiene.");
                    continue;
                }
                if(requirement==ProfilePortable.Capability)
                {
                    if(ProfilePortable.Problem(op,target.Family) is {} unportable)Problem("requirement-unmet",op.Id,unportable);
                    continue;
                }
                // Delegated only when the recipe itself enforces it when it runs (installer, or a policy that refuses without the patch).
                if(ProfileV2Legacy.IsLegacyType(op.Type)&&Enforced(op) is {} enforced&&enforced.Contains(requirement))
                {notes.Add(op.Title+": «"+requirement+"» lo impone la propia receta al ejecutarse.");continue;}
                switch(options.Capabilities?.Invoke(requirement))
                {
                    case true:break;
                    case false:Problem("requirement-unmet",op.Id,"El proyecto no cumple "+requirement+".");break;
                    default:Problem("requirement-unverifiable",op.Id,"No se puede comprobar "+requirement+" antes de ejecutar.");break;
                }
            }
            foreach(string sha in op.Embedded)
            {
                if(!d.Embedded.TryGetValue(sha,out var content)){Problem("content-missing",op.Id,"Falta el contenido incorporado "+sha[..12]+"….");continue;}
                byte[] bytes;
                try{bytes=ProfileV2Legacy.Bytes(content);}catch(FormatException){Problem("content-altered",op.Id,"El contenido "+sha[..12]+"… no se puede leer.");continue;}
                if(ProjectHistory.Hash(bytes)!=sha)Problem("content-altered",op.Id,"El contenido incorporado "+sha[..12]+"… no coincide con su huella.");
            }
        }
        if(problems.Count>0)return Result([],null);

        // Seeds: the run master is resolved once; a converted recipe draws its stream seed once.
        ulong? master=null;
        if(d.Seed.Scheme==DrSeed.Scheme&&ops.Any(o=>o.Rng.Mode==ProfileOperationRegistry.RngDerived))
            master=d.Seed.Policy==ProfileV2.Fixed?DrSeed.Parse(d.Seed.Master!):options.Master??BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8));
        else if(d.Seed.Scheme==DrSeed.Scheme&&d.Seed.Policy==ProfileV2.Fixed)master=DrSeed.Parse(d.Seed.Master!);
        if(options.Master is {} asked&&d.Seed.Policy==ProfileV2.Fixed&&master is {} own&&asked!=own)
        {Problem("seed-fixed",null,"El perfil tiene semilla fija: no admite otra semilla maestra.");return Result([],null);}
        // What was drawn becomes part of the plan, so that executing it plans exactly the same seeds again.
        if(master is {} drawn&&d.Seed.Policy!=ProfileV2.Fixed)options=options with {Master=drawn};
        if(ops.Any(o=>o.Rng.Mode==ProfileOperationRegistry.RngShared&&o.Rng.Stream is null))
            options=options with {LegacyDraw=options.LegacyDraw??RandomNumberGenerator.GetInt32(int.MaxValue)};

        // Units in the profile's order: consecutive operations of one shared stream form one unit.
        var units=new List<ProfileUnit>();
        for(int i=0;i<ops.Length;)
        {
            var op=ops[i];var executor=executors.Find(op.Type)!;
            if(op.Rng.Mode==ProfileOperationRegistry.RngShared)
            {
                string? stream=op.Rng.Stream;int j=i;
                while(j<ops.Length&&ops[j].Rng.Mode==ProfileOperationRegistry.RngShared&&ops[j].Rng.Stream==stream)j++;
                var group=ops[i..j];
                if(group.Any(o=>executors.Find(o.Type)!=executor))Problem("executor-mixed",op.Id,"Un flujo heredado se ejecuta con un único motor.");
                RngContext rng;int seed;
                if(stream is not null){rng=ProfileV2.StreamContext(d,stream);seed=rng.Seed32;}
                else
                {
                    seed=ProfileV2Legacy.RunSeed(d.Seed,options.Rom??0,options.LegacyDraw!.Value);
                    rng=RngContext.Legacy(seed,RngContext.GlobalUtilRand);
                }
                if(target.Family=="XY"&&seed<0)Problem("seed-unsupported",op.Id,"El motor de X/Y necesita una semilla desde 0: el flujo tiene "+seed+".");
                units.Add(new(units.Count,executor,group,stream,rng,seed,[]));i=j;
            }
            else
            {
                RngContext? rng=null;
                try{rng=ProfileV2.Resolve(d,op,master,options.Rom);}
                catch(Exception e)when(e is InvalidOperationException or InvalidDataException){Problem("seed-invalid",op.Id,e.Message);}
                units.Add(new(units.Count,executor,[op],null,rng,null,[]));i++;
            }
        }
        for(int u=0;u<units.Count;u++)
        {
            var unit=units[u];
            // P2.2-C: mints an earlier selected unit installs are checked before this unit runs (execution checks compatibility again on
            // the state the earlier units leave), as preconditions that depend on earlier units are. Otherwise they are checked now.
            using(units.Take(u).Any(prior=>prior.Operations.Any(o=>o.Type==ProfileMintRequirement.Installer))?ProfileMintRequirement.Defer():null)
                if(unit.Executor.Compatibility(d,unit.Operations,target,session) is {} incompatible)Problem("executor-incompatible",unit.Operations[0].Id,incompatible);
        }

        // Preconditions: checked now when nothing selected before can change them; otherwise right before their unit.
        var project=new ProfileProjectFiles(session.ProjectRoot);
        var checkedFiles=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var inputs=new Dictionary<string,bool?>(StringComparer.Ordinal);var projectInputs=new Dictionary<string,bool?>(StringComparer.Ordinal);
        var effective=new HashSet<string>(history.Effective().Select(e=>e.Operation.InstanceId),StringComparer.Ordinal);
        for(int u=0;u<units.Count;u++)
        {
            var unit=units[u];var planned=new List<ProfilePlannedPrecondition>();
            bool Untouched(string relative)=>units.Take(u).All(prior=>prior.Operations.All(o=>prior.Executor.MayWrite(o,session) is {} w&&!w.Any(x=>ProjectFileNames.Same(x,relative))));
            foreach(var op in unit.Operations)
            {
                // The CRO/CRR repair has no conditions on bytes: profiles made before ProfilePortable still carry the ones of their author.
                foreach(var p in op.Preconditions.Where(p=>op.Type!=ProfilePortable.Integrity||p.Kind=="operation"))
                {
                    if(p.Kind=="operation")
                    {
                        // A state outside the profile, produced by an earlier application: the effective history must still hold it.
                        if(!effective.Contains(p.Ref))Problem("precondition-failed",op.Id,"El proyecto no conserva la operación previa "+p.Ref+".");
                        continue;
                    }
                    if(p.Kind is "file" or "record"&&!ProfileV2.PortableRef(p.Ref)){Problem("precondition-invalid",op.Id,"Precondición con una ruta no portable.");continue;}
                    string relative=Relative(p.Ref);
                    if(!Untouched(relative)){planned.Add(new(op.Id,p,ProfilePreconditionTime.BeforeUnit));continue;}
                    bool? holds=Check(project,unit.Executor,op,p);
                    // Kept in the plan: execution checks it again on the snapshot it really starts from.
                    if(holds==true){if(p.Kind=="file")checkedFiles[relative]=p.Sha256!;planned.Add(new(op.Id,p,ProfilePreconditionTime.Plan));}
                    else Problem(holds is null?"precondition-unverifiable":"precondition-failed",op.Id,(holds is null?"No se puede comprobar":"No se cumple")+" la precondición "+p.Kind+" "+p.Ref+".");
                }
                // Inputs are evidence of the recorded run, never a requirement: they only say whether an exact reproduction is possible.
                if(op.Inputs is {Length:>0} recorded)
                {
                    bool? same=true,outside=true;
                    foreach(var input in recorded)
                    {
                        if(input.Kind=="file"&&input.Ref.StartsWith("external:",StringComparison.Ordinal))
                        {
                            // Evidence of the plan only: the report credits what the engine really reads when its executor says so.
                            bool? now;
                            try{now=unit.Executor.External(op,input);}
                            catch(Exception e)when(e is IOException or UnauthorizedAccessException){now=null;}
                            outside=Combine(outside,now);
                            continue;
                        }
                        if(input.Kind is not ("file" or "record")||!Untouched(Relative(input.Ref))){same=same==false?false:null;continue;}
                        // A record fingerprint (P1.4-D1) is read as its executor reads a record precondition; never as a condition.
                        bool? equal=input.Kind=="file"?string.Equals(project.Sha256(Relative(input.Ref)),input.Sha256,StringComparison.OrdinalIgnoreCase):unit.Executor.Precondition(project,op,input);
                        if(equal==false)same=false;else if(equal is null&&same==true)same=null;
                    }
                    // A profile without the evidence its executor needs (a Gen6 trainer profile without table fingerprints) is never credited,
                    // here nor in the report, whatever the engine reads.
                    if(same==true&&!unit.Executor.InputsComplete(op,session))same=null;
                    projectInputs[op.Id]=same;
                    same=Combine(same,outside);
                    inputs[op.Id]=same;
                    if(same==false)notes.Add(InputsDifferNote(op.Title));
                }
            }
            units[u]=unit with {Preconditions=planned};
        }
        return Result(units,master,checkedFiles,inputs,projectInputs);
    }

    private static string Relative(string reference)
    {
        string path=reference.Replace('/',Path.DirectorySeparatorChar);
        // A record reference names its file before «#member» or «@0xrange».
        int hash=path.IndexOf('#'),range=path.LastIndexOf("@0x",StringComparison.Ordinal);
        return hash>=0?path[..hash]:range>=0?path[..range]:path;
    }
    private static bool? Check(IProfileFiles files,ProfileOperationExecutor executor,ProfileV2Operation op,HistoryReference p)=>p.Kind switch
    {
        "file"=>p.Sha256 is null?files.Exists(Relative(p.Ref)):string.Equals(files.Sha256(Relative(p.Ref)),p.Sha256,StringComparison.OrdinalIgnoreCase),
        _=>executor.Precondition(files,op,p),
    };

    /// <summary>The hash of everything a plan decided (see <see cref="ProfilePlan.Fingerprint"/>).</summary>
    internal static string InputsDifferNote(string title)=>title+": sus huellas de entrada difieren de las registradas; se aplica con las mismas reglas y semilla, pero la reproducción exacta no se puede acreditar.";
    /// <summary>Evidence: false wins over unknown, unknown over the same.</summary>
    internal static bool? Combine(bool? a,bool? b)=>a==false||b==false?false:a is null||b is null?null:true;
    /// <summary>
    /// The recorded external inputs of <paramref name="op"/> against what its engine really read: the same hash, true; another hash, or one
    /// the executor manages that was not read, false; a read without an accredited hash, or one the profile does not record, unknown.
    /// </summary>
    internal static bool? EffectiveExternal(ProfileOperationExecutor executor,ProfileV2Operation op,IReadOnlyList<(string Ref,string? Sha256)> reads)
    {
        bool? same=true;
        var recorded=(op.Inputs??[]).Where(r=>r.Kind=="file"&&r.Ref.StartsWith("external:",StringComparison.Ordinal)).ToArray();
        foreach(var input in recorded)
        {
            int at=reads.ToList().FindIndex(r=>r.Ref==input.Ref);
            // Not read: a table the executor manages was simply not used (false); one it does not know is unknown. No file is read here.
            if(at<0){same=Combine(same,executor.ManagedExternals.Contains(input.Ref)?false:null);continue;}
            var sha=reads[at].Sha256;
            same=Combine(same,sha is null?null:string.Equals(sha,input.Sha256,StringComparison.OrdinalIgnoreCase));
        }
        if(reads.Any(r=>recorded.All(x=>x.Ref!=r.Ref)))same=Combine(same,null);
        return same;
    }
    internal static string Fingerprint(ProfilePlan p)
    {
        var text=new System.Text.StringBuilder();
        void Add(object? value)=>text.Append(value).Append('\u001f');
        Add(ProfileV2.DocumentSha256(p.Document));Add(p.Target);Add(p.ProjectRoot);Add(p.HistorySha256);Add(p.Master);Add(p.Options.Rom);
        Add(string.Join(",",p.Problems.Select(x=>x.Code+":"+x.Operation)));
        foreach(var u in p.Units)
        {
            Add(u.Index);Add(u.Executor.GetType().FullName);Add(u.Stream);Add(u.LegacySeed);
            // The whole operation, not only its id: a plan whose operation was swapped for another with the same id is a different plan.
            foreach(var o in u.Operations)Add(o.Id+"="+HistoryCanonical.JsonSha256(JsonSerializer.SerializeToNode(o,ProfileV2.Options)!));
            Add(u.Rng is null?null:JsonSerializer.Serialize(u.Rng.Describe()));
            foreach(var c in u.Preconditions)Add(c.Operation+"|"+c.Reference.Kind+"|"+c.Reference.Ref+"|"+c.Reference.Sha256+"|"+c.When);
        }
        foreach(var (file,sha) in p.CheckedFiles.OrderBy(f=>f.Key,StringComparer.OrdinalIgnoreCase))Add(file+"="+sha);
        return ProjectHistory.Hash(System.Text.Encoding.UTF8.GetBytes(text.ToString()));
    }

    // ---- stage, execute, verify, commit, report --------------------------------------------------------------------------

    /// <summary>
    /// Runs a plan on a staged copy and commits it as one history application. Before the commit nothing touches the project: a failure
    /// or a cancellation discards the stage. The commit is one verified transaction (game files, journal and extension).
    /// </summary>
    internal static async Task<ProfileRunReport> ExecuteAsync(ProfilePlan plan,GameProjectSession session,CancellationToken token=default)
    {
        if(!plan.Executable)throw new ProfileRunException("plan-blocked","El plan no se puede ejecutar: "+string.Join(" · ",plan.Problems.Select(p=>p.Message)));
        var d=plan.Document;var history=session.History;
        // The plan is the one that was made (not edited afterwards), for this project.
        if(Fingerprint(plan)!=plan.Fingerprint)throw new ProfileRunException("plan-altered","El plan se modificó después de planificarse: vuelve a planificar.");
        if(!string.Equals(plan.ProjectRoot,Path.GetFullPath(session.ProjectRoot),StringComparison.OrdinalIgnoreCase))
            throw new ProfileRunException("plan-mismatch","El plan se hizo para otro proyecto.");
        // Every static check again, against the project as it is now (history, files, records, patches, requirements, contents, target):
        // planning the same document with the same seeds must give exactly the same plan.
        var again=Plan(d,session,plan.Options,plan.Executors,plan.Types);
        if(!again.Executable||again.Fingerprint!=plan.Fingerprint)
            throw new ProfileRunException("plan-stale","El proyecto, su historial o una condición comprobada cambiaron desde la planificación: vuelve a planificar."+
                (again.Problems.Count>0?" "+string.Join(" · ",again.Problems.Select(p=>p.Message)):""));
        // From here only what was just validated runs: the units of the new plan, built from the document.
        plan=again;
        plan.Options.Probe?.Invoke("replanned");
        string historySha=plan.HistorySha256;
        // The history the units read: once, without recovery, and exactly the one just validated.
        HistoryExtensionSnapshot validated;
        try{validated=session.History.ReadExtendedWithoutRecovery().Snapshot;}
        catch(Exception e)when(e is IOException or InvalidDataException or JsonException)
        {throw new ProfileRunException("plan-stale","No se puede leer el historial sin modificarlo: "+e.Message+" No se ha escrito nada.",e);}
        if(ProjectHistory.Hash(JsonSerializer.SerializeToUtf8Bytes(validated.Document))!=historySha)
            throw new ProfileRunException("plan-stale","El historial cambió desde la planificación: vuelve a planificar.");
        var snapshot=await Task.Run(()=>GlobalTemplateApplication.Snapshot(session),token);
        // The snapshot the stage starts from must be the state just checked.
        foreach(var (file,sha) in plan.CheckedFiles)
            if(!string.Equals(snapshot.GetValueOrDefault(ProjectFileNames.Resolve(file,snapshot.ContainsKey)),sha,StringComparison.OrdinalIgnoreCase))throw new ProfileRunException("plan-stale","El archivo "+file+" cambió desde la planificación.");
        var application=Guid.NewGuid();
        var identity=ProfileV2.Application(d,d.Seed.Scheme==DrSeed.Scheme?plan.Master:null);
        var steps=new List<HistoryStep>();var units=new List<(ProfileUnit Unit,ProfileUnitResult Result,string[] Files,string Potential)>();
        using var stage=new ProfileStage(session,snapshot);
        plan.Options.Probe?.Invoke("staged");
        // Static preconditions (file, record, patch) hold on the snapshot this run really starts from; the stage only reads bytes with its fingerprint.
        foreach(var unit in plan.Units)
            foreach(var p in unit.Preconditions.Where(p=>p.When==ProfilePreconditionTime.Plan))
            {
                var op=unit.Operations.First(o=>o.Id==p.Operation);
                if(Check(stage,unit.Executor,op,p.Reference) is not true)
                    throw new ProfileRunException("precondition-failed","La precondición "+p.Reference.Kind+" "+p.Reference.Ref+" de «"+op.Title+"» ya no se cumple en el proyecto. No se ha escrito nada.");
            }
        foreach(var unit in plan.Units)
        {
            token.ThrowIfCancellationRequested();
            foreach(var p in unit.Preconditions.Where(p=>p.When==ProfilePreconditionTime.BeforeUnit))
            {
                var op=unit.Operations.First(o=>o.Id==p.Operation);
                if(Check(stage,unit.Executor,op,p.Reference) is not true)
                    throw new ProfileRunException("precondition-failed","La precondición "+p.Reference.Kind+" "+p.Reference.Ref+" de «"+op.Title+"» no se cumple en el estado que dejan las operaciones anteriores. No se ha escrito nada.");
            }
            var context=new ProfileUnitContext(d,unit,stage,session,plan.Options.Report)
                {Earlier=units.SelectMany(u=>u.Unit.Operations.Select(o=>(o,u.Files))).ToArray(),History=validated,Cancellation=token};
            stage.BeginUnit();
            ProfileUnitResult result;
            try
            {
                // Services reused by an executor never capture history on their own: the application is recorded once, below.
                using(HistoryCapture.Suppress())
                {
                    if(unit.Executor.Grouped)result=await unit.Executor.ExecuteAsync(context,token);
                    else
                    {
                        // The random scope of the operation is always closed, on success, exception or cancellation.
                        using var scope=unit.Executor.IsolatesItself?null:unit.Rng?.Scope();
                        result=unit.Executor.Execute(context);
                    }
                }
            }
            catch(OperationCanceledException){throw;}
            // An external engine whose end could not be confirmed may still use the stage it was given: it is kept, and the message says where.
            catch(ProfileRunException e)when(e.InnerException is EngineTerminationException)
            {
                var kept=stage.Retain();
                throw new ProfileRunException(e.Code,e.Message+(kept.Count==0?"":" Se conserva también el proyecto en preparación que recibió: "+string.Join(", ",kept)+"."),e.InnerException);
            }
            catch(ProfileRunException){throw;}
            catch(Exception e){throw new ProfileRunException("execution-failed","«"+unit.Operations[0].Title+"» falló: "+e.Message+" No se ha escrito nada.",e);}
            var changes=stage.EndUnit();
            if(!unit.Executor.Grouped&&unit.Executor.MayWrite(unit.Operations[0],session) is {} declared&&
               changes.FirstOrDefault(c=>!declared.Any(x=>ProjectFileNames.Same(x,c.Relative))).Relative is {} undeclared)
                throw new ProfileRunException("undeclared-write","«"+unit.Operations[0].Title+"» modificó "+undeclared+", que su ejecutor no declara. No se ha escrito nada.");
            var files=changes.Select(c=>new FileChange(Path.Combine(session.ProjectRoot,c.Relative),c.Before,c.After)).ToArray();
            string potential=ProfileOperationRegistry.Min(unit.Operations.Select(o=>o.Reproduction.Potential).Append(result.Potential??"exact"));
            steps.Add(Step(d,unit,result,files,application,identity,potential,session));
            units.Add((unit,result,changes.Select(c=>c.Relative.Replace('\\','/')).ToArray(),potential));
            plan.Options.Probe?.Invoke("unit");
        }
        token.ThrowIfCancellationRequested();
        // Verify: the project and its history are exactly as when the stage was taken, and the stage added or removed nothing.
        var now=await Task.Run(()=>GlobalTemplateApplication.Snapshot(session),token);
        // Read without recovery: a save interrupted during the run is refused, never recovered by the application (P1.4-D1).
        string verified;
        try{verified=ProjectHistory.Hash(JsonSerializer.SerializeToUtf8Bytes(history.ReadWithoutRecovery()));}
        catch(Exception e)when(e is IOException or InvalidDataException or JsonException)
        {throw new ProfileRunException("source-changed","El historial no se puede leer sin modificarlo: "+e.Message+" No se ha escrito nada.",e);}
        if(now.Count!=snapshot.Count||snapshot.Any(p=>now.GetValueOrDefault(p.Key)!=p.Value)||verified!=historySha)
            throw new ProfileRunException("source-changed","El proyecto o su historial cambiaron durante la aplicación. No se ha escrito nada.");
        stage.VerifyContext();
        plan.Options.Probe?.Invoke("verified");
        // Bound to the verified snapshot: a file changed since then is refused here, and after this the transaction itself refuses any
        // file that is no longer exactly these bytes. A concurrent change is never taken as the new original.
        var final=stage.Final();
        token.ThrowIfCancellationRequested();
        // Commit: from here the transaction either completes or rolls back; it is not cancelled half way.
        IReadOnlyList<HistoryStepResult> recorded;
        try{recorded=history.CommitSequence(steps,final,historySha,application.ToString("N"),recover:false);}
        catch(InterruptedSaveException e)
        {throw new ProfileRunException("source-changed","Apareció un guardado interrumpido antes del commit: no se recupera. "+e.Message+" No se ha escrito nada.",e);}
        // Restore points are best effort: the report says whether the application really can be undone as a whole.
        return Report(plan,application,units,recorded) with {Irreversible=Irreversible(session,application.ToString("D"))};
    }

    private static HistoryStep Step(ProfileV2Document d,ProfileUnit unit,ProfileUnitResult result,FileChange[] files,Guid application,HistoryApplication identity,
        string potential,GameProjectSession session)
    {
        var parameters=new Dictionary<string,string>{{ProjectHistory.ProfileApplicationKey,application.ToString("D")},{"ProfileId",d.Id},{"ProfileOperation",unit.Operations[0].Id}};
        // P1.4-D4-D: a declared CRO/CRR mode the run's own configuration does not carry (studio templates) is kept in the journal, as the
        // editors record it (INTEG-CRO-04), so a profile made from this history declares the same one. Never deduced.
        if(!unit.Executor.Grouped&&unit.Operations[0].Cro?.Mode is {} croMode&&(result.Config??unit.Operations[0].Config)[CroPreventiveIntegrity.Key] is null)
            parameters[CroPreventiveIntegrity.Key]=croMode;
        var reads=result.Reads.Select(r=>new HistoryReference("file",r.Relative.Replace('\\','/'),r.Sha256.ToUpperInvariant()));
        if(unit.Executor.Grouped)
        {
            var template=result.Template??throw new InvalidDataException("El motor heredado no devolvió la receta que ejecutó.");
            var capture=HistoryGlobalCapture.Describe(template,result.Seed,session.ProjectRoot,session.GameName,session.Generation);
            var config=(JsonObject)capture.Config.DeepClone();
            config[ProfileIdentitiesKey]=new JsonObject
            {
                ["Stream"]=unit.Stream,
                ["Operations"]=new JsonArray(unit.Operations.Select(o=>(JsonNode)JsonValue.Create(o.Id)!).ToArray()),
                // What the profile declared per operation and the recipe alone does not say: it survives a profile made from this history.
                [DeclaredKey]=new JsonArray(unit.Operations.Select(o=>(JsonNode)new JsonObject
                {
                    ["Omitted"]=new JsonArray(o.Coverage.Omitted.Select(x=>(JsonNode)new JsonObject{["What"]=x.What,["Reason"]=x.Reason}).ToArray()),
                    ["Requires"]=new JsonArray(o.Requires.Select(r=>(JsonNode)JsonValue.Create(r)!).ToArray()),
                    ["Potential"]=o.Reproduction.Potential,
                }).ToArray()),
            };
            var limits=unit.Operations.SelectMany(o=>o.Coverage.Omitted.Select(x=>x.What)).Distinct().ToArray();
            // An embedded stream keeps its recorded seed record as is; a converted recipe records the seed its run used. Its limitations
            // and preconditions are recorded with it, never dropped.
            capture=capture with {Config=config,Rng=unit.Rng,Potential=ProfileOperationRegistry.Min([capture.Potential,potential]),
                Coverage=limits.Length>0?"partial":capture.Coverage,Reason=limits.Length>0?"Limitaciones declaradas por el perfil: "+string.Join(", ",limits)+".":capture.Reason,
                Preconditions=[..capture.Preconditions,..unit.Operations.SelectMany(o=>o.Preconditions).Where(p=>capture.Preconditions.All(c=>c.Ref!=p.Ref||c.Kind!=p.Kind))]};
            var operation=HistoryCapture.Describe(session.ProjectRoot,capture,files)!;
            operation=operation with {ApplicationId=application,Application=identity,OperationId=Guid.ParseExact(unit.Operations[0].Id,"D"),
                Dependencies=[..operation.Dependencies,..reads.Where(r=>operation.Dependencies.All(x=>x.Ref!=r.Ref))]};
            return new HistoryStep("Global Template","Aplicar Global Template · "+template.Name,parameters,files,operation){Template=template,Seed=result.Seed};
        }
        var op=unit.Operations[0];
        // Requirements and mandatory dependencies travel as their own fields (conditions); declared omissions as partial coverage and its
        // reason (limitations). A profile made from this history keeps both and gains no guarantee.
        var capabilities=ProfileOperationRegistry.Default.Find(op.Type)?.Capabilities??[];
        var extraRequires=op.Requires.Where(r=>r!="game:"+d.Target.Family.ToLowerInvariant()&&!capabilities.Contains(r)).ToArray();
        var declared=op.Coverage.Omitted.Select(x=>x.What+": "+x.Reason).ToArray();
        var written=files.Select(f=>new HistoryReference("file",HistoryCapture.Reference(session.ProjectRoot,f.Path),Convert.ToHexString(f.Fingerprint)));
        var described=new HistoryOperation(op.Type,(JsonObject)(result.Config??op.Config).DeepClone(),application,identity)
        {
            OperationId=Guid.ParseExact(op.Id,"D"),Rng=unit.Rng,
            Dependencies=written.Concat(reads).DistinctBy(r=>r.Ref,StringComparer.OrdinalIgnoreCase).OrderBy(r=>r.Ref,StringComparer.Ordinal).ToArray(),
            // What the run needed is kept next to what the profile declared: the record never has fewer conditions than the run used.
            Preconditions=[..op.Preconditions,..result.Preconditions.Where(p=>!op.Preconditions.Any(x=>SamePrecondition(x,p)))],
            Embedded=result.Embedded??op.Embedded.Select(sha=>ProfileV2Legacy.Bytes(d.Embedded[sha])).ToArray(),
            // A partial coverage is the profile's declared one or the editor's own: neither is ever recorded as complete.
            Coverage=declared.Length>0||result.Coverage=="partial"?"partial":op.Coverage.Level,Potential=potential,
            Reason=declared.Length>0?string.Join(" · ",declared)+(result.Reason is {} r?" · "+r:""):result.Reason,
            Requires=extraRequires,DependsOn=op.DependsOn??[],
            // The file and record conditions the profile declared stay conditions when the profile is rebuilt, whatever the edit's contract.
            Mandatory=op.Type=="record.edit"?op.Preconditions.Where(p=>p.Kind is "file" or "record").Distinct().ToArray():[],
        };
        return new HistoryStep(Module,ActionPrefix+op.Title,parameters,files,described){Section=SectionProgress.RouteForOperation(op.Type,described.Config)};
    }

    internal static bool SamePrecondition(HistoryReference a,HistoryReference b)=>a.Kind==b.Kind&&string.Equals(a.Sha256,b.Sha256,StringComparison.OrdinalIgnoreCase)&&
        string.Equals(ProjectFileNames.Identity(a.Ref),ProjectFileNames.Identity(b.Ref),StringComparison.OrdinalIgnoreCase);

    private static ProfileRunReport Report(ProfilePlan plan,Guid application,List<(ProfileUnit Unit,ProfileUnitResult Result,string[] Files,string Potential)> units,
        IReadOnlyList<HistoryStepResult> recorded)
    {
        var d=plan.Document;
        // P1.4-E R03.1: the external inputs are credited by what the engine really read, never by the plan's look at them. Evidence only:
        // nothing here blocks, changes a potential or verifies.
        var inputsMatch=new Dictionary<string,bool?>(plan.InputsMatch,StringComparer.Ordinal);var notesOut=new List<string>(plan.Notes);
        foreach(var u in units)
        {
            if(u.Result.ExternalReads is not {} reads||u.Unit.Operations.Length!=1)continue;
            var op=u.Unit.Operations[0];
            if(!plan.InputsMatch.TryGetValue(op.Id,out bool? planned))continue;
            bool? now=Combine(plan.ProjectInputsMatch.TryGetValue(op.Id,out var inProject)?inProject:null,EffectiveExternal(u.Unit.Executor,op,reads));
            inputsMatch[op.Id]=now;
            if(now==planned)continue;
            // The plan's look at them stays, as what it was: the report's conclusion is the effective one.
            if(planned==false&&notesOut.IndexOf(InputsDifferNote(op.Title)) is int at and >=0)
                notesOut[at]="Al planificar — "+InputsDifferNote(op.Title)+" Las lecturas efectivas del motor prevalecen en este informe.";
            if(now==false)
                notesOut.Add(op.Title+": según las lecturas efectivas del motor, sus entradas externas difieren de las registradas; se aplicó con las mismas reglas y semilla, pero la reproducción exacta no se puede acreditar.");
            else if(now is null)
                notesOut.Add(op.Title+": según las lecturas efectivas del motor, sus entradas externas no se pudieron acreditar; se aplicó con las mismas reglas y semilla, pero la reproducción exacta no se puede acreditar.");
        }
        var reports=units.Select((u,i)=>new ProfileUnitReport(u.Unit.Operations.Select(o=>o.Id).ToArray(),u.Unit.Executor.Grouped?ProfileOperationRegistry.LegacyBlock:u.Unit.Operations[0].Type,
            u.Unit.Stream,recorded[i].Entry.Id.ToString("D"),recorded[i].Record?.InstanceId,recorded[i].Record?.Rng,u.Potential,u.Files,u.Result.Warnings)).ToArray();
        var reasons=new List<string>();
        if(plan.Operations.Count()!=d.Operations.Length)reasons.Add("Selección parcial: "+plan.Operations.Count()+" de "+d.Operations.Length+" operaciones.");
        reasons.AddRange(d.Coverage.Omitted.Select(o=>o.What+": "+o.Reason));
        var limitations=plan.Operations.SelectMany(o=>o.Coverage.Omitted.Select(x=>o.Title+" · "+x.What+": "+x.Reason)).ToList();
        // The coverage of the report is never above that of what ran: a unit is partial when its operation declares it or its editor says so.
        // Coverage and reproduction potential are separate; the reasons are stated once.
        foreach(var u in units)
        {
            string title=u.Unit.Operations[0].Title;
            if(u.Result.Coverage=="partial")
            {
                string why=u.Result.Reason??"El editor no describió toda la operación.";
                limitations.Add(title+" · cobertura: "+why);
                reasons.Add(title+": "+why);
            }
            if(u.Unit.Operations.Any(o=>o.Coverage.Level=="partial"))reasons.Add(title+": cobertura parcial declarada por el perfil.");
        }
        reasons=reasons.Distinct().ToList();
        string[] distinct=limitations.Distinct().ToArray();
        return new(application.ToString("D"),d.Id,d.Integrity.OperationsSha256,plan.Master is {} m&&d.Seed.Scheme==DrSeed.Scheme?DrSeed.Format(m):null,plan.Options.Rom,
            reports,reasons.Count==0?"complete":"partial",reasons,ProfileOperationRegistry.Min(units.Select(u=>u.Potential)),false,distinct,inputsMatch,notesOut);
    }

    // ---- undo and redo of an application --------------------------------------------------------------------------------

    /// <summary>The entries of an application that own its changes (not the per-action rows of a Global Template), in journal order.</summary>
    internal static IReadOnlyList<HistoryEntry> Entries(ProjectHistory history,string applicationId)=>
        history.Read().Entries.Where(e=>e.Parameters.GetValueOrDefault(ProjectHistory.ProfileApplicationKey)==applicationId).ToArray();

    /// <summary>
    /// Undoes a whole application in one transaction: its entries, newest first. Undoing one entry alone stays possible with the ordinary
    /// «Deshacer» (newest first, as always).
    /// </summary>
    internal static IReadOnlyList<HistoryEntry> Undo(GameProjectSession session,string applicationId)
    {
        var entries=Holders(session.History,applicationId,applied:true);
        if(entries.Length==0)throw new InvalidOperationException("La aplicación no tiene cambios vigentes que deshacer.");
        if(Incomplete(session,entries) is {} why)throw new InvalidOperationException(why);
        return RestorePoints.UndoSequence(session.History,session.ProjectRoot,entries,"undo-"+applicationId);
    }
    /// <summary>Redoes an undone application: undoes the entries that undid it, newest first. Files come back; nothing runs again.</summary>
    internal static IReadOnlyList<HistoryEntry> Redo(GameProjectSession session,string applicationId)
    {
        var undos=Holders(session.History,applicationId,applied:false);
        if(undos.Length==0)throw new InvalidOperationException("La aplicación no está deshecha.");
        if(Incomplete(session,undos) is {} why)throw new InvalidOperationException(why);
        return RestorePoints.UndoSequence(session.History,session.ProjectRoot,undos,"redo-"+applicationId);
    }
    /// <summary>Null when every change the application holds now has a complete restore point; otherwise why it cannot be undone at once.</summary>
    internal static string? Irreversible(GameProjectSession session,string applicationId)
    {
        var entries=Holders(session.History,applicationId,applied:true);
        return entries.Length==0?"La aplicación no tiene cambios vigentes.":Incomplete(session,entries);
    }
    private static string? Incomplete(GameProjectSession session,Guid[] entries)
    {
        int missing=entries.Count(id=>!RestorePoints.Complete(session.History.StorageDirectory,id));
        return missing==0?null:"Faltan "+missing+" de "+entries.Length+" puntos de restauración de la aplicación: no se puede deshacer entera y no se deshace a medias.";
    }
    /// <summary>
    /// For each entry of the application, the newest link of its undo chain (the entry, its undo, the undo of that undo...): an odd chain
    /// means the change is in force and its last link holds it; an even one, that it is undone by its last link. Single undos and redos of
    /// one unit, made with the ordinary «Deshacer», are followed the same way. Newest first, as the undos must run.
    /// </summary>
    private static Guid[] Holders(ProjectHistory history,string applicationId,bool applied)
    {
        var all=history.Read().Entries;
        var position=all.Select((e,i)=>(e.Id,i)).ToDictionary(p=>p.Id,p=>p.i);
        var undoneBy=new Dictionary<Guid,Guid>();
        foreach(var e in all)
            if(e.Parameters.TryGetValue("UndoOf",out var raw)&&Guid.TryParse(raw,out var target))undoneBy[target]=e.Id;
        var holders=new List<Guid>();
        foreach(var entry in Entries(history,applicationId))
        {
            Guid last=entry.Id;int links=1;
            while(undoneBy.TryGetValue(last,out var next)){last=next;links++;}
            if(links%2==1==applied)holders.Add(last);
        }
        return holders.OrderByDescending(id=>position[id]).ToArray();
    }
}

/// <summary>
/// The staged copy a run works on. It starts as the project itself, read only; the first write copies the project files (RomFS, ExeFS and
/// ExHeader) into a private temporary folder, and a legacy unit hands over the copy the engine wrote. Only files of the project snapshot
/// exist: adding or removing one is refused. Every temporary folder it created is removed when it is disposed; the project never.
/// </summary>
/// <summary>
/// One resource, one identity. A project holds its ExeFS code as «code.bin» or «.code.bin» (never both), and that physical name is the
/// one every record keeps: the snapshot, the history and the files a commit writes. A reference made on another project, which may hold
/// the other name, finds the same file; nothing is ever renamed or duplicated.
/// </summary>
internal static class ProjectFileNames
{
    internal static bool IsCode(string relative)=>Path.GetFileName(relative) is {} name&&(name.Equals("code.bin",StringComparison.OrdinalIgnoreCase)||name.Equals(".code.bin",StringComparison.OrdinalIgnoreCase));
    private static string Other(string relative)=>Path.Combine(Path.GetDirectoryName(relative)??"",Path.GetFileName(relative).StartsWith('.')?"code.bin":".code.bin");
    /// <summary>The name <paramref name="relative"/> has where <paramref name="has"/> says it exists, or itself.</summary>
    internal static string Resolve(string relative,Func<string,bool> has)
    {
        if(has(relative))return relative;
        string moved=Moved(relative);
        foreach(string name in new[]{IsCode(relative)?Other(relative):relative,moved,IsCode(moved)?Other(moved):moved})if(name!=relative&&has(name))return name;
        return relative;
    }
    private const string Extracted="Extracted";
    /// <summary>
    /// The same file under the other name of its root folder: an extraction made by this application has «RomFS» and «ExeFS», and one made with
    /// other tools «ExtractedRomFS» and «ExtractedExeFS». They are the same resource, so a profile made on one applies on the other.
    /// </summary>
    private static string Moved(string relative)
    {
        int end=relative.IndexOfAny(['/','\\']);if(end<=0)return relative;
        string folder=relative[..end],rest=relative[end..];
        return folder.Equals("RomFS",StringComparison.OrdinalIgnoreCase)||folder.Equals("ExeFS",StringComparison.OrdinalIgnoreCase)?Extracted+folder+rest:Stock(relative);
    }
    private static string Stock(string relative)=>new[]{"ExtractedRomFS","ExtractedExeFS"}.Any(f=>relative.Length>f.Length&&relative[f.Length] is '/' or '\\'&&relative.StartsWith(f,StringComparison.OrdinalIgnoreCase))?relative[Extracted.Length..]:relative;
    internal static bool Same(string a,string b)
    {
        (a,b)=(Stock(a),Stock(b));
        return string.Equals(a,b,StringComparison.OrdinalIgnoreCase)||
            IsCode(a)&&IsCode(b)&&string.Equals(Path.GetDirectoryName(a),Path.GetDirectoryName(b),StringComparison.OrdinalIgnoreCase);
    }
    /// <summary>A reference name with the resource's identity: for comparing references from different projects.</summary>
    internal static string Identity(string reference)=>Stock(reference).Replace('\\','/').Replace("/.code.bin","/code.bin",StringComparison.OrdinalIgnoreCase);
}

internal sealed class ProfileStage:IProfileFiles,IDisposable
{
    internal const string Prefix="DR-profile-run-";
    private readonly string _project;
    private readonly IReadOnlyDictionary<string,string> _original;
    private readonly string[] _folders;
    private readonly Dictionary<string,string> _hashes;
    private readonly List<string> _owned=[];
    private bool _retained;
    private bool _writable;
    private string? _unitRoot;
    private Dictionary<string,string>? _unitHashes;
    private Dictionary<string,byte[]>? _unitBefore;
    internal string Root {get;private set;}

    internal ProfileStage(GameProjectSession session,IReadOnlyDictionary<string,string> snapshot)
    {
        _project=session.ProjectRoot;Root=_project;_original=snapshot;
        _hashes=new(snapshot,StringComparer.OrdinalIgnoreCase);
        _context=Pin(_project,snapshot);
        _folders=[Path.GetRelativePath(_project,session.GameConfiguration.RomFS),Path.GetRelativePath(_project,session.GameConfiguration.ExeFS)];
    }
    internal IReadOnlyCollection<string> Files=>_original.Keys.ToArray();

    /// <summary>
    /// The key of a file: the name the project holds it under (the snapshot's). ExeFS code may be «code.bin» or «.code.bin» but is one
    /// resource: either name finds it, and the engine's copies, which keep it hidden, are read under whichever name they have.
    /// </summary>
    private string Key(string relative)=>ProjectFileNames.Resolve(relative,_original.ContainsKey);
    private static string Physical(string root,string key)=>Path.Combine(root,ProjectFileNames.Resolve(key,r=>File.Exists(Path.Combine(root,r))));
    public bool Exists(string relative)=>_original.ContainsKey(Key(relative))&&File.Exists(Physical(Root,Key(relative)));
    public byte[] Read(string relative)
    {
        relative=Key(relative);
        if(!_original.ContainsKey(relative))throw new FileNotFoundException("El archivo no forma parte del proyecto: "+relative);
        byte[] bytes=File.ReadAllBytes(Physical(Root,relative));
        // Until the stage is a private copy it reads the project: only bytes with the snapshot's fingerprint are accepted.
        if(!_writable&&!string.Equals(ProjectHistory.Hash(bytes),_original[relative],StringComparison.OrdinalIgnoreCase))
            throw new ProfileRunException("source-changed","El archivo "+relative+" cambió durante la aplicación. No se ha escrito nada.");
        return bytes;
    }
    public string? Sha256(string relative)=>_hashes.GetValueOrDefault(Key(relative));
    /// <summary>The name the project gives <paramref name="relative"/>, for the records that mention it.</summary>
    internal string NameOf(string relative)=>Key(relative);

    /// <summary>Writes an existing project file on the stage (never on the project).</summary>
    internal void Write(string relative,byte[] bytes)
    {
        relative=Key(relative);
        if(!_original.ContainsKey(relative))throw new InvalidOperationException("El staging solo modifica archivos existentes del proyecto: "+relative);
        EnsureWritable();
        if(_unitBefore is not null&&!_unitBefore.ContainsKey(relative))_unitBefore[relative]=Read(relative);
        File.WriteAllBytes(Physical(Root,relative),bytes);
        _hashes[relative]=ProjectHistory.Hash(bytes);
    }
    internal string NewWorkspace()
    {
        string folder=Path.Combine(Path.GetTempPath(),Prefix+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);_owned.Add(folder);return folder;
    }
    private void EnsureWritable()
    {
        if(_writable)return;
        string root=Path.Combine(NewWorkspace(),"stage");
        foreach(string relative in _original.Keys)
        {
            string target=Path.Combine(root,relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            // The copy must be the snapshot that was verified, not whatever the project holds now.
            byte[] bytes=File.ReadAllBytes(Physical(Root,relative));
            if(!string.Equals(ProjectHistory.Hash(bytes),_original[relative],StringComparison.OrdinalIgnoreCase))
                throw new ProfileRunException("source-changed","El archivo "+relative+" cambió durante la aplicación. No se ha escrito nada.");
            File.WriteAllBytes(target,bytes);
        }
        Context(root);
        // A unit that began on the project takes its "before" bytes from this verified copy, never from the live project.
        if(_unitRoot is not null&&string.Equals(_unitRoot,_project,StringComparison.OrdinalIgnoreCase))_unitRoot=root;
        Root=root;_writable=true;
    }
    /// <summary>Takes the copy a legacy unit left as the new stage, after checking it has exactly the project's files.</summary>
    internal void Adopt(string root)
    {
        string full=Path.GetFullPath(root);
        if(!_owned.Any(o=>full.StartsWith(Path.GetFullPath(o)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("La copia del motor no pertenece a esta aplicación.");
        var known=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string relative in _original.Keys)
        {
            string path=Physical(full,relative);
            if(!File.Exists(path))throw new InvalidDataException("La receta eliminó un archivo: "+relative);
            known.Add(Path.GetFullPath(path));
        }
        foreach(string folder in _folders)
        {
            string copy=Path.Combine(full,folder);
            if(!Directory.Exists(copy))continue;
            foreach(string file in Directory.EnumerateFiles(copy,"*",SearchOption.AllDirectories))
                if(!known.Contains(Path.GetFullPath(file)))throw new InvalidDataException("La receta añadió un recurso que necesita un instalador específico: "+Path.GetRelativePath(full,file));
        }
        Context(full);
        Root=full;_writable=true;
        foreach(string relative in _original.Keys)_hashes[relative]=ProjectHistory.Hash(File.ReadAllBytes(Physical(Root,relative)));
    }
    /// <summary>
    /// The title's headers at the project root (NCCH header and ExHeader), copied to the stage as read-only context: an installer that
    /// identifies the title by them (Omega Ruby, which shares its code with Alpha Sapphire) reads the same bytes as on the project. They are
    /// not project files of the snapshot, so <see cref="Write"/> refuses them and they are never part of the result.
    /// </summary>
    internal static readonly string[] ContextFiles=["ncchheader.bin","HeaderNCCH0.bin","HeaderNCCH.bin","exheader.bin","DecryptedExHeader.bin"];
    /// <summary>
    /// The headers' fingerprints, pinned with the snapshot: the stage only ever holds those bytes, an installer's reads of them are checked
    /// against them, and the commit refuses if the project's headers are no longer exactly them. A header taken by the snapshot itself is
    /// already a project file and is left out.
    /// </summary>
    private readonly IReadOnlyDictionary<string,string> _context;
    private static Dictionary<string,string> Pin(string project,IReadOnlyDictionary<string,string> snapshot)=>
        ContextFiles.Where(n=>!snapshot.ContainsKey(n)&&File.Exists(Path.Combine(project,n)))
            .ToDictionary(n=>n,n=>ProjectHistory.Hash(File.ReadAllBytes(Path.Combine(project,n))),StringComparer.OrdinalIgnoreCase);
    /// <summary>The pinned SHA-256 of a context header of the stage, or null when it is not one.</summary>
    internal string? ContextSha256(string name)=>_context.GetValueOrDefault(name);
    private void Context(string root)
    {
        foreach(var (name,sha) in _context)
        {
            string target=Path.Combine(root,name);
            byte[] bytes=File.Exists(target)?File.ReadAllBytes(target):File.ReadAllBytes(Path.Combine(_project,name));
            if(!string.Equals(ProjectHistory.Hash(bytes),sha,StringComparison.OrdinalIgnoreCase))
                throw new ProfileRunException("source-changed","La cabecera "+name+" cambió durante la aplicación. No se ha escrito nada.");
            if(!File.Exists(target))File.WriteAllBytes(target,bytes);
        }
    }
    /// <summary>Refuses when the project's headers are no longer the pinned ones (changed, removed or added).</summary>
    internal void VerifyContext()
    {
        var now=Pin(_project,_original);
        if(now.Count!=_context.Count||_context.Any(p=>!string.Equals(now.GetValueOrDefault(p.Key),p.Value,StringComparison.OrdinalIgnoreCase)))
            throw new ProfileRunException("source-changed","Las cabeceras del título cambiaron durante la aplicación. No se ha escrito nada.");
    }
    internal void BeginUnit(){_unitRoot=Root;_unitHashes=new(_hashes,StringComparer.OrdinalIgnoreCase);_unitBefore=new(StringComparer.OrdinalIgnoreCase);}
    /// <summary>The files this unit changed, with their bytes before and after it.</summary>
    internal IReadOnlyList<(string Relative,byte[] Before,byte[] After)> EndUnit()
    {
        var changes=new List<(string,byte[],byte[])>();
        foreach(string relative in _original.Keys.Order(StringComparer.OrdinalIgnoreCase))
        {
            if(_hashes[relative]==_unitHashes![relative])continue;
            byte[] before=_unitBefore!.TryGetValue(relative,out var b)?b:File.ReadAllBytes(Physical(_unitRoot!,relative));
            // The bytes a unit started from are the ones the stage held then (the snapshot's for the first unit).
            if(!string.Equals(ProjectHistory.Hash(before),_unitHashes![relative],StringComparison.OrdinalIgnoreCase))
                throw new ProfileRunException("source-changed","El archivo "+relative+" cambió durante la aplicación. No se ha escrito nada.");
            changes.Add((relative,before,Read(relative)));
        }
        _unitBefore=null;_unitHashes=null;_unitRoot=null;
        return changes;
    }
    /// <summary>
    /// The changes of the whole run, from the project's bytes to the stage's. Each original is read once and must have the fingerprint of
    /// the snapshot the run started from; <see cref="FileTransaction"/> then refuses to replace a file that no longer has those bytes.
    /// </summary>
    internal IReadOnlyList<FileChange> Final()=>_original.Keys.Where(r=>_hashes[r]!=_original[r]).Order(StringComparer.OrdinalIgnoreCase)
        .Select(r=>new FileChange(Path.Combine(_project,r),Verified(Path.Combine(_project,r),r),Read(r))).ToArray();
    private byte[] Verified(string path,string relative)
    {
        byte[] bytes=File.ReadAllBytes(path);
        if(!string.Equals(ProjectHistory.Hash(bytes),_original[relative],StringComparison.OrdinalIgnoreCase))
            throw new ProfileRunException("source-changed","El archivo "+relative+" cambió durante la aplicación. No se ha escrito nada.");
        return bytes;
    }
    /// <summary>Makes the stage a private, verified copy (before a unit that reads it out of process).</summary>
    internal void Materialize()=>EnsureWritable();

    /// <summary>
    /// Keeps the stage's own temporary folders on disk (never the project): an external process given the stage may still be using them
    /// (P1.4-D4-B R03.2). Returns their paths for the diagnostic.
    /// </summary>
    internal IReadOnlyList<string> Retain()
    {
        _retained=true;
        string temp=Path.Combine(Path.GetFullPath(Path.GetTempPath()),Prefix);
        return _owned.Select(Path.GetFullPath).Where(f=>f.StartsWith(temp,StringComparison.OrdinalIgnoreCase)&&Directory.Exists(f)).ToArray();
    }
    public void Dispose()
    {
        if(_retained)return;
        string temp=Path.GetFullPath(Path.GetTempPath());
        foreach(string folder in _owned)
        {
            string full=Path.GetFullPath(folder);
            // Only our own uniquely named temporary folders; never the project.
            if(!full.StartsWith(Path.Combine(temp,Prefix),StringComparison.OrdinalIgnoreCase))continue;
            try{if(Directory.Exists(full))Directory.Delete(full,true);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}

/// <summary>
/// The legacy engine block executor (P1.4-C2): one shared stream — the whole converted recipe, or one embedded stream — rebuilt as the
/// Global Template v1 recipe it came from and run by the original engine (headless Batch bridge) on the stage, with the stream's exact
/// seed. The base manual phase therefore runs inside the engine pass, before its finalizers, exactly as the recipe does.
/// </summary>
internal sealed class ProfileLegacyExecutor:ProfileOperationExecutor
{
    internal override IReadOnlyCollection<string> Types=>ProfileV2Legacy.LegacyTypes;
    internal override bool Grouped=>true;
    internal override string? Compatibility(ProfileV2Document d,IReadOnlyList<ProfileV2Operation> unit,ProfileTarget target,GameProjectSession session)
    {
        if(target.Generation is not (6 or 7))return "El motor heredado requiere Gen6 o Gen7.";
        if(session.GameConfiguration.Limits.Expanded)return BatchRomExecution.ExpandedNotice;
        if(!File.Exists(BatchRomExecution.RunnerPath))return "Falta el motor heredado (LegacyBatch/pk3DS.WinForms.exe).";
        GlobalTemplateDocument template;
        try{template=ProfileV2Converter.Recipe(d,unit).Template;}
        catch(ProfileV2Exception e){return "El flujo heredado no se puede reconstruir como receta: "+e.Message;}
        // Strict dependencies: the embedded copy or a local file with the declared SHA-256; never another file.
        return RecipeDependencies.StrictProblem(template,session.ProjectRoot) is {} missing?"Dependencia no disponible con su huella: "+missing:null;
    }
    internal override async Task<ProfileUnitResult> ExecuteAsync(ProfileUnitContext context,CancellationToken token)
    {
        var (_,template)=ProfileV2Converter.Recipe(context.Document,context.Operations);
        // The engine and its preflight see the state the earlier units left: a private, verified copy opened as a project.
        context.Stage.Materialize();
        GameProjectSession staged;
        try{staged=GameProjectSession.Open(context.Stage.Root,recoverInterruptedSave:false);}
        catch(Exception e)when(e is not OperationCanceledException)
        {throw new ProfileRunException("engine-preflight","El estado que dejan las operaciones anteriores no se puede abrir como proyecto: "+e.Message+" No se ha escrito nada.",e);}
        token.ThrowIfCancellationRequested();
        string workspace=context.Stage.NewWorkspace();
        var run=await new GlobalTemplateApplication(context.Session).RunEngineAsync(template,workspace,context.Stage.Root,
            context.LegacySeed??throw new InvalidOperationException("Un flujo heredado necesita su semilla."),context.Report,null,token,strict:true,checkOn:staged);
        context.Stage.Adopt(run.Stage);
        return new(){Template=template,Seed=run.Seed,Warnings=run.Warnings,Potential="seeded",Reason=HistoryCapture.SharedGenerator};
    }
}
