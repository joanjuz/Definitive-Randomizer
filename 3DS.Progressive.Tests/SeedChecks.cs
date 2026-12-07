using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using pk3DS.Core;
using pk3DS.Core.Randomizers;
using pk3DS.Core.Structures.PersonalInfo;
using ThreeDS.Progressive.Services;

/// <summary>
/// Synthetic checks of the seed engine <c>dr-seed-1</c>, the random contexts and the isolation of the legacy global generator.
/// Fixed vectors were computed by an independent implementation; no ROM, no game.
/// </summary>
internal static class SeedChecks
{
    private const ulong Max=ulong.MaxValue;
    private static readonly Guid Key=Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static int _probe;
    private static bool _probeFails;
    // A last registered state whose preparation or restoration can fail on demand.
    private static int _tail;
    private static bool _tailEnterFails,_tailRestoreFails;

    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        RngScope.Register(new RngStaticState("SeedChecks.Probe",()=>_probe,
            mode=>{if(_probeFails)throw new InvalidOperationException("synthetic failure");if(mode==RngStaticMode.Reset)_probe=0;},state=>_probe=(int)state));
        RngScope.Register(new RngStaticState("SeedChecks.Tail",()=>_tail,
            mode=>{if(_tailEnterFails)throw new InvalidOperationException("synthetic enter failure");if(mode==RngStaticMode.Reset)_tail=0;},
            state=>{if(_tailRestoreFails)throw new InvalidOperationException("synthetic restore failure");_tail=(int)state;}));
        Vectors(check,reject);
        Derivations(check);
        Contexts(check,reject);
        Scopes(check,reject);
        Concurrency(check,reject);
        Engines(check);
        History(check,reject);
    }

    private static void Vectors(Action<bool,string> check,Action<Action,string> reject)
    {
        string g=Key.ToString("D");
        check(DrSeed.Derive(0,"op",g)==2616170659341257008UL&&DrSeed.Derive(Max,"op",g)==1596776528064458911UL,"Seed_VectorOperation");
        check(DrSeed.ForOperation(0,Key)==2616170659341257008UL&&DrSeed.ForOperation(Max,Key)==1596776528064458911UL,"Seed_VectorForOperation");
        check(DrSeed.ForRom(0,1)==16341455826431305821UL&&DrSeed.ForRom(Max,1)==15264363753763143330UL&&DrSeed.ForRom(1234567890123456789,2)==1958036679029554225UL,"Seed_VectorRom");
        check(DrSeed.ForRom(0,0)==0&&DrSeed.ForRom(Max,0)==Max,"Seed_RomZeroIsTheMaster");
        check(DrSeed.ForStream(2616170659341257008UL,"species")==15588816513419049822UL&&DrSeed.Derive(42,"stream","línea ✓ 🎲")==9120615945553120098UL,"Seed_VectorStreamAndUnicode");
        check(DrSeed.ToSeed32(0)==0&&DrSeed.ToSeed32(Max)==0&&DrSeed.ToSeed32(0x180000000)==1&&DrSeed.ToSeed32(0x123456789ABCDEF0)==143165576&&
            DrSeed.ToSeed32(0x7FFFFFFF)==int.MaxValue&&DrSeed.ToSeed32(0x80000000)==0,"Seed_VectorSeed32");
        check(DrSeed.ToSeed32(2616170659341257008UL)==563824746&&DrSeed.ToSeed32(16341455826431305821UL)==769944355&&DrSeed.ToSeed32(15588816513419049822UL)==1195598168,"Seed_VectorSeed32Derived");
        // Different 64-bit seeds can share their 32-bit seed: the reduction is documented, never assumed injective.
        check(DrSeed.ToSeed32(0)==DrSeed.ToSeed32(Max)&&DrSeed.ToSeed32(0)==DrSeed.ToSeed32(0x80000000),"Seed_Seed32CollisionsExist");
        var rng=new Random(3);
        check(Enumerable.Range(0,10000).All(_=>DrSeed.ToSeed32((ulong)rng.NextInt64()<<1^(ulong)rng.Next())>=0),"Seed_Seed32NeverNegative");

        check(DrSeed.Format(0)=="0"&&DrSeed.Format(Max)=="18446744073709551615","Seed_FormatCanonical");
        check(DrSeed.TryParse("0",out var zero)&&zero==0&&DrSeed.TryParse("18446744073709551615",out var max)&&max==Max&&DrSeed.Parse(DrSeed.Format(12345678901234567890))==12345678901234567890,"Seed_ParseRoundTrip");
        foreach(string bad in new[]{"","00","01","+1","-1"," 1","1 ","1_0","1e3","18446744073709551616","99999999999999999999","１","0x10"})
            check(!DrSeed.TryParse(bad,out _)&&!RngContext.IsMaster(bad),"Seed_ParseRejects_"+(bad.Length==0?"empty":bad.Trim()==bad?bad:"spaces"));
        check(!DrSeed.TryParse(null!,out _),"Seed_ParseRejectsNull");
        check(Throws<FormatException>(()=>DrSeed.Parse("01"))&&Throws<FormatException>(()=>DrSeed.Parse("18446744073709551616")),"Seed_ParseThrowsOnNonCanonical");
        reject(()=>DrSeed.Derive(1,"","k"),"Seed_DeriveRejectsEmptyDomain");
        reject(()=>DrSeed.Derive(1,"op",""),"Seed_DeriveRejectsEmptyKey");
        reject(()=>DrSeed.Derive(1,"op","a\0b"),"Seed_DeriveRejectsSeparator");
        reject(()=>DrSeed.ForStream(1,"\uD800"),"Seed_DeriveRejectsInvalidUnicode");
        reject(()=>DrSeed.ForRom(1,-1),"Seed_RomRejectsNegativeIndex");
        reject(()=>DrSeed.ForOperation(1,Guid.Empty),"Seed_OperationNeedsIdentity");
        // The master never travels as a JSON number: a double would lose it.
        string json=JsonSerializer.Serialize(RngContext.ForOperation(Max,Key).Describe());
        check(json.Contains("\"Master\":\"18446744073709551615\"")&&JsonNode.Parse(json)!["Master"] is JsonValue v&&v.GetValueKind()==JsonValueKind.String,"Seed_MasterSerializedAsText");
    }

    private static bool Throws<T>(Action action) where T:Exception
    {
        try{action();}catch(T){return true;}
        return false;
    }

    private static void Derivations(Action<bool,string> check)
    {
        ulong master=987654321987654321UL;
        Guid[] ids=Enumerable.Range(1,6).Select(i=>new Guid(i,0,0,new byte[8])).ToArray();
        Dictionary<Guid,ulong> Seeds(IEnumerable<Guid> order)=>order.ToDictionary(id=>id,id=>DrSeed.ForOperation(master,id));
        var forward=Seeds(ids);var backward=Seeds(ids.Reverse());
        check(ids.All(id=>forward[id]==backward[id]),"Seed_OperationIndependentOfOrder");
        var inserted=Seeds(ids.Take(3).Append(Guid.Parse("11111111-2222-3333-4444-555555555555")).Concat(ids.Skip(3)));
        var removed=Seeds(ids.Where((_,i)=>i!=2));
        check(ids.All(id=>inserted[id]==forward[id])&&removed.All(p=>forward[p.Key]==p.Value),"Seed_InsertOrRemoveKeepsOtherSeeds");
        check(DrSeed.ForOperation(master,ids[0])!=DrSeed.ForOperation(master+1,ids[0]),"Seed_OperationDependsOnMaster");
        var roms=Enumerable.Range(0,64).Select(i=>DrSeed.ForRom(master,i)).ToArray();
        check(roms.Distinct().Count()==64&&roms.Select((s,i)=>DrSeed.ForRom(master,i)==s).All(b=>b),"Seed_RomSeedsStable");
        check(Enumerable.Range(0,64).Reverse().All(i=>DrSeed.ForRom(master,i)==roms[i]),"Seed_RomSeedsIndependentOfOrder");
        ulong op=DrSeed.ForOperation(roms[3],ids[0]);
        check(DrSeed.ForStream(op,"species")!=DrSeed.ForStream(op,"moves")&&DrSeed.ForStream(op,"species")==DrSeed.Derive(op,"stream","species"),"Seed_StreamsNamed");
        // Repetition in the same process: no hidden state.
        check(Enumerable.Range(0,3).Select(_=>DrSeed.ForStream(DrSeed.ForOperation(DrSeed.ForRom(master,5),ids[4]),"x")).Distinct().Count()==1,"Seed_RepeatableInProcess");
    }

    private static void Contexts(Action<bool,string> check,Action<Action,string> reject)
    {
        // Legacy seeds keep every Int32, negative ones included, and their single shared flow.
        foreach(int seed in new[]{int.MinValue,-123,-1,0,int.MaxValue})
        {
            var legacy=RngContext.Legacy(seed,RngContext.GlobalUtilRand);
            var again=RngContext.Reproduce(legacy.Describe());
            check(again.Seed32==seed&&again.Scheme==RngContext.LegacyScheme&&again.Master is null&&again.Isolation==RngContext.GlobalUtilRand&&again.Describe().Derivation is null,"Seed_LegacyReproduced_"+seed);
        }
        reject(()=>RngContext.Legacy(1,RngContext.LocalRandom).Stream("x"),"Seed_LegacyHasNoStreams");
        check(JsonSerializer.Serialize(RngContext.Legacy(-5,RngContext.GlobalUtilRand).Describe())==
            "{\"Scheme\":\"legacy-int32\",\"Master\":null,\"Seed32\":-5,\"Isolation\":\"global-util-rand\",\"Streams\":[]}","Seed_LegacyRecordUnchanged");

        ulong master=Max-7;Guid other=Guid.Parse("0f0e0d0c-0b0a-0908-0706-050403020100");
        var context=RngContext.ForOperation(master,Key,rom:2);
        ulong romSeed=DrSeed.ForRom(master,2),effective=DrSeed.ForOperation(romSeed,Key);
        check(context.Master==master&&context.Rom==2&&context.RomSeed==romSeed&&context.OperationKey==Key&&context.Effective==effective&&
            context.Seed32==DrSeed.ToSeed32(effective)&&context.Isolation==RngContext.Scoped&&context.Mode==RngContext.DerivedMode,"Seed_ContextCarriesEveryLevel");
        check(RngContext.ForOperation(master,Key).RomSeed==master&&RngContext.ForOperation(master,Key).Rom is null,"Seed_ContextOutsideBatchUsesMaster");
        var species=context.Stream("species");context.Stream("moves");context.Stream("species");
        var record=context.Describe();
        check(record.Streams.SequenceEqual(["species","moves"])&&record.Derivation!.Streams.Length==2&&record.Derivation.Streams[0].Seed==DrSeed.Format(species.Seed)&&
            species.Seed==DrSeed.ForStream(effective,"species")&&species.Seed32==DrSeed.ToSeed32(species.Seed)&&RngContext.Problem(record) is null,"Seed_ContextRecordsStreamsUsed");
        check(record.Derivation!.Generator==RngContext.Generator&&record.Scheme==DrSeed.Scheme,"Seed_ContextRecordsVersions");
        var parsed=JsonSerializer.Deserialize<HistoryRngRecord>(JsonSerializer.Serialize(record),new JsonSerializerOptions{UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow})!;
        check(JsonSerializer.Serialize(parsed)==JsonSerializer.Serialize(record)&&RngContext.Problem(parsed) is null,"Seed_ContextRecordRoundTrip");

        var reproduced=RngContext.Reproduce(record);
        check(reproduced.Mode==RngContext.ExplicitMode&&reproduced.Seed32==context.Seed32&&reproduced.Effective==effective&&reproduced.Stream("species")==species&&
            reproduced.Describe().Streams.SequenceEqual(["species"]),"Seed_ExplicitReproductionKeepsSeeds");
        var renewed=RngContext.ForOperation(12345,reproduced.OperationKey!.Value,reproduced.Rom);
        check(renewed.Mode==RngContext.DerivedMode&&renewed.OperationKey==Key&&renewed.Effective==DrSeed.ForOperation(DrSeed.ForRom(12345,2),Key)&&renewed.Effective!=effective,"Seed_NewAdventureDerivesFromNewMaster");

        var d=record.Derivation!;
        var forged=new (string Name,HistoryRngRecord Record)[]
        {
            ("Seed32",record with {Seed32=record.Seed32^1}),("Negative",record with {Seed32=-1}),("Effective",record with {Derivation=d with {Effective=DrSeed.Format(effective+1)}}),
            ("RomSeed",record with {Derivation=d with {RomSeed=DrSeed.Format(master)}}),("Rom",record with {Derivation=d with {Rom=3}}),("NegativeRom",record with {Derivation=d with {Rom=-1}}),
            ("Master",record with {Master=DrSeed.Format(master-1)}),("MasterText",record with {Master="018446744073709551608"}),
            ("Key",record with {Derivation=d with {Operation=other.ToString("D")}}),("KeyCase",record with {Derivation=d with {Operation=Key.ToString("D").ToUpperInvariant()}}),
            ("EmptyKey",record with {Derivation=d with {Operation=Guid.Empty.ToString("D")}}),("Mode",record with {Derivation=d with {Mode="random"}}),
            ("Generator",record with {Derivation=d with {Generator="xorshift"}}),("StreamSeed",record with {Derivation=d with {Streams=[d.Streams[0] with {Seed="1"},d.Streams[1]]}}),
            ("StreamSeed32",record with {Derivation=d with {Streams=[d.Streams[0] with {Seed32=1},d.Streams[1]]}}),("StreamNames",record with {Streams=["moves","species"]}),
            ("DuplicateStream",record with {Streams=["species","species"],Derivation=d with {Streams=[d.Streams[0],d.Streams[0]]}}),
            ("NoDerivation",record with {Derivation=null}),("Isolation",record with {Isolation=RngContext.LocalRandom}),
            ("LegacyWithDerivation",record with {Scheme=RngContext.LegacyScheme,Master=null}),("Scheme",record with {Scheme="dr-seed-2"}),
        };
        foreach(var (name,bad) in forged)
            check(RngContext.Problem(bad) is not null,"Seed_ForgedRecordRejected_"+name);
        reject(()=>RngContext.Reproduce(record with {Seed32=record.Seed32^1}),"Seed_ReproduceRejectsForgedRecord");
        reject(()=>RngContext.ForOperation(1,Guid.Empty),"Seed_ContextNeedsIdentity");
        reject(()=>RngContext.ForOperation(1,Key,-1),"Seed_ContextRejectsNegativeRom");
    }

    private static int[] Draw(int count=6)=>
        [..Enumerable.Range(0,count).Select(_=>Util.Rand.Next()),(int)Util.Random32(),MoveRandomizer.GetRandomFirstMoveAny(),MoveRandomizer.GetRandomFirstMoveAny(),_probe++];
    private static int[] Fresh(int seed,int count=6){var r=new Random(seed);return Enumerable.Range(0,count).Select(_=>r.Next()).ToArray();}

    private static void Scopes(Action<bool,string> check,Action<Action,string> reject)
    {
        // Repetition: the same seed gives the same draws whatever the outer generator and static states are.
        Util.ReseedRand(-77);MoveRandomizer.GetRandomFirstMoveAny();_probe=40;
        int[] first;using(var scope=RngScope.Enter(1234)){first=Draw();check(RngScope.Current==scope&&scope.Isolated.Contains("MoveRandomizer.FirstMoveSequence"),"Seed_ScopeIsCurrent");}
        Util.ReseedRand(5);for(int i=0;i<7;i++)MoveRandomizer.GetRandomFirstMoveAny();_probe=99;
        int[] second;using(RngScope.Enter(1234))second=Draw();
        check(first.SequenceEqual(second)&&first[..6].SequenceEqual(Fresh(1234))&&first[^1]==0,"Seed_ScopeRepeatsWithCanonicalStatics");
        check(RngScope.Current is null&&_probe==99,"Seed_ScopeRestoresRegisteredState");

        // The outer generator and states are the same objects, untouched: the outer flow continues as if nothing ran.
        Util.ReseedRand(42);var outer=Util.Rand;int a=outer.Next();
        int firstMoves=Measure();
        using(RngScope.Enter(7)){Draw();Util.ReseedRand(3);Draw();}
        var reference=new Random(42);reference.Next();
        check(ReferenceEquals(Util.Rand,outer)&&Util.Rand.Next()==reference.Next()&&a==new Random(42).Next(),"Seed_ScopeRestoresOuterGenerator");
        check(firstMoves==Measure(),"Seed_ScopeRestoresOuterFirstMoves");

        // Nested scopes: the inner one is independent, the outer one continues where it was.
        int[] nestedOuter,nestedInner;
        using(RngScope.Enter(10))
        {
            int x=Util.Rand.Next();
            using(RngScope.Enter(20))nestedInner=Draw();
            int y=Util.Rand.Next();nestedOuter=[x,y];
        }
        int[] inner20;using(RngScope.Enter(20))inner20=Draw();
        check(nestedInner[..^1].SequenceEqual(inner20[..^1])&&nestedOuter.SequenceEqual(Fresh(10,2)),"Seed_NestedScopes");
        // Ending the outer scope first also ends the inner one; ending it again does nothing.
        var before=Util.Rand;var o=RngScope.Enter(1);var i2=RngScope.Enter(2);o.Dispose();
        check(ReferenceEquals(Util.Rand,before)&&RngScope.Current is null,"Seed_OuterDisposalEndsInner");
        i2.Dispose();o.Dispose();
        check(ReferenceEquals(Util.Rand,before)&&RngScope.Current is null,"Seed_DisposeIsIdempotent");

        // Exceptions inside a scope restore everything.
        before=Util.Rand;_probe=5;
        reject(()=>{using(RngScope.Enter(9)){using(RngScope.Enter(8)){Draw();throw new IOException("synthetic");}}},"Seed_ScopeException");
        check(ReferenceEquals(Util.Rand,before)&&RngScope.Current is null&&_probe==5&&OtherThreadEnters(),"Seed_ScopeExceptionRestores");
        // A state that cannot be prepared fails the scope before it starts and leaves nothing behind.
        int beforeFailure=Measure();_probeFails=true;
        try{reject(()=>RngScope.Enter(4),"Seed_StaticFailureRejectsScope");}finally{_probeFails=false;}
        check(ReferenceEquals(Util.Rand,before)&&RngScope.Current is null&&_probe==5&&OtherThreadEnters()&&beforeFailure==Measure(),"Seed_StaticFailureRestores");
        // A rollback that cannot restore one state still restores the others and releases the lock.
        _probe=5;beforeFailure=Measure();_tailEnterFails=_tailRestoreFails=true;
        try{check(Aggregate(()=>RngScope.Enter(4),2),"Seed_RollbackFailureRejectsScope");}finally{_tailEnterFails=_tailRestoreFails=false;}
        check(ReferenceEquals(Util.Rand,before)&&RngScope.Current is null&&_probe==5&&OtherThreadEnters()&&beforeFailure==Measure(),"Seed_RollbackRestoresEveryOtherState");
        // A state that cannot be restored when a scope ends: every other state comes back, the failure is reported and nothing stays open.
        _probe=6;_tail=3;beforeFailure=Measure();
        var outerScope=RngScope.Enter(1);RngScope.Enter(2);_probe=50;_tailRestoreFails=true;
        try{check(Aggregate(outerScope.Dispose,2),"Seed_RestoreFailureReported");}finally{_tailRestoreFails=false;}
        check(ReferenceEquals(Util.Rand,before)&&RngScope.Current is null&&_probe==6&&OtherThreadEnters()&&beforeFailure==Measure(),"Seed_RestoreFailureEndsInnerAndOuter");
        _tail=0;
        reject(()=>RngScope.Register(new RngStaticState("SeedChecks.Probe",()=>0,_=>{},_=>{})),"Seed_StaticNamesUnique");

        // Legacy block: the same flow ReseedRand gives, with the static states it would have shared, without changing the outer ones.
        foreach(int seed in new[]{int.MinValue,-1,0,77})
        {
            int[] Prepare(){MoveRandomizer.ResetFirstMoveSequence();Util.ReseedRand(11);MoveRandomizer.GetRandomFirstMoveAny();return [];}
            Prepare();Util.ReseedRand(seed);int[] shared=Draw()[..^1];
            Prepare();int[] block;using(var legacy=RngContext.Legacy(seed,RngContext.GlobalUtilRand).Scope()){check(legacy.Mode==RngStaticMode.Inherit,"Seed_LegacyScopeInherits_"+seed);block=Draw()[..^1];}
            int afterBlock=Measure();
            Prepare();int untouched=Measure();
            check(shared.SequenceEqual(block)&&afterBlock==untouched,"Seed_LegacyBlockKeepsSharedFlow_"+seed);
        }
        using(var scope=RngContext.ForOperation(3,Key).Scope())
            check(scope.Mode==RngStaticMode.Reset&&scope.Seed==RngContext.ForOperation(3,Key).Seed32,"Seed_ContextScopeUsesItsSeed");
    }
    /// <summary>
    /// Fingerprint of the outer first-move state: draws from a copy of it inside a legacy block, which gives the outer state back
    /// untouched (checked against the unscoped flow by <c>Seed_LegacyBlockKeepsSharedFlow</c>).
    /// </summary>
    private static int Measure()
    {
        using(RngScope.EnterLegacyBlock(77))
            return Enumerable.Range(0,5).Aggregate(17,(h,_)=>h*31+MoveRandomizer.GetRandomFirstMoveAny());
    }

    /// <summary>The action fails with every failure reported together: <paramref name="count"/> inner exceptions.</summary>
    private static bool Aggregate(Action action,int count)
    {
        try{action();return false;}
        catch(AggregateException e){return e.InnerExceptions.Count==count;}
    }

    private static bool OtherThreadEnters()
    {
        bool entered=false;var thread=new Thread(()=>{using(RngScope.Enter(1))entered=true;}){IsBackground=true};thread.Start();
        return thread.Join(5000)&&entered;
    }

    private static void Concurrency(Action<bool,string> check,Action<Action,string> reject)
    {
        // A second thread waits for the outermost scope of the first one: the scoped generator is never shared.
        using var opened=new ManualResetEventSlim();using var release=new ManualResetEventSlim();
        int[]? holder=null;bool otherEntered=false;Exception? failure=null;
        var owner=new Thread(()=>
        {
            try
            {
                using(RngScope.Enter(500)){holder=[Util.Rand.Next()];opened.Set();release.Wait();holder=[..holder,Util.Rand.Next()];}
            }
            catch(Exception e){failure=e;opened.Set();}
        });
        owner.Start();opened.Wait();
        var waiter=new Thread(()=>{using(RngScope.Enter(600)){Util.Rand.Next();otherEntered=true;}});waiter.Start();
        bool exclusiveWaited=!Task.Run(()=>{using(RngScope.Exclusive()){}}).Wait(300);
        check(!waiter.Join(300)&&!otherEntered&&exclusiveWaited,"Seed_ConcurrentScopeWaits");
        release.Set();owner.Join();
        check(waiter.Join(5000)&&otherEntered&&failure is null&&holder!.SequenceEqual(Fresh(500,2)),"Seed_ConcurrentScopeNotDisturbed");

        // Many threads at once: each scope sees exactly its own sequence.
        var results=new int[8][];
        var threads=Enumerable.Range(0,8).Select(i=>new Thread(()=>{for(int round=0;round<20;round++)using(RngScope.Enter(i*1000+round)){var values=Enumerable.Range(0,50).Select(_=>Util.Rand.Next()).ToArray();if(round==19)results[i]=values;}})).ToArray();
        foreach(var t in threads)t.Start();
        foreach(var t in threads)t.Join();
        check(results.Select((r,i)=>r.SequenceEqual(Fresh(i*1000+19,50))).All(b=>b)&&RngScope.Current is null,"Seed_ConcurrentScopesIsolated");

        // A scope ends on the thread that opened it.
        var scope=RngScope.Enter(1);
        Exception? wrong=null;var foreign=new Thread(()=>{try{scope.Dispose();}catch(Exception e){wrong=e;}});foreign.Start();foreign.Join();
        scope.Dispose();
        check(wrong is InvalidOperationException&&RngScope.Current is null&&OtherThreadEnters(),"Seed_ScopeEndsOnItsThread");

        // Exclusive access is released only by its own thread: a foreign release fails and does not consume the valid one.
        var exclusive=RngScope.Exclusive();
        wrong=null;foreign=new Thread(()=>{try{exclusive.Dispose();}catch(Exception e){wrong=e;}});foreign.Start();foreign.Join();
        bool heldAfterForeign=!Task.Run(()=>{using(RngScope.Enter(1)){}}).Wait(300);
        exclusive.Dispose();exclusive.Dispose();
        check(wrong is InvalidOperationException&&heldAfterForeign&&OtherThreadEnters(),"Seed_ExclusiveReleasedOnlyByItsThread");
    }

    private static void Engines(Action<bool,string> check)
    {
        // The current engines run unchanged inside a scope: same seed, same result, and nothing leaks outside.
        using var f=new Fixture(GameVersion.USUM);
        byte[][] records=f.PersonalRecords;
        byte[] Run(int seed)
        {
            using(RngScope.Enter(seed))
            {
                var table=records.Take(60).Select(r=>new PersonalTable((byte[])r.Clone(),GameVersion.USUM).Table[0]).ToArray();
                var randomizer=new PersonalRandomizer(table,f.Game){TypeCount=18};
                for(int i=1;i<table.Length;i++)randomizer.Randomize(table[i],i);
                var moves=Enumerable.Range(0,8).Select(_=>MoveRandomizer.GetRandomFirstMoveAny());
                return [..table.SelectMany(p=>p.Write()),..moves.Select(m=>(byte)m)];
            }
        }
        Util.ReseedRand(9);var outer=Util.Rand;
        byte[] once=Run(31),twice=Run(31),other=Run(32);
        check(once.SequenceEqual(twice)&&!once.SequenceEqual(other)&&ReferenceEquals(Util.Rand,outer)&&Util.Rand.Next()==new Random(9).Next(),"Seed_PersonalRandomizerIsolated");
    }

    private static void History(Action<bool,string> check,Action<Action,string> reject)
    {
        string root=Path.Combine(Path.GetTempPath(),"seed-checks-"+Guid.NewGuid().ToString("N"));
        string project=Path.Combine(root,"project"),data=Path.Combine(project,"data.bin");Directory.CreateDirectory(project);File.WriteAllBytes(data,[0]);
        try
        {
            ProjectHistory Open()=>new(project,"USUM",Path.Combine(root,"state"));
            HistoryEntry Commit(HistoryOperation? operation,Dictionary<string,string>? parameters=null)
            {
                var history=Open();byte value=File.ReadAllBytes(data)[0];
                history.Commit([new FileChange(data,[value],[(byte)(value+1)])],"Tests","Randomizar prueba",[],parameters??new(){{"Scope","All"},{"Seed","-5"}},operation:operation);
                return history.Read().Entries[^1];
            }
            HistoryOperation Operation(RngContext rng,Guid id)=>new("moves.randomize",new JsonObject{["power"]=true},Guid.NewGuid(),HistoryApplication.Editor()){OperationId=id,Rng=rng,Potential="exact"};

            // A derived context with its streams is stored and read back whole; exact stays potential, never verified.
            var context=RngContext.ForOperation(Max,Key,1);context.Stream("species");
            var entry=Commit(Operation(context,Key));
            var stored=Open().ReadExtended().Links[entry.Id].Op!;
            check(JsonSerializer.Serialize(stored.Rng)==JsonSerializer.Serialize(context.Describe())&&stored.OperationId==Key.ToString("D")&&
                stored.Reproduction is {Potential:"exact",Verified:null}&&stored.Coverage=="complete","Seed_HistoryStoresDerivedContext");
            var again=RngContext.Reproduce(stored.Rng!);
            check(again.Seed32==context.Seed32&&again.Stream("species")==context.Stream("species"),"Seed_HistoryContextReproducible");
            check(!Open().Read().Entries[^1].Parameters.ContainsKey("Seed"),"Seed_JournalEntryKeepsNoSeed");

            // A derived seed belongs to the operation that ran; an explicit one may come from another.
            Guid fresh=Guid.NewGuid();int count=Open().Read().Entries.Count;
            reject(()=>Commit(Operation(RngContext.ForOperation(5,Key),fresh)),"Seed_HistoryRejectsDerivedSeedOfAnotherOperation");
            check(Open().Read().Entries.Count==count&&File.ReadAllBytes(data)[0]==1,"Seed_RejectedOperationWritesNothing");
            var explicitEntry=Commit(Operation(RngContext.Reproduce(stored.Rng!),fresh));
            check(Open().ReadExtended().Links[explicitEntry.Id].Op is {Rng.Derivation.Mode:RngContext.ExplicitMode} op&&op.OperationId==fresh.ToString("D")&&op.Rng.Seed32==context.Seed32,"Seed_HistoryStoresExplicitReproduction");

            // Legacy seeds keep their sign; old entries without a record acquire no seed.
            var legacy=Commit(Operation(RngContext.Legacy(int.MinValue,RngContext.LocalRandom),Guid.NewGuid()));
            check(Open().ReadExtended().Links[legacy.Id].Op!.Rng is {Scheme:RngContext.LegacyScheme,Seed32:int.MinValue,Master:null,Derivation:null},"Seed_HistoryKeepsNegativeLegacySeed");
            var old=Commit(null);
            var snapshot=Open().ReadExtended();
            check(!snapshot.Links.ContainsKey(old.Id)&&snapshot.Potential(old)=="rules"&&!old.Parameters.ContainsKey("Seed"),"Seed_OldEntryGetsNoSeed");

            // A record altered on disk is not trusted.
            string path=Open().ExtensionPath;var node=JsonNode.Parse(File.ReadAllBytes(path))!.AsObject();
            node["Entries"]![entry.Id.ToString("D")]!["Op"]!["Rng"]!["Seed32"]=context.Seed32^1;
            File.WriteAllText(path,node.ToJsonString(),new UTF8Encoding(false));
            snapshot=Open().ReadExtended();
            check((!snapshot.Links.TryGetValue(entry.Id,out var tampered)||tampered.Op is null)&&snapshot.Diagnostics.Count>0&&snapshot.Potential(entry)=="rules","Seed_HistoryRejectsAlteredSeed");
        }
        finally{try{Directory.Delete(root,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
}
