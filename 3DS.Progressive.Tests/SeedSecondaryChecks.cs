using System.IO;
using System.Reflection;
using System.Windows.Controls;
using pk3DS.Core;
using pk3DS.Core.Maps.Gen6;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using static SeedIntegrationChecks;

/// <summary>
/// dr-seed-1 in the secondary 3DS editors (P1.3-C): statics, trades, shops, TM/HM, tutors, Pickup, field items, Totem BST and the
/// grass of a catch zone. Synthetic XY/ORAS/SM/USUM tables; no ROM, not in game.
/// </summary>
internal static class SeedSecondaryChecks
{
    private sealed record Prepared(byte[] Output,RngContext? Rng,int Changes,Action Apply);
    private sealed record Secondary(string Name,string Type,GameVersion[] Versions,Func<GameVersion,Fixture> Make,Func<GameProjectSession,RngContext,Prepared> Prepare,string[] Streams);
    private static readonly GameVersion[] Gen6=[GameVersion.XY,GameVersion.ORAS],Gen7=[GameVersion.SM,GameVersion.USUM];
    private static readonly string[] NoStreams=[],ShopStreams=[NativeGen7MartBridge.RegularStream,NativeGen7MartBridge.BpStream,NativeGen7MartBridge.CapsuleStream];
    private static readonly Gen7MartState AllShopSteps=new(RandomRegular:true,RandomBP:true,BanCapsule:true);

    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        foreach(var editor in Editors())foreach(var version in editor.Versions)Operation(version,editor,check);
        GlobalGenerator(check);
        ShopStreams7(check);
        Concurrency(check);
        Failures(check,reject);
        Legacy(check);
    }

    private static byte[] Join(IEnumerable<byte[]> parts)=>parts.SelectMany(p=>p).ToArray();
    private static Prepared Of(EditorProposal p,Action<EditorProposal> apply)=>new(Join(p.Files.Select(f=>f.Proposed())),p.Capture?.Rng,p.Changes.Count,()=>apply(p));
    private static Prepared Of(MartShopPreview p,GameMartService editor)=>new(Join([p.Output,p.ItemOutput??[]]),p.Capture?.Rng,p.Changes.Count,()=>editor.Apply(p));
    private static Dictionary<string,int> Options(IProjectEditor editor,params (string Key,int Value)[] values)
    {
        var options=EditorValues.Flatten(editor.RandomOptions);foreach(var (k,v) in values)options[k]=v;return options;
    }
    private static int[] All(IProjectEditor editor)=>editor.Entries.Select(e=>e.Id).ToArray();
    private static Fixture With(GameVersion version,Action<Fixture> setup){var f=new Fixture(version);setup(f);return f;}
    private static int Count(Fixture f)=>f.Session.History.Read().Entries.Count;
    private static (HistoryEntry Entry,HistoryOperationRecord Op,HistoryExtensionSnapshot Snapshot) Last(Fixture f)
    {
        var snapshot=f.Session.History.ReadExtended();var entry=snapshot.Document.Entries[^1];
        return (entry,snapshot.Links[entry.Id].Op!,snapshot);
    }

    private static void FieldItems7(Fixture f)
    {
        ModuleChecks.CreateArchives(f);
        // Distinct items, so the shuffle changes something whatever the seed.
        var items=new GameFieldItemsService(f.Session);int[] all=All(items);
        for(int i=0;i<all.Length&&i<12;i++){var values=EditorValues.Flatten(items.Read(all[i]));values["Item"]=17+i;items.Save(all[i],values);}
    }
    private static void Totem(Fixture f){ModuleChecks.CreateArchives(f);f.Game.InitializePersonal();f.Game.InitializeLearnset();}
    private static TotemRuleRow[] TotemRules(GameStaticEncounterService statics)
    {
        var rules=statics.TotemRules().ToArray();foreach(var r in rules)r.Use=false;
        var first=rules.First(r=>r.Id==4);first.Use=true;first.MinBST=1;first.MaxBST=1530;return rules;
    }
    /// <summary>X/Y zone 1 without a table, copied from zone 0, which has no grass: the catch zone draws its grass.</summary>
    private static void CatchZone(Fixture f)
    {
        var service=new Map3dsCatchZoneService(f.Session);var d=Map3dsCatchZoneChecks.Data();
        f.WriteGarc(service.ZoneArchive,Zones(d),f.Game.GetGARCReference("encdata"));
        f.WriteGarc(service.BlockArchive,d.Blocks,f.Game.GetGARCReference("mapGR"));
    }
    private static byte[][] Zones((byte[][] Zones,byte[][] Matrices,byte[][] Blocks) d)=>[Map3dsCatchZoneChecks.Zone(0,[new(12,12)],Map3dsCatchGrassChecks.Table(0,false)),d.Zones[1],d.Zones[2]];
    private static Gen6MapBackend CatchBackend(){var d=Map3dsCatchZoneChecks.Data();return Map3dsCatchZoneChecks.Backend((Zones(d),d.Matrices,d.Blocks));}

    private static IEnumerable<Secondary> Editors()
    {
        yield return new("Estáticos Gen6","statics.randomize",Gen6,v=>With(v,HistoryCaptureChecks.SetupStatics6),(s,rng)=>{var e=new GameStaticEncounter6Service(s);
            return Of(e.Preview(Options(e,("ScaleLevels",1),("LevelFlat",5)),All(e),rng),e.Apply);},NoStreams);
        yield return new("Intercambios Gen6","trades.randomize",Gen6,v=>With(v,f=>Trade6Checks.Setup(f)),(s,rng)=>{var e=new GameTrade6Service(s);
            return Of(e.Preview(Options(e,("Offers",1)),[1],rng),e.Apply);},NoStreams);
        yield return new("MT/MO Gen6","machines.randomize",Gen6,v=>With(v,f=>Machine6Checks.Setup(f)),(s,rng)=>{var e=new GameMachine6Service(s);
            return Of(e.Preview(Options(e,("Tms",1),("Field",0)),[1],rng),e.Apply);},NoStreams);
        yield return new("Tutores ORAS","tutors.randomize",[GameVersion.ORAS],v=>With(v,Tutor6Checks.Setup),(s,rng)=>{var e=new GameTutor6Service(s);
            return Of(e.Preview(Options(e,("Moves",1),("Prices",1)),[0,1,2],rng),e.Apply);},NoStreams);
        yield return new("Tiendas Gen6","shops.randomize",Gen6,v=>With(v,f=>Mart6Checks.Setup(f)),(s,rng)=>{var e=new GameMart6Service(s);
            return Of(e.Preview(Options(e,("Operation",0),("UseChecks",0),("SpecialOnly",0),("KeepX",1)),All(e),rng),e.Apply);},NoStreams);
        yield return new("Tiendas Gen6 (borrador)","shops.randomize",Gen6,v=>With(v,f=>Mart6Checks.Setup(f)),(s,rng)=>{var e=new GameMart6Service(s);
            return Of(e.PrepareDraft(e.ReadAllItems(),Options(e,("UseChecks",1),("Randomize",1)),All(e),rng),e.Apply);},NoStreams);
        yield return new("Objetos de campo Gen6","field-items.randomize",Gen6,v=>With(v,HistoryCaptureChecks.SetupFieldItems6),(s,rng)=>{var e=new GameFieldItems6Service(s);
            return Of(e.Preview(Options(e),All(e),rng),e.Apply);},NoStreams);
        yield return new("Pickup","pickup.randomize",[..Gen6,..Gen7],v=>With(v,HistoryCaptureChecks.SetupPickup),(s,rng)=>{var e=new GamePickupService(s);
            return Of(e.Preview(e.Randomize(e.Read(),rng)),e.Apply);},NoStreams);
        yield return new("Estáticos Gen7","statics.randomize",Gen7,v=>With(v,ModuleChecks.CreateArchives),(s,rng)=>{var e=new GameStaticEncounterService(s);
            return Of(e.PreviewRecords(Options(e,("ScaleLevels",1),("LevelFlat",3)),All(e),rng),e.Apply);},NoStreams);
        yield return new("Objetos de campo Gen7","field-items.randomize",Gen7,v=>With(v,FieldItems7),(s,rng)=>{var e=new GameFieldItemsService(s);
            return Of(e.Preview(Options(e,("ExcludeKey",1)),All(e),rng),e.Apply);},NoStreams);
        yield return new("Tótem BST","statics.totem-bst",[GameVersion.USUM],v=>With(v,Totem),(s,rng)=>{var e=new GameStaticEncounterService(s);
            return Of(e.PreviewTotemRules(TotemRules(e),true,rng),e.Apply);},NoStreams);
        yield return new("Tiendas Gen7","shops.randomize",[GameVersion.SM],v=>With(v,f=>HistoryCaptureChecks.SetupMartsSm(f)),(s,rng)=>{var e=new GameMartService(s);
            return Of(NativeGen7MartBridge.Prepare(e,AllShopSteps,rng),e);},ShopStreams);
        yield return new("MT Gen7","machines.randomize",[GameVersion.USUM],v=>With(v,f=>HistoryCaptureChecks.SetupMachines7(f,tutors:false)),(s,rng)=>{var e=new GameMachineTutorService(s);
            e.RandomizeMachines(rng);var (files,changes)=e.PrepareMachines(false);return new(Join(files.Select(x=>x.Proposed())),rng,changes.Count,()=>e.SaveMachines());},NoStreams);
        yield return new("Tutores Gen7","tutors.randomize",[GameVersion.USUM],v=>With(v,f=>HistoryCaptureChecks.SetupMachines7(f,tutors:true)),(s,rng)=>{var e=new GameMachineTutorService(s);
            e.RandomizeTutorMoves(rng);var p=e.PreviewTutorEdits();return new(Join([p.ShopOutput,p.CodeOutput]),p.Capture?.Rng,p.Changes.Count,()=>e.ApplyTutorEdits(p));},NoStreams);
        yield return new("Hierba de zona de captura X/Y","map.catch-zone",[GameVersion.XY],v=>With(v,CatchZone),(s,rng)=>{var e=new Map3dsCatchZoneService(s);
            return Of(e.Preview(CatchBackend(),1,[(32,2)],0,()=>rng),e.Apply);},NoStreams);
    }

    /// <summary>Seed, determinism, isolation, history and explicit reproduction of the recorded seed for one secondary editor.</summary>
    private static void Operation(GameVersion version,Secondary editor,Action<bool,string> check)
    {
        using var f=editor.Make(version);string label=$"{version} {editor.Name}";int count=Count(f);
        var outer=Perturb();
        var first=editor.Prepare(f.Session,Op(A));
        check(first.Rng is {Scheme:"dr-seed-1",Isolation:"scoped"} rng&&rng.Seed32==Op(A).Seed32&&rng.OperationKey==A,label+": the draw receives the derived seed of its operation");
        check(first.Changes>0,label+": the synthetic operation actually randomizes");
        check(Untouched(outer),label+": the outer generator comes back untouched and nothing is drawn outside the scope");
        check(Count(f)==count,label+": a preview records nothing");
        Scramble(5,7);outer=Perturb();
        var second=editor.Prepare(f.Session,Op(A));
        check(second.Output.SequenceEqual(first.Output)&&second.Changes==first.Changes&&Untouched(outer),label+": same identity, seed, configuration and inputs give the same result whatever the outer state");
        check(editor.Prepare(f.Session,Op(B)).Rng?.Seed32==Op(B).Seed32&&Op(B).Seed32!=Op(A).Seed32,label+": another identity derives its own seed");

        first.Apply();
        var (entry,op,snapshot)=Last(f);
        check(Count(f)==count+1&&op.Type==editor.Type&&op.Rng is {Scheme:"dr-seed-1",Isolation:"scoped",Derivation:{Mode:"derived",Rom:null}}&&op.OperationId==A.ToString("D")&&
            op.Rng.Derivation.Operation==A.ToString("D")&&op.Rng.Master==DrSeed.Format(Master)&&op.Rng.Seed32==Op(A).Seed32&&op.Rng.Streams.SequenceEqual(editor.Streams)&&
            op.Rng.Derivation.Streams.Select(s=>s.Name).SequenceEqual(editor.Streams)&&RngContext.Problem(op.Rng) is null,
            label+": Historial V3 records the dr-seed-1 seed actually used, keyed by the operation"+(editor.Streams.Length>0?", with the streams it used":", without streams"));
        check(snapshot.Applications[op.ApplicationId].Master==DrSeed.Format(Master),label+": the application keeps its master");

        RestorePoints.Undo(f.Session.History,f.Root,entry.Id);
        var replay=editor.Prepare(f.Session,RngContext.Reproduce(op.Rng!));
        check(replay.Output.SequenceEqual(first.Output),label+": the recorded seed reproduces the applied preview");
        replay.Apply();
        var again=Last(f).Op;
        check(again.Rng is {Derivation.Mode:"explicit"}&&again.Rng.Derivation.Operation==A.ToString("D")&&again.OperationId!=A.ToString("D")&&again.Rng.Seed32==op.Rng!.Seed32&&
            again.Rng.Streams.SequenceEqual(editor.Streams)&&RngContext.Problem(again.Rng) is null,label+": an explicit reproduction records the same seed under a new identity");
    }

    /// <summary>A generator that fails when anything draws from it.</summary>
    private sealed class Tripwire:Random
    {
        internal int Draws;
        private int Fail(){Draws++;throw new InvalidOperationException("Util.Rand was drawn.");}
        protected override double Sample()=>Fail();
        public override int Next()=>Fail();
        public override int Next(int maxValue)=>Fail();
        public override int Next(int minValue,int maxValue)=>Fail();
        public override long NextInt64()=>Fail();
        public override long NextInt64(long maxValue)=>Fail();
        public override long NextInt64(long minValue,long maxValue)=>Fail();
        public override double NextDouble()=>Fail();
        public override float NextSingle()=>Fail();
        public override void NextBytes(byte[] buffer)=>Fail();
        public override void NextBytes(Span<byte> buffer)=>Fail();
    }
    private static readonly PropertyInfo Rand=typeof(Util).GetProperty(nameof(Util.Rand))!;

    /// <summary>
    /// The secondary editors that choose species (statics, trades, catch-zone grass, wild encounters) only read the allowed pool of
    /// <see cref="SpeciesRandomizer"/>: their legacy paths draw from their own local generator and never from <see cref="Util.Rand"/>.
    /// </summary>
    private static void GlobalGenerator(Action<bool,string> check)
    {
        var saved=Util.Rand;var wire=new Tripwire();Rand.SetValue(null,wire);
        try
        {
            void Legacy(string label,Func<Prepared> run)
            {
                Exception? failure=null;Prepared? result=null;
                try{result=run();}catch(Exception e){failure=e;}
                check(failure is null&&wire.Draws==0&&ReferenceEquals(Util.Rand,wire)&&result is {Changes:>0,Rng:{Scheme:"legacy-int32",Isolation:"local-random",Seed32:-11}},
                    label+": the legacy path draws only from its local generator, never from Util.Rand"+(failure is null?"":" ("+failure.Message+")"));
            }
            foreach(var version in Gen6)
            {
                using(var f=With(version,HistoryCaptureChecks.SetupStatics6))
                    Legacy(version+" Estáticos Gen6",()=>{var e=new GameStaticEncounter6Service(f.Session);return Of(e.Preview(Options(e,("ScaleLevels",1),("LevelFlat",5)),All(e),-11),e.Apply);});
                using(var f=With(version,x=>Trade6Checks.Setup(x)))
                    Legacy(version+" Intercambios Gen6",()=>{var e=new GameTrade6Service(f.Session);return Of(e.Preview(Options(e,("Offers",1)),[1],-11),e.Apply);});
            }
            foreach(var version in Gen7)
            {
                using(var f=With(version,ModuleChecks.CreateArchives))
                {
                    Legacy(version+" Estáticos Gen7",()=>{var e=new GameStaticEncounterService(f.Session);return Of(e.Preview(Options(e,("ScaleLevels",1),("LevelFlat",3)),All(e),-11),e.Apply);});
                    Legacy(version+" Encuentros salvajes (completado incluido)",()=>{var e=new GameEncounterService(f.Session);return Of(e.Preview(Options(e),All(e),-11),e.Apply);});
                }
            }
            using(var f=With(GameVersion.XY,CatchZone))
                Legacy("XY Hierba de zona de captura",()=>{var e=new Map3dsCatchZoneService(f.Session);return Of(e.Preview(CatchBackend(),1,[(32,2)],0,seed:-11),e.Apply);});
        }
        finally{Rand.SetValue(null,saved);}
    }

    /// <summary>
    /// The Gen7 shop recipe is a composite operation: regular shops, BP shops and the Ability Capsule ban each draw from a named
    /// stream of the operation. Replays and explicit int seeds keep the single legacy seed for every step.
    /// </summary>
    private static void ShopStreams7(Action<bool,string> check)
    {
        using var f=With(GameVersion.SM,x=>HistoryCaptureChecks.SetupMartsSm(x));
        (MartShopPreview Preview,GameMartService Editor) Prepare(Gen7MartState state,RngContext rng){var e=new GameMartService(f.Session);return (NativeGen7MartBridge.Prepare(e,state,rng),e);}
        int[] Regular(GameMartService e)=>e.RegularShops.SelectMany(s=>s.Rows.Select(r=>r.ItemId)).ToArray();
        int[] StepSeeds(MartShopPreview p)=>p.Capture!.Config["Steps"]!.AsArray().Where(s=>s!["Seed"] is not null).Select(s=>s!["Seed"]!.GetValue<int>()).ToArray();

        var full=Prepare(AllShopSteps,Op(A));var rng=full.Preview.Capture!.Rng!;var record=rng.Describe();
        int[] expected=ShopStreams.Select(name=>Op(A).Stream(name).Seed32).ToArray();
        check(record.Streams.SequenceEqual(ShopStreams)&&record.Derivation!.Streams.Select(s=>s.Seed32).SequenceEqual(expected)&&StepSeeds(full.Preview).SequenceEqual(expected)&&
            expected.Distinct().Count()==3&&!expected.Contains(rng.Seed32),"Gen7 shops: every random step draws from its own named stream, recorded with its derived seed");
        var withoutBp=Prepare(AllShopSteps with{RandomBP=false},Op(A));
        check(withoutBp.Preview.Capture!.Rng!.Describe().Streams.SequenceEqual([NativeGen7MartBridge.RegularStream,NativeGen7MartBridge.CapsuleStream])&&
            StepSeeds(withoutBp.Preview).SequenceEqual([expected[0],expected[2]]),"Gen7 shops: disabling a step records only the streams used and keeps the seeds of the others");
        check(Regular(withoutBp.Editor).SequenceEqual(Regular(full.Editor)),"Gen7 shops: the regular shops, which BP never touches, keep the same result");
        var regularOnly=Prepare(AllShopSteps with{RandomBP=false,BanCapsule=false},Op(A));
        check(regularOnly.Preview.Capture!.Rng!.Describe().Streams.SequenceEqual([NativeGen7MartBridge.RegularStream]),"Gen7 shops: a recipe with one random step records one stream");

        // A preview rebuilt for the same operation keeps identity and seeds and records its streams anew.
        var operation=Op(A);var first=Prepare(AllShopSteps,OperationSeeds.Again(operation)).Preview.Capture!.Rng!;var rebuilt=Prepare(AllShopSteps with{RandomBP=false},OperationSeeds.Again(operation)).Preview.Capture!.Rng!;
        check(first.OperationKey==rebuilt.OperationKey&&first.Seed32==rebuilt.Seed32&&first.Describe().Streams.Length==3&&rebuilt.Describe().Streams.Length==2&&operation.Describe().Streams.Length==0,
            "Gen7 shops: rebuilding the preview of the same operation keeps its seeds and records only the streams of the new preview");

        var legacy=Prepare(AllShopSteps,RngContext.Legacy(-9,RngContext.LocalRandom)).Preview;
        check(StepSeeds(legacy).SequenceEqual([-9,-9,-9])&&legacy.Capture!.Rng!.Describe() is {Scheme:"legacy-int32",Seed32:-9,Master:null,Streams.Length:0},
            "Gen7 shops: a legacy seed (negative included) keeps its shared seed for every step and derives no streams");
        using(HistoryCapture.Suppress())
            check(OperationSeeds.ForLocalEditor() is {Scheme:"legacy-int32",Seed32:>=0,Isolation:"local-random"},"Secondary editors: a replay keeps creating a legacy seed");
    }

    /// <summary>
    /// A secondary operation waits for a main operation that holds the generator and gets its own result; a legacy secondary draw
    /// runs alongside without touching the generator of the main one.
    /// </summary>
    private static void Concurrency(Action<bool,string> check)
    {
        using var f=With(GameVersion.XY,x=>Trade6Checks.Setup(x));
        Prepared Trade(RngContext rng){var e=new GameTrade6Service(f.Session);return Of(e.Preview(Options(e,("Offers",1)),[1],rng),e.Apply);}
        byte[] alone=Trade(Op(B)).Output;byte[] legacyAlone=Trade(RngContext.Legacy(-4,RngContext.LocalRandom)).Output;
        int[] Draws(Random random)=>Enumerable.Range(0,5).Select(_=>random.Next()).ToArray();
        int[] expected=Draws(new Random(Op(A).Seed32));

        using var held=new ManualResetEventSlim();using var release=new ManualResetEventSlim();int[]? scoped=null;Exception? failure=null;
        var main=new Thread(()=>{try{using var scope=Op(A).Scope();held.Set();release.Wait();scoped=Draws(Util.Rand);}catch(Exception e){failure=e;}});
        main.Start();held.Wait();
        byte[]? legacy=null;var legacyThread=new Thread(()=>legacy=Trade(RngContext.Legacy(-4,RngContext.LocalRandom)).Output);legacyThread.Start();
        bool legacyRan=legacyThread.Join(10000);
        byte[]? secondary=null;var waiting=new Thread(()=>secondary=Trade(Op(B)).Output);waiting.Start();
        bool waited=!waiting.Join(300);
        release.Set();main.Join();bool done=waiting.Join(10000);
        check(legacyRan&&legacy is not null&&legacy.SequenceEqual(legacyAlone),"Concurrency: a legacy secondary draw runs while a main operation holds the generator and keeps its result");
        check(waited&&done&&secondary is not null&&secondary.SequenceEqual(alone),"Concurrency: a dr-seed-1 secondary operation waits for the main one and gets its own result");
        check(failure is null&&scoped is not null&&scoped.SequenceEqual(expected),"Concurrency: the main operation keeps its sequence while secondary editors run");
    }

    /// <summary>An error inside the scope restores the outer state; a stale proposal fails without writing or recording.</summary>
    private static void Failures(Action<bool,string> check,Action<Action,string> reject)
    {
        using(var f=With(GameVersion.XY,HistoryCaptureChecks.SetupFieldItems6))
        {
            var outer=Perturb();var e=new GameFieldItems6Service(f.Session);int count=Count(f);
            reject(()=>e.Preview(Options(e),[All(e)[0]],Op(A)),"Failures: an invalid secondary operation fails inside its scope");
            check(Untouched(outer)&&Count(f)==count,"Failures: the error restores the outer generator and records nothing");
        }
        using(var f=new Fixture(GameVersion.XY))
        {
            string path=Trade6Checks.Setup(f).Path;
            var stale=new GameTrade6Service(f.Session);var proposal=stale.Preview(Options(stale,("Offers",1)),[1],Op(A));
            var other=new GameTrade6Service(f.Session);other.Apply(other.Preview(Options(other,("Offers",1)),[1],Op(B)));
            int count=Count(f);byte[] current=File.ReadAllBytes(path);
            reject(()=>stale.Apply(proposal),"Failures: a stale secondary proposal fails");
            check(Count(f)==count&&File.ReadAllBytes(path).SequenceEqual(current),"Failures: the stale proposal writes and records nothing");
        }
    }

    /// <summary>Explicit int entry points keep legacy-int32 (negative seeds included); deterministic options receive no seed.</summary>
    private static void Legacy(Action<bool,string> check)
    {
        using(var f=With(GameVersion.XY,x=>Trade6Checks.Setup(x)))
        {
            var e=new GameTrade6Service(f.Session);
            check(e.Preview(Options(e,("Offers",1)),[1],-5).Capture!.Rng!.Describe() is {Scheme:"legacy-int32",Seed32:-5,Isolation:"local-random",Master:null},"Legacy: a negative int seed keeps legacy-int32");
            check(e.Preview(Options(e,("Offers",0)),[1]).Capture?.Rng is null,"Legacy: enabling trades draws nothing and receives no seed");
        }
        using(var f=With(GameVersion.XY,x=>Machine6Checks.Setup(x)))
        {
            var e=new GameMachine6Service(f.Session);
            check(e.Preview(Options(e,("Tms",0),("Hms",0),("HmRestriction",1)),[1]).Capture?.Rng is null,"Legacy: a TM/HM preset draws nothing and receives no seed");
        }
        using(var f=With(GameVersion.USUM,x=>HistoryCaptureChecks.SetupMachines7(x,tutors:false)))
        {
            var e=new GameMachineTutorService(f.Session);int count=Count(f);
            e.RandomizeMachines(-3);e.RandomizeMachines(Op(A));e.SaveMachines();
            var op=Last(f).Op;
            check(Count(f)==count+1&&op.Rng is {Scheme:"dr-seed-1",Derivation.Mode:"derived"}&&op.OperationId==A.ToString("D")&&
                op.Config["Seeds"]!.AsArray().Select(n=>n!.GetValue<int>()).SequenceEqual([-3,Op(A).Seed32]),"Gen7 TMs: the saved draft records the operation of its last draw and every seed it drew");
        }
    }

    /// <summary>The editors' own entry points and views: a direct action is a new dr-seed-1 operation; a replay keeps legacy-int32.</summary>
    internal static void Routes(Action<bool,string> check)
    {
        var flags=BindingFlags.NonPublic|BindingFlags.Instance;
        using(var f=With(GameVersion.XY,x=>Trade6Checks.Setup(x)))
        {
            var e=new GameTrade6Service(f.Session);var options=Options(e,("Offers",1));
            var a=e.Preview(options,[1]).Capture!.Rng!;var b=e.Preview(options,[1]).Capture!.Rng!;
            check(a is {Scheme:"dr-seed-1",Mode:"derived"}&&b.Scheme=="dr-seed-1"&&a.OperationKey!=b.OperationKey&&RngScope.Current is null,"Trades: each preview of the editor is a new dr-seed-1 operation");
            using(HistoryCapture.Suppress())
                check(e.Preview(options,[1]).Capture!.Rng is {Scheme:"legacy-int32",Isolation:"local-random"},"Trades: a replay keeps its legacy seed");
        }
        using(var f=With(GameVersion.XY,HistoryCaptureChecks.SetupPickup))
        {
            var e=new GamePickupService(f.Session);int count=Count(f);var rows=e.Randomize(e.Read());var proposal=e.Preview(rows);
            var rng=proposal.Capture!.Rng!;e.Apply(proposal);var op=Last(f).Op;
            check(rng.Scheme=="dr-seed-1"&&op.OperationId==rng.OperationKey!.Value.ToString("D")&&op.Rng!.Seed32==rng.Seed32&&Count(f)==count+1,"Pickup: «Randomizar» creates the operation that the history records");
        }
        using(var f=With(GameVersion.USUM,Totem))
        {
            var e=new GameStaticEncounterService(f.Session);
            check(e.PreviewTotemRules(TotemRules(e),true).Capture!.Rng is {Scheme:"dr-seed-1"}&&e.PreviewTotemRules(TotemRules(e),false).Capture!.Rng is null,
                "Totem: the BST rules are a dr-seed-1 operation; the level caps draw nothing and receive no seed");
        }
        using(var f=With(GameVersion.XY,CatchZone))
        {
            var p=new Map3dsCatchZoneService(f.Session).Preview(CatchBackend(),1,[(32,2)],0);
            check(p.Capture!.Rng is {Scheme:"dr-seed-1"} rng&&p.Parameters["GrassSeed"]==rng.Seed32.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "Catch zone: drawing the grass is a dr-seed-1 operation and the proposal shows its seed");
        }
        using(var f=With(GameVersion.XY,x=>Mart6Checks.Setup(x)))
        {
            var view=new ThreeDS.Progressive.Gen6MartView(f.Session);
            var boxes=(System.Collections.IDictionary)typeof(ThreeDS.Progressive.Gen6MartView).GetField("_checks",flags)!.GetValue(view)!;
            foreach(CheckBox box in boxes.Values)box.IsChecked=false;
            ((CheckBox)boxes["Randomize"]!).IsChecked=true;view.Preview();
            var pending=(EditorProposal)typeof(ThreeDS.Progressive.Gen6MartView).GetField("_pending",flags)!.GetValue(view)!;
            check(pending.Capture!.Rng is {Scheme:"dr-seed-1"} rng&&pending.Seed==rng.Seed32,"Gen6 shops view: a randomizing preview is a dr-seed-1 operation");
            ((CheckBox)boxes["Randomize"]!).IsChecked=false;((CheckBox)boxes["KeepX"]!).IsChecked=true;view.Preview();
            pending=(EditorProposal)typeof(ThreeDS.Progressive.Gen6MartView).GetField("_pending",flags)!.GetValue(view)!;
            check(pending.Capture?.Rng is null,"Gen6 shops view: a preview that draws nothing receives no seed");
        }
        using(var f=With(GameVersion.SM,x=>HistoryCaptureChecks.SetupMartsSm(x)))
        {
            var type=typeof(ThreeDS.Progressive.MartEditorView);var view=new ThreeDS.Progressive.MartEditorView(f.Session);
            var selected=(bool[])type.GetField("_recipeSelected",flags)!.GetValue(view)!;selected[0]=selected[1]=true;
            MartShopPreview Preview(string method){type.GetMethod(method,flags)!.Invoke(view,null);return (MartShopPreview)type.GetField("_pending",flags)!.GetValue(view)!;}
            var operation=(RngContext)type.GetField("_previewRng",flags)!.GetValue(view)!;
            var first=Preview("Preview").Capture!.Rng!;selected[1]=false;var rebuilt=Preview("Preview").Capture!.Rng!;
            check(first is {Scheme:"dr-seed-1"}&&first.OperationKey==operation.OperationKey&&rebuilt.OperationKey==first.OperationKey&&rebuilt.Describe().Streams.SequenceEqual([NativeGen7MartBridge.RegularStream])&&
                first.Describe().Streams.SequenceEqual([NativeGen7MartBridge.RegularStream,NativeGen7MartBridge.BpStream]),"Gen7 shops view: rebuilding the preview keeps the operation and records only the streams it used");
            var regenerated=Preview("RegeneratePreview").Capture!.Rng!;
            check(regenerated.Scheme=="dr-seed-1"&&regenerated.OperationKey!=first.OperationKey,"Gen7 shops view: «Generar vista previa» starts a new operation");
            int count=Count(f);type.GetMethod("Apply",flags)!.Invoke(view,null);var op=Last(f).Op;
            var next=(RngContext)type.GetField("_previewRng",flags)!.GetValue(view)!;
            check(Count(f)==count+1&&op.OperationId==regenerated.OperationKey!.Value.ToString("D")&&op.Rng!.Streams.SequenceEqual([NativeGen7MartBridge.RegularStream])&&next.OperationKey!=regenerated.OperationKey,
                "Gen7 shops view: saving records the previewed operation and the next save is a new one");
        }
    }
}
