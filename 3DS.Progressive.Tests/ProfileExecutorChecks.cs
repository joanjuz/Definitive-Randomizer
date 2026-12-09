using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core;
using pk3DS.Core.Randomizers;
using pk3DS.Core.Structures;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

/// <summary>
/// Profile V2 executors of the main randomizers (P1.4-C3). The reference is the editor: it applies an operation on project A, a profile
/// is made from that history, and the runner applies it on an identical, untouched project B. Synthetic tables in X/Y, ORAS, Sun/Moon
/// and Ultra Sun/Ultra Moon; no ROM, not in game. Equal bytes here do not attest the exact reproduction of a real ROM.
/// </summary>
internal static class ProfileExecutorChecks
{
    private static readonly DateTime Now=new(2026,12,8,12,0,0,DateTimeKind.Utc);
    private static readonly GameVersion[] Versions=[GameVersion.XY,GameVersion.ORAS,GameVersion.SM,GameVersion.USUM];
    private static readonly LevelUpRandomSettings LevelUp=new(false,true,60,true,12,true,true,40,true,true);

    private static Guid Id(int n)=>new(n,0x0C3C,0x4C03,[0x80,0x33,0,0,0,0,0,7]);
    private static RngContext Seed(int n)=>SeedIntegrationChecks.Op(Id(n));
    private static int[] All(IProjectEditor e)=>e.Entries.Select(x=>x.Id).ToArray();
    private static Dictionary<string,int> Options(IProjectEditor editor,params (string Key,int Value)[] values)
    {
        var options=EditorValues.Flatten(editor.RandomOptions);foreach(var (k,v) in values)options[k]=v;return options;
    }

    /// <summary>One editor action. <see cref="Trainers"/> selects the fixture with learnsets and teams.</summary>
    private sealed record Case(string Type,string Label,Action<GameProjectSession,int> Apply,bool Trainers=false);

    private static IEnumerable<Case> Cases(GameVersion version,string csv)
    {
        yield return new("moves.randomize","moves",(s,n)=>{var m=new GameMoveService(s);
            m.ApplyMovePreview(m.PreviewMoves(BatchAction.MoveRandomize,new(){MoveTypes=true,MoveCategories=true},m.Entries.Select(e=>e.Id).ToArray(),Seed(n)));});
        yield return new("moves.metronome","metronome",(s,_)=>{var m=new GameMoveService(s);
            m.ApplyMovePreview(m.PreviewMoves(BatchAction.Metronome,new(),m.Entries.Select(e=>e.Id).ToArray()));});
        yield return new("personal.randomize","pokemon",(s,n)=>s.ApplyPersonalPreview(s.PreviewPersonal(BatchAction.PersonalRandomize,
            new(){Stats=true,Shuffle=true,Types=true,Abilities=true,Items=true,Tms=true,TypeTutors=true},s.Entries.Select(e=>e.Index).ToArray(),Seed(n))));
        yield return new("personal.modify","modify",(s,_)=>s.ApplyPersonalPreview(s.PreviewPersonal(BatchAction.PersonalModify,
            new(){RemoveEvs=true,ScaleExperience=true,ExperiencePercent=150,QuickHatch=true},s.Entries.Select(e=>e.Index).ToArray())));
        yield return new("personal.modify","stats CSV",(s,_)=>s.ApplyPersonalPreview(s.PreviewPersonal(BatchAction.PersonalModify,
            new(){PersonalTemplate=true,TemplatePath=csv},s.Entries.Select(e=>e.Index).ToArray())));
        yield return new("personal.ban-traps","traps",(s,_)=>s.ApplyPersonalPreview(s.PreviewPersonal(BatchAction.BanTrappingAbilities,new(),s.Entries.Select(e=>e.Index).ToArray())));
        foreach(var (operation,type) in new[]{(0,"evolutions.customize"),(1,"evolutions.randomize"),(2,"evolutions.every-level"),(3,"evolutions.remove-trade")})
            yield return new(type,type,(s,n)=>{var e=new GameEvolutionService(s);
                e.Apply(e.Preview(Options(e,("Operation",operation)),All(e),operation==3?null:Seed(n)));});
        yield return new("egg-moves.randomize","egg",(s,n)=>{var e=new GameEggMoveService(s);e.Apply(e.Preview(Options(e,("Count",7)),All(e),Seed(n)));});
        yield return new("level-up-moves.randomize","level up",(s,n)=>{var l=new GameLevelUpService(s);l.ApplyRandomization(l.PrepareSeededRandomization(LevelUp,Seed(n)));});
        yield return new("level-up-moves.metronome","level up metronome",(s,_)=>{var l=new GameLevelUpService(s);l.ApplyRandomization(l.PrepareRandomization(LevelUp,true));});
        yield return new("encounters.randomize","wild",(s,n)=>{var e=new GameEncounterService(s);e.Apply(e.PreviewSeeded(Options(e),All(e),Seed(n)));});
        if(version is GameVersion.SM or GameVersion.USUM)
            yield return new("encounters.randomize","progressive wild",(s,n)=>{var e=new GameEncounterService(s);
                // Ranges that hold the synthetic species (BST 420), recorded in the options and the Wild template.
                var ranges=Enumerable.Range(0,6).SelectMany(i=>new[]{("BST."+i+".MinBST",400),("BST."+i+".MaxBST",440)});
                e.Apply(e.PreviewSeeded(Options(e,[("Progressive",1),..ranges]),All(e),Seed(n)));});
        if(OperatingSystem.IsWindows())
            yield return new("trainers.randomize","trainers",(s,n)=>{var t=new GameTrainerService(s);var o=Options(t);if(s.Generation==6)o["CHK_StoryMEvos"]=0;
                t.Apply(t.Preview(o,[1,2],Seed(n)));},Trainers:true);
    }

    private static Fixture Project(GameVersion version,bool trainers=false)
    {
        var f=trainers?TrainerMovePowerScenario.Create(version):HistoryCaptureChecks.Create(version);
        GlobalApplicationChecks.PrepareOpenable(f);
        // One trade evolution, so removing them changes something.
        var records=ModuleChecks.Read(f,"evolution").Select(r=>(byte[])r.Clone()).ToArray();
        BitConverter.GetBytes((ushort)5).CopyTo(records[1],0);BitConverter.GetBytes((ushort)2).CopyTo(records[1],4);
        f.WriteGarc(ModuleChecks.PathFor(f,"evolution"),records,f.Game.GetGARCReference("evolution"));
        return f;
    }
    private static GameProjectSession Open(Fixture f)=>GameProjectSession.Open(f.Root,recoverInterruptedSave:false);
    private static Dictionary<string,string> Files(GameProjectSession s)=>GlobalTemplateApplication.Snapshot(s);
    private static bool Same(Dictionary<string,string> a,Dictionary<string,string> b)=>a.Count==b.Count&&a.All(p=>b.GetValueOrDefault(p.Key)==p.Value);
    private static string HistorySha(GameProjectSession s)=>ProjectHistory.Hash(JsonSerializer.SerializeToUtf8Bytes(s.History.Read()));
    private static ProfileV2Document FromHistory(GameProjectSession s)=>
        ProfileV2FromHistory.FromProject(s.History,new(Now,"Desde el historial",ProfileId:Id(999),AppVersion:"1.1.0-preview.5")).Document;
    private static ProfileV2Document Reseal(ProfileV2Document d)=>ProfileV2.Read(ProfileV2.Write(d with
    {
        Compatibility=d.Compatibility with {},Reproduction=new(ProfileOperationRegistry.Min(d.Operations.Select(o=>o.Reproduction.Potential))),
        Coverage=new(d.Coverage.Omitted.Length==0&&d.Operations.All(o=>o.Coverage.Level=="complete")?"complete":"partial",d.Coverage.Omitted)
    }));
    private static ProfileV2Document With(ProfileV2Document d,params ProfileV2Operation[] ops)
    {
        var used=ops.SelectMany(o=>o.Embedded).ToHashSet(StringComparer.Ordinal);
        return Reseal(d with {Operations=ops,Embedded=d.Embedded.Where(e=>used.Contains(e.Key)).ToDictionary(e=>e.Key,e=>e.Value)});
    }
    private static ProfileV2Document Configure(ProfileV2Document d,Action<JsonObject> edit)
    {
        var config=(JsonObject)d.Operations[0].Config.DeepClone();edit(config);
        return With(d,d.Operations[0] with {Config=config});
    }
    private static bool Has(ProfilePlan plan,string code)=>plan.Problems.Any(p=>p.Code==code);
    private static string Why(ProfilePlan plan)=>plan.Executable?"":" ["+string.Join(" · ",plan.Problems.Select(p=>p.Code+": "+p.Message))+"]";
    private static async Task<string?> Code(Func<Task> run)
    {
        try{await run();return null;}
        catch(ProfileRunException e){return e.Code;}
    }
    private static HistoryOperationRecord[] Records(GameProjectSession s)=>s.History.ReadExtended().Effective().Select(e=>e.Operation).ToArray();
    private static string Sha(JsonObject o)=>HistoryCanonical.JsonSha256(o);

    internal static async Task Run(Action<bool,string> check)
    {
        using var state=new TestState();
        string folder=Path.Combine(Path.GetTempPath(),"dr-c3-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        string csv=Path.Combine(folder,"stats.csv");
        File.WriteAllText(csv,"Entry,Pokemon,HP,ATK,DEF,SPA,SPD,SPE\n1,,111,112,113,114,115,116\n25,,99,,,,,\n",Encoding.UTF8);
        try
        {
            Registry(check);
            foreach(var version in Versions)
            {
                foreach(var item in Cases(version,csv))await Module(version,item,check);
                await Integration(version,csv,check);
            }
            await Compatibility(csv,check);
            await Mixed(check);
        }
        finally{Directory.Delete(folder,true);}
    }

    private static void Registry(Action<bool,string> check)
    {
        check(Profile3dsExecutors.Types.All(t=>ProfileExecutorRegistry.Default.Find(t) is Profile3dsExecutor&&ProfileOperationRegistry.Default.Find(t) is {Executable:true})&&
              Profile3dsExecutors.All().SelectMany(e=>e.Types).Order(StringComparer.Ordinal).SequenceEqual(Profile3dsExecutors.Types.Order(StringComparer.Ordinal)),
              "Registry_EveryC3TypeHasOneExecutor");
        string[] later=["machines.randomize","tutors.randomize","shops.randomize","trades.randomize","statics.randomize","field-items.randomize","pickup.randomize",
            "record.edit","template.csv","template.authored","records.without-megas","patch.player-level-caps"];
        check(later.All(t=>ProfileExecutorRegistry.Default.Find(t) is null&&ProfileOperationRegistry.Default.Find(t) is {Executable:false}),"Registry_LaterPhasesStayWithoutExecutor");
    }

    private static async Task Module(GameVersion version,Case item,Action<bool,string> check)
    {
        string label=version+" "+item.Label+": ";
        using var a=Project(version,item.Trainers);using var b=Project(version,item.Trainers);
        var source=Open(a);var original=Files(source);
        item.Apply(source,1);
        var edited=Files(source);var reference=Records(source).Single();
        check(!Same(original,edited)&&reference.Type==item.Type,label+"the editor changes the synthetic project");
        var d=FromHistory(source);var op=d.Operations.Single();
        var target=Open(b);SeedIntegrationChecks.Scramble(11,5);var outer=SeedIntegrationChecks.Perturb();
        var plan=ProfileRunner.Plan(d,target,new());
        check(plan.Executable&&Same(original,Files(target)),label+"the profile of that history plans without writing"+Why(plan));
        var report=await ProfileRunner.ExecuteAsync(plan,target);
        var result=Files(Open(b));var record=Records(Open(b)).Single();
        check(Same(edited,result),label+"the profile writes the same bytes as the editor");
        check(SeedIntegrationChecks.Untouched(outer),label+"the outer generator and static states come back untouched");
        check(record.Type==item.Type&&Sha(record.Config)==Sha(reference.Config)&&record.Embedded.SequenceEqual(reference.Embedded)&&
              record.Rng?.Seed32==reference.Rng?.Seed32&&(record.Rng is null)==(reference.Rng is null)&&report.Units.Single().Warnings.All(w=>!w.StartsWith("La configuración efectiva",StringComparison.Ordinal)),
              label+"Historial V3 records the configuration, contents and seed that ran");
        check(ProfileOperationRegistry.Rank(report.Potential)<=ProfileOperationRegistry.Rank(op.Reproduction.Potential)&&!report.Verified&&record.Reproduction.Verified is null,
              label+"running it never raises the reproduction or verifies it");
        var again=FromHistory(Open(b)).Operations.Single();
        check(again.Id==op.Id&&Sha(again.Config)==Sha(op.Config)&&again.Embedded.SequenceEqual(op.Embedded)&&again.Rng.Seed?.Seed32==op.Rng.Seed?.Seed32&&again.Requires.SequenceEqual(op.Requires),
              label+"the profile rebuilt from the new history keeps identity, configuration, contents and seed");
        check((op.Rng.Mode=="none")==(plan.Units.Single().Rng is null),label+(op.Rng.Mode=="none"?"deterministic: no seed is created":"the recorded seed is explicit"));

        // Strict configuration: nothing unknown is ignored and nothing missing is filled in. Planning writes nothing.
        var fresh=Open(b);var unwritten=Files(fresh);
        var unknown=ProfileRunner.Plan(Configure(d,o=>o["Surprise"]=1),fresh,new());
        string removed=op.Config.Select(p=>p.Key).First(k=>k!="Action");
        var missing=ProfileRunner.Plan(Configure(d,o=>o.Remove(removed)),fresh,new());
        check(Has(unknown,"config-invalid")&&Has(missing,"config-invalid")&&Same(unwritten,Files(Open(b))),label+"an unknown or missing option blocks the plan");
    }

    // ---- several modules in one profile -------------------------------------------------------------------------------

    private static async Task Integration(GameVersion version,string csv,Action<bool,string> check)
    {
        string label=version+" integration: ";
        var cases=Cases(version,csv).Where(c=>!c.Trainers).ToDictionary(c=>c.Label);
        string[] order=["egg","evolutions.randomize","moves","egg","level up","wild","metronome"];
        using var a=Project(version);using var b=Project(version);
        var source=Open(a);var original=Files(source);
        for(int i=0;i<order.Length;i++){source=Open(a);cases[order[i]].Apply(source,10+i);}
        var d=FromHistory(Open(a));
        check(d.Operations.Length==order.Length&&d.Operations.Count(o=>o.Type=="egg-moves.randomize")==2&&d.Operations.Select(o=>o.Id).Distinct().Count()==order.Length,
              label+"a repeated operation stays, each with its identity");
        var target=Open(b);
        var plan=ProfileRunner.Plan(d,target,new());
        check(plan.Executable,label+"the multi-module profile plans"+Why(plan));
        var report=await ProfileRunner.ExecuteAsync(plan,target);
        check(Same(Files(Open(a)),Files(Open(b))),label+"seven operations give the editor's bytes");
        var applied=Files(Open(b));
        ProfileRunner.Undo(Open(b),report.ApplicationId);
        check(Same(original,Files(Open(b)))&&Records(Open(b)).Length==0,label+"undo restores the whole application");
        ProfileRunner.Redo(Open(b),report.ApplicationId);
        check(Same(applied,Files(Open(b)))&&Records(Open(b)).Length==order.Length,label+"redo brings it back without running again");
        var second=await ProfileRunner.ExecuteAsync(ProfileRunner.Plan(d,Open(b),new()),Open(b));
        check(second.ApplicationId!=report.ApplicationId&&second.Units.Select(u=>u.InstanceId).Intersect(report.Units.Select(u=>u.InstanceId)).Any()==false&&
              Records(Open(b)).Length==2*order.Length,label+"applying again creates new instance identities");

        // A failing operation in the middle leaves nothing behind.
        using var c=Project(version);var failing=Open(c);var before=Files(failing);string journal=HistorySha(failing);
        var broken=d.Operations.Select((o,i)=>i==2?o with {Config=new JsonObject(o.Config.Select(p=>KeyValuePair.Create<string,JsonNode?>(p.Key,p.Key=="Scope"?new JsonArray(999999):p.Value?.DeepClone())))}:o).ToArray();
        var brokenPlan=ProfileRunner.Plan(With(d,broken),failing,new());
        check(brokenPlan.Executable&&await Code(()=>ProfileRunner.ExecuteAsync(brokenPlan,failing))=="execution-failed"&&Same(before,Files(Open(c)))&&journal==HistorySha(Open(c)),
              label+"a failure in the third operation writes nothing");

        // Selection and mandatory dependencies.
        var ids=d.Operations.Select(o=>o.Id).ToArray();
        var partial=ProfileRunner.Plan(d,failing,new(){Selection=[ids[3],ids[1]]});
        check(partial.Executable&&partial.Units.Select(u=>u.Operations[0].Id).SequenceEqual([ids[1],ids[3]]),label+"a partial selection keeps the profile's order");
        var dependent=With(d,d.Operations.Select((o,i)=>i==1?o with {DependsOn=[ids[0]],After=o.After.Where(x=>x!=ids[0]).ToArray()}:o).ToArray());
        check(Has(ProfileRunner.Plan(dependent,failing,new(){Selection=[ids[1]]}),"selection-invalid"),label+"an excluded mandatory dependency blocks");

        // Independence: with derived seeds, an inserted operation that changes none of its inputs does not change a result.
        var egg=d.Operations[0] with {Rng=new(ProfileOperationRegistry.RngDerived),After=[],Inputs=null};
        var evolution=d.Operations[1] with {Rng=new(ProfileOperationRegistry.RngDerived),After=[],Inputs=null};
        byte[] Eggs(Fixture f)=>File.ReadAllBytes(ModuleChecks.PathFor(f,"eggmove"));
        using var alone=Project(version);using var inserted=Project(version);using var repeated=Project(version);
        await ProfileRunner.ExecuteAsync(ProfileRunner.Plan(With(d,egg),Open(alone),new(){Master=77}),Open(alone));
        SeedIntegrationChecks.Scramble(3,9);
        await ProfileRunner.ExecuteAsync(ProfileRunner.Plan(With(d,evolution,egg),Open(inserted),new(){Master=77}),Open(inserted));
        await ProfileRunner.ExecuteAsync(ProfileRunner.Plan(With(d,egg),Open(repeated),new(){Master=77}),Open(repeated));
        check(Eggs(alone).SequenceEqual(Eggs(inserted))&&Eggs(alone).SequenceEqual(Eggs(repeated)),label+"an independent derived operation keeps its result, in the same process");
        check(Records(Open(alone)).Single().Rng is {Derivation.Mode:"derived"} rng&&rng.Derivation!.Operation==egg.Id,label+"a derived seed is keyed by the operation");

        // Legacy 32-bit seeds, negative ones included, are kept and reproduce themselves.
        var legacy=With(d,egg with {Rng=new(ProfileOperationRegistry.RngExplicit,RngContext.Legacy(-2000000001,RngContext.GlobalUtilRand).Describe()),Reproduction=new("rules")});
        using var one=Project(version);using var two=Project(version);
        await ProfileRunner.ExecuteAsync(ProfileRunner.Plan(legacy,Open(one),new()),Open(one));SeedIntegrationChecks.Scramble(21,4);
        await ProfileRunner.ExecuteAsync(ProfileRunner.Plan(legacy,Open(two),new()),Open(two));
        check(Eggs(one).SequenceEqual(Eggs(two))&&Records(Open(one)).Single().Rng is {Scheme:"legacy-int32",Seed32:-2000000001},label+"a negative legacy seed is kept as recorded and repeats");
    }

    private static async Task Compatibility(string csv,Action<bool,string> check)
    {
        async Task Blocks(GameVersion version,string name,Action<JsonObject> edit,string label,bool trainers=false)
        {
            using var a=Project(version,trainers);var source=Open(a);Cases(version,csv).Single(c=>c.Label==name).Apply(source,1);
            var d=Configure(FromHistory(source),edit);
            using var b=Project(version,trainers);var plan=ProfileRunner.Plan(d,Open(b),new());
            check(Has(plan,"executor-incompatible")&&await Code(()=>ProfileRunner.ExecuteAsync(plan,Open(b)))=="plan-blocked","Compatibility_"+label+Why(plan));
        }
        await Blocks(GameVersion.USUM,"moves",o=>o["TypeCount"]=19,"AnotherTypeCountBlocks");
        await Blocks(GameVersion.USUM,"egg",o=>o["Options"]!["Hms"]=1,"Gen6EggOptionOnGen7Blocks");
        await Blocks(GameVersion.XY,"egg",o=>o["Options"]!.AsObject().Remove("Hms"),"MissingGen6EggOptionBlocks");
        await Blocks(GameVersion.XY,"modify",o=>o["SetCall"]=true,"SosCallsOnGen6Blocks");
        await Blocks(GameVersion.USUM,"modify",o=>o["FullHms"]=true,"HiddenMachinesOnGen7Blocks");
        await Blocks(GameVersion.USUM,"wild",o=>o.Remove("TemplateSha256"),"MissingWildTemplateBlocks");
        // A content that is not the declared one never replaces it.
        using var f=Project(GameVersion.USUM);var s=Open(f);Cases(GameVersion.USUM,csv).Single(c=>c.Label=="stats CSV").Apply(s,1);
        var profile=FromHistory(s);var op=profile.Operations.Single();
        var other=Configure(profile,o=>o["Template"]!["Sha256"]=new string('A',64));
        using var g=Project(GameVersion.USUM);
        check(Has(ProfileRunner.Plan(other,Open(g),new()),"config-invalid"),"Content_AnUndeclaredContentBlocks");
        var detached=Configure(profile,o=>o.Remove("Template"));
        check(Has(ProfileRunner.Plan(detached,Open(g),new()),"config-invalid"),"Content_ATemplateRunWithoutItsCsvBlocks");
        File.AppendAllText(csv,"2,,1,,,,,\n");
        await ProfileRunner.ExecuteAsync(ProfileRunner.Plan(profile,Open(g),new()),Open(g));
        check(Same(Files(Open(f)),Files(Open(g)))&&op.Embedded.Length==1,"Content_TheEmbeddedCsvRunsAfterTheOriginalFileChanged");
    }

    // ---- modern and legacy operations in one profile ------------------------------------------------------------------

    private static async Task Mixed(Action<bool,string> check)
    {
        foreach(var version in Versions)
        {
            using var a=Project(version);using var b=Project(version);
            var source=Open(a);
            var recipe=GlobalTemplateDocument.Empty(version.ToString(),a.Game.Generation);
            NativeMasterBatchBridge.Capture(recipe,new MasterBatchState(BatchAction.PersonalRandomize,new(){Abilities=true},0),a.Game.Generation);
            recipe.SetSection("Actions",new JsonArray(new JsonObject{["Id"]="personal.randomize",["Parameters"]=new JsonObject()}));
            var application=new GlobalTemplateApplication(source);
            using(var preview=await application.PreviewAsync(recipe))application.Apply(preview);
            source=Open(a);Cases(version,"").Single(c=>c.Label=="moves").Apply(source,1);
            source=Open(a);Cases(version,"").Single(c=>c.Label=="egg").Apply(source,2);
            var d=FromHistory(Open(a));
            check(d.Operations.Select(o=>o.Type).SequenceEqual([ProfileOperationRegistry.LegacyBlock,"moves.randomize","egg-moves.randomize"]),version+" mixed: legacy block and modern operations in one profile");
            var plan=ProfileRunner.Plan(d,Open(b),new());
            check(plan.Executable,version+" mixed: it plans"+Why(plan));
            if(!plan.Executable)continue;
            var report=await ProfileRunner.ExecuteAsync(plan,Open(b));
            check(Same(Files(Open(a)),Files(Open(b)))&&report.Units.Count==3,version+" mixed: the same bytes as the recipe and the editors");
            if(version!=GameVersion.USUM)continue;
            // A modern operation that cannot be applied without the legacy block keeps that dependency through the history.
            var moves=d.Operations[1] with {DependsOn=[d.Operations[0].Id],After=[],Inputs=null};
            var dependent=With(d,d.Operations[0],moves);
            using var c=Project(version);
            var ordered=ProfileRunner.Plan(dependent,Open(c),new());
            check(ordered.Executable,"mixed: a modern operation that depends on the legacy block plans"+Why(ordered));
            await ProfileRunner.ExecuteAsync(ordered,Open(c));
            var rebuilt=FromHistory(Open(c));
            check(rebuilt.Operations.Single(o=>o.Id==moves.Id).DependsOn is [var needed]&&needed==d.Operations[0].Id&&
                  ProfileV2.SelectionProblem(rebuilt,[moves.Id]) is not null,"mixed: the dependency on the legacy block survives the history");
        }
    }
}
