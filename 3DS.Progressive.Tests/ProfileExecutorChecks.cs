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
    internal static RngContext Seed(int n)=>SeedIntegrationChecks.Op(Id(n));
    internal static int[] All(IProjectEditor e)=>e.Entries.Select(x=>x.Id).ToArray();
    internal static Dictionary<string,int> Options(IProjectEditor editor,params (string Key,int Value)[] values)
    {
        var options=EditorValues.Flatten(editor.RandomOptions);foreach(var (k,v) in values)options[k]=v;return options;
    }

    /// <summary>One editor action. <see cref="Trainers"/> selects the fixture with learnsets and teams.</summary>
    private sealed record Case(string Type,string Label,Action<GameProjectSession,int> Apply,bool Trainers=false);

    /// <summary>The cases as real ones (<c>--profile-v2-real</c>): the editor's own calls, on any project of that version.</summary>
    internal static IEnumerable<RealCase> Real(GameVersion version,string csv)=>Cases(version,csv).Select((c,i)=>new RealCase("C3",c.Type,c.Label,[version],s=>c.Apply(s,100+i)));
    private static IEnumerable<Case> Cases(GameVersion version,string csv)
    {
        yield return new("moves.randomize","moves",(s,n)=>{var m=new GameMoveService(s);
            m.ApplyMovePreview(m.PreviewMoves(BatchAction.MoveRandomize,new(){MoveTypes=true,MoveCategories=true},m.Entries.Select(e=>e.Id).ToArray(),Seed(n)));});
        yield return new("moves.randomize","move numbers",(s,n)=>{var m=new GameMoveService(s);
            m.ApplyMovePreview(m.PreviewMoves(BatchAction.MoveRandomize,new(){MovePower=true,MoveAccuracy=true,MovePp=true},m.Entries.Select(e=>e.Id).ToArray(),Seed(n)));});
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
        // P2.2-F: the optional power caps by learn level travel in Settings.PowerCaps.
        yield return new("level-up-moves.randomize","level up caps",(s,n)=>{var l=new GameLevelUpService(s);l.ApplyRandomization(l.PrepareSeededRandomization(LevelUp with {PowerCaps=TrainerMovePowerTable.Default},Seed(n)));});
        yield return new("level-up-moves.metronome","level up metronome",(s,_)=>{var l=new GameLevelUpService(s);l.ApplyRandomization(l.PrepareRandomization(LevelUp,true));});
        yield return new("level-up-moves.pre-evolutions","pre-evolution moves",(s,_)=>{var l=new GameLevelUpService(s);l.ApplyRandomization(l.PreparePreEvolutions());});
        yield return new("level-up-moves.pre-evolutions","pre-evolution moves at their level",(s,_)=>{var l=new GameLevelUpService(s);l.ApplyRandomization(l.PreparePreEvolutions(true));});
        yield return new("encounters.randomize","wild",(s,n)=>{var e=new GameEncounterService(s);e.Apply(e.PreviewSeeded(Options(e),All(e),Seed(n)));});
        if(version is GameVersion.SM or GameVersion.USUM)
            yield return new("encounters.randomize","progressive wild",(s,n)=>{var e=new GameEncounterService(s);
                // Ranges that hold the synthetic species (BST 420), recorded in the options and the Wild template.
                var ranges=Enumerable.Range(0,6).SelectMany(i=>new[]{("BST."+i+".MinBST",400),("BST."+i+".MaxBST",440)});
                e.Apply(e.PreviewSeeded(Options(e,[("Progressive",1),..ranges]),All(e),Seed(n)));});
        if(OperatingSystem.IsWindows())
            yield return new("trainers.randomize","trainers",(s,n)=>{var t=new GameTrainerService(s);var o=Options(t);if(s.Generation==6)o["CHK_StoryMEvos"]=0;
                t.Apply(t.Preview(o,[1,2],Seed(n)));},Trainers:true);
        if(OperatingSystem.IsWindows())
            yield return new("trainers.randomize","trainer team rules",(s,n)=>{var t=new GameTrainerService(s);var o=Options(t,[("GlobalTeams.NoRepeats",1),("GlobalTeams.DiverseTypes",1),("GlobalTeams.ShuffleNames",1),
                ..s.Generation==7?new[]{("GlobalTeams.RandomNatures",1),("GlobalTeams.RandomEvs",1)}:[]]);if(s.Generation==6)o["CHK_StoryMEvos"]=0;t.Apply(t.Preview(o,[1,2],Seed(n)));},Trainers:true);
    }

    internal static Fixture Project(GameVersion version,bool trainers=false)
    {
        var f=trainers?TrainerMovePowerScenario.Create(version):HistoryCaptureChecks.Create(version);
        GlobalApplicationChecks.PrepareOpenable(f);
        // One trade evolution, so removing them changes something.
        var records=ModuleChecks.Read(f,"evolution").Select(r=>(byte[])r.Clone()).ToArray();
        BitConverter.GetBytes((ushort)5).CopyTo(records[1],0);BitConverter.GetBytes((ushort)2).CopyTo(records[1],4);
        f.WriteGarc(ModuleChecks.PathFor(f,"evolution"),records,f.Game.GetGARCReference("evolution"));
        // Its first stage learns a move that the evolution does not, so there is something for the reminder.
        var learnsets=ModuleChecks.Read(f,"levelup").Select(r=>(byte[])r.Clone()).ToArray();
        learnsets[1]=[33,0,1,0,45,0,1,0,22,0,7,0,255,255,255,255];
        f.WriteGarc(ModuleChecks.PathFor(f,"levelup"),learnsets,f.Game.GetGARCReference("levelup"));
        // The move reminder of the game, which the levels of those moves need.
        string code=Directory.GetFiles(f.Game.ExeFS,"*code.bin").Single();File.WriteAllBytes(code,[..File.ReadAllBytes(code),..PreEvolutionMovesChecks.Reminder(version is GameVersion.SM or GameVersion.USUM)]);
        return f;
    }
    internal static GameProjectSession Open(Fixture f)=>GameProjectSession.Open(f.Root,recoverInterruptedSave:false);
    internal static Dictionary<string,string> Files(GameProjectSession s)=>GlobalTemplateApplication.Snapshot(s);
    internal static bool Same(Dictionary<string,string> a,Dictionary<string,string> b)=>a.Count==b.Count&&a.All(p=>b.GetValueOrDefault(p.Key)==p.Value);
    private static string HistorySha(GameProjectSession s)=>ProjectHistory.Hash(JsonSerializer.SerializeToUtf8Bytes(s.History.Read()));
    internal static ProfileV2Document FromHistory(GameProjectSession s)=>
        ProfileV2FromHistory.FromProject(s.History,new(Now,"Desde el historial",ProfileId:Id(999),AppVersion:"1.1.0-preview.5")).Document;
    internal static ProfileV2Document Reseal(ProfileV2Document d)=>ProfileV2.Read(ProfileV2.Write(d with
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

    /// <summary><paramref name="part"/>: one game, or «shared», «review» and «mixed» for what does not depend on it; the parts can run at the same time. Null runs everything.</summary>
    internal static async Task Run(Action<bool,string> check,string? part=null)
    {
        using var state=new TestState();
        string folder=Path.Combine(Path.GetTempPath(),"dr-c3-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        string csv=Path.Combine(folder,"stats.csv");
        File.WriteAllText(csv,"Entry,Pokemon,HP,ATK,DEF,SPA,SPD,SPE\n1,,111,112,113,114,115,116\n25,,99,,,,,\n",Encoding.UTF8);
        try
        {
            bool shared=part is null or "shared" or "review" or "mixed" or "reminder";bool In(string name)=>part is null||part==name;
            var versions=Versions.Where(v=>part is null||v.ToString()==part).ToArray();
            if(!shared&&versions.Length==0)throw new ArgumentException("Parte desconocida: "+part);
            if(In("shared"))Registry(check);
            foreach(var version in versions)
            {
                foreach(var item in Cases(version,csv))await Module(version,item,check);
                await Integration(version,csv,check);
            }
            if(!shared)return;
            if(In("shared"))await Compatibility(csv,check);
            if(In("reminder"))foreach(var version in Versions)await Reminder(version,check);
            if(In("review"))await Review(check);
            if(In("mixed"))await Mixed(check);
        }
        finally{Directory.Delete(folder,true);}
    }

    internal static void Registry(Action<bool,string> check)
    {
        check(Profile3dsExecutors.Types.All(t=>ProfileExecutorRegistry.Default.Find(t) is Profile3dsExecutor&&ProfileOperationRegistry.Default.Find(t) is {Executable:true})&&
              Profile3dsExecutors.All().Where(e=>e is not ProfileSecondaryExecutor).SelectMany(e=>e.Types).Order(StringComparer.Ordinal).SequenceEqual(Profile3dsExecutors.Types.Order(StringComparer.Ordinal)),
              "Registry_EveryC3TypeHasOneExecutor");
        string[] later=["template.stats","patch.cro-recipes"];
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

    /// <summary>The moves of the pre-evolutions, and a randomization after them: it takes them out and adds the ones of the new lists, here and in the profile.</summary>
    private static async Task Reminder(GameVersion version,Action<bool,string> check)
    {
        foreach(bool keep in new[]{true,false})
        {
            string label=version+(keep?" reminder with levels: ":" reminder from the start: ");
            using var a=Project(version);using var b=Project(version);var original=Files(Open(a));
            static (int Move,int Level)[][] Lists(GameProjectSession s){var l=new GameLevelUpService(s);return [..l.Entries.Select(e=>l.Read(e.Index).Select(m=>(m.Move,m.Level)).ToArray())];}
            static (int Move,int Level)[] Marked((int Move,int Level)[][] lists)=>[..lists.SelectMany(l=>l).Where(m=>ReminderLevels.IsMarked(m.Level))];
            var added=new GameLevelUpService(Open(a));added.ApplyRandomization(added.PreparePreEvolutions(keep));var first=Lists(Open(a));
            check(Marked(first).Length>0&&Marked(first).Any(m=>m.Level!=ReminderLevels.First(false))==keep,label+"the lists have them");
            var random=new GameLevelUpService(Open(a));var preview=random.PrepareSeededRandomization(LevelUp,Seed(7));
            check(preview.Restored&&preview.Program.Count==0,label+"the randomization adds them again and the program is already changed");
            random.ApplyRandomization(preview);var second=Lists(Open(a));
            check(Marked(second).Length>0&&!Marked(second).SequenceEqual(Marked(first))&&new GameLevelUpService(Open(a)).PreparePreEvolutions(keep).Changes.Count==0,label+"they are the ones of the new lists");
            var metronome=new GameLevelUpService(Open(a));var only=metronome.PrepareRandomization(LevelUp,true);check(!only.Restored&&metronome.PreviewLearnsets(only).Values.All(l=>l.All(m=>m is {Move:118,Level:1})),label+"the Metronome mode leaves none");
            var d=FromHistory(Open(a));var target=Open(b);var plan=ProfileRunner.Plan(d,target,new());
            check(d.Operations.Length==2&&plan.Executable,label+"the profile plans"+Why(plan));
            var report=await ProfileRunner.ExecuteAsync(plan,target);check(Same(Files(Open(a)),Files(Open(b))),label+"the profile gives the editor's bytes");
            ProfileRunner.Undo(Open(b),report.ApplicationId);check(Same(original,Files(Open(b))),label+"undo brings back the lists and the program");
        }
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

    // ---- coordinator review: strict nested configuration (R01) and effective compatibility (R02) --------------------

    /// <summary>Replaces the embedded template of the only operation, as an edited profile would.</summary>
    private static ProfileV2Document Retemplate(ProfileV2Document d,Action<JsonObject> edit,bool indented=false)
    {
        var op=d.Operations[0];string old=op.Config["TemplateSha256"]!.GetValue<string>();
        var template=JsonNode.Parse(d.Embedded[old].Text)!.AsObject();edit(template);
        string text=template.ToJsonString(new JsonSerializerOptions{WriteIndented=indented});
        string sha=ProjectHistory.Hash(Encoding.UTF8.GetBytes(text));
        var config=(JsonObject)op.Config.DeepClone();config["TemplateSha256"]=sha;
        return Reseal(d with {Operations=[op with {Config=config,Embedded=[sha]}],Embedded=new Dictionary<string,ProfileV2Content>{{sha,new("application/json",text)}}});
    }
    /// <summary>The same property whatever case the template writes it in.</summary>
    private static string Key(JsonObject o,string name)=>o.Select(p=>p.Key).First(k=>k.Equals(name,StringComparison.OrdinalIgnoreCase));

    private static async Task Review(Action<bool,string> check)
    {
        // Runs an edited profile on an untouched project: the code it was refused with (null: it ran), and nothing written when refused.
        async Task<(string? Code,bool Untouched,Dictionary<string,string> After,ProfileRunReport? Report)> Try(GameVersion version,ProfileV2Document d,bool trainers)
        {
            using var f=Project(version,trainers);var s=Open(f);var before=Files(s);string journal=HistorySha(s);
            var plan=ProfileRunner.Plan(d,s,new());
            ProfileRunReport? report=null;
            string? code=!plan.Executable?plan.Problems[0].Code:await Code(async()=>report=await ProfileRunner.ExecuteAsync(plan,s));
            return (code,Same(before,Files(Open(f)))&&journal==HistorySha(Open(f)),Files(Open(f)),report);
        }
        async Task Refused(GameVersion version,ProfileV2Document d,string code,string label,bool trainers=false)
        {
            var r=await Try(version,d,trainers);
            check(r.Code==code&&r.Untouched,label+" ["+(r.Code??"ran")+"]");
        }
        async Task Equivalent(GameVersion version,ProfileV2Document d,Dictionary<string,string> expected,string label,bool trainers=false)
        {
            var r=await Try(version,d,trainers);
            check(r.Code is null&&Same(expected,r.After)&&r.Report!.Units.Single().Warnings.Any(w=>w.StartsWith("La configuración efectiva normaliza",StringComparison.Ordinal)),
                label+" ["+(r.Code??"ran")+"]");
        }
        (ProfileV2Document Profile,Dictionary<string,string> Result) Record(GameVersion version,Action<GameProjectSession> apply,bool trainers=false)
        {
            using var f=Project(version,trainers);apply(Open(f));
            return (FromHistory(Open(f)),Files(Open(f)));
        }

        foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})
        {
            // Three Progressive BST ranges, other than the editor's six: dynamic keys that must be accepted.
            var wild=Record(version,s=>
            {
                var e=new GameEncounterService(s);
                var ranges=new[]{(1,30),(31,60),(61,100)}.SelectMany((r,i)=>new[]{("MinLevel",r.Item1),("MaxLevel",r.Item2),("MinBST",400),("MaxBST",440),("FullRandom",0)}
                    .Select(v=>("BST."+i+"."+v.Item1,v.Item2))).ToDictionary(v=>v.Item1,v=>v.Item2);
                e.RestoreRangeOptions(ranges);
                e.Apply(e.PreviewSeeded(Options(e,[("Progressive",1),..ranges.Select(v=>(v.Key,v.Value))]),All(e),Seed(1)));
            });
            var valid=await Try(version,wild.Profile,false);
            check(valid.Code is null&&Same(wild.Result,valid.After)&&wild.Profile.Operations[0].Config["Options"]!["BST.2.MaxBST"] is not null&&
                  wild.Profile.Operations[0].Config["Options"]!["BST.3.MaxBST"] is null,version+" R01 wild: three dynamic BST ranges run as recorded");
            ProfileV2Document Wild(Action<JsonObject> edit)=>Configure(wild.Profile,c=>edit(c["Options"]!.AsObject()));
            await Refused(version,Wild(o=>o["Surprise"]=1),"executor-incompatible",version+" R01 wild: an unknown nested option blocks");
            await Refused(version,Wild(o=>o.Remove("UniquePerTable")),"executor-incompatible",version+" R01 wild: a missing option blocks");
            await Refused(version,Wild(o=>o["BST"]=101),"executor-incompatible",version+" R01 wild: a value out of range blocks");
            await Refused(version,Wild(o=>o["BST.0.Color"]=1),"config-invalid",version+" R01 wild: an unknown range field blocks");
            await Refused(version,Wild(o=>o.Remove("BST.1.MinBST")),"config-invalid",version+" R01 wild: an incomplete range blocks");
            await Refused(version,Wild(o=>{foreach(var key in o.Select(p=>p.Key).Where(k=>k.StartsWith("BST.1.")).ToArray())o.Remove(key);}),"config-invalid",version+" R01 wild: a gap between ranges blocks");
        }
        {
            var wild=Record(GameVersion.USUM,s=>Cases(GameVersion.USUM,"").Single(c=>c.Label=="wild").Apply(s,1));
            await Refused(GameVersion.USUM,Retemplate(wild.Profile,t=>t[Key(t,"version")]=2),"executor-incompatible","R01 wild template: another version blocks");
            await Refused(GameVersion.USUM,Retemplate(wild.Profile,t=>t[Key(t,"game")]="ORAS"),"executor-incompatible","R01 wild template: another game blocks");
            await Refused(GameVersion.USUM,Retemplate(wild.Profile,t=>t[Key(t,"g1")]=false),"config-mismatch","R02 wild: a template that disagrees with the options is not silently replaced");
            await Equivalent(GameVersion.USUM,Retemplate(wild.Profile,_=>{}),wild.Result,"R02 wild: the same template written otherwise is equivalent");
        }
        if(OperatingSystem.IsWindows())
            foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})
            {
                // The rules of the trainer selected in the editor (not the first one) are part of the controls.
                var trainers=Record(version,s=>
                {
                    var t=new GameTrainerService(s);t.SelectOptionsEntry(2);var o=Options(t);if(s.Generation==6)o["CHK_StoryMEvos"]=0;
                    t.Apply(t.Preview(o,[1,2],Seed(1)));
                },true);
                var controls=trainers.Profile.Operations[0].Config["Controls"]!.AsObject();
                var valid=await Try(version,trainers.Profile,true);
                check(controls["Rule.2.CapUse"] is not null&&controls["Rule.1.CapUse"] is null&&valid.Code is null&&Same(trainers.Result,valid.After),
                    version+" R01 trainers: the rules of another selected trainer run as recorded ["+(valid.Code??"ran")+"]");
                ProfileV2Document Controls(Action<JsonObject> edit)=>Configure(trainers.Profile,c=>edit(c["Controls"]!.AsObject()));
                await Refused(version,Controls(o=>o["CHK_Surprise"]=1),"executor-incompatible",version+" R01 trainers: an unknown control blocks",true);
                await Refused(version,Controls(o=>o.Remove("CHK_RandomPKM")),"executor-incompatible",version+" R01 trainers: a missing control blocks",true);
                await Refused(version,Controls(o=>o["CHK_RandomPKM"]=2),"executor-incompatible",version+" R01 trainers: a value out of range blocks",true);
                await Refused(version,Controls(o=>o.Remove("Rule.2.LevelCap")),"executor-incompatible",version+" R01 trainers: an incomplete trainer rule blocks",true);
                await Refused(version,Controls(o=>o["Rule.999999.CapUse"]=0),"executor-incompatible",version+" R01 trainers: a rule for a trainer the game does not have blocks",true);
                await Refused(version,Controls(o=>o["Rule.x.CapUse"]=0),"config-invalid",version+" R01 trainers: a malformed rule key blocks",true);
                await Refused(version,Controls(o=>o["BST.0.Color"]=0),"config-invalid",version+" R01 trainers: an unknown range field blocks",true);
                await Refused(version,Retemplate(trainers.Profile,t=>t["Surprise"]=1),"executor-incompatible",version+" R01 trainer template: an unknown member blocks",true);
                await Refused(version,Retemplate(trainers.Profile,t=>t[Key(t,"Game")]="ORAS"),"executor-incompatible",version+" R01 trainer template: another game blocks",true);
                await Refused(version,Retemplate(trainers.Profile,t=>
                {
                    var caps=t[Key(t,"LevelCaps")]!.AsObject();
                    caps[Key(caps,"Trainers")]!.AsArray().Add(new JsonObject{["TrainerID"]=60000,["Use"]=true});
                }),"executor-incompatible",version+" R01 trainer template: a rule for a trainer the game does not have blocks",true);
                // The controls win over the template in the engine: a template that says otherwise would be silently overridden.
                await Refused(version,Retemplate(trainers.Profile,t=>
                {
                    var caps=t[Key(t,"LevelCaps")]!.AsObject();string gap=Key(caps,"PreviousTrainerGap");
                    caps[gap]=caps[gap]!.GetValue<int>()==7?8:7;
                }),"config-mismatch",version+" R02 trainers: a template that disagrees with the controls blocks",true);
                await Equivalent(version,Retemplate(trainers.Profile,_=>{},indented:true),trainers.Result,version+" R02 trainers: the same template written otherwise is equivalent",true);
                await Equivalent(version,Controls(o=>{foreach(string key in ProfileTrainersExecutor.HistoricalControls)o.Remove(key);}),trainers.Result,
                    version+" R02 trainers: controls recorded before Progressive Move Power are equivalent",true);
            }
        {
            var egg=Record(GameVersion.USUM,s=>Cases(GameVersion.USUM,"").Single(c=>c.Label=="egg").Apply(s,1));
            int count;using(var f=Project(GameVersion.USUM))count=new GameEggMoveService(Open(f)).Entries.Count;
            await Equivalent(GameVersion.USUM,Configure(egg.Profile,c=>c["Scope"]=new JsonArray(Enumerable.Range(1,count).Reverse().Select(i=>(JsonNode)JsonValue.Create(i)!).ToArray())),
                egg.Result,"R02 scope: every record listed, in any order, is All");
            var level=Record(GameVersion.USUM,s=>{var l=new GameLevelUpService(s);l.ApplyRandomization(l.PrepareSeededRandomization(LevelUp with {ScalePowerByLevel=false},Seed(1)));});
            await Equivalent(GameVersion.USUM,Configure(level.Profile,c=>
            {
                c["Settings"]!.AsObject().Remove("ScalePowerByLevel");
                c["Exclusions"]=new JsonArray(c["Exclusions"]!.AsArray().Reverse().Select(n=>n!.DeepClone()).ToArray());
            }),level.Result,"R02 level up: exclusions as a set and an older record without the power order are equivalent");

            // The state an earlier operation leaves is checked again: here it changes the number of types before the moves run.
            var moves=Record(GameVersion.USUM,s=>Cases(GameVersion.USUM,"").Single(c=>c.Label=="moves").Apply(s,1));
            using var target=Project(GameVersion.USUM);var session=Open(target);var before=Files(session);
            var reference=target.Game.GetGARCReference("gametext");
            byte[] text=TextFile.GetBytes(target.Game,Enumerable.Range(0,999).Select(i=>"Entry"+i).ToArray());
            string temporary=Path.Combine(target.Root,"..",Guid.NewGuid().ToString("N"));
            target.WriteGarc(temporary,Enumerable.Range(0,target.Game.GameText.Max(row=>row.Index)+1).Select(_=>text).ToArray(),reference);
            byte[] fewer=File.ReadAllBytes(temporary);File.Delete(temporary);
            var rewrite=new Rewrite(Enumerable.Range(0,10).Select(language=>Path.GetRelativePath(target.Root,
                Path.Combine(target.Game.RomFS,reference.GetRelativeGARC(language,"gametext").Reference))).ToArray(),fewer);
            var first=moves.Profile.Operations[0] with {Id=Id(500).ToString("D"),Type="shops.presets",Algo=OperationTypeRegistry.Get("shops.presets").Algorithm,
                Title="Cambia los tipos",Config=new JsonObject(),Rng=new(ProfileOperationRegistry.RngNone),Reproduction=new("exact"),After=[],Inputs=null};
            var both=With(moves.Profile,first,moves.Profile.Operations[0] with {After=[],Inputs=null});
            var plan=ProfileRunner.Plan(both,session,new(),new ProfileExecutorRegistry([rewrite,new ProfileMovesExecutor()]));
            check(plan.Executable&&await Code(()=>ProfileRunner.ExecuteAsync(plan,session))=="executor-incompatible"&&rewrite.Ran&&Same(before,Files(Open(target))),
                "R02 staging: compatibility is checked again on what the earlier operations leave"+Why(plan));
        }
    }

    /// <summary>Test executor of a type without a production one: writes the same bytes into some files of the stage.</summary>
    private sealed class Rewrite(string[] files,byte[] bytes):ProfileOperationExecutor
    {
        internal bool Ran;
        internal override IReadOnlyCollection<string> Types=>["shops.presets"];
        internal override ProfileUnitResult Execute(ProfileUnitContext c)
        {
            foreach(string file in files)if(c.Stage.Exists(file))c.Stage.Write(file,bytes);
            Ran=true;return new(){Potential="exact"};
        }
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
