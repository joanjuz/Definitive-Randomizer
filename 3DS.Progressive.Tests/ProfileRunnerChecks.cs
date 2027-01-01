using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core;
using pk3DS.Core.Randomizers;
using pk3DS.Core.Structures.PersonalInfo;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

/// <summary>
/// Profile V2 runner (P1.4-C2): planning, synthetic modern executors, transactions with Historial V3, undo/redo of an application, and the
/// legacy engine block compared with the original Global Template engine on synthetic projects. No ROM, not in game.
/// </summary>
internal static class ProfileRunnerChecks
{
    private static readonly DateTime Now=new(2026,12,8,12,0,0,DateTimeKind.Utc);
    private static string G(int n)=>new Guid(n,0x0C2C,0x4C02,[0x80,0x22,0,0,0,0,0,7]).ToString("D");
    private static string Rel(Fixture f,string path)=>Path.GetRelativePath(f.Root,path).Replace('\\','/');
    private static string Banner="ExeFS/banner.bin",Header="ExeFS/header.bin";

    // ---- synthetic executors (tests only: never registered in ProfileExecutorRegistry.Default) ------------------------------

    private static int _static=7;
    private static bool _registered;
    private static void RegisterStatic()
    {
        if(_registered)return;_registered=true;
        RngScope.Register(new RngStaticState("tests.profile-runner",()=>_static,mode=>{if(mode==RngStaticMode.Reset)_static=0;},state=>_static=(int)state));
    }

    /// <summary>Writes <c>count</c> bytes of <c>target</c>: drawn from the scoped generator (random types) or the fixed <c>value</c>.</summary>
    private sealed class Synthetic(params string[] types):ProfileOperationExecutor
    {
        internal readonly List<string> Ran=[];
        internal string? FailOn,ExternalOn,CancelOn;
        internal CancellationTokenSource? Cancel;
        internal override IReadOnlyCollection<string> Types=>types;
        internal override string? ConfigProblem(ProfileV2Operation op)=>op.Config["target"] is JsonValue?null:"La operación sintética necesita target.";
        internal override IReadOnlyCollection<string>? MayWrite(ProfileV2Operation op,GameProjectSession session)=>[Target(op)];
        internal override bool? Precondition(IProfileFiles files,ProfileV2Operation op,HistoryReference p)=>
            p.Kind=="record"?string.Equals(files.Sha256(p.Ref.Split('#')[0].Replace('/','\\')),p.Sha256,StringComparison.OrdinalIgnoreCase):null;
        internal static string Target(ProfileV2Operation op)=>op.Config["target"]!.GetValue<string>().Replace('/','\\');
        internal override ProfileUnitResult Execute(ProfileUnitContext c)
        {
            var op=c.Operation;Ran.Add(op.Id);
            byte[] bytes=c.Stage.Read(Target(op));int count=op.Config["count"]?.GetValue<int>()??16;
            for(int i=0;i<count;i++)bytes[i]=op.Rng.Mode=="none"?(byte)op.Config["value"]!.GetValue<int>():(byte)Util.Rand.Next(256);
            _static=12345;
            c.Stage.Write(Target(op),bytes);
            if(ExternalOn==op.Id)File.WriteAllBytes(Path.Combine(c.Session.ProjectRoot,Target(op)),bytes);
            if(CancelOn==op.Id)Cancel!.Cancel();
            if(FailOn==op.Id)throw new InvalidOperationException("Fallo sintético después de escribir en el staging.");
            return new(){Potential="exact"};
        }
    }

    private static ProfileV2Operation Op(int n,string type,string mode,string target,HistoryRngRecord? seed=null,int value=0,string? potential=null)=>
        new(G(n),type,OperationTypeRegistry.Get(type).Algorithm,"Operación "+n,new JsonObject{["target"]=target,["value"]=value},new(mode,seed),[],["game:usum"],[],[],[],
            new("complete",[]),new(potential??(type=="moves.randomize"||mode=="none"?"exact":"seeded")),"");
    private static ProfileV2Document Doc(ProfileV2Seed seed,params ProfileV2Operation[] ops)=>ProfileV2.Read(ProfileV2.Write(new ProfileV2Document(ProfileV2.Format,ProfileV2.Version,G(1000),
        "Perfil del runner","","","2026-12-08T12:00:00Z","2026-12-08T12:00:00Z",new("Definitive Randomizer","1.1.0-preview.5"),new("3ds","USUM",7,["US","UM"]),
        new("1.1.0-preview.5",[]),seed,ops,new(),new("complete",[]),new("none"),new("profile-v2"),[],new("","",""))));
    private static readonly ProfileV2Seed PerRun=new(DrSeed.Scheme,ProfileV2.PerRun);

    private static Fixture Project(GameVersion version)
    {
        var f=new Fixture(version);ModuleChecks.CreateArchives(f);GlobalApplicationChecks.PrepareOpenable(f);return f;
    }
    private static Dictionary<string,string> Files(Fixture f)=>GlobalTemplateApplication.Snapshot(f.Session);
    private static string HistorySha(Fixture f)=>ProjectHistory.Hash(JsonSerializer.SerializeToUtf8Bytes(f.Session.History.Read()));
    private static bool Same(Dictionary<string,string> a,Dictionary<string,string> b)=>a.Count==b.Count&&a.All(p=>b.GetValueOrDefault(p.Key)==p.Value);
    private static int Workspaces()=>Directory.Exists(Path.GetTempPath())?Directory.EnumerateDirectories(Path.GetTempPath(),ProfileStage.Prefix+"*").Count():0;
    private static async Task<string?> Code(Func<Task> run)
    {
        try{await run();return null;}
        catch(ProfileRunException e){return e.Code;}
        catch(OperationCanceledException){return "cancelled";}
    }
    private static bool Has(ProfilePlan plan,string code)=>plan.Problems.Any(p=>p.Code==code);
    /// <summary>Appended to a check's name: the plan's problems, so a failure says why.</summary>
    private static string Why(ProfilePlan plan)=>plan.Executable?"":" ["+string.Join(" · ",plan.Problems.Select(p=>p.Code+": "+p.Message))+"]";
    private static byte[] Bytes(Fixture f,string relative)=>File.ReadAllBytes(Path.Combine(f.Root,relative.Replace('/','\\')));

    internal static async Task Run(Action<bool,string> check,Action<Action,string> reject,string? only=null)
    {
        using var state=new TestState();
        RegisterStatic();
        (string Name,Func<Task> Run)[] parts=[("planning",()=>{Registry(check);Planning(check);return Task.CompletedTask;}),("modern",()=>Modern(check)),("transactions",()=>Transactions(check)),("legacy",()=>Legacy(check)),("review",()=>Review(check))];
        if(only is not null&&parts.All(p=>p.Name!=only))throw new ArgumentException("Parte desconocida: "+only);
        foreach(var part in parts.Where(p=>only is null||p.Name==only)){var clock=System.Diagnostics.Stopwatch.StartNew();await part.Run();Console.WriteLine($"  {part.Name}: {clock.Elapsed.TotalSeconds:0} s");}
    }

    /// <summary>Writes fixed bytes into one project file of the stage (a test executor bound to a deterministic type).</summary>
    private sealed class Put(byte[] bytes):ProfileOperationExecutor
    {
        internal override IReadOnlyCollection<string> Types=>["personal.modify"];
        internal override string? ConfigProblem(ProfileV2Operation op)=>op.Config["target"] is JsonValue?null:"Falta target.";
        internal override IReadOnlyCollection<string>? MayWrite(ProfileV2Operation op,GameProjectSession session)=>[Synthetic.Target(op)];
        internal override ProfileUnitResult Execute(ProfileUnitContext c){c.Stage.Write(Synthetic.Target(c.Operation),bytes);return new(){Potential="exact"};}
    }
    private static ProfileV2Document Reseal(ProfileV2Document d)=>ProfileV2.Read(ProfileV2.Write(d));
    private static ProfileV2Document Edit(ProfileV2Document d,string type,Func<ProfileV2Operation,ProfileV2Operation> edit)=>
        Reseal(d with {Operations=d.Operations.Select(o=>o.Type==type?edit(o):o).ToArray()});
    private static ProfileV2Document FromGt(JsonNode root)=>ProfileV2Converter.FromGlobalTemplate(Encoding.UTF8.GetBytes(root.ToJsonString()),new(Now,AppVersion:"1.1.0-preview.5")).Document;
    private static ProfileV2Document FromHistory(Fixture f)=>ProfileV2FromHistory.FromProject(f.Session.History,new(Now,"Desde el historial",ProfileId:Guid.NewGuid(),AppVersion:"1.1.0-preview.5")).Document;

    // ---- coordinator review (R01–R06) ----------------------------------------------------------------------------------

    private static async Task Review(Action<bool,string> check)
    {
        await Requirements(check);
        await StrictDependencies(check);
        await ReadOnlyPlanning(check);
        await Concurrency(check);
        await StagedPreflight(check);
        await Fidelity(check);
        await Reversibility(check);
        await Precisions(check);
    }

    // Final precisions: R03.1 (only validated units run), R03.2 (static preconditions on the real snapshot), R04.1 (A → B → A).
    private static async Task Precisions(Action<bool,string> check)
    {
        var executors=Base.With(new Synthetic("moves.randomize","trainers.randomize"));
        using(var f=Project(GameVersion.USUM))
        {
            var d=Doc(PerRun,Op(1,"moves.randomize","derived",Banner),Op(2,"trainers.randomize","derived",Header));
            var plan=ProfileRunner.Plan(d,f.Session,new(){Master=5},executors);
            // Same id, other configuration, the original document kept.
            var swapped=plan.Units.Select((u,i)=>i==1?u with {Operations=[u.Operations[0] with {Config=new JsonObject{["target"]=Banner,["value"]=9}}]}:u).ToArray();
            var before=Files(f);string journal=HistorySha(f);
            check(await Code(()=>ProfileRunner.ExecuteAsync(plan with {Units=swapped},f.Session))=="plan-altered"&&Same(before,Files(f))&&journal==HistorySha(f),
                "R03_1_SwappedOperationWithSameIdRefused");
            var forged=plan with {Units=swapped};forged=forged with {Fingerprint=ProfileRunner.Fingerprint(forged)};
            check(await Code(()=>ProfileRunner.ExecuteAsync(forged,f.Session))=="plan-stale"&&Same(before,Files(f))&&journal==HistorySha(f),
                "R03_1_ForgedPlanNeverRunsItsOwnUnits");
        }
        using(var f=Project(GameVersion.USUM))
        {
            // A static record precondition, broken between the second planning and the snapshot the stage starts from.
            string bannerPath=Path.Combine(f.Root,Banner.Replace('/','\\'));byte[] foreign=Enumerable.Repeat((byte)0x44,64).ToArray();
            var guarded=Doc(PerRun,Op(2,"trainers.randomize","derived",Header) with {Preconditions=[new("record",Banner+"#0",ProjectHistory.Hash(Bytes(f,Banner)))]});
            var plan=ProfileRunner.Plan(guarded,f.Session,new(){Master=5,Probe=s=>{if(s=="replanned")File.WriteAllBytes(bannerPath,foreign);}},executors);
            string headerSha=Files(f)[Header.Replace('/','\\')],journal=HistorySha(f);
            check(plan.Executable&&await Code(()=>ProfileRunner.ExecuteAsync(plan,f.Session))=="precondition-failed"&&File.ReadAllBytes(bannerPath).SequenceEqual(foreign)&&
                  Files(f)[Header.Replace('/','\\')]==headerSha&&journal==HistorySha(f),"R03_2_StaticPreconditionBoundToSnapshot");
        }
        using(var f=Project(GameVersion.USUM))
        {
            // A → B → A: no net change, but two entries that say the file held A.
            string bannerPath=Path.Combine(f.Root,Banner.Replace('/','\\'));byte[] a=Bytes(f,Banner);byte[] foreign=Enumerable.Repeat((byte)0x55,64).ToArray();
            var back=Base.With(new Synthetic("moves.randomize")).With(new Put(a));
            var d=Doc(PerRun,Op(1,"moves.randomize","derived",Banner),Op(2,"personal.modify","none",Banner));
            var plan=ProfileRunner.Plan(d,f.Session,new(){Master=5},back);
            string journal=HistorySha(f);
            f.Session.History.BeforeCommit=()=>{File.WriteAllBytes(bannerPath,foreign);journal=HistorySha(f);};
            string failure;try{await ProfileRunner.ExecuteAsync(plan,f.Session);failure="none";}catch(Exception e){failure=e.GetType().Name;}
            f.Session.History.BeforeCommit=null;
            check(failure!="none"&&File.ReadAllBytes(bannerPath).SequenceEqual(foreign)&&journal==HistorySha(f),"R04_1_NetZeroFileChangedBeforeCommitRefused ("+failure+")");
            File.WriteAllBytes(bannerPath,a);
            var written=File.GetLastWriteTimeUtc(bannerPath);
            plan=ProfileRunner.Plan(d,f.Session,new(){Master=5},back);
            string? ran=plan.Executable?await Code(()=>ProfileRunner.ExecuteAsync(plan,f.Session)):"blocked";
            var entries=f.Session.History.Read().Entries.Where(e=>e.Parameters.ContainsKey(ProjectHistory.ProfileApplicationKey)).ToArray();
            check(ran is null&&entries.Length==2&&Bytes(f,Banner).SequenceEqual(a)&&File.GetLastWriteTimeUtc(bannerPath)==written,"R04_1_NetZeroFileHeldNotRewritten"+Why(plan)+" "+ran);
            // Undoing it is the same case: the file is held, not rewritten.
            var report=entries[0].Parameters[ProjectHistory.ProfileApplicationKey];
            f.Session.History.BeforeCommit=()=>File.WriteAllBytes(bannerPath,foreign);
            bool refused;try{ProfileRunner.Undo(f.Session,report);refused=false;}catch(Exception){refused=true;}
            f.Session.History.BeforeCommit=null;
            check(refused&&File.ReadAllBytes(bannerPath).SequenceEqual(foreign),"R04_1_NetZeroUndoRefusesConcurrentChange");
        }
        using(var f=Project(GameVersion.USUM))
        {
            // The "before" bytes of a unit that begins on the project (the first legacy unit) come from the verified copy.
            string bannerPath=Path.Combine(f.Root,Banner.Replace('/','\\'));byte[] a=Bytes(f,Banner);
            using var stage=new ProfileStage(f.Session,Files(f));
            stage.BeginUnit();stage.Materialize();
            File.WriteAllBytes(bannerPath,Enumerable.Repeat((byte)0x66,64).ToArray());
            string engine=Path.Combine(stage.NewWorkspace(),"engine");
            foreach(string file in Directory.EnumerateFiles(stage.Root,"*",SearchOption.AllDirectories))
            {
                string target=Path.Combine(engine,Path.GetRelativePath(stage.Root,file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(file,target);
            }
            File.WriteAllBytes(Path.Combine(engine,Banner.Replace('/','\\')),Enumerable.Repeat((byte)0x77,64).ToArray());
            stage.Adopt(engine);
            var change=stage.EndUnit().Single();
            check(change.Before.SequenceEqual(a),"R04_1_LegacyBeforeBytesFromVerifiedCopy");
        }
    }

    // R01: a legacy requirement is delegated only when the recipe itself enforces it.
    private static async Task Requirements(Action<bool,string> check)
    {
        using var f=Project(GameVersion.USUM);
        var profile=Convert(Recipe(f,"USUM",manual:true));
        var extra=Edit(profile,ProfileOperationRegistry.LegacyBlock,o=>o with {Requires=[..o.Requires,"patch:nature-mints"]});
        string block=extra.Operations.Single(o=>o.Type==ProfileOperationRegistry.LegacyBlock).Id;
        var unknown=ProfileRunner.Plan(extra,f.Session,new(){LegacyDraw=1});
        var unmet=ProfileRunner.Plan(extra,f.Session,new(){LegacyDraw=1,Capabilities=_=>false});
        var met=ProfileRunner.Plan(extra,f.Session,new(){LegacyDraw=1,Capabilities=r=>r=="patch:nature-mints"?true:null});
        check(unknown.Problems.Any(p=>p.Code=="requirement-unverifiable"&&p.Operation==block)&&unmet.Problems.Any(p=>p.Code=="requirement-unmet"&&p.Operation==block)&&met.Executable,
            "R01_LegacyRequirementNotEnforcedByEngineIsChecked");
        var other=Edit(profile,ProfileOperationRegistry.LegacyBlock,o=>o with {Requires=[..o.Requires,"capability:runner-unknown"]});
        check(Has(ProfileRunner.Plan(other,f.Session,new(){LegacyDraw=1,Capabilities=r=>r=="patch:nature-mints"?true:null}),"requirement-unverifiable"),
            "R01_UnknownLegacyRequirementBlocks");
        // The Player Level Caps installer of a playercaps manual operation: enforced by the recipe itself, so delegated.
        var root=JsonNode.Parse(Recipe(f,"USUM",manual:true).ToJson())!.AsObject();
        root["ProgressiveApp"]!["ManualEdits"]!["Operations"]!.AsArray().Add(new JsonObject{["Kind"]="playercaps",["Key"]="playercaps:1",
            ["Payload"]=JsonNode.Parse("{\"Table\":{\"Entries\":[{\"Label\":\"x\",\"Kind\":0,\"FlagOffset\":16,\"FlagBit\":8,\"Cap\":15}]}}")});
        var caps=FromGt(root);
        var capsOp=caps.Operations.Single(o=>o.Type==ProfileOperationRegistry.LegacyManual);
        var capsPlan=ProfileRunner.Plan(caps,f.Session,new(){LegacyDraw=1});
        check(capsOp.Requires.Contains("patch:player-level-caps")&&!capsPlan.Problems.Any(p=>p.Code.StartsWith("requirement-",StringComparison.Ordinal))&&
              capsPlan.Notes.Any(n=>n.Contains("patch:player-level-caps",StringComparison.Ordinal)&&n.Contains("impone la propia receta",StringComparison.Ordinal)),
            "R01_RequirementEnforcedByEngineDelegated"+Why(capsPlan));
        await Task.CompletedTask;
    }

    // R02: dependencies only with their declared SHA-256.
    private static async Task StrictDependencies(Action<bool,string> check)
    {
        using var f=Project(GameVersion.USUM);
        const string text="runner,dependency\n1,2\n";string sha=ProjectHistory.Hash(Encoding.UTF8.GetBytes(text));
        string local=Path.Combine(f.Root,"runner-extra.txt");
        ProfileV2Document With(bool embedded)
        {
            var root=JsonNode.Parse(Recipe(f,"USUM",manual:false).ToJson())!.AsObject();
            var asset=new JsonObject{["FileName"]="runner-extra.txt",["Sha256"]=sha};
            if(embedded)asset["Content"]=text;
            root["Assets"]=new JsonArray(asset);
            return FromGt(root);
        }
        var inside=With(true);var outside=With(false);
        var plan=ProfileRunner.Plan(inside,f.Session,new(){LegacyDraw=3});
        string? ran=plan.Executable?await Code(()=>ProfileRunner.ExecuteAsync(plan,f.Session)):"blocked";
        check(ran is null,"R02_EmbeddedContentUsed"+Why(plan)+" "+ran);
        check(Has(ProfileRunner.Plan(outside,f.Session,new(){LegacyDraw=3}),"executor-incompatible"),"R02_MissingExternalDependencyBlocks");
        File.WriteAllText(local,"runner,dependency\n9,9\n");
        check(Has(ProfileRunner.Plan(outside,f.Session,new(){LegacyDraw=3}),"executor-incompatible"),"R02_DifferentExternalDependencyBlocks");
        File.WriteAllText(local,text);
        var same=ProfileRunner.Plan(outside,f.Session,new(){LegacyDraw=3});
        File.WriteAllText(local,"runner,dependency\n9,9\n");
        var before=Files(f);
        check(same.Executable&&await Code(()=>ProfileRunner.ExecuteAsync(same,f.Session))=="plan-stale"&&Same(before,Files(f)),"R02_DependencyChangedAfterPlanningBlocks");
        File.WriteAllText(local,text);
        same=ProfileRunner.Plan(outside,f.Session,new(){LegacyDraw=3});
        check(same.Executable&&await Code(()=>ProfileRunner.ExecuteAsync(same,f.Session)) is null,"R02_IdenticalExternalFileUsed"+Why(same));
        // The Global Template keeps its old rule: a different local file only warns, and its preview still runs.
        File.WriteAllText(local,"runner,dependency\n9,9\n");
        var gtRoot=JsonNode.Parse(Recipe(f,"USUM",manual:false).ToJson())!.AsObject();
        gtRoot["Assets"]=new JsonArray(new JsonObject{["FileName"]="runner-extra.txt",["Sha256"]=sha});
        var gt=GlobalTemplateDocument.Parse(gtRoot.ToJsonString(),"USUM",7);
        f.Session.RefreshPersonalAfterExternalEdit();f.Session.GameConfiguration.InitializeMoves();
        using var preview=await new GlobalTemplateApplication(f.Session).PreviewAsync(gt);
        check(preview.Warnings.Count>0,"R02_GlobalTemplateBehaviourUnchanged");
    }

    // R03: planning reads only; execution revalidates everything and refuses another plan or project.
    private static async Task ReadOnlyPlanning(Action<bool,string> check)
    {
        var executors=Base.With(new Synthetic("moves.randomize","trainers.randomize"));
        var a=Op(1,"moves.randomize","derived",Banner);var b=Op(2,"trainers.randomize","derived",Header);
        using var f=Project(GameVersion.USUM);
        string journal=f.Session.History.ExtensionPath[..^".v3.json".Length]+".json",pending=journal+".pending";
        Directory.CreateDirectory(pending);
        var before=Files(f);
        var blocked=ProfileRunner.Plan(Doc(PerRun,a),f.Session,new(){Master=1},executors);
        check(Has(blocked,"history-unavailable")&&Directory.Exists(pending)&&!File.Exists(journal)&&Same(before,Files(f)),"R03_InterruptedSaveRefusedWithoutRecovering");
        Directory.Delete(pending);
        // A static record precondition is checked again when the plan runs.
        var guarded=Doc(PerRun,b with {Preconditions=[new("record",Banner+"#0",ProjectHistory.Hash(Bytes(f,Banner)))]});
        var plan=ProfileRunner.Plan(guarded,f.Session,new(){Master=1},executors);
        File.WriteAllBytes(Path.Combine(f.Root,Banner.Replace('/','\\')),Enumerable.Repeat((byte)0x33,64).ToArray());
        check(plan.Executable&&plan.CheckedFiles.Count==0&&await Code(()=>ProfileRunner.ExecuteAsync(plan,f.Session))=="plan-stale","R03_StaticRecordPreconditionRevalidated");
        // Altered plans and plans of another project.
        plan=ProfileRunner.Plan(Doc(PerRun,a,b),f.Session,new(){Master=1},executors);
        check(await Code(()=>ProfileRunner.ExecuteAsync(plan with {Units=plan.Units.Reverse().ToArray()},f.Session))=="plan-altered"&&
              await Code(()=>ProfileRunner.ExecuteAsync(plan with {Document=Doc(PerRun,b,a)},f.Session))=="plan-altered"&&
              await Code(()=>ProfileRunner.ExecuteAsync(plan with {Master=2},f.Session))=="plan-altered","R03_AlteredPlanRefused");
        using(var other=Project(GameVersion.USUM))
        {
            var untouched=Files(other);
            check(await Code(()=>ProfileRunner.ExecuteAsync(plan,other.Session))=="plan-mismatch"&&Same(untouched,Files(other)),"R03_PlanOfAnotherProjectRefused");
        }
        using(var xy=Project(GameVersion.XY))
            check(await Code(()=>ProfileRunner.ExecuteAsync(plan,xy.Session)) is "plan-mismatch","R03_PlanMovedToIncompatibleTargetRefused");
        // A profile limited to one game of the family cannot be checked on a project that only knows its family.
        var limited=Reseal(Doc(PerRun,a) with {Target=new("3ds","USUM",7,["UM"])});
        check(Has(ProfileRunner.Plan(limited,f.Session,new(){Master=1},executors),"target-unverifiable"),"R03_SingleGameProfileNotRunOnTheFamily");
        check(ProfileRunner.Plan(Doc(PerRun,a,b),f.Session,new(){Master=1},executors) is {Executable:true} ok&&await Code(()=>ProfileRunner.ExecuteAsync(ok,f.Session)) is null,
            "R03_UnchangedPlanRuns");
    }

    // R04: a change made between the checks and the commit is refused, never overwritten.
    private static async Task Concurrency(Action<bool,string> check)
    {
        var executors=Base.With(new Synthetic("moves.randomize","trainers.randomize"));
        var d=Doc(PerRun,Op(1,"moves.randomize","derived",Banner),Op(2,"trainers.randomize","derived",Header));
        using var f=Project(GameVersion.USUM);
        string bannerPath=Path.Combine(f.Root,Banner.Replace('/','\\')),headerPath=Path.Combine(f.Root,Header.Replace('/','\\'));
        byte[] foreign=Enumerable.Repeat((byte)0x5A,64).ToArray();
        string journal=HistorySha(f);
        var plan=ProfileRunner.Plan(d,f.Session,new(){Master=4,Probe=s=>{if(s=="verified")File.WriteAllBytes(bannerPath,foreign);}},executors);
        check(await Code(()=>ProfileRunner.ExecuteAsync(plan,f.Session))=="source-changed"&&File.ReadAllBytes(bannerPath).SequenceEqual(foreign)&&journal==HistorySha(f),
            "R04_ChangeAfterVerificationRefusedAndKept");
        var before=Files(f);
        plan=ProfileRunner.Plan(d,f.Session,new(){Master=4},executors);
        // A missing journal is created empty before the transaction (as a single commit does): compare its entries.
        f.Session.History.BeforeCommit=()=>{File.WriteAllBytes(headerPath,foreign);journal=HistorySha(f);};
        string failure;try{await ProfileRunner.ExecuteAsync(plan,f.Session);failure="none";}catch(Exception e){failure=e.GetType().Name;}
        f.Session.History.BeforeCommit=null;
        var now=Files(f);
        check(failure!="none"&&File.ReadAllBytes(headerPath).SequenceEqual(foreign)&&now[Banner.Replace('/','\\')]==before[Banner.Replace('/','\\')]&&journal==HistorySha(f),
            $"R04_ChangeBeforeTransactionRefusedAndKept ({failure}; header kept {File.ReadAllBytes(headerPath).SequenceEqual(foreign)}, banner {now[Banner.Replace('/','\\')]==before[Banner.Replace('/','\\')]}, journal {journal==HistorySha(f)})");
        // The same for a block undo.
        var (report,_)=await Apply(d,new(){Master=4},executors,f);
        journal=HistorySha(f);var applied=Files(f);
        f.Session.History.BeforeCommit=()=>File.WriteAllBytes(bannerPath,foreign);
        bool refused;try{ProfileRunner.Undo(f.Session,report.ApplicationId);refused=false;}catch(Exception){refused=true;}
        f.Session.History.BeforeCommit=null;
        check(refused&&File.ReadAllBytes(bannerPath).SequenceEqual(foreign)&&Files(f)[Header.Replace('/','\\')]==applied[Header.Replace('/','\\')]&&journal==HistorySha(f),
            "R04_UndoRefusesConcurrentChangeAndKeepsIt");
    }

    // R05: the legacy engine's preflight checks the stage the earlier units leave.
    private static async Task StagedPreflight(Action<bool,string> check)
    {
        using var source=Project(GameVersion.USUM);
        var gt=Recipe(source,"USUM",manual:true,onlyManual:true);
        var app=new GlobalTemplateApplication(source.Session);
        using(var p=await app.PreviewAsync(gt))app.Apply(p);
        var history=FromHistory(source);
        string personal=Rel(source,source.PersonalPath);
        var put=Op(9,"personal.modify","none",personal);
        var mixed=Reseal(history with {Operations=[put,..history.Operations]});
        using(var target=Project(GameVersion.USUM))
        {
            // The project is unusable until the earlier unit puts its file back: the engine works only if it sees the stage.
            byte[] good=File.ReadAllBytes(target.PersonalPath);
            File.WriteAllBytes(target.PersonalPath,new byte[256]);
            var plan=ProfileRunner.Plan(mixed,target.Session,new(),Base.With(new Put(good)));
            string? ran=plan.Executable?await Code(()=>ProfileRunner.ExecuteAsync(plan,target.Session)):"blocked";
            check(ran is null&&Hp(target,1)==61,"R05_EarlierUnitEstablishesWhatTheBlockNeeds"+Why(plan)+" "+ran);
        }
        using(var target=Project(GameVersion.USUM))
        {
            var before=Files(target);string journal=HistorySha(target);bool engineStarted=false;
            var plan=ProfileRunner.Plan(mixed,target.Session,new(){Report=_=>engineStarted=true},Base.With(new Put(new byte[256])));
            string? code=plan.Executable?await Code(()=>ProfileRunner.ExecuteAsync(plan,target.Session)):"blocked";
            check(code=="engine-preflight"&&!engineStarted&&Same(before,Files(target))&&journal==HistorySha(target),"R05_EarlierUnitBreaksTheBlockBeforeTheEngine ("+code+")");
        }
    }

    // R06 A: what the profile declared survives the history and a profile made from it.
    private static async Task Fidelity(Action<bool,string> check)
    {
        using(var f=Project(GameVersion.USUM))
        {
            var profile=Convert(Recipe(f,"USUM",manual:true));
            var limited=Edit(profile,ProfileOperationRegistry.LegacyBlock,o=>o with {Coverage=new("partial",[..o.Coverage.Omitted,new("orden-manual","Declarada por el perfil.")]),
                Reproduction=new("rules"),Requires=[..o.Requires,"patch:nature-mints"]});
            string block=limited.Operations.Single(o=>o.Type==ProfileOperationRegistry.LegacyBlock).Id;
            var plan=ProfileRunner.Plan(limited,f.Session,new(){LegacyDraw=8,Capabilities=_=>true});
            await ProfileRunner.ExecuteAsync(plan,f.Session);
            var record=f.Session.History.ReadExtended().Effective().Single().Operation;
            check(record.Coverage=="partial"&&record.Reproduction.Potential=="rules","R06A_LegacyLimitationRecordedInHistory");
            var back=FromHistory(f).Operations.Single(o=>o.Id==block);
            check(back.Coverage.Omitted.Any(o=>o.What=="orden-manual")&&back.Reproduction.Potential=="rules"&&back.Requires.Contains("patch:nature-mints"),
                "R06A_LegacyLimitationSurvivesProfileFromHistory");
        }
        var a=Op(1,"moves.randomize","derived",Banner) with {Coverage=new("partial",[new("orden-manual","Declarada por el perfil.")]),Reproduction=new("rules"),
            Requires=["game:usum","patch:nature-mints"]};
        var (report,fm)=await Apply(Doc(PerRun,a),new(){Master=2,Capabilities=_=>true},Base.With(new Synthetic("moves.randomize")));
        using(fm)
        {
            var record=fm.Session.History.ReadExtended().Effective().Single().Operation;
            var rebuilt=FromHistory(fm);var back=rebuilt.Operations.Single();
            check(record.Requires is ["patch:nature-mints"]&&!record.Reason!.Contains("patch:",StringComparison.Ordinal)&&
                  back.Requires.SequenceEqual(["game:usum","patch:nature-mints"]),"C3A_RequirementsRecordedAsConditions");
            check(back.Id==a.Id&&back.Coverage.Level=="partial"&&back.Coverage.Omitted.Any(o=>o.Reason.Contains("orden-manual",StringComparison.Ordinal)&&!o.Reason.Contains("patch:",StringComparison.Ordinal))&&
                  back.Reproduction.Potential=="rules","C3A_LimitationsStayDistinctFromRequirements");
            var executors=Base.With(new Synthetic("moves.randomize"));
            using var second=Project(GameVersion.USUM);
            var unmet=ProfileRunner.Plan(Edit(rebuilt,"moves.randomize",o=>o with {Config=a.Config}),second.Session,new(){Capabilities=_=>false},executors);
            var unknown=ProfileRunner.Plan(Edit(rebuilt,"moves.randomize",o=>o with {Config=a.Config}),second.Session,new(),executors);
            var before=Files(second);
            check(Has(unmet,"requirement-unmet")&&Has(unknown,"requirement-unverifiable")&&await Code(()=>ProfileRunner.ExecuteAsync(unmet,second.Session))=="plan-blocked"&&Same(before,Files(second)),
                "C3A_UnmetRequirementBlocksTheSecondApplication");
        }
        // Mandatory dependencies between operations of one application come back as dependencies; plain history adds none.
        var first=Op(1,"moves.randomize","derived",Banner);var dependent=Op(2,"trainers.randomize","derived",Header) with {DependsOn=[first.Id]};
        var (_,fd)=await Apply(Doc(PerRun,first,dependent),new(){Master=3},Base.With(new Synthetic("moves.randomize","trainers.randomize")));
        using(fd)
        {
            var rebuilt=FromHistory(fd);var types=rebuilt.Operations;
            check(types[1].DependsOn is [var needed]&&needed==types[0].Id&&types[0].DependsOn is null&&ProfileV2.SelectionProblem(rebuilt,[types[1].Id]) is not null&&
                  types.All(o=>o.Requires.SequenceEqual(["game:usum"])),"C3A_MandatoryDependencySurvivesHistory");
        }
    }

    // R06 B: an application is never presented as fully reversible without all its restore points.
    private static async Task Reversibility(Action<bool,string> check)
    {
        var executors=Base.With(new Synthetic("moves.randomize","trainers.randomize"));
        var d=Doc(PerRun,Op(1,"moves.randomize","derived",Banner),Op(2,"trainers.randomize","derived",Header));
        using(var f=Project(GameVersion.USUM))
        {
            int saves=0;RestorePoints.BeforeSave=_=>{if(++saves==2)throw new IOException("Punto de restauración no guardado (prueba).");};
            ProfileRunReport report;
            try{(report,_)=await Apply(d,new(){Master=6},executors,f);}finally{RestorePoints.BeforeSave=null;}
            var applied=Files(f);
            bool refused;try{ProfileRunner.Undo(f.Session,report.ApplicationId);refused=false;}catch(InvalidOperationException){refused=true;}
            check(!report.Reversible&&report.Irreversible!.Contains("1 de 2",StringComparison.Ordinal)&&refused&&Same(applied,Files(f)),"R06B_MissingPointReportedAndUndoRefused");
        }
        using(var f=Project(GameVersion.USUM))
        {
            // One application with a file point and an empty point, then more empty points than are kept: the group stays whole.
            var empty=Op(3,"trainers.randomize","derived",Header) with {Config=new JsonObject{["target"]=Header,["value"]=0,["count"]=0}};
            var (first,_)=await Apply(Doc(PerRun,Op(1,"moves.randomize","derived",Banner),empty),new(){Master=6},executors,f);
            var before=Files(f);
            for(int i=0;i<RestorePoints.Keep+1;i++)await Apply(Doc(PerRun,empty),new(){Master=(ulong)(10+i)},executors,f);
            check(first.Reversible&&ProfileRunner.Irreversible(f.Session,first.ApplicationId) is null,"R06B_GroupKeptWholeWhenPruning");
            ProfileRunner.Undo(f.Session,first.ApplicationId);
            check(!Same(before,Files(f))&&f.Session.History.ReadExtended().Effective().All(e=>e.Operation.ApplicationId!=first.ApplicationId),"R06B_GroupUndoneAfterPruning");
        }
    }

    // ---- registry -----------------------------------------------------------------------------------------------------

    /// <summary>Production without the modern executors, so the synthetic ones can stand for their types.</summary>
    private static readonly ProfileExecutorRegistry Base=new([new ProfileLegacyExecutor()]);

    private static void Registry(Action<bool,string> check)
    {
        // The nx.* types run with SwitchProfiles (SWSH-009), never with the 3DS runner.
        var executable=ProfileOperationRegistry.Default.All.Where(c=>c.Executable&&c.Platforms.Contains("3ds")).Select(c=>c.Id).Order(StringComparer.Ordinal).ToArray();
        check(executable.SequenceEqual(ProfileExecutorRegistry.Default.Types.Order(StringComparer.Ordinal))&&
              executable.SequenceEqual(ProfileV2Legacy.LegacyTypes.Concat(Profile3dsExecutors.Every).Order(StringComparer.Ordinal)),
            "Registry_ExecutableTypesMatchProductionExecutors");
        check(ProfileExecutorRegistry.Default.Types.All(t=>ProfileExecutorRegistry.Default.Find(t) is ProfileLegacyExecutor or Profile3dsExecutor),"Registry_NoSyntheticExecutorInProduction");
        bool duplicate=false;try{_=new ProfileExecutorRegistry([new Synthetic("moves.randomize"),new Synthetic("moves.randomize")]);}catch(InvalidOperationException){duplicate=true;}
        check(duplicate,"Registry_TwoExecutorsForOneTypeRefused");
        var with=Base.With(new Synthetic("moves.randomize"));
        check(with.Find("moves.randomize") is Synthetic&&with.Find(ProfileOperationRegistry.LegacyBlock) is ProfileLegacyExecutor&&ProfileExecutorRegistry.Default.Find("moves.randomize") is ProfileMovesExecutor&&
              Base.Find("moves.randomize") is null,
            "Registry_ExtensibleWithoutTouchingDefault");
    }

    // ---- planning -----------------------------------------------------------------------------------------------------

    private static void Planning(Action<bool,string> check)
    {
        using var f=Project(GameVersion.USUM);
        var synthetic=new Synthetic("moves.randomize","trainers.randomize","personal.modify");
        var executors=Base.With(synthetic);
        var before=Files(f);string history=HistorySha(f);
        var a=Op(1,"moves.randomize","derived",Banner);var b=Op(2,"trainers.randomize","derived",Header);var c=Op(3,"personal.modify","none",Banner,value:9);
        var d=Doc(PerRun,a,b,c);
        var plan=ProfileRunner.Plan(d,f.Session,new(){Master=42},executors);
        check(plan.Executable&&plan.Units.Count==3&&plan.Master==42&&plan.Units.Select(u=>u.Operations[0].Id).SequenceEqual([a.Id,b.Id,c.Id]),"Plan_ValidProfileInOrder");
        check(Same(before,Files(f))&&history==HistorySha(f)&&synthetic.Ran.Count==0,"Plan_WritesNothingAndRunsNothing");
        // Invalid document: an operation edited without resealing.
        var tampered=d with {Operations=[d.Operations[0] with {Config=new JsonObject{["target"]=Header,["value"]=1}},..d.Operations[1..]]};
        check(Has(ProfileRunner.Plan(tampered,f.Session,new(){Master=42},executors),"profile-invalid"),"Plan_InvalidProfileBlocked");
        // Partial selection, asked in another order: the profile's order is kept and nothing is completed.
        var partial=ProfileRunner.Plan(d,f.Session,new(){Master=42,Selection=[c.Id,a.Id]},executors);
        check(partial.Executable&&partial.Units.Select(u=>u.Operations[0].Id).SequenceEqual([a.Id,c.Id]),"Plan_PartialSelectionKeepsProfileOrder");
        // Mandatory dependency left out; conflicts.
        var dep=Doc(PerRun,a,b with {DependsOn=[a.Id]});
        check(Has(ProfileRunner.Plan(dep,f.Session,new(){Master=42,Selection=[b.Id]},executors),"selection-invalid")&&
              ProfileRunner.Plan(dep,f.Session,new(){Master=42,Selection=[a.Id,b.Id]},executors).Executable,"Plan_ExcludedDependencyBlocksWithoutCompleting");
        var conflict=Doc(PerRun,a,b with {Conflicts=[a.Id]});
        check(Has(ProfileRunner.Plan(conflict,f.Session,new(){Master=42},executors),"selection-invalid")&&
              ProfileRunner.Plan(conflict,f.Session,new(){Master=42,Selection=[b.Id]},executors).Executable,"Plan_ConflictsBlockOnlyTogether");
        // A recognized type without executor blocks the selection that includes it; the rest stays applicable.
        var orphan=Op(4,"machines.randomize","derived",Header);
        var withOrphan=Doc(PerRun,a,orphan);
        var blocked=ProfileRunner.Plan(withOrphan,f.Session,new(){Master=42},executors);
        check(Has(blocked,"executor-missing")&&blocked.Units.Count==0&&blocked.Problems.Single(p=>p.Code=="executor-missing").Operation==orphan.Id,"Plan_TypeWithoutExecutorBlocksSelection");
        check(ProfileRunner.Plan(withOrphan,f.Session,new(){Master=42,Selection=[a.Id]},executors).Executable,"Plan_SelectionWithoutTheUnexecutableTypeRuns");
        check(Has(ProfileRunner.Plan(d,f.Session,new(){Master=42}),"config-invalid"),"Plan_ProductionRefusesAConfigurationItCannotRun");
        // Incompatible game.
        using(var xy=Project(GameVersion.XY))check(Has(ProfileRunner.Plan(d,xy.Session,new(){Master=42},executors),"target-incompatible"),"Plan_IncompatibleGameBlocked");
        // Configuration the executor rejects.
        var noTarget=Doc(PerRun,a with {Config=new JsonObject{["value"]=1}});
        check(Has(ProfileRunner.Plan(noTarget,f.Session,new(){Master=42},executors),"config-invalid"),"Plan_InvalidExecutorConfigurationBlocked");
        // Embedded content absent or altered in memory.
        const string csv="Move,Power\n1,40\n";string sha=ProfileV2.ContentSha256(csv);
        var withContent=ProfileV2.Read(ProfileV2.Write(Doc(PerRun,c) with {Operations=[c with {Config=new JsonObject{["target"]=Banner,["value"]=1,["Csv"]=new JsonObject{["embeddedSha256"]=sha}},Embedded=[sha]}],Embedded=new(){[sha]=new("text/csv",csv)}}));
        var contentPlan=ProfileRunner.Plan(withContent,f.Session,null,executors);
        check(contentPlan.Executable,"Plan_EmbeddedContentVerified"+Why(contentPlan));
        check(Has(ProfileRunner.Plan(withContent with {Embedded=new(){[sha]=new("text/csv","Move,Power\n1,99\n")}},f.Session,null,executors),"profile-invalid")&&
              Has(ProfileRunner.Plan(withContent with {Embedded=new()},f.Session,null,executors),"profile-invalid"),"Plan_EmbeddedContentAlteredOrMissingBlocked");
        // Requirements: a patch requirement of a modern operation needs an answer before running.
        var patched=Doc(PerRun,a with {Requires=["game:usum","patch:nature-mints"]});
        check(Has(ProfileRunner.Plan(patched,f.Session,new(){Master=42},executors),"requirement-unverifiable")&&
              Has(ProfileRunner.Plan(patched,f.Session,new(){Master=42,Capabilities=_=>false},executors),"requirement-unmet")&&
              ProfileRunner.Plan(patched,f.Session,new(){Master=42,Capabilities=_=>true},executors).Executable,"Plan_RequirementsCheckedBeforeRunning");
        // Preconditions: static when nothing before can change them; deferred to the state the earlier units leave otherwise.
        string bannerSha=ProjectHistory.Hash(Bytes(f,Banner));
        var staticOk=Doc(PerRun,b with {Preconditions=[new("file",Banner,bannerSha)]});
        var staticBad=Doc(PerRun,b with {Preconditions=[new("file",Banner,new string('0',64))]});
        check(ProfileRunner.Plan(staticOk,f.Session,new(){Master=42},executors) is {Executable:true} ok&&ok.CheckedFiles.Count==1&&
              Has(ProfileRunner.Plan(staticBad,f.Session,new(){Master=42},executors),"precondition-failed"),"Plan_StaticPreconditionCheckedNow");
        var dynamic=Doc(PerRun,a,b with {Preconditions=[new("record",Banner+"#0",new string('0',64))]});
        var deferred=ProfileRunner.Plan(dynamic,f.Session,new(){Master=42},executors);
        check(deferred.Executable&&deferred.Units[1].Preconditions.Single().When==ProfilePreconditionTime.BeforeUnit,"Plan_DynamicPreconditionDeferred");
        var external=Doc(PerRun,b with {Preconditions=[new("operation",Guid.NewGuid().ToString("D"),null)]});
        check(Has(ProfileRunner.Plan(external,f.Session,new(){Master=42},executors),"precondition-failed"),"Plan_OperationPreconditionNeedsEffectiveHistory");
        // Inputs are evidence, never a requirement.
        var inputs=Doc(PerRun,b with {Inputs=[new("file",Banner,new string('A',64))]});
        var withInputs=ProfileRunner.Plan(inputs,f.Session,new(){Master=42},executors);
        check(withInputs.Executable&&withInputs.InputsMatch[b.Id]==false&&withInputs.Notes.Any(n=>n.Contains("reproducción exacta",StringComparison.Ordinal)),"Plan_InputsDifferDoNotBlock");
        // Fixed master: another one is refused.
        var fixedDoc=Doc(new(DrSeed.Scheme,ProfileV2.Fixed,"99"),a);
        check(ProfileRunner.Plan(fixedDoc,f.Session,null,executors).Master==99&&Has(ProfileRunner.Plan(fixedDoc,f.Session,new(){Master=5},executors),"seed-fixed"),"Plan_FixedMasterKept");
        check(Same(before,Files(f))&&history==HistorySha(f),"Plan_NoPersistentWritesAfterAllPlans");
    }

    // ---- modern synthetic execution ------------------------------------------------------------------------------------------

    private static async Task<(ProfileRunReport Report,Fixture Project)> Apply(ProfileV2Document d,ProfileRunOptions options,ProfileExecutorRegistry executors,Fixture? f=null)
    {
        f??=Project(GameVersion.USUM);
        var plan=ProfileRunner.Plan(d,f.Session,options,executors);
        if(!plan.Executable)throw new InvalidOperationException(string.Join(" · ",plan.Problems.Select(p=>p.Code+": "+p.Message)));
        return (await ProfileRunner.ExecuteAsync(plan,f.Session),f);
    }

    private static async Task Modern(Action<bool,string> check)
    {
        var synthetic=new Synthetic("moves.randomize","trainers.randomize","personal.modify");
        var executors=Base.With(synthetic);
        var a=Op(1,"moves.randomize","derived",Banner);var b=Op(2,"trainers.randomize","derived",Header);
        var x=Op(5,"moves.randomize","derived",Banner) with {Title="Repetida"};
        var d=Doc(PerRun,a,b,x);
        var (first,f1)=await Apply(d,new(){Master=777},executors);
        using(f1)
        {
            check(synthetic.Ran.SequenceEqual([a.Id,b.Id,x.Id])&&first.Units.Count==3,"Modern_RepeatedTypeRunsInProfileOrder");
            var (second,f2)=await Apply(d,new(){Master=777},executors);
            using(f2)check(Bytes(f1,Banner).SequenceEqual(Bytes(f2,Banner))&&Bytes(f1,Header).SequenceEqual(Bytes(f2,Header)),"Modern_SameConfigAndSeedSameOutput");
            var records=f1.Session.History.ReadExtended().Effective().Select(e=>e.Operation).ToArray();
            check(records.Select(r=>r.OperationId).SequenceEqual([a.Id,b.Id,x.Id])&&records.All(r=>r.ApplicationId==first.ApplicationId)&&records.Select(r=>r.InstanceId).Distinct().Count()==3,
                "Modern_StableIdentitiesOneApplication");
            check(records.All(r=>r.Rng is {Scheme:"dr-seed-1",Master:"777"}&&r.Rng.Derivation!.Operation==r.OperationId)&&
                  records[0].Rng!.Seed32==RngContext.ForOperation(777,Guid.Parse(a.Id)).Seed32,"Modern_DerivedSeedsByIdentity");
            check(first.Units.All(u=>u.Seed is not null&&u.InstanceId is not null)&&first.Master=="777"&&!first.Verified,"Modern_ReportCarriesSeedsAndNoVerification");
            // Applying the profile again: new application and instances, same operation identities and seeds.
            var (again,_)=await Apply(d,new(){Master=777},executors,f1);
            var all=f1.Session.History.ReadExtended().Effective().Select(e=>e.Operation).ToArray();
            check(again.ApplicationId!=first.ApplicationId&&all.Length==6&&all.Select(r=>r.InstanceId).Distinct().Count()==6&&
                  all.Skip(3).Select(r=>r.OperationId).SequenceEqual([a.Id,b.Id,x.Id])&&all.Skip(3).Select(r=>r.Rng!.Seed32).SequenceEqual(all.Take(3).Select(r=>r.Rng!.Seed32)),
                "Modern_RepeatedApplicationNewInstancesSameIdentitiesAndSeeds");
        }
        // Inserting or excluding an independent operation does not change the seed (nor the result) of the others.
        var (alone,fa)=await Apply(Doc(PerRun,b),new(){Master=777},executors);
        var (withOther,fb)=await Apply(Doc(PerRun,a,b),new(){Master=777},executors);
        using(fa)using(fb)
            check(Bytes(fa,Header).SequenceEqual(Bytes(fb,Header))&&alone.Units[0].Seed!.Seed32==withOther.Units[1].Seed!.Seed32,"Modern_InsertingIndependentOperationKeepsSeedAndOutput");
        // Explicit seeds are kept as recorded, negative legacy-int32 values included.
        var legacySeed=RngContext.Legacy(-424242,RngContext.LocalRandom).Describe();
        var derivedElsewhere=RngContext.ForOperation(5,Guid.Parse(G(77))).Describe();
        var explicitDoc=Doc(PerRun,b with {Rng=new("explicit",legacySeed)},Op(6,"moves.randomize","explicit",Banner,derivedElsewhere));
        var (explicitRun,fe)=await Apply(explicitDoc,new(),executors);
        using(fe)
        {
            var recorded=fe.Session.History.ReadExtended().Effective().Select(e=>e.Operation.Rng).ToArray();
            check(recorded[0] is {Scheme:"legacy-int32",Seed32:-424242}&&recorded[1] is {} r1&&r1.Seed32==derivedElsewhere.Seed32&&r1.Master==derivedElsewhere.Master&&
                  r1.Derivation?.Operation==derivedElsewhere.Derivation?.Operation&&explicitRun.Master is null,"Modern_ExplicitSeedsPreservedIncludingNegative");
        }
        // Static states and the global generator are restored after success and after an exception.
        var outer=Util.Rand;_static=7;
        var failing=new Synthetic("moves.randomize"){FailOn=a.Id};
        using(var ff=Project(GameVersion.USUM))
        {
            var plan=ProfileRunner.Plan(Doc(PerRun,a),ff.Session,new(){Master=1},Base.With(failing));
            string? code=await Code(()=>ProfileRunner.ExecuteAsync(plan,ff.Session));
            check(code=="execution-failed"&&ReferenceEquals(Util.Rand,outer)&&_static==7&&RngScope.Current is null,"Modern_StatesRestoredAfterException");
        }
        check(ReferenceEquals(Util.Rand,outer)&&_static==7,"Modern_StatesRestoredAfterSuccess");
    }

    // ---- transactions and history --------------------------------------------------------------------------------------------

    private static async Task Transactions(Action<bool,string> check)
    {
        var a=Op(1,"moves.randomize","derived",Banner);var b=Op(2,"trainers.randomize","derived",Header);
        var d=Doc(PerRun,a,b);
        int workspaces=Workspaces();
        using(var f=Project(GameVersion.USUM))
        {
            var before=Files(f);string history=HistorySha(f);
            // Failure before writing: a blocked plan is never executed.
            var blocked=ProfileRunner.Plan(Doc(PerRun,a,Op(4,"machines.randomize","derived",Header)),f.Session,new(){Master=1},Base.With(new Synthetic("moves.randomize")));
            check(await Code(()=>ProfileRunner.ExecuteAsync(blocked,f.Session))=="plan-blocked"&&Same(before,Files(f))&&history==HistorySha(f),"Tx_BlockedPlanWritesNothing");
            // Failure during the execution, after an earlier unit wrote the stage.
            var failing=new Synthetic("moves.randomize","trainers.randomize"){FailOn=b.Id};
            var plan=ProfileRunner.Plan(d,f.Session,new(){Master=1},Base.With(failing));
            check(await Code(()=>ProfileRunner.ExecuteAsync(plan,f.Session))=="execution-failed"&&failing.Ran.Count==2&&Same(before,Files(f))&&history==HistorySha(f)&&Workspaces()==workspaces,
                "Tx_FailureDuringExecutionWritesNothingAndCleansStage");
            // Cancellation while running.
            var cancelling=new Synthetic("moves.randomize","trainers.randomize"){CancelOn=a.Id,Cancel=new()};
            plan=ProfileRunner.Plan(d,f.Session,new(){Master=1},Base.With(cancelling));
            check(await Code(()=>ProfileRunner.ExecuteAsync(plan,f.Session,cancelling.Cancel.Token))=="cancelled"&&cancelling.Ran.SequenceEqual([a.Id])&&Same(before,Files(f))&&history==HistorySha(f)&&
                  Workspaces()==workspaces,"Tx_CancellationWritesNothing");
            // A dynamic precondition that the earlier unit breaks stops the run before its unit.
            var guarded=Doc(PerRun,a,b with {Preconditions=[new("record",Banner+"#0",ProjectHistory.Hash(Bytes(f,Banner)))]});
            var okExecutors=Base.With(new Synthetic("moves.randomize","trainers.randomize"));
            plan=ProfileRunner.Plan(guarded,f.Session,new(){Master=1},okExecutors);
            check(plan.Executable&&await Code(()=>ProfileRunner.ExecuteAsync(plan,f.Session))=="precondition-failed"&&Same(before,Files(f))&&history==HistorySha(f),"Tx_DynamicPreconditionCheckedOnStage");
            // An executor that writes the project directly is detected; nothing is committed.
            var rogue=new Synthetic("moves.randomize","trainers.randomize"){ExternalOn=a.Id};
            byte[] banner=Bytes(f,Banner);
            plan=ProfileRunner.Plan(d,f.Session,new(){Master=1},Base.With(rogue));
            check(await Code(()=>ProfileRunner.ExecuteAsync(plan,f.Session))=="source-changed"&&history==HistorySha(f),"Tx_WritesOutsideTheStageDetected");
            File.WriteAllBytes(Path.Combine(f.Root,Banner.Replace('/','\\')),banner);
            // The plan's checks are stale once the history changes.
            plan=ProfileRunner.Plan(d,f.Session,new(){Master=1},okExecutors);
            f.Session.History.Commit([],"Tests","External",[],new Dictionary<string,string>{{"RecordTemplateUse","true"}});
            check(await Code(()=>ProfileRunner.ExecuteAsync(plan,f.Session))=="plan-stale"&&Same(before,Files(f)),"Tx_StalePlanRefused");
            // Interrupted commit: the transaction rolls back game files, journal and extension.
            before=Files(f);history=HistorySha(f);string extension=File.Exists(f.Session.History.ExtensionPath)?ProjectHistory.Hash(File.ReadAllBytes(f.Session.History.ExtensionPath)):"";
            plan=ProfileRunner.Plan(d,f.Session,new(){Master=1},okExecutors);
            f.Session.History.AfterReplace=i=>{if(i==1)throw new IOException("Corte simulado durante el commit.");};
            string interrupted;try{await ProfileRunner.ExecuteAsync(plan,f.Session);interrupted="no";}catch(Exception e){interrupted=e.GetType().Name+": "+e.Message;}
            f.Session.History.AfterReplace=null;
            // An absent extension may be left as the empty one the transaction needed as its target (existing rule): it describes nothing.
            var extended=f.Session.History.ReadExtended();
            bool sameFiles=Same(before,Files(f)),sameJournal=history==HistorySha(f),
                 sameExtension=extension==""?!extended.Links.Any()&&extended.Applications.Count==0:ProjectHistory.Hash(File.ReadAllBytes(f.Session.History.ExtensionPath))==extension;
            check(interrupted.StartsWith("IOException",StringComparison.Ordinal)&&sameFiles&&sameJournal&&sameExtension,
                $"Tx_InterruptedCommitRollsBackEverything ({interrupted}; files {sameFiles}, journal {sameJournal}, extension {sameExtension})");
        }
        using(var f=Project(GameVersion.USUM))
        {
            var before=Files(f);int entries=f.Session.History.Read().Entries.Count;
            var executors=Base.With(new Synthetic("moves.randomize","trainers.randomize"));
            var (report,_)=await Apply(d,new(){Master=31},executors,f);
            var after=Files(f);var journal=f.Session.History.Read();
            var own=journal.Entries.Where(e=>e.Parameters.GetValueOrDefault(ProjectHistory.ProfileApplicationKey)==report.ApplicationId).ToArray();
            check(journal.Entries.Count==entries+2&&own.Length==2,"Tx_OneEntryPerUnitNoDuplicateCaptures");
            check(own[0].Files.Single().Path.Replace('\\','/')==Banner&&own[1].Files.Single().Path.Replace('\\','/')==Header&&
                  own.All(e=>after[e.Files[0].Path]==e.Files[0].AfterSha256&&before[e.Files[0].Path]==e.Files[0].BeforeSha256),"Tx_FilesJournalAndFinalStateAgree");
            var extended=f.Session.History.ReadExtended();
            check(own.All(e=>extended.Links.TryGetValue(e.Id,out var l)&&l.Op is {} op&&op.ApplicationId==report.ApplicationId)&&
                  extended.Applications[report.ApplicationId] is {Source:"profile"} app&&app.ProfileId==d.Id&&app.ProfileOperationsSha256==d.Integrity.OperationsSha256&&app.Master=="31",
                "Tx_ExtensionRecordsApplicationAndProfile");
            check(f.Session.History.InspectCurrentState().Entries.Values.All(v=>v==HistoryEntryState.Verified),"Tx_HistoryVerifiesAgainstFiles");
            check(extended.Effective().All(e=>e.Operation.Reproduction.Verified is null)&&!report.Verified,"Tx_NothingVerifiedByRunning");
            // The history it produced becomes a profile again, with the same identities, seeds and order.
            var back=ProfileV2FromHistory.FromProject(f.Session.History,new(Now,"Desde el historial",ProfileId:Guid.NewGuid(),AppVersion:"1.1.0-preview.5")).Document;
            check(back.Operations.Select(o=>o.Id).SequenceEqual([a.Id,b.Id])&&back.Operations.All(o=>o.Rng.Mode=="explicit")&&
                  back.Operations.Select(o=>o.Rng.Seed!.Seed32).SequenceEqual(report.Units.Select(u=>u.Seed!.Seed32)),"Tx_RunRepresentedBackFromHistory");
            // The ordinary single undo still works on the newest unit, and its redo too.
            string bannerKey=Banner.Replace('/','\\'),headerKey=Header.Replace('/','\\');
            var latest=RestorePoints.LatestUndoable(f.Session.History,f.Root);
            check(latest?.Id==own[1].Id,"Tx_SingleUndoAvailableOnNewestUnit");
            RestorePoints.Undo(f.Session.History,f.Root,own[1].Id);
            check(Files(f)[headerKey]==before[headerKey]&&Files(f)[bannerKey]==after[bannerKey],"Tx_SingleUndoIsNewestUnitOnly");
            RestorePoints.Undo(f.Session.History,f.Root,f.Session.History.Read().Entries[^1].Id);
            check(Same(after,Files(f)),"Tx_SingleRedoOfOneUnit");
            // The whole application at once, following that chain; then redo, and again.
            ProfileRunner.Undo(f.Session,report.ApplicationId);
            check(Same(before,Files(f))&&f.Session.History.ReadExtended().Effective().All(e=>e.Operation.ApplicationId!=report.ApplicationId),"Tx_UndoApplicationAtOnce");
            ProfileRunner.Redo(f.Session,report.ApplicationId);
            check(Same(after,Files(f))&&f.Session.History.ReadExtended().Effective().Count(e=>e.Operation.ApplicationId==report.ApplicationId)==2,"Tx_RedoApplicationRestoresWithoutRunning");
            ProfileRunner.Undo(f.Session,report.ApplicationId);ProfileRunner.Redo(f.Session,report.ApplicationId);
            check(Same(after,Files(f))&&f.Session.History.InspectCurrentState().Entries.Values.All(v=>v==HistoryEntryState.Verified),"Tx_RepeatedUndoRedoConsistent");
            bool refused=false;try{ProfileRunner.Redo(f.Session,report.ApplicationId);}catch(InvalidOperationException){refused=true;}
            check(refused&&Same(after,Files(f)),"Tx_RedoOfAppliedApplicationRefused");
        }
        // Honesty: an inherited limitation is reported and keeps the potential down.
        var limited=Doc(PerRun,a with {Coverage=new("partial",[new("orden-manual","Orden sin acreditar.")]),Reproduction=new("rules")});
        var (honest,fh)=await Apply(limited,new(){Master=1},Base.With(new Synthetic("moves.randomize")));
        using(fh)check(honest.Limitations.Any(l=>l.Contains("orden-manual",StringComparison.Ordinal))&&honest.Potential=="rules"&&honest.Units[0].Potential=="rules"&&
                       fh.Session.History.ReadExtended().Effective().Single().Operation.Reproduction.Potential=="rules","Honesty_LimitationsKeptAndNeverRaised");
        var (partialRun,fp)=await Apply(Doc(PerRun,a,b),new(){Master=1,Selection=[b.Id]},Base.With(new Synthetic("moves.randomize","trainers.randomize")));
        using(fp)check(partialRun.Coverage=="partial"&&partialRun.CoverageReasons.Any(r=>r.StartsWith("Selección parcial",StringComparison.Ordinal)),"Honesty_PartialSelectionReportedPartial");
    }

    // ---- legacy engine block ---------------------------------------------------------------------------------------------

    private static GlobalTemplateDocument Recipe(Fixture f,string game,bool manual,int? xySeed=null,bool onlyManual=false)
    {
        int generation=f.Game.Generation;
        var doc=GlobalTemplateDocument.Empty(game,generation);
        var actions=new JsonArray();
        if(xySeed is int seed)actions.Add(new JsonObject{["Id"]="rng.seed",["Parameters"]=new JsonObject{["value"]=seed.ToString()}});
        if(!onlyManual)
        {
            NativeMasterBatchBridge.Capture(doc,new MasterBatchState(BatchAction.PersonalRandomize,new(){Abilities=true},0),generation);
            NativeMasterBatchBridge.Capture(doc,new MasterBatchState(BatchAction.MoveRandomize,new(){MoveTypes=true},0),generation);
            actions.Add(new JsonObject{["Id"]="personal.randomize",["Parameters"]=new JsonObject()});
            actions.Add(new JsonObject{["Id"]="moves.randomize",["Parameters"]=new JsonObject()});
        }
        if(manual)
        {
            actions.Add(new JsonObject{["Id"]=ManualEditTemplate.ActionId,["Parameters"]=new JsonObject()});
            var app=doc.Section("ProgressiveApp") as JsonObject??new JsonObject();
            app["ManualEdits"]=new JsonObject{["Version"]=2,["Game"]=game,["Generation"]=generation,
                ["Entries"]=new JsonArray(new JsonObject{["Kind"]="personal",["Entry"]=1,["Field"]="HP",["Before"]="60",["After"]="61",["Language"]=-1}),
                ["Operations"]=new JsonArray(),["MissingHistoryPayloads"]=new JsonArray()};
            doc.SetSection("ProgressiveApp",app);
        }
        doc.SetSection("Actions",actions);
        return GlobalTemplateDocument.Parse(doc.ToJson(),game,generation);
    }
    private static ProfileV2Document Convert(GlobalTemplateDocument doc)=>
        ProfileV2Converter.FromGlobalTemplate(Encoding.UTF8.GetBytes(doc.ToJson()),new(Now,AppVersion:"1.1.0-preview.5")).Document;
    /// <summary>The original engine (the Global Template preview path) with an exact seed, on a clean copy: the changed files' hashes.</summary>
    private static async Task<Dictionary<string,string>> Original(Fixture f,GlobalTemplateDocument doc,int? seed)
    {
        string workspace=Path.Combine(Path.GetTempPath(),"DR-global-preview-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(workspace);
        try
        {
            if(seed is null)
            {
                using var preview=await new GlobalTemplateApplication(f.Session).PreviewAsync(doc);
                return preview.Files.ToDictionary(p=>p.RelativePath,p=>p.AfterSha256,StringComparer.OrdinalIgnoreCase);
            }
            var run=await new GlobalTemplateApplication(f.Session).RunEngineAsync(doc.Clone(),workspace,f.Root,seed,null);
            var before=Files(f);
            return before.Keys.Select(k=>(k,ProjectHistory.Hash(File.ReadAllBytes(File.Exists(Path.Combine(run.Stage,k))?Path.Combine(run.Stage,k):Path.Combine(Path.GetDirectoryName(Path.Combine(run.Stage,k))!,".code.bin")))))
                .Where(p=>p.Item2!=before[p.k]).ToDictionary(p=>p.k,p=>p.Item2,StringComparer.OrdinalIgnoreCase);
        }
        finally{try{Directory.Delete(workspace,true);}catch(IOException){}}
    }
    private static Dictionary<string,string> Changed(Dictionary<string,string> before,Dictionary<string,string> after)=>
        after.Where(p=>before[p.Key]!=p.Value).ToDictionary(p=>p.Key,p=>p.Value,StringComparer.OrdinalIgnoreCase);
    private static int Hp(Fixture f,int entry)=>new PersonalTable(f.PersonalRecords[entry],f.Game.Version).Table[0].HP;

    private static async Task Legacy(Action<bool,string> check)
    {
        int workspaces=Workspaces();
        // Classic recipe with its base manual phase, against the original engine with the same seed.
        using(var f=Project(GameVersion.USUM))
        {
            var doc=Recipe(f,"USUM",manual:true);var profile=Convert(doc);
            check(profile.Seed.Scheme=="legacy-int32"&&profile.Operations.Any(o=>o.Type==ProfileOperationRegistry.LegacyValues),"Legacy_ClassicConverted");
            check(ProfileV2Converter.Recipe(profile,profile.Operations).Template.SourcePath is null,"Legacy_RecipeRebuiltFromProfileContentsOnly");
            // Cancelled while the engine runs: the process is stopped and nothing is written.
            using(var cancel=new CancellationTokenSource())
            {
                var start=Files(f);string journal0=HistorySha(f);
                var cancelling=ProfileRunner.Plan(profile,f.Session,new(){LegacyDraw=1,Report=_=>cancel.Cancel()});
                check(await Code(()=>ProfileRunner.ExecuteAsync(cancelling,f.Session,cancel.Token))=="cancelled"&&Same(start,Files(f))&&journal0==HistorySha(f)&&Workspaces()==workspaces,
                    "Legacy_CancelledEngineWritesNothing");
            }
            var expected=await Original(f,doc,-123456);
            var before=Files(f);
            var plan=ProfileRunner.Plan(profile,f.Session,new(){LegacyDraw=-123456});
            check(plan.Executable&&plan.Units.Count==1&&plan.Units[0].LegacySeed==-123456,"Legacy_PlanOneUnitWithNegativeSeed");
            var report=await ProfileRunner.ExecuteAsync(plan,f.Session);
            var changed=Changed(before,Files(f));
            check(expected.Count>0&&changed.Count==expected.Count&&expected.All(p=>changed.GetValueOrDefault(p.Key)==p.Value),"Legacy_ClassicSameBytesAsOriginalEngine");
            check(Hp(f,1)==61,"Legacy_BaseManualPhaseAppliedInsideEnginePass");
            var op=f.Session.History.ReadExtended().Effective().Single().Operation;
            check(op.Type=="global-template.apply"&&op.Rng is {Scheme:"legacy-int32",Seed32:-123456}&&op.OperationId==profile.Operations[0].Id&&report.Units[0].Seed!.Seed32==-123456,
                "Legacy_NegativeSeedRecordedAsIs");
            var journal=f.Session.History.Read();
            check(journal.Entries.Count(e=>e.Parameters.ContainsKey("GlobalTemplateSnapshot"))==1&&journal.Entries.Count(e=>e.Parameters.ContainsKey("ActionId"))==doc.Actions.Count,
                "Legacy_RecordedLikeAGlobalTemplateApplication");
            // Back to a profile: one embedded stream with the recorded seed and the same operation identities.
            var back=ProfileV2FromHistory.FromProject(f.Session.History,new(Now,"Desde el historial",ProfileId:Guid.NewGuid(),AppVersion:"1.1.0-preview.5")).Document;
            check(back.Streams is {Length:1} s&&s[0].Seed.Seed32==-123456&&back.Operations.Select(o=>o.Id).SequenceEqual(profile.Operations.Select(o=>o.Id))&&
                  back.Operations.Select(o=>o.Type).SequenceEqual(profile.Operations.Select(o=>o.Type)),"Legacy_RunRepresentedBackWithIdentitiesAndSeed");
            // Undo and redo of the application.
            var applied=Files(f);
            ProfileRunner.Undo(f.Session,report.ApplicationId);
            check(Same(before,Files(f))&&!f.Session.History.ReadExtended().Effective().Any(),"Legacy_UndoApplication");
            ProfileRunner.Redo(f.Session,report.ApplicationId);
            check(Same(applied,Files(f))&&f.Session.History.ReadExtended().Effective().Count()==1,"Legacy_RedoApplication");
        }
        // Only manual operations.
        using(var f=Project(GameVersion.USUM))
        {
            var doc=Recipe(f,"USUM",manual:true,onlyManual:true);var profile=Convert(doc);
            check(profile.Operations.All(o=>o.Type!=ProfileOperationRegistry.LegacyBlock),"Legacy_ManualOnlyHasNoBlock");
            var expected=await Original(f,doc,5);var before=Files(f);
            await ProfileRunner.ExecuteAsync(ProfileRunner.Plan(profile,f.Session,new(){LegacyDraw=5}),f.Session);
            var changed=Changed(before,Files(f));
            check(Hp(f,1)==61&&changed.Count==expected.Count&&expected.All(p=>changed.GetValueOrDefault(p.Key)==p.Value),"Legacy_ManualOnlySameAsOriginalEngine");
        }
        // Ordered recipe: the rebuilt recipe has the same execution plan.
        var ordered=ProfileV2ConversionChecks.Ordered();
        var orderedProfile=ProfileV2Converter.FromGlobalTemplate(Encoding.UTF8.GetBytes(ordered.ToJsonString()),new(Now)).Document;
        check(ProfileV2ConversionChecks.Plan(ProfileV2Converter.Recipe(orderedProfile,orderedProfile.Operations).Json).SequenceEqual(ProfileV2ConversionChecks.Plan(ordered.ToJsonString())),
            "Legacy_OrderedRecipeSamePlan");
        // X/Y with rng.seed: the original preview applies the rng.seed series; the runner passes that same seed, once.
        using(var f=Project(GameVersion.XY))
        {
            var doc=Recipe(f,"XY",manual:false,xySeed:1234);var profile=Convert(doc);
            check(profile.Seed is {Scheme:"xy-v1",Policy:"fixed",Master:"1234"},"Legacy_XyRngSeedIsFixedXyV1");
            var expected=await Original(f,doc,null);var before=Files(f);
            var plan=ProfileRunner.Plan(profile,f.Session,new(){LegacyDraw=987654});
            check(plan.Units[0].LegacySeed==1234,"Legacy_XyFixedSeedIgnoresTheDraw");
            var report=await ProfileRunner.ExecuteAsync(plan,f.Session);
            var changed=Changed(before,Files(f));
            check(report.Units[0].Seed!.Seed32==1234&&changed.Count==expected.Count&&expected.All(p=>changed.GetValueOrDefault(p.Key)==p.Value),"Legacy_XyRngSeedSameAsOriginalPreview");
            check(profile.Operations[0].Config["actions"]!.AsArray().Any(x=>x!["id"]!.GetValue<string>()=="rng.seed"),"Legacy_XyRngSeedActionKeptInBlock");
            // From the history: the embedded stream carries the recorded seed; a recipe whose rng.seed disagrees does not override it.
            var back=ProfileV2FromHistory.FromProject(f.Session.History,new(Now,"Desde el historial",ProfileId:Guid.NewGuid(),AppVersion:"1.1.0-preview.5")).Document;
            check(back.Streams![0].Seed.Seed32==1234,"Legacy_XyStreamKeepsRecordedSeed");
            var forged=ProfileV2.Read(ProfileV2.Write(back with {Streams=[back.Streams[0] with {Seed=RngContext.Legacy(4321,RngContext.GlobalUtilRand).Describe()}]}));
            using var g=Project(GameVersion.XY);
            var expected2=await Original(g,doc,4321);var before2=Files(g);
            var plan2=ProfileRunner.Plan(forged,g.Session);
            var report2=await ProfileRunner.ExecuteAsync(plan2,g.Session);
            var changed2=Changed(before2,Files(g));
            check(plan2.Units[0].LegacySeed==4321&&report2.Units[0].Seed!.Seed32==4321&&changed2.Count==expected2.Count&&expected2.All(p=>changed2.GetValueOrDefault(p.Key)==p.Value),
                "Legacy_StreamSeedNeverReinterpretedFromRngSeed");
            var negative=ProfileV2.Read(ProfileV2.Write(back with {Streams=[back.Streams[0] with {Seed=RngContext.Legacy(-5,RngContext.GlobalUtilRand).Describe()}]}));
            check(Has(ProfileRunner.Plan(negative,g.Session),"seed-unsupported"),"Legacy_XyNegativeSeedBlockedBeforeRunning");
        }
        // Two independent legacy streams and a mixed profile, reproduced on a clean copy of the same project.
        using(var source=Project(GameVersion.USUM))
        using(var target=Project(GameVersion.USUM))
        {
            check(Same(Files(source),Files(target)),"Legacy_CleanCopiesStartEqual");
            var first=Recipe(source,"USUM",manual:true);
            var app=new GlobalTemplateApplication(source.Session);
            using(var p=await app.PreviewAsync(first))app.Apply(p);
            var second=Recipe(source,"USUM",manual:false);
            // The editor reloads the project after applying; here, the session's cached records.
            source.Session.RefreshPersonalAfterExternalEdit();source.Session.GameConfiguration.InitializeMoves();
            app=new GlobalTemplateApplication(source.Session);
            using(var p=await app.PreviewAsync(second))app.Apply(p);
            var history=ProfileV2FromHistory.FromProject(source.Session.History,new(Now,"Dos flujos",ProfileId:Guid.NewGuid(),AppVersion:"1.1.0-preview.5")).Document;
            check(history.Streams is {Length:2} st&&st[0].Id!=st[1].Id&&st[0].Seed.Seed32!=st[1].Seed.Seed32,"Legacy_TwoStreamsFromHistory");
            var firstStream=history.Operations.Where(o=>o.Rng.Stream==history.Streams![0].Id).Select(o=>o.Id).ToArray();
            check(firstStream.Length>1&&Has(ProfileRunner.Plan(history,target.Session,new(){Selection=firstStream.Take(1).ToArray()}),"selection-invalid")&&
                  ProfileRunner.Plan(history,target.Session,new(){Selection=firstStream}).Executable,"Legacy_StreamSelectionIndivisible");
            // Mixed: a synthetic modern operation before and after the two streams, on files the recipes do not write.
            var a=Op(1,"moves.randomize","derived",Banner);var b=Op(2,"trainers.randomize","derived",Header);
            var mixed=ProfileV2.Read(ProfileV2.Write(history with {Operations=[a,..history.Operations,b]}));
            var executors=Base.With(new Synthetic("moves.randomize","trainers.randomize"));
            var plan=ProfileRunner.Plan(mixed,target.Session,new(){Master=55},executors);
            check(plan.Executable&&plan.Units.Count==4&&plan.Units[1].Stream==history.Streams![0].Id&&plan.Units[2].Stream==history.Streams[1].Id,"Legacy_MixedPlanUnits");
            var report=await ProfileRunner.ExecuteAsync(plan,target.Session);
            var src=Files(source);var dst=Files(target);
            string[] modern=[Banner.Replace('/','\\'),Header.Replace('/','\\')];
            check(src.Where(p=>!modern.Contains(p.Key,StringComparer.OrdinalIgnoreCase)).All(p=>dst[p.Key]==p.Value),"Legacy_TwoStreamsReproduceTheOriginalApplications");
            var (alone,fa)=await Apply(Doc(PerRun,a,b),new(){Master=55},executors);
            using(fa)check(Bytes(fa,Banner).SequenceEqual(Bytes(target,Banner))&&Bytes(fa,Header).SequenceEqual(Bytes(target,Header)),"Legacy_MixedModernOperationsIndependentOfStreams");
            var records=target.Session.History.ReadExtended().Effective().Select(e=>e.Operation).ToArray();
            var streams=history.Streams!;
            check(records.Length==4&&records.All(r=>r.ApplicationId==report.ApplicationId)&&records[1].Rng?.Seed32==streams[0].Seed.Seed32&&records[2].Rng?.Seed32==streams[1].Seed.Seed32,
                "Legacy_MixedOneApplicationStreamsKeepTheirSeeds");
            var again=ProfileV2FromHistory.FromProject(target.Session.History,new(Now,"Otra vez",ProfileId:Guid.NewGuid(),AppVersion:"1.1.0-preview.5")).Document;
            check(again.Operations.Select(o=>o.Id).SequenceEqual(mixed.Operations.Select(o=>o.Id))&&again.Streams is {} again2&&again2.Select(s=>s.Id).SequenceEqual(streams.Select(s=>s.Id))&&
                  again2.Select(s=>s.Seed.Seed32).SequenceEqual(streams.Select(s=>s.Seed.Seed32)),"Legacy_MixedRunRepresentedBackWithoutLoss");
        }
        check(Workspaces()==workspaces,"Legacy_StagesRemoved");
    }
}
