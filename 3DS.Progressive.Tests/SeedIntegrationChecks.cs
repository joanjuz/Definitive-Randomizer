using System.IO;
using System.Reflection;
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
    private const ulong Master=18446744073709551557UL;
    private static readonly Guid A=Guid.Parse("6f1c9a52-3b7e-4d0a-9c11-2a8e5b7d4f03"),B=Guid.Parse("0d2b4e6f-8a1c-4e3d-b5f7-9c0a1e2d3f40");
    private static RngContext Op(Guid id)=>RngContext.ForOperation(Master,id);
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
        FirstMoveSequence(check);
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
    /// <summary>Changes the generator and the first-move pool outside: a scoped operation must not see or keep them.</summary>
    private static (Random Rand,object Pool) Perturb()
    {
        Util.ReseedRand(-31337);_=Util.Rand.Next();for(int i=0;i<3;i++)MoveRandomizer.GetRandomFirstMoveAny();
        return (Util.Rand,FirstPool.GetValue(null)!);
    }
    private static bool Untouched((Random Rand,object Pool) outer)=>ReferenceEquals(Util.Rand,outer.Rand)&&ReferenceEquals(FirstPool.GetValue(null),outer.Pool)&&RngScope.Current is null;

    /// <summary>Seed, determinism, isolation, sessions, history and exact reproduction of the recorded seed for one editor.</summary>
    private static void Operation(GameVersion version,Editor editor,Action<bool,string> check)
    {
        using var f=editor.Make(version);string label=$"{version} {editor.Name}";
        string path=ModuleChecks.PathFor(f,editor.Table);byte[] before=File.ReadAllBytes(path);int count=Count(f);
        var outer=Perturb();
        var first=editor.Prepare(f.Session,Op(A));
        check(first.Seed==Op(A).Seed32&&first.Rng is {Scheme:"dr-seed-1",Isolation:"scoped"},label+": the engine receives the derived 32-bit seed");
        check(first.Changes>0,label+": the synthetic operation actually randomizes");
        check(Untouched(outer),label+": the outer generator and FirstMoveSequence come back untouched");
        check(Count(f)==count&&File.ReadAllBytes(path).SequenceEqual(before),label+": a preview writes and records nothing");
        outer=Perturb();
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
        Util.ReseedRand(77);for(int i=0;i<9;i++)MoveRandomizer.GetRandomFirstMoveAny();
        outer=(Util.Rand,FirstPool.GetValue(null)!);int[] second=Draw();
        check(first.SequenceEqual(second)&&Untouched(outer),"FirstMoveSequence: an operation draws the same first moves whatever the outer pool order");
        // A legacy block inherits the outer order (P1.3-A): with another order it draws otherwise, so the reset is what isolates.
        int[] Inherited(){using var scope=RngScope.EnterLegacyBlock(Op(A).Seed32);return Enumerable.Range(0,12).Select(_=>MoveRandomizer.GetRandomFirstMoveAny()).ToArray();}
        Perturb();int[] inheritedA=Inherited();Util.ReseedRand(77);for(int i=0;i<9;i++)MoveRandomizer.GetRandomFirstMoveAny();int[] inheritedB=Inherited();
        check(!inheritedA.SequenceEqual(inheritedB),"FirstMoveSequence: without the canonical reset the outer order changes the draws");
    }
}
