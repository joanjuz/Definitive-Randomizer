using System.IO;
using pk3DS.Core;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using static ProfileSecondaryChecks;

/// <summary>
/// H-01 (P2.2-A, corrected in P2.2-H01, option B): «Nuevas semillas, mismas reglas» on the operation types whose executor needs the seed it
/// recorded. The executors of Gen7 TM drafts, USUM tutor drafts, Gen7 shops and studio templates declare <c>RequiresRecordedSeed</c>:
/// <see cref="ProfileEditing.Regenerate"/> keeps their seed and counts them as kept, so the profile still plans with ProfileRunner and
/// ProfileBatch and their result repeats in every ROM. A Gen6 TM operation, whose executor takes any seed, is the control and turns derived. Also D-10: the trainer engine changes the moves and keeps the species with
/// Better Movesets and species randomization off. Synthetic projects; plans only, nothing is written to a project; no ROM, not in game.
/// </summary>
internal static class ProfileRegenerateCharacterizationChecks
{
    private static readonly DateTime Now=new(2026,12,17,12,0,0,DateTimeKind.Utc);
    private const ulong Master=123456789;

    private sealed record Case(GameVersion Version,string Type,string Label,Action<Fixture> Setup,Action<GameProjectSession> Apply,bool Pinned);

    private static AuthoredTemplate StudioMoves(GameProjectSession p)
    {
        var t=AuthoredTemplate.Create(p,"Moves");t.Rows.Add(new(){["Move"]="9",["PP"]="31",["Power"]="77",["BattlePatch"]=""});return t;
    }

    private static IEnumerable<Case> Cases()
    {
        // Gen7 TM and USUM tutor drafts (recorded draws), as ProfileSecondaryChecks applies them.
        yield return new(GameVersion.USUM,"machines.randomize","TM draft with two draws",f=>HistoryCaptureChecks.SetupMachines7(f,false),s=>
        {
            var e=new GameMachineTutorService(s);e.Machines[5].MoveId=165;e.RandomizeMachines(Seed(12));
            e.Machines[1].MoveId=e.Machines[1].MoveId==1?2:1;e.RandomizeMachines(Seed(13));e.SaveMachines();
        },true);
        yield return new(GameVersion.USUM,"machines.randomize","TM draft with legacy seeds",f=>HistoryCaptureChecks.SetupMachines7(f,false),
            s=>{var e=new GameMachineTutorService(s);e.RandomizeMachines(-3);e.RandomizeMachines(606);e.SaveMachines();},true);
        yield return new(GameVersion.USUM,"tutors.randomize","tutor draft",f=>HistoryCaptureChecks.SetupMachines7(f,true),s=>
        {
            var e=new GameMachineTutorService(s);e.RandomizeTutorMoves(Seed(14));e.RandomizeTutorMoves(-21);e.ApplyTutorEdits(e.PreviewTutorEdits());
        },true);
        // Gen7 shops: legacy steps and the dr-seed-1 streams of the native bridge.
        foreach(var (version,setup) in new[]{(GameVersion.SM,(Action<Fixture>)(f=>HistoryCaptureChecks.SetupMartsSm(f))),(GameVersion.USUM,(Action<Fixture>)UsumShopSetup)})
        {
            yield return new(version,"shops.randomize","shop steps",setup,s=>
            {
                var e=new GameMartService(s);e.RandomizeShops(false,false,true,-12,Pool);e.RandomizeShops(true,seed:5,customPool:Pool);e.Apply(e.Prepare());
            },true);
            yield return new(version,"shops.randomize","shop recipe streams",setup,s=>
            {
                var e=new GameMartService(s);
                e.Apply(NativeGen7MartBridge.Prepare(e,new Gen7MartState(RandomRegular:true,RandomBP:true,FreeMega:true),Seed(15)));
            },true);
        }
        // Studio templates, Gen6 and Gen7 (legacy-int32 seed).
        foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})
            yield return new(version,"template.authored","studio moves",ModuleChecks.CreateArchives,s=>ProfileTemplateChecks.Use(s,StudioMoves(s),31),true);
        // Control: a Gen6 TM randomization takes the seed it is given.
        yield return new(GameVersion.XY,"machines.randomize","Gen6 TM/HM (control)",f=>{ModuleChecks.CreateArchives(f);Machine6Checks.Setup(f);},s=>
        {
            var e=new GameMachine6Service(s);e.Apply(e.Preview(Options(e,("Tms",1)),[1],Seed(1)));
        },false);
    }

    private static bool SameRng(ProfileV2Rng a,ProfileV2Rng b)=>System.Text.Json.JsonSerializer.Serialize(a)==System.Text.Json.JsonSerializer.Serialize(b);

    /// <summary>One operation that keeps its seed (studio template) next to one that derives (Gen6 TM): «Nuevas semillas» varies one and the Batch warning says so.</summary>
    private static void Mixed(Action<bool,string> check)
    {
        const string label="H01 XY mixed (studio template + Gen6 TM): ";
        void Setup(Fixture f){ModuleChecks.CreateArchives(f);Machine6Checks.Setup(f);}
        ProfileV2Document d;
        using(var a=Project(GameVersion.XY,Setup))
        {
            var s=Open(a);
            var e=new GameMachine6Service(s);e.Apply(e.Preview(Options(e,("Tms",1)),[1],Seed(1)));
            ProfileTemplateChecks.Use(s,StudioMoves(s),31);
            d=FromHistory(Open(a));
        }
        var tm=d.Operations.Where(o=>o.Type=="machines.randomize").ToArray();var template=d.Operations.Where(o=>o.Type=="template.authored").ToArray();
        check(tm.Length==1&&template.Length==1&&d.Operations.All(o=>o.Rng.Mode==ProfileOperationRegistry.RngExplicit),label+"the profile has both operations with a recorded seed");
        var (ops,_,kept)=ProfileEditing.RegenerationScope(d);
        check(ops==1&&kept==1,label+$"RegenerationScope: one regenerable, one kept (ops {ops}, kept {kept})");
        var regenerated=ProfileEditing.Regenerate(d,Now,()=>42);
        check(regenerated.Operations.Single(o=>o.Type=="machines.randomize").Rng.Mode==ProfileOperationRegistry.RngDerived&&
              SameRng(regenerated.Operations.Single(o=>o.Type=="template.authored").Rng,template[0].Rng),label+"Regenerate derives the TM seed and keeps the template's");
        string output=Path.Combine(Path.GetTempPath(),"DR-h01-"+Guid.NewGuid().ToString("N"));
        try
        {
            using var b=Project(GameVersion.XY,Setup);var s=Open(b);
            var plan=new ProfileBatch(s,rebuild:NoRebuild).Plan(new(d,null,2,Master.ToString(),ProfileBatchSeeds.Profile,output,"h01",false,false));
            check(plan.Executable,label+"ProfileBatch plans"+(plan.Executable?"":" ["+string.Join(" · ",plan.Problems.Select(p=>p.Code+": "+p.Message))+"]"));
            check(plan.Warnings.Any(w=>w.Contains("varía 1 de ellas")&&w.Contains("la otra necesita su semilla registrada y repetirá su resultado")),
                label+"the warning names the mixed case: «Nuevas semillas» varies one, the other repeats ["+string.Join(" | ",plan.Warnings)+"]");
        }
        finally{if(Directory.Exists(output))Directory.Delete(output,true);}
    }

    private static readonly ProfileBatch.RebuildRom NoRebuild=(_,_,_,_)=>throw new InvalidOperationException("La caracterización solo planifica.");

    internal static void Run(Action<bool,string> check)
    {
        using var state=new TestState();
        foreach(var item in Cases())
        {
            string label="H01 "+item.Version+" "+item.Type+" "+item.Label+": ";
            try{One(item,label,check);}
            catch(Exception e){check(false,label+e.GetType().Name+" "+e.Message);}
        }
        try{Mixed(check);}
        catch(Exception e){check(false,"H01 mixed: "+e.GetType().Name+" "+e.Message);}
        if(OperatingSystem.IsWindows())
            foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})
            {
                try{BetterMovesKeepSpecies(version,check);}
                catch(Exception e){check(false,"D10 "+version+": "+e.GetType().Name+" "+e.Message);}
            }
    }

    /// <summary>
    /// D-10 (OF-06 without random species): the trainer engine with <c>CHK_RandomPKM=0</c>, original moves (<c>CB_Moves=0</c>) and
    /// Better Movesets for every category changes the moves and keeps every species, form and level.
    /// </summary>
    private static void BetterMovesKeepSpecies(GameVersion version,Action<bool,string> check)
    {
        using var f=TrainerMovePowerScenario.Create(version);
        var trdata=ModuleChecks.Read(f,"trdata");var trpoke=ModuleChecks.Read(f,"trpoke");
        var host=new ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerLogicHost(f.Game,trdata,trpoke);
        var options=TrainerMovePowerScenario.Options(host,0,TrainerMovePowerScenario.Better);
        var run=host.Run(options,TrainerMovePowerScenario.Seed);
        int size=f.Game.Generation==7?32:18;
        (int Species,int Form,int Level)[] Mons(byte[][] teams)=>Enumerable.Range(1,3).SelectMany(t=>Enumerable.Range(0,teams[t].Length/size).Select(p=>
        {
            byte[] slot=teams[t].AsSpan(p*size,size).ToArray();
            if(f.Game.Generation==7){var pk=new pk3DS.Core.Structures.TrainerPoke7(slot);return (pk.Species,pk.Form,pk.Level);}
            return ((int)BitConverter.ToUInt16(slot,4),(int)BitConverter.ToUInt16(slot,6),(int)BitConverter.ToUInt16(slot,2));
        })).ToArray();
        var before=Mons(trpoke);var after=Mons(run.Teams);
        var movesBefore=TrainerMovePowerScenario.Team(f,trpoke).Select(m=>string.Join(",",m.Moves)).ToArray();
        var movesAfter=TrainerMovePowerScenario.Team(f,run.Teams).Select(m=>string.Join(",",m.Moves)).ToArray();
        check(options["CHK_RandomPKM"]==0&&options["CB_Moves"]==0&&options["CHK_BetterMovesets"]==1,"D10 "+version+": species randomization off, original moves, Better Movesets on");
        check(before.Length>0&&before.SequenceEqual(after),"D10 "+version+": every trainer Pokémon keeps its species, form and level ["+string.Join(" ",after.Select(m=>m.Species+"/"+m.Form+"/Lv"+m.Level))+"]");
        int changed=movesBefore.Zip(movesAfter).Count(p=>p.First!=p.Second);
        check(changed>0,"D10 "+version+": Better Movesets changes the moves of "+changed+" of "+movesBefore.Length+" Pokémon ["+string.Join(" | ",movesAfter)+"]");
    }

    private static void One(Case item,string label,Action<bool,string> check)
    {
        ProfileV2Document d;
        using(var a=Project(item.Version,item.Setup)){item.Apply(Open(a));d=FromHistory(Open(a));}
        var targets=d.Operations.Where(o=>o.Type==item.Type).ToArray();
        check(targets.Length>0&&targets.All(o=>o.Rng.Mode==ProfileOperationRegistry.RngExplicit)&&d.Seed.Scheme==DrSeed.Scheme,
            label+"the profile from history records the seed explicitly ["+string.Join(",",d.Operations.Select(o=>o.Type+":"+o.Rng.Mode))+"]");

        // The scope the manager shows: pinned operations are kept, the control is regenerable.
        var (ops,_,kept)=ProfileEditing.RegenerationScope(d);
        if(item.Pinned)check(ops==0&&kept>=targets.Length,label+$"RegenerationScope counts them as kept (ops {ops}, kept {kept})");
        else check(ops>=targets.Length&&kept==0,label+$"RegenerationScope counts them as regenerable (ops {ops}, kept {kept})");

        var regenerated=ProfileEditing.Regenerate(d,Now,()=>42);
        var after=regenerated.Operations.Where(o=>o.Type==item.Type).ToArray();
        bool sameConfig=regenerated.Operations.Select(o=>o.Config.ToJsonString()).SequenceEqual(d.Operations.Select(o=>o.Config.ToJsonString()));
        if(item.Pinned)
            check(sameConfig&&after.Length==targets.Length&&after.Zip(targets).All(p=>SameRng(p.First.Rng,p.Second.Rng)&&p.First.Rng.Mode==ProfileOperationRegistry.RngExplicit&&p.First.Rng.Seed is not null),
                label+"Regenerate keeps their recorded seed and configuration");
        else check(after.All(o=>o.Rng.Mode==ProfileOperationRegistry.RngDerived&&o.Rng.Seed is null)&&sameConfig,
            label+"Regenerate makes them derived without a seed and keeps their configuration");

        string output=Path.Combine(Path.GetTempPath(),"DR-h01-"+Guid.NewGuid().ToString("N"));
        try
        {
            using var b=Project(item.Version,item.Setup);var s=Open(b);
            var before=Files(s);

            // Individual run: the profile as saved and the regenerated one plan.
            var saved=ProfileRunner.Plan(d,s,new(){Master=Master});
            check(saved.Executable,label+"the saved profile plans with ProfileRunner"+Why(saved));
            var fresh=ProfileRunner.Plan(regenerated,s,new(){Master=Master});
            check(fresh.Executable,label+"ProfileRunner plans the regenerated profile"+Why(fresh));

            // Batch: «semillas del perfil» plans and warns that the recorded seeds repeat; «Nuevas semillas» is refused the same way.
            var batch=new ProfileBatch(s,rebuild:NoRebuild);
            var keep=batch.Plan(new(d,null,2,Master.ToString(),ProfileBatchSeeds.Profile,output,"h01",false,false));
            check(keep.Executable&&keep.Roms.All(r=>r.Seeds.Where(x=>targets.Any(o=>o.Id==x.Operation)).All(x=>x is {Kind:"registered",VariesPerRom:false})),
                label+"ProfileBatch with the profile's seeds plans, the recorded seed repeats in every ROM"+(keep.Executable?"":" ["+string.Join(" · ",keep.Problems.Select(p=>p.Code+": "+p.Message))+"]"));
            if(item.Pinned)
                check(keep.Warnings.Any(w=>w.Contains("necesitan su semilla registrada")||w.Contains("necesita su semilla registrada"))&&
                      !keep.Warnings.Any(w=>w.Contains("Para variarlas")),label+"and its warning does not recommend «Nuevas semillas, mismas reglas», which cannot change them ["+string.Join(" | ",keep.Warnings)+"]");
            var batchFresh=batch.Plan(new(d,null,2,Master.ToString(),ProfileBatchSeeds.Regenerate,output,"h01",false,false));
            string batchSeen=string.Join(" · ",batchFresh.Problems.Select(p=>p.Code+": "+p.Message));
            if(item.Pinned)
            {
                var lines=batchFresh.Roms.Select(r=>r.Seeds.Where(x=>targets.Any(o=>o.Id==x.Operation)).ToArray()).ToArray();
                check(batchFresh.Executable&&lines.All(l=>l.Length==targets.Length&&l.All(x=>x is {Kind:"registered",VariesPerRom:false}))&&
                      lines[0].Select(x=>x.Seed32).SequenceEqual(lines[1].Select(x=>x.Seed32))&&lines[0].All(x=>x.Seed32 is not null),
                    label+"ProfileBatch «Nuevas semillas» plans and every ROM repeats the recorded seed ["+batchSeen+"]");
            }
            else check(batchFresh.Executable&&batchFresh.Roms.Select(r=>r.Seeds.First(x=>targets.Any(o=>o.Id==x.Operation)).Seed32).Distinct().Count()==2,
                label+"ProfileBatch «Nuevas semillas» plans with a different seed per ROM ["+batchSeen+"]");

            check(Same(before,Files(Open(b)))&&!Directory.Exists(output),label+"planning wrote nothing");
        }
        finally{if(Directory.Exists(output))Directory.Delete(output,true);}
    }
}
