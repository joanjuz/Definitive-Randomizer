using System.IO;
using System.Reflection;
using System.Windows.Controls;
using pk3DS.Core;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

/// <summary>
/// The main randomizations of the 3DS editors run as <c>dr-seed-1</c> operations: Pokémon (Personal), moves, evolutions, egg
/// moves, Level Up moves, trainers and wild encounters, in X/Y, ORAS, Sun/Moon and Ultra Sun/Ultra Moon. Synthetic tables; no
/// ROM, not in game. It checks seeds, isolation, identity and the history; it does not attest the exact reproduction of a ROM.
/// </summary>
internal static class SeedIntegrationChecks
{
    internal const ulong Master=18446744073709551557UL;
    internal static readonly Guid A=Guid.Parse("6f1c9a52-3b7e-4d0a-9c11-2a8e5b7d4f03"),B=Guid.Parse("0d2b4e6f-8a1c-4e3d-b5f7-9c0a1e2d3f40");
    internal static RngContext Op(Guid id)=>RngContext.ForOperation(Master,id);
    private sealed record Prepared(byte[] Output,int Seed,int Changes,RngContext? Rng,Action Apply);
    private sealed record Editor(string Name,string Table,string Type,Func<GameVersion,Fixture> Make,Func<GameProjectSession,RngContext,Prepared> Prepare);
    private static readonly FieldInfo FirstPool=typeof(MoveRandomizer).GetField("first",BindingFlags.NonPublic|BindingFlags.Static)!;
    private static readonly LevelUpRandomSettings LevelUp=new(false,true,60,true,12,true,true,40,true,true);

    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        foreach(var version in new[]{GameVersion.XY,GameVersion.ORAS,GameVersion.SM,GameVersion.USUM})
        {
            foreach(var editor in Editors())Operation(version,editor,check);
            Reorder(version,check);
            Unchanged(version,check);
            Failures(version,check,reject);
            Legacy(version,check);
        }
        EditorRoute(check);
        SeedSecondaryChecks.Run(check,reject);
        FirstMoveSequence(check);
        Concurrency(check);
        if(OperatingSystem.IsWindows())
        {
            foreach(var version in new[]{GameVersion.SM,GameVersion.USUM})TrainerSanitize(version,check);
            foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})TrainerRuns(version,check,reject);
        }
        bool automated=ThreeDS.Progressive.StudioDialog.AutomatedChecks;ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;
        try{PokemonRoute(check);LevelUpRoute(check);SeedSecondaryChecks.Routes(check);}
        finally{ThreeDS.Progressive.StudioDialog.AutomatedChecks=automated;}
    }

    private static byte[] Join(IEnumerable<byte[]> parts)=>parts.SelectMany(p=>p).ToArray();
    private static Prepared Of(EditorProposal p,Action<EditorProposal> apply)=>new(Join(p.Files.Select(f=>f.Proposed())),p.Seed,p.Changes.Count,p.Capture?.Rng,()=>apply(p));
    private static Prepared Of(BatchPreview p,Action<BatchPreview> apply)=>new(Join(p.CopyRecords()),p.Seed,p.Changes.Count,p.Capture?.Rng,()=>apply(p));
    private static Dictionary<string,int> Options(IProjectEditor editor,params (string Key,int Value)[] values)
    {
        var options=EditorValues.Flatten(editor.RandomOptions);foreach(var (k,v) in values)options[k]=v;return options;
    }
    private static IEnumerable<Editor> Editors()
    {
        Fixture Tables(GameVersion v)=>HistoryCaptureChecks.Create(v);
        yield return new("Pokémon","personal","personal.randomize",Tables,(s,rng)=>Of(s.PreviewPersonal(BatchAction.PersonalRandomize,
            new BatchSettings{Seed=-5,Types=true,Abilities=true,Stats=true},s.Entries.Select(e=>e.Index).ToArray(),rng),s.ApplyPersonalPreview));
        yield return new("Movimientos","move","moves.randomize",Tables,(s,rng)=>{var m=new GameMoveService(s);
            return Of(m.PreviewMoves(BatchAction.MoveRandomize,new BatchSettings{MoveTypes=true,MoveCategories=true},m.Entries.Select(e=>e.Id).ToArray(),rng),m.ApplyMovePreview);});
        yield return new("Evoluciones","evolution","evolutions.randomize",Tables,(s,rng)=>{var e=new GameEvolutionService(s);
            return Of(e.Preview(Options(e,("Operation",1)),e.Entries.Select(x=>x.Id).ToArray(),rng),e.Apply);});
        yield return new("Evoluciones personalizadas","evolution","evolutions.customize",Tables,(s,rng)=>{var e=new GameEvolutionService(s);
            return Of(e.Preview(Options(e,("Operation",0)),e.Entries.Select(x=>x.Id).ToArray(),rng),e.Apply);});
        yield return new("Movimientos huevo","eggmove","egg-moves.randomize",Tables,(s,rng)=>{var e=new GameEggMoveService(s);
            return Of(e.Preview(Options(e,("Count",7)),e.Entries.Select(x=>x.Id).ToArray(),rng),e.Apply);});
        yield return new("Level Up","levelup","level-up-moves.randomize",Tables,(s,rng)=>{var l=new GameLevelUpService(s);var p=l.PrepareSeededRandomization(LevelUp,rng);
            return new(p.Output,rng.Seed32,p.Changes.Count,p.Capture?.Rng,()=>l.ApplyRandomization(p));});
        yield return new("Encuentros salvajes","encdata","encounters.randomize",Tables,(s,rng)=>{var e=new GameEncounterService(s);
            return Of(e.PreviewRecords(Options(e),e.Entries.Select(x=>x.Id).ToArray(),rng),e.Apply);});
        if(OperatingSystem.IsWindows())
            yield return new("Entrenadores","trpoke","trainers.randomize",TrainerMovePowerScenario.Create,(s,rng)=>{var t=new GameTrainerService(s);
                var o=Options(t);if(s.Generation==6)o["CHK_StoryMEvos"]=0;return Of(t.Preview(o,[1,2],rng),t.Apply);});
    }
    private static GameProjectSession Reopen(Fixture f){f.Game.InitializePersonal();f.Game.InitializeMoves();return Fixture.CreateSession(f.Game,f.Root,f.PersonalPath);}
    private static (HistoryEntry Entry,HistoryOperationRecord Op,HistoryExtensionSnapshot Snapshot) Last(Fixture f)
    {
        var snapshot=f.Session.History.ReadExtended();var entry=snapshot.Document.Entries[^1];
        return (entry,snapshot.Links[entry.Id].Op!,snapshot);
    }
    private static int Count(Fixture f)=>f.Session.History.Read().Entries.Count;
    /// <summary>
    /// Changes the generator and the first-move pool outside: a scoped operation must not see or keep them. <c>Next</c> is the
    /// value the outer generator gives next if nothing drew from it.
    /// </summary>
    internal static (Random Rand,object Pool,int? Next) Perturb()
    {
        Util.ReseedRand(-31337);_=Util.Rand.Next();var pool=FirstPool.GetValue(null)!;
        var probe=new Random(-31337);probe.Next();
        return (Util.Rand,pool,probe.Next());
    }
    /// <summary>Same objects, nothing drawn from the outer generator (its next value is unchanged), no scope left open.</summary>
    internal static bool Untouched((Random Rand,object Pool,int? Next) outer)=>ReferenceEquals(Util.Rand,outer.Rand)&&ReferenceEquals(FirstPool.GetValue(null),outer.Pool)&&
        RngScope.Current is null&&!RngScope.HeldByCurrentThread&&(outer.Next is not {} next||Util.Rand.Next()==next);
    internal static void Scramble(int seed,int draws){Util.ReseedRand(seed);for(int i=0;i<draws;i++)MoveRandomizer.GetRandomFirstMoveAny();}

    /// <summary>Seed, determinism, isolation, sessions, history and exact reproduction of the recorded seed for one editor.</summary>
    private static void Operation(GameVersion version,Editor editor,Action<bool,string> check)
    {
        using var f=editor.Make(version);string label=$"{version} {editor.Name}";
        string path=ModuleChecks.PathFor(f,editor.Table);byte[] before=File.ReadAllBytes(path);int count=Count(f);
        var outer=Perturb();
        var first=editor.Prepare(f.Session,Op(A));
        check(first.Seed==Op(A).Seed32&&first.Rng is {Scheme:"dr-seed-1",Isolation:"scoped"},label+": the engine receives the derived 32-bit seed");
        check(first.Changes>0,label+": the synthetic operation actually randomizes");
        check(Untouched(outer),label+": the outer generator and FirstMoveSequence come back untouched; preparing the operation draws nothing outside its scope");
        check(Count(f)==count&&File.ReadAllBytes(path).SequenceEqual(before),label+": a preview writes and records nothing");
        Scramble(5,7);outer=Perturb();
        var second=editor.Prepare(f.Session,Op(A));
        check(second.Output.SequenceEqual(first.Output)&&second.Changes==first.Changes&&Untouched(outer),label+": same seed, configuration, identity and inputs give the same result whatever the outer state");
        var other=editor.Prepare(Reopen(f),Op(A));
        check(other.Output.SequenceEqual(first.Output),label+": another session gives the same result");
        check(editor.Prepare(f.Session,Op(B)).Seed==Op(B).Seed32&&Op(B).Seed32!=Op(A).Seed32,label+": another identity derives its own seed");

        first.Apply();
        var (entry,op,snapshot)=Last(f);
        check(op.Type==editor.Type&&op.Rng is {Scheme:"dr-seed-1",Isolation:"scoped",Derivation:{Mode:"derived",Rom:null}}&&op.Rng.Derivation.Operation==A.ToString("D")&&
            op.OperationId==A.ToString("D")&&op.Rng.Master==DrSeed.Format(Master)&&op.Rng.Seed32==first.Seed&&op.Rng.Streams.Length==0&&op.Rng.Derivation.Streams.Length==0&&
            RngContext.Problem(op.Rng) is null,label+": Historial V3 records the dr-seed-1 seed actually used, keyed by the operation, without streams");
        check(snapshot.Applications[op.ApplicationId].Master==DrSeed.Format(Master)&&!entry.Parameters.ContainsKey("Seed"),label+": the application keeps its master; the journal keeps no seed");
        byte[] applied=File.ReadAllBytes(path);

        // The recorded seed is verifiable: undo, then reproduce it explicitly under a new identity.
        RestorePoints.Undo(f.Session.History,f.Root,entry.Id);
        check(File.ReadAllBytes(path).SequenceEqual(before),label+": undo restores the table");
        var replay=editor.Prepare(Reopen(f),RngContext.Reproduce(op.Rng!));
        check(replay.Output.SequenceEqual(first.Output),label+": the recorded seed reproduces the applied preview");
        replay.Apply();
        var again=Last(f).Op;
        check(File.ReadAllBytes(path).SequenceEqual(applied)&&again.Rng is {Derivation.Mode:"explicit"}&&again.Rng.Derivation.Operation==A.ToString("D")&&
            again.OperationId!=A.ToString("D")&&again.Rng.Seed32==op.Rng!.Seed32&&RngContext.Problem(again.Rng) is null,label+": an explicit reproduction gives the same bytes under a new identity");
    }

    /// <summary>Two independent operations applied in either order keep their seeds and their results.</summary>
    private static void Reorder(GameVersion version,Action<bool,string> check)
    {
        var editors=Editors().ToDictionary(e=>e.Name);var egg=editors["Movimientos huevo"];var evo=editors["Evoluciones"];
        (byte[] Egg,byte[] Evo,int EggSeed,int EvoSeed) Run(bool eggFirst)
        {
            using var f=HistoryCaptureChecks.Create(version);
            if(eggFirst){egg.Prepare(f.Session,Op(A)).Apply();evo.Prepare(f.Session,Op(B)).Apply();}
            else{evo.Prepare(f.Session,Op(B)).Apply();egg.Prepare(f.Session,Op(A)).Apply();}
            var ops=f.Session.History.ReadExtended().Effective().Select(e=>e.Operation).ToArray();
            return (File.ReadAllBytes(ModuleChecks.PathFor(f,"eggmove")),File.ReadAllBytes(ModuleChecks.PathFor(f,"evolution")),
                ops.Single(o=>o.Type=="egg-moves.randomize").Rng!.Seed32,ops.Single(o=>o.Type=="evolutions.randomize").Rng!.Seed32);
        }
        var x=Run(true);var y=Run(false);
        check(x.EggSeed==y.EggSeed&&x.EvoSeed==y.EvoSeed&&x.EggSeed==Op(A).Seed32&&x.EvoSeed==Op(B).Seed32,version+" reordering independent operations keeps their seeds");
        check(x.Egg.SequenceEqual(y.Egg)&&x.Evo.SequenceEqual(y.Evo),version+" reordering independent operations keeps their results");
    }

    /// <summary>A valid randomization that changes nothing is still a recorded operation with its seed.</summary>
    private static void Unchanged(GameVersion version,Action<bool,string> check)
    {
        using var f=HistoryCaptureChecks.Create(version);var e=new GameEvolutionService(f.Session);
        var proposal=e.Preview(Options(e,("Operation",0),("Species",0),("Trade",0)),e.Entries.Select(x=>x.Id).ToArray(),Op(A));
        check(proposal.Changes.Count==0&&proposal.CanApply,version+" an operation without changes can be applied");
        e.Apply(proposal);var (entry,op,_)=Last(f);
        check(entry.Parameters.ContainsKey(ProjectHistory.NoFileChanges)&&op is {Type:"evolutions.customize",Rng.Scheme:"dr-seed-1"}&&op.OperationId==A.ToString("D"),version+" an operation without changes is recorded with its seed");
    }

    /// <summary>Errors inside and after the scope leave no partial change and no scoped generator behind.</summary>
    private static void Failures(GameVersion version,Action<bool,string> check,Action<Action,string> reject)
    {
        using var f=HistoryCaptureChecks.Create(version);var outer=Perturb();int count=Count(f);
        var wild=new GameEncounterService(f.Session);
        reject(()=>wild.PreviewRecords(Options(wild),[int.MaxValue],Op(A)),version+" an error inside the scope fails");
        check(Untouched(outer)&&Count(f)==count,version+" an error inside the scope restores the outer state and records nothing");
        string path=ModuleChecks.PathFor(f,"eggmove");byte[] before=File.ReadAllBytes(path);
        var eggs=new GameEggMoveService(f.Session);var proposal=eggs.Preview(Options(eggs,("Count",7)),eggs.Entries.Select(x=>x.Id).ToArray(),Op(A));
        f.Session.History.AfterReplace=_=>throw new IOException("synthetic failure");
        try{reject(()=>eggs.Apply(proposal),version+" an interrupted application fails");}
        finally{f.Session.History.AfterReplace=null;}
        check(File.ReadAllBytes(path).SequenceEqual(before)&&Count(f)==count,version+" an interrupted application leaves no partial change");
        File.WriteAllBytes(path,[..before.Take(before.Length-1),(byte)(before[^1]^0xFF)]);
        reject(()=>eggs.Apply(proposal),version+" a stale proposal fails");
        check(Count(f)==count,version+" a stale proposal records nothing");
    }

    /// <summary>Replays and the explicit legacy entry points keep their seeds and their shared flow.</summary>
    private static void Legacy(GameVersion version,Action<bool,string> check)
    {
        using var f=HistoryCaptureChecks.Create(version);
        check(OperationSeeds.ForEditor() is {Scheme:"dr-seed-1"} a&&OperationSeeds.ForEditor() is {} b&&a.OperationKey!=b.OperationKey,version+" each direct editor action is a new operation");
        var moves=new GameMoveService(f.Session);
        var legacy=moves.PreviewMoves(BatchAction.MoveRandomize,new BatchSettings{Seed=-77,MoveTypes=true},moves.Entries.Select(e=>e.Id).ToArray());
        check(legacy.Seed==-77&&legacy.Capture!.Rng!.Describe() is {Scheme:"legacy-int32",Seed32:-77,Master:null},version+" the legacy entry point keeps negative int32 seeds");
        var wild=new GameEncounterService(f.Session);
        check(wild.Preview(Options(wild),wild.Entries.Select(e=>e.Id).ToArray(),-3).Capture!.Rng!.Describe() is {Scheme:"legacy-int32",Seed32:-3,Isolation:"local-random"},version+" the legacy local generator keeps its seed");
        using(HistoryCapture.Suppress())
        {
            check(OperationSeeds.ForEditor() is null,version+" a replay creates no dr-seed-1 operation");
            var outer=Perturb();var eggs=new GameEggMoveService(f.Session);
            var replay=eggs.Preview(Options(eggs,("Count",7)),eggs.Entries.Select(e=>e.Id).ToArray());
            check(replay.Capture!.Rng!.Scheme=="legacy-int32"&&!ReferenceEquals(Util.Rand,outer.Rand)&&RngScope.Current is null,version+" a replay keeps the legacy seed and its shared generator flow");
        }
    }

    /// <summary>The «Randomizar movimientos» tool of the move editor creates the operation; the other actions keep their path.</summary>
    private static void EditorRoute(Action<bool,string> check)
    {
        using var f=HistoryCaptureChecks.Create(GameVersion.USUM);
        var view=new ThreeDS.Progressive.MoveEditorView(f.Session);
        var tools=typeof(ThreeDS.Progressive.MoveEditorView).GetField("_tools",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(view)!;
        var generate=(Func<BatchAction,BatchSettings,IReadOnlyList<int>,BatchPreview>)typeof(ThreeDS.Progressive.BatchToolsView).GetField("_generate",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(tools)!;
        var random=generate(BatchAction.MoveRandomize,new BatchSettings{Seed=12,MoveTypes=true},[1,2,3]);
        check(random.Capture!.Rng is {Scheme:"dr-seed-1"} rng&&random.Seed==rng.Seed32,"Move editor: «Randomizar movimientos» is a dr-seed-1 operation and shows its seed");
        check(generate(BatchAction.Metronome,new BatchSettings(),[1,2,3]).Capture!.Rng is null,"Move editor: Metronome keeps its path without a seed");
    }

    /// <summary>
    /// The first-move pool of <see cref="MoveRandomizer"/> keeps its order between calls. An operation starts it from the
    /// canonical pool whatever ran before, and the outer pool (the same object, in the same order) comes back afterwards.
    /// </summary>
    private static void FirstMoveSequence(Action<bool,string> check)
    {
        int[] Draw(){using var scope=Op(A).Scope();return Enumerable.Range(0,12).Select(_=>MoveRandomizer.GetRandomFirstMoveAny()).ToArray();}
        var outer=Perturb();int[] first=Draw();
        check(Untouched(outer),"FirstMoveSequence: the outer pool comes back after an operation");
        // Another outer order and generator: the operation does not see them.
        Scramble(77,9);
        outer=(Util.Rand,FirstPool.GetValue(null)!,null);int[] second=Draw();
        check(first.SequenceEqual(second)&&Untouched(outer),"FirstMoveSequence: an operation draws the same first moves whatever the outer pool order");
        // A legacy block inherits the outer order (P1.3-A): with another order it draws otherwise, so the reset is what isolates.
        int[] Inherited(){using var scope=RngScope.EnterLegacyBlock(Op(A).Seed32);return Enumerable.Range(0,12).Select(_=>MoveRandomizer.GetRandomFirstMoveAny()).ToArray();}
        Scramble(-31337,3);int[] inheritedA=Inherited();Scramble(77,9);int[] inheritedB=Inherited();
        check(!inheritedA.SequenceEqual(inheritedB),"FirstMoveSequence: without the canonical reset the outer order changes the draws");
    }

    /// <summary>
    /// An operation and a legacy run on two threads. The legacy run (Level Up with a fixed int seed) holds the generator while it
    /// reseeds and draws, so it waits for the operation's scope instead of replacing its generator, and both keep their results.
    /// </summary>
    private static void Concurrency(Action<bool,string> check)
    {
        using var f=HistoryCaptureChecks.Create(GameVersion.USUM);
        byte[] reference=new GameLevelUpService(f.Session).PrepareSeededRandomization(LevelUp,4242).Output;
        int[] expected=Draws(new Random(Op(A).Seed32));
        using var held=new ManualResetEventSlim();using var release=new ManualResetEventSlim();
        int[]? scoped=null;byte[]? legacy=null;Exception? failure=null;
        var operation=new Thread(()=>{try{using var scope=Op(A).Scope();held.Set();release.Wait();scoped=Draws(Util.Rand);}catch(Exception ex){failure=ex;}});
        operation.Start();held.Wait();
        var old=new Thread(()=>{try{legacy=new GameLevelUpService(f.Session).PrepareSeededRandomization(LevelUp,4242).Output;}catch(Exception ex){failure=ex;}});
        old.Start();
        bool waited=!old.Join(500);
        release.Set();operation.Join();old.Join();
        check(failure is null&&waited,"Concurrency: a legacy run waits while an operation holds the generator");
        check(scoped is not null&&scoped.SequenceEqual(expected),"Concurrency: the operation keeps its own generator while a legacy run waits");
        check(legacy is not null&&legacy.SequenceEqual(reference),"Concurrency: the legacy run keeps its seed and its sequence");

        // Real operations side by side: dr-seed-1 egg moves and legacy Level Up, three times each.
        var eggs=Editors().Single(e=>e.Name=="Movimientos huevo");byte[] eggReference=eggs.Prepare(f.Session,Op(A)).Output;
        var results=new System.Collections.Concurrent.ConcurrentBag<bool>();
        var threads=new[]
        {
            new Thread(()=>{for(int i=0;i<3;i++)results.Add(eggs.Prepare(f.Session,Op(A)).Output.SequenceEqual(eggReference));}),
            new Thread(()=>{for(int i=0;i<3;i++)results.Add(new GameLevelUpService(f.Session).PrepareSeededRandomization(LevelUp,4242).Output.SequenceEqual(reference));}),
        };
        foreach(var t in threads)t.Start();foreach(var t in threads)t.Join();
        check(results.Count==6&&results.All(r=>r),"Concurrency: an operation and a legacy run in parallel give their sequential results");

        // The trainer engine runs on its own STA thread: a caller holding the generator is refused, never left waiting.
        using var trainers=TrainerMovePowerScenario.Create(GameVersion.USUM);Exception? refused=null;bool finished=false;
        var holder=new Thread(()=>
        {
            try{using var scope=Op(B).Scope();var t=new GameTrainerService(trainers.Session);t.Preview(Options(t),[1,2],Op(A));}
            catch(InvalidOperationException ex){refused=ex;}
            finished=true;
        });
        holder.SetApartmentState(ApartmentState.MTA);holder.Start();
        check(holder.Join(TimeSpan.FromMinutes(2))&&finished&&refused is not null&&!RngScope.HeldByCurrentThread,"Concurrency: the trainer engine refuses a caller that holds the generator instead of deadlocking");
    }
    private static int[] Draws(Random random)=>Enumerable.Range(0,5).Select(_=>random.Next()).ToArray();

    /// <summary>
    /// Gen7 trainers with moves from the level-up table replace banned moves with <see cref="MoveRandomizer.GetRandomFirstMove(int)"/>:
    /// the real path that reads FirstMoveSequence.
    /// </summary>
    private static void TrainerSanitize(GameVersion version,Action<bool,string> check)
    {
        using var f=TrainerMovePowerScenario.Create(version);
        // Struggle (banned) in every learnset: the current moves always contain it.
        var learn=new pk3DS.Core.Structures.Learnset6(new byte[4]){Moves=[33,45,165,52],Levels=[1,1,1,1]};
        f.WriteGarc(ModuleChecks.PathFor(f,"levelup"),Enumerable.Range(0,840).Select(_=>learn.Write()).ToArray(),f.Game.GetGARCReference("levelup"));f.Game.InitializeLearnset();
        var host=new ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerLogicHost(f.Game,ModuleChecks.Read(f,"trdata"),ModuleChecks.Read(f,"trpoke"));
        var options=TrainerMovePowerScenario.Options(host,2);
        string Print((byte[][] Headers,byte[][] Teams) run)=>Convert.ToHexString(Join(run.Teams));
        var outer=Perturb();string a=Print(host.Run(options,Op(A).Scope));
        check(Untouched(outer),version+" trainer sanitize: the outer generator and FirstMoveSequence come back untouched");
        Scramble(77,9);outer=(Util.Rand,FirstPool.GetValue(null)!,null);string b=Print(host.Run(options,Op(A).Scope));
        check(a==b&&Untouched(outer),version+" trainer sanitize: same result whatever the outer first-move pool");
        var moves=TrainerMovePowerScenario.Team(f,host.Run(options,Op(A).Scope).Teams).SelectMany(t=>t.Moves).ToArray();
        int[] firstMoves=[1,40,52,55,64,71,84,98,122,141];
        check(!moves.Contains(165)&&moves.Any(m=>firstMoves.Contains(m)&&m!=52),version+" trainer sanitize: the banned move is replaced from the first-move pool");
        // The legacy run from the canonical pool equals the operation; from another pool order it does not: the path reads it.
        MoveRandomizer.ResetFirstMoveSequence();string legacy=Print(host.Run(options,Op(A).Seed32));
        Scramble(77,9);string shifted=Print(host.Run(options,Op(A).Seed32));
        check(legacy==a&&shifted!=a,version+" trainer sanitize: the scope starts from the canonical pool the legacy run would need");
    }

    /// <summary>
    /// Trainer runs with other options in between give the same result (the engine's static settings and caches do not leak
    /// between runs), and preparing a run (Capture, forms) draws nothing from the outer generator.
    /// </summary>
    private static void TrainerRuns(GameVersion version,Action<bool,string> check,Action<Action,string> reject)
    {
        using var f=TrainerMovePowerScenario.Create(version);var t=new GameTrainerService(f.Session);
        var first=Options(t);if(f.Game.Generation==6)first["CHK_StoryMEvos"]=0;
        var other=new Dictionary<string,int>(first);
        foreach(var key in other.Keys.Where(k=>k.StartsWith("CHK_",StringComparison.Ordinal)).Take(6).ToArray())other[key]=1-other[key];
        string Run(Dictionary<string,int> o,Guid id)=>Convert.ToHexString(Join(t.Preview(o,[1,2,3],Op(id)).Files.Select(x=>x.Proposed())));
        var outer=Perturb();string a=Run(first,A);
        check(Untouched(outer),version+" trainers: Capture and the option forms draw nothing from the outer generator");
        _=Run(other,B);t.RestoreOptions(t.CaptureOptions(first));
        check(Run(first,A)==a,version+" trainers: a run with other options in between leaves no static state behind");
    }

    /// <summary>«Randomizar Pokémon» from the main window: dr-seed-1 created by the view, effective seed shown, applied without drawing again.</summary>
    private static void PokemonRoute(Action<bool,string> check)
    {
        using var f=HistoryCaptureChecks.Create(GameVersion.USUM);
        var main=new ThreeDS.Progressive.MainWindow();main.LoadProject(f.Session);
        var flags=BindingFlags.NonPublic|BindingFlags.Instance;
        var tool=(ThreeDS.Progressive.BatchToolsView)typeof(ThreeDS.Progressive.MainWindow).GetField("_personalTools",flags)!.GetValue(main)!;
        tool.OpenAction(BatchAction.PersonalRandomize);
        typeof(ThreeDS.Progressive.BatchToolsView).GetMethod("Preview_Click",flags)!.Invoke(tool,[null,new System.Windows.RoutedEventArgs()]);
        var preview=(BatchPreview)typeof(ThreeDS.Progressive.BatchToolsView).GetField("_preview",flags)!.GetValue(tool)!;
        var rng=preview.Capture!.Rng!;var seedText=(TextBlock)typeof(ThreeDS.Progressive.BatchToolsView).GetField("SeedText",flags)!.GetValue(tool)!;
        check(rng.Scheme=="dr-seed-1"&&preview.Seed==rng.Seed32&&seedText.Text==rng.Seed32.ToString(System.Globalization.CultureInfo.InvariantCulture),"PokemonUi: the preview is a dr-seed-1 operation and shows its effective seed");
        byte[][] expected=preview.CopyRecords();
        Scramble(-7,4);
        typeof(ThreeDS.Progressive.BatchToolsView).GetMethod("Apply_Click",flags)!.Invoke(tool,[null,new System.Windows.RoutedEventArgs()]);
        var op=Last(f).Op;var applied=ModuleChecks.Read(f,"personal");
        check(op is {Type:"personal.randomize",Rng.Scheme:"dr-seed-1"}&&op.Rng.Derivation!.Effective==rng.Describe().Derivation!.Effective&&op.OperationId==rng.OperationKey!.Value.ToString("D"),"PokemonUi: the history records the seed of the preview");
        check(applied.Length==expected.Length&&applied.Zip(expected).All(p=>p.First.SequenceEqual(p.Second)),"PokemonUi: applying writes the preview without drawing again");
        main.Close();
    }

    /// <summary>The Level Up editor's real buttons: dr-seed-1 created by the view, applied without drawing again.</summary>
    private static void LevelUpRoute(Action<bool,string> check)
    {
        using var f=HistoryCaptureChecks.Create(GameVersion.XY);
        var view=new ThreeDS.Progressive.LevelUpView(f.Session);
        view.Measure(new System.Windows.Size(1170,760));view.Arrange(new System.Windows.Rect(0,0,1170,760));view.UpdateLayout();
        Button Find(string text)=>Descendants(view).OfType<Button>().Single(b=>b.Content as string==text);
        void Click(Button button){button.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));UiPump.Idle();}
        Click(Find("Generar vista previa · Randomizar TODOS"));
        var preview=(LevelUpBatchPreview)typeof(ThreeDS.Progressive.LevelUpView).GetField("_bulkPreview",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(view)!;
        var rng=preview.Capture!.Rng!;
        check(rng.Scheme=="dr-seed-1"&&Count(f)==0,"LevelUpUi: the preview is a dr-seed-1 operation and records nothing");
        Scramble(-7,4);
        Click(Find("Aplicar propuesta global"));
        var op=Last(f).Op;
        check(op is {Type:"level-up-moves.randomize",Rng.Scheme:"dr-seed-1"}&&op.Rng.Derivation!.Effective==rng.Describe().Derivation!.Effective&&op.Rng.Seed32==rng.Seed32,"LevelUpUi: the history records the seed of the preview");
        check(File.ReadAllBytes(ModuleChecks.PathFor(f,"levelup")).SequenceEqual(preview.Output),"LevelUpUi: applying writes the preview without drawing again");
    }
    private static IEnumerable<System.Windows.DependencyObject> Descendants(System.Windows.DependencyObject root)
    {
        foreach(var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
        {yield return child;foreach(var nested in Descendants(child))yield return nested;}
    }
}
