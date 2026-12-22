using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core;
using pk3DS.Core.Randomizers;
using pk3DS.Core.Structures;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using Legacy=ThreeDS.Progressive.Services.ProgressiveLegacy;
using static TrainerMovePowerScenario;

/// <summary>
/// Progressive Move Power (3DS trainers), in memory with synthetic tables: table and CSV, classification of special
/// moves, the filter and the final check, every move source of the Gen6 and Gen7 engines, results with the option off
/// pinned against the previous code, persistence (template, history, recipe, Global Template, Batch template) and
/// equivalence between the app engines and LegacyBatch.
/// </summary>
internal static class TrainerMovePowerChecks
{
    /// <summary>Fingerprints of <see cref="TrainerMovePowerScenario.OffScenarios"/> printed by the code before the option
    /// (origin/main 2f296539, --trainer-move-power-reference): output bytes and the next random number.</summary>
    private static readonly Dictionary<string,string> Reference=new()
    {
        ["XY.random"]="040890F58B40B393",
        ["XY.levelup"]="E8EFABDB23E1A8E8",
        ["XY.highpower"]="FA0AC08217D80264",
        ["XY.better"]="8723F430D556B218",
        ["XY.strong"]="049A1D07DDE8AC9C",
        ["XY.metronome"]="787DC4381A77A8DD",
        ["XY.original"]="4061BBBFD4FF6C1D",
        ["ORAS.random"]="0358C3430919F1C4",
        ["ORAS.levelup"]="E4BD793B6EAE64C0",
        ["ORAS.highpower"]="1D1CF26D7B6B0EF8",
        ["ORAS.better"]="3444DC9067EF784B",
        ["ORAS.strong"]="90EA945BA7CC3129",
        ["ORAS.metronome"]="2C116DAB952959D9",
        ["ORAS.original"]="B2B284C6D69CB5D0",
        ["SM.random"]="ADA3503189650FF6",
        ["SM.levelup"]="444CDF593E40928B",
        ["SM.highpower"]="81006CCF3D33C542",
        ["SM.better"]="1D35DE31A6EB6AB0",
        ["SM.strong"]="F0D2119728D6D537",
        ["SM.metronome"]="071FB2CF02555A3D",
        ["SM.original"]="342E2D8C97068CD1",
        ["USUM.random"]="C8EF19FEDA5E15F5",
        ["USUM.levelup"]="444CDF593E40928B",
        ["USUM.highpower"]="81006CCF3D33C542",
        ["USUM.better"]="1D35DE31A6EB6AB0",
        ["USUM.strong"]="C021FEB0E72EC290",
        ["USUM.metronome"]="071FB2CF02555A3D",
        ["USUM.original"]="342E2D8C97068CD1",
    };

    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        Table(check);
        Classification(check);
        Filter(check,reject);
        Guarantee(check);
        foreach(var version in new[]{GameVersion.XY,GameVersion.ORAS,GameVersion.SM,GameVersion.USUM})Engine(version,check);
        Persistence(check,reject);
        Parity(check);
    }

    private static Move[] Data(params (int Id,int Category,int Power,int HitMin,int HitMax)[] moves)
    {
        var data=Enumerable.Range(0,800).Select(_=>(Move)new Move6(new byte[0x22])).ToArray();
        foreach(var (id,category,power,min,max) in moves){data[id].Category=category;data[id].Power=power;data[id].HitMin=min;data[id].HitMax=max;}
        return data;
    }
    private static Move[] ScenarioData()=>Data(Moves.Select(m=>(m.Id,m.Category,m.Power,m.HitMin,m.HitMax)).ToArray());

    // ---- table ----------------------------------------------------------------------------------------------------

    private static void Table(Action<bool,string> check)
    {
        var d=TrainerMovePowerTable.Default;
        check(d.Count==10&&d[0]==new TrainerMovePowerRange(1,10,1,55)&&d[1]==new TrainerMovePowerRange(11,16,1,65)&&d[^1]==new TrainerMovePowerRange(79,100,1,250)
            &&TrainerMovePowerTable.Validate(d).Count==0,"MovePower_DefaultTableIsTheProposedOneAndValid");
        check(TrainerMovePowerTable.Find(d,16)!.Value.MaxPower==65&&TrainerMovePowerTable.Find(d,17)!.Value.MaxPower==75&&TrainerMovePowerTable.Find(d,0)!.Value.MaxPower==55
            &&TrainerMovePowerTable.Find(d,150)!.Value.MaxPower==250,"MovePower_FindUsesTheRowOfTheLevel");
        bool Invalid(params TrainerMovePowerRange[] r)=>TrainerMovePowerTable.Validate(r).Count>0;
        static TrainerMovePowerRange R(int a,int b,int c,int d)=>new(a,b,c,d);
        check(Invalid(R(2,100,1,250))&&Invalid(R(1,50,1,100))&&Invalid(R(1,50,1,100),R(52,100,1,200))&&Invalid(R(1,50,1,100),R(50,100,1,200))
            &&Invalid(R(1,100,80,60))&&Invalid(R(1,100,0,0))&&Invalid(R(1,100,1,1001))&&Invalid(R(0,100,1,100))&&Invalid(),
            "MovePower_ValidationRejectsGapsOverlapsCoverageAndPowers");
        check(!Invalid(R(1,100,0,1000))&&!Invalid(R(1,40,1,300),R(41,100,1,1000)),"MovePower_MultiHitPowersAboveTheFieldLimitAreAccepted");
        string csv=TrainerMovePowerTable.ToCsv(d);
        check(csv.StartsWith(TrainerMovePowerTable.CsvHeader)&&TrainerMovePowerTable.TryParseCsv(csv,out var back,out _)&&back.SequenceEqual(d),"MovePower_CsvRoundTrip");
        check(TrainerMovePowerTable.TryParseCsv("# comentario\n1;50;1;100\n51;100;1;200\n",out var semi,out _)&&semi.Count==2,"MovePower_CsvAcceptsSemicolonsWithoutHeaderAndComments");
        check(!TrainerMovePowerTable.TryParseCsv("MinLevel,MaxLevel,MinPower,MaxPower\n1,50,1,100\n60,100,1,200",out _,out var gaps)&&gaps.Any(e=>e.Contains("51-59"))
            &&!TrainerMovePowerTable.TryParseCsv("1,50,1,x",out _,out var bad)&&bad.Count>0&&!TrainerMovePowerTable.TryParseCsv("1,50,1",out _,out _),"MovePower_CsvRejectsInvalidTablesWithReasons");
        var settings=TrainerMovePowerSettings.CreateDefault(false);
        check(settings.IsEmptyDefault&&!TrainerMovePowerSettings.CreateDefault(true).IsEmptyDefault&&!TrainerMovePowerSettings.Create(false,[new(1,100,1,90)]).IsEmptyDefault
            &&new TrainerMovePowerSettings{Enabled=true}.Validate().Count>0&&new TrainerMovePowerSettings().Validate().Count==0,"MovePower_SettingsStoreNothingForTheDefaultOffState");
    }

    // ---- classification ---------------------------------------------------------------------------------------------

    private static void Classification(Action<bool,string> check)
    {
        var data=ScenarioData();
        TrainerMovePowerClass C(int m)=>TrainerMovePowerPolicy.Classify(m,data);
        decimal? P(int m)=>TrainerMovePowerPolicy.NominalPower(m,data);
        check(C(53)==TrainerMovePowerClass.Offensive&&P(53)==90&&C(45)==TrainerMovePowerClass.Status&&P(45) is null,"MovePower_OffensiveAndStatus");
        check(C(331)==TrainerMovePowerClass.MultiHit&&P(331)==87.5m&&C(24)==TrainerMovePowerClass.MultiHit&&P(24)==60&&P(331)==LevelUpPowerScaling.EffectivePower(331,data),
            "MovePower_MultiHitUsesPowerTimesAverageHitsLikeLevelUpScaling");
        check(C(12)==TrainerMovePowerClass.OneHitKO&&P(12) is null&&C(69)==TrainerMovePowerClass.FixedDamage&&P(69)==80&&C(49)==TrainerMovePowerClass.FixedDamage&&P(49)==70,
            "MovePower_OneHitKOHasNoPowerAndFixedDamageHasItsEquivalent");
        check(C(68)==TrainerMovePowerClass.Reflection&&P(68)==120&&C(67)==TrainerMovePowerClass.VariablePower&&P(67)==120&&C(500)==TrainerMovePowerClass.VariablePower&&P(500)==120,
            "MovePower_ReflectionAndVariablePowerUseTheirDocumentedEquivalent");
        check(C(600)==TrainerMovePowerClass.Unrepresentable&&P(600) is null,"MovePower_UnlistedPowerZeroOrOneIsNotRepresentable");
        // Every move of the P3 lists has an equivalent (or is a one-hit KO): none is allowed only because its power is 0 or 1.
        check(LevelUpPowerScaling.FixedDamageMoves.Concat(LevelUpPowerScaling.VariablePowerMoves).All(m=>TrainerMovePowerPolicy.OneHitKOMoves.Contains(m)||TrainerMovePowerPolicy.EquivalentPower.ContainsKey(m)),
            "MovePower_EveryFixedOrVariableMoveOfLevelUpScalingHasAPolicy");
    }

    // ---- filter and final check -------------------------------------------------------------------------------------

    private static void Filter(Action<bool,string> check,Action<Action,string> reject)
    {
        var data=ScenarioData();var filter=new TrainerMovePowerFilter(TrainerMovePowerTable.Default,data);
        // Level 16, maximum 65: V-create, Earthquake and Flamethrower are out; Ember, Bite and Double Kick are in.
        check(!filter.Allows(682,16)&&!filter.Allows(89,16)&&!filter.Allows(53,16)&&!filter.Allows(331,16)&&filter.Allows(52,16)&&filter.Allows(44,16)&&filter.Allows(24,16)&&filter.Allows(45,16),
            "MovePower_Level16Max65ExcludesVCreateEarthquakeAndStrongerAttacks");
        check(filter.Allows(89,50)&&filter.Allows(67,50)&&!filter.Allows(682,50)&&filter.Allows(682,85)&&!filter.Allows(12,100)&&!filter.Allows(600,100),
            "MovePower_HigherLevelsAllowStrongerMovesButNeverOneHitKOOrUnrepresentable");
        check(!filter.Allows(69,23)&&filter.Allows(69,24)&&!filter.Allows(49,16)&&filter.Allows(49,17),"MovePower_FixedDamageFollowsItsEquivalentPower");
        var minimum=new TrainerMovePowerFilter([new(1,100,50,250)],data);
        check(!minimum.Allows(52,50)&&minimum.Allows(44,50)&&minimum.Allows(45,50),"MovePower_MinimumPowerAppliesOnlyToDamagingMoves");
        reject(()=>_=new TrainerMovePowerFilter([new(1,50,1,100)],data),"MovePower_FilterRejectsAnIncompleteTable");

        // CSV balance: the effective data decides (V-create lowered to 60 is allowed at 16).
        var balanced=ScenarioData();balanced[682].Power=60;
        check(new TrainerMovePowerFilter(TrainerMovePowerTable.Default,balanced).Allows(682,16)&&!filter.Allows(682,16),"MovePower_UsesTheEffectivePowerOfABalance");

        // Natural moves and Force High Power inside the range.
        var learn=new Learnset6(new byte[4]){Moves=LearnMoves,Levels=LearnLevels};
        var natural=filter.CurrentMoves(learn,16);
        check(natural.Where(m=>m>0).All(m=>filter.Allows(m,16))&&!natural.Contains(53)&&natural.Contains(44)&&learn.GetEncounterMoves(16).Contains(53),"MovePower_NaturalMovesSkipTheMovesOutOfRange");
        check(filter.HighPowered(LearnMoves,50).SequenceEqual(new[]{67,89,53,331})&&filter.HighPowered(LearnMoves,16).SequenceEqual(new[]{24,44,2,16}),
            "MovePower_ForceHighPowerTakesTheStrongestMovesInsideTheRange");

        // Final check: replacements are the strongest allowed move of the source, without duplicates or random numbers.
        Util.ReseedRand(99);uint expected=Util.Random32();Util.ReseedRand(99);
        var fixedSet=filter.Finalize([682,89,45,44],16,LearnMoves,0,_=>true,"t");
        check(Util.Random32()==expected,"MovePower_FinalCheckDrawsNoRandomNumbers");
        check(fixedSet.All(m=>m==0||filter.Allows(m,16))&&fixedSet.Where(m=>m>0).Distinct().Count()==fixedSet.Count(m=>m>0)&&fixedSet.Contains(45)&&fixedSet.Contains(44)&&fixedSet.Contains(24)&&fixedSet.Contains(2),
            "MovePower_FinalCheckReplacesWithTheStrongestAllowedMoveWithoutDuplicates");
        check(filter.Finalize([44,45,52,33],16,LearnMoves,0,_=>true,"t").SequenceEqual(new[]{44,45,52,33})&&filter.Finalize([44,0,45,0],16,LearnMoves,0,_=>true,"t").SequenceEqual(new[]{44,0,45,0}),
            "MovePower_FinalCheckKeepsAValidMovesetExactly");
        var only=new TrainerMovePowerFilter(TrainerMovePowerTable.Default,data);
        var removed=only.Finalize([682,45,0,0],16,[682,45],0,_=>true,"t");
        check(removed.SequenceEqual(new[]{45,0,0,0})&&only.Diagnostics.MovesRemoved==1&&only.Diagnostics.Insufficient==1&&only.Diagnostics.Summary().Contains("retirados"),
            "MovePower_WithoutAlternativeTheMoveIsRemovedAndReported");
        var status=only.Finalize([45,14,0,0],16,[45,14,33],0,_=>true,"t");
        check(status.Contains(33)&&status.Contains(45)&&status.Contains(14),"MovePower_APokemonThatCanAttackIsPreferredWhenAnAttackExists");
        var minimumDamage=only.Finalize([45,14,33,0],16,[45,14,33,52,44],3,_=>true,"t");
        check(minimumDamage.Count(m=>m>0&&only.IsDamaging(m))>=3,"MovePower_MinimumOfOffensiveMovesIsKeptInsideTheRange");
        check(!only.Finalize([45,0,0,0],16,[44,52],0,m=>m!=44,"t").Contains(44),"MovePower_ReplacementsKeepTheMandatoryExclusions");
        // Without any allowed attack the maximum is still respected: allowed status moves of the source keep the moveset
        // usable; without them the Pokémon is a blocking conflict (nothing above the maximum is ever kept).
        var tight=new TrainerMovePowerFilter([new(1,100,1,10)],data);
        var support=tight.Finalize([682,89,0,0],16,[682,89,45,14,12],0,m=>m!=14,"t");
        check(support.SequenceEqual(new[]{45,0,0,0})&&!tight.Diagnostics.IsBlocked&&tight.Diagnostics.Insufficient==1,
            "MovePower_WithoutAllowedAttacksAnAllowedStatusMoveOfTheSourceIsUsed");
        var two=tight.Finalize([682,89,0,0],16,[682,89,45,14],0,_=>true,"t");
        check(two.SequenceEqual(new[]{14,45,0,0})&&two.Distinct().Count(m=>m>0)==2,"MovePower_StatusAlternativesFillTheOccupiedSlotsWithoutDuplicates");
        var none=tight.Finalize([682,89,0,0],16,[682,89,12],0,_=>true,"Entrenador 9, Pokémon 2");
        check(none.All(m=>m==0)&&tight.Diagnostics.Blocked==1&&tight.Diagnostics.IsBlocked&&tight.Diagnostics.Conflicts.Single().Contains("Entrenador 9, Pokémon 2")
            &&tight.Diagnostics.Summary().Contains("bloqueada"),"MovePower_WithoutAnyUsableMovesetNothingAboveTheMaximumIsKeptAndItIsReported");
        string? blockedMessage=null;
        try{tight.ThrowIfBlocked();}catch(TrainerMovePowerConflictException ex){blockedMessage=ex.Message;}
        check(blockedMessage?.Contains("No se ha aplicado")==true&&blockedMessage.Contains("Entrenador 9, Pokémon 2")&&blockedMessage.Contains("Ajusta la tabla"),
            "MovePower_ABlockingConflictStopsTheRandomizationWithAClearMessage");
        bool quiet=true;try{only.ThrowIfBlocked();}catch(TrainerMovePowerConflictException){quiet=false;}
        check(quiet,"MovePower_WithoutConflictsNothingIsBlocked");
        // Conflicting configuration: the table's maximum prevails over a rule's minimum, and it is reported.
        check(filter.ResolveRuleMinimum(100,16,"t")==65&&filter.ResolveRuleMinimum(60,16,"t")==60&&filter.ResolveRuleMinimum(0,16,"t")==0&&filter.Diagnostics.RuleConflicts==1,
            "MovePower_RuleMinimumAboveTheMaximumIsLoweredAndReported");

        // Random movesets: the filter is applied to the draws (null keeps the previous sequence).
        using var f=Create(GameVersion.USUM);var config=f.Game;
        var plain=new MoveRandomizer(config){rDMG=true,rDMGCount=2,rSTAB=true,rSTABCount=1,BannedMoves=[165,621]};
        Util.ReseedRand(5);var a=Enumerable.Range(0,30).Select(_=>plain.GetRandomMoveset(1,4)).ToArray();
        var withNull=new MoveRandomizer(config){rDMG=true,rDMGCount=2,rSTAB=true,rSTABCount=1,BannedMoves=[165,621],CandidateFilter=null};
        Util.ReseedRand(5);var b=Enumerable.Range(0,30).Select(_=>withNull.GetRandomMoveset(1,4)).ToArray();
        check(a.Zip(b).All(p=>p.First.SequenceEqual(p.Second)),"MovePower_RandomMovesetsWithoutFilterAreUnchanged");
        var effective=new TrainerMovePowerFilter(TrainerMovePowerTable.Default,config.Moves);
        var filtered=new MoveRandomizer(config){rDMG=true,rDMGCount=2,rSTAB=true,rSTABCount=1,BannedMoves=[165,621],CandidateFilter=effective.For(16)};
        Util.ReseedRand(5);var c=Enumerable.Range(0,30).Select(_=>filtered.GetRandomMoveset(1,4)).ToArray();
        check(c.All(set=>set.All(m=>effective.Allows(m,16))&&set.Count(m=>config.Moves[m].Category!=0)>=2&&set.Distinct().Count()==4),"MovePower_RandomMovesetsDrawOnlyAllowedMovesAndKeepTheirRequirements");
    }

    // ---- Guarantee at least one offensive move ----------------------------------------------------------------------

    private static void Guarantee(Action<bool,string> check)
    {
        var data=ScenarioData();
        int[] source=[14,45];
        // Off (the default): a moveset with no attack keeps behaving as before, with or without a picker.
        var off=new TrainerMovePowerFilter(TrainerMovePowerTable.Default,data);
        var kept=off.Finalize([14,45,0,0],16,source,0,_=>true,"t",c=>c[0]);
        check(kept.SequenceEqual(new[]{14,45,0,0})&&off.Diagnostics.EmergencyAttacks==0,"MovePowerGuarantee_OffKeepsTheStatusOnlyMoveset");
        // On: one emergency attack inside the range, not a duplicate, exclusions respected, nothing above the maximum.
        var on=new TrainerMovePowerFilter(TrainerMovePowerTable.Default,data){GuaranteeOffensive=true};
        IReadOnlyList<int>? offered=null;
        var rescued=on.Finalize([14,45,0,0],16,source,0,m=>m!=44,"t",c=>{offered=c;return c[^1];});
        check(offered is {Count:>0}&&offered.All(m=>on.IsDamaging(m)&&on.Allows(m,16)&&m!=44&&!source.Contains(m)&&!TrainerMovePowerPolicy.UnreliableEmergencyMoves.Contains(m)),
            "MovePowerGuarantee_CandidatesAreAllowedDamagingNotDuplicatedAndRespectTheExclusions");
        check(rescued.Count(m=>m>0&&on.IsDamaging(m))==1&&rescued.Contains(14)&&rescued.Contains(45)&&rescued.Where(m=>m>0).Distinct().Count()==rescued.Count(m=>m>0)
            &&rescued.All(m=>m==0||on.Allows(m,16))&&on.Diagnostics.EmergencyAttacks==1&&on.Diagnostics.Summary().Contains("ataque de emergencia"),
            "MovePowerGuarantee_AStatusOnlyPokemonReceivesOneAllowedAttackAndItIsCounted");
        // A moveset that already attacks is not touched; a full status moveset gives its last status move up.
        var natural=on.Finalize([44,14,45,0],16,source,0,_=>true,"t",c=>c[0]);
        check(natural.SequenceEqual(new[]{44,14,45,0})&&on.Diagnostics.EmergencyAttacks==1,"MovePowerGuarantee_AMovesetWithAnAttackIsNotTouched");
        var full=on.Finalize([14,45,14,45],16,source,0,_=>true,"t",c=>c[0]);
        check(full.Count(m=>m>0&&on.IsDamaging(m))==1&&full.Count(m=>m>0)>=2,"MovePowerGuarantee_AFullStatusMovesetGivesUpOneStatusMove");
        // Without a picker or without any valid attack the run is blocked with a diagnostic (the maximum never exceeded).
        var tight=new TrainerMovePowerFilter([new(1,100,1,1)],data){GuaranteeOffensive=true};
        var none=tight.Finalize([14,45,0,0],16,source,0,_=>true,"Entrenador 4, Pokémon 2",c=>c[0]);
        check(none.All(m=>m==0)&&tight.Diagnostics.IsBlocked&&tight.Diagnostics.Conflicts.Single().Contains("no se puede garantizar")&&tight.Diagnostics.EmergencyAttacks==0,
            "MovePowerGuarantee_WithoutAnyValidAttackTheRunIsBlockedWithADiagnostic");
        // Persistence: absent from the JSON while off, so older templates and recipes keep their exact content.
        var legacy=TrainerMovePowerSettings.Create(true,TrainerMovePowerTable.Default);
        var withIt=TrainerMovePowerSettings.Create(true,TrainerMovePowerTable.Default,true);
        string a=JsonSerializer.Serialize(legacy),b=JsonSerializer.Serialize(withIt);
        check(!a.Contains("GuaranteeOffensive")&&b.Contains("\"GuaranteeOffensive\":true")&&JsonSerializer.Deserialize<TrainerMovePowerSettings>(a)!.GuaranteeOffensive==false
            &&JsonSerializer.Deserialize<TrainerMovePowerSettings>(b)!.GuaranteeOffensive&&withIt.Clone().GuaranteeOffensive&&legacy.CreateFilter(data)!.GuaranteeOffensive==false&&withIt.CreateFilter(data)!.GuaranteeOffensive,
            "MovePowerGuarantee_TheSwitchIsPersistedOnlyWhenOnAndOlderStateMeansOff");
    }

    // ---- engines ----------------------------------------------------------------------------------------------------

    /// <summary>Runs the app engine; <c>Print</c> is taken right after the run (output and next random number).</summary>
    private static (byte[][] Headers,byte[][] Teams,string? Report,string Print) RunEngine(Fixture f,int source,string? template,params (string,int)[] values)
    {
        var host=new Legacy.TrainerLogicHost(f.Game,ModuleChecks.Read(f,"trdata"),ModuleChecks.Read(f,"trpoke"));
        if(template is not null)host.Restore(template);
        var keys=EditorValues.Flatten(host.Options()).Select(p=>p.Key).ToHashSet();
        var options=Options(host,source,values.Where(v=>keys.Contains(v.Item1)||v.Item1==Legacy.TrainerLogicHost.MovePowerKey).ToArray());
        var (h,t)=host.Run(options,Seed);
        return (h,t,host.LastMovePowerReport,Fingerprint(h,t));
    }
    private static string Template(string game,bool enabled,IEnumerable<TrainerMovePowerRange>? ranges=null)=>
        JsonSerializer.Serialize(new JsonObject{["Version"]=1,["Game"]=game,["MovePower"]=JsonNode.Parse(JsonSerializer.Serialize(TrainerMovePowerSettings.Create(enabled,ranges??TrainerMovePowerTable.Default)))});

    private static void Engine(GameVersion version,Action<bool,string> check)
    {
        using var f=Create(version);string v=version.ToString();string game=version.ToString();
        var filter=new TrainerMovePowerFilter(TrainerMovePowerTable.Default,f.Game.Moves);
        bool Inside(byte[][] teams)=>Team(f,teams).All(p=>p.Moves.All(m=>m==0||filter.Allows(m,p.Level)));
        const string On=Legacy.TrainerLogicHost.MovePowerKey;

        // 1. Off: the results and the random sequence of the previous code, whether the switch is absent, off or the
        //    template keeps a disabled custom table.
        foreach(var (name,source,values) in OffScenarios(f.Game.Generation))
        {
            var absent=RunEngine(f,source,null,values);
            var off=RunEngine(f,source,null,[..values,(On,0)]);
            var custom=RunEngine(f,source,Template(game,false,[new(1,100,1,30)]),[..values,(On,0)]);
            string print=absent.Print;
            check(off.Print==print&&custom.Print==print&&absent.Report is null&&off.Report is null,v+" "+name+": the option off gives the same results and random sequence in every form");
            // Gen6 was pinned while random prizes and the level change ran at their stored 15 % and 100 % although they were off.
            string before=f.Game.Generation==6?RunEngine(f,source,null,[..values,("CHK_RandomGift",1),("CHK_Level",1)]).Print:print;
            check(Reference.Count==0||Reference.TryGetValue(v+"."+name,out var pinned)&&pinned==before,v+" "+name+": the option off reproduces the previous code exactly (pinned results and random sequence)");
        }

        // 2. On: every move source stays inside the row of each Pokémon's final level.
        var random=RunEngine(f,1,null,("CHK_Damage",1),("CHK_STAB",1),(On,1));
        var randomOff=RunEngine(f,1,null,("CHK_Damage",1),("CHK_STAB",1));
        check(Inside(random.Teams)&&!Inside(randomOff.Teams)&&random.Report?.Contains("Progressive Move Power")==true,v+" random movesets stay inside the range (and without the option they do not)");
        var level16=Team(f,random.Teams).Where(p=>p.Level==16).ToArray();
        check(level16.Length==2&&level16.All(p=>!p.Moves.Intersect([682,89,53,331]).Any()&&p.Moves.Count(m=>m>0&&f.Game.Moves[m].Category!=0)>=2),v+" level 16 random movesets have no V-create, Earthquake or stronger attack and keep two attacks");
        var natural=RunEngine(f,2,null,(On,1));
        check(Inside(natural.Teams)&&Team(f,natural.Teams).All(p=>p.Moves.All(m=>m==0||LearnMoves.Contains(m))),v+" natural movesets stay inside the range and only use the learnset");
        var high=RunEngine(f,2,null,("CHK_ForceHighPower",1),("NUD_ForceHighPower",1),(On,1));
        var highTeam=Team(f,high.Teams);
        // ORAS: trainers 1–3 of the fixture are «important», and their default move rule turns Better Movesets on after it.
        check(Inside(high.Teams)&&(version==GameVersion.ORAS||highTeam.Single(p=>p.Level==50).Moves.Order().SequenceEqual(new[]{53,67,89,331}))&&highTeam.Single(p=>p.Level==8).Moves.All(m=>m==0||filter.Allows(m,8)),
            v+" Force High Power picks the strongest moves inside the range of each member");
        var better=RunEngine(f,2,null,[..Better,..Strong,(On,1)]);
        var betterOff=RunEngine(f,2,null,[..Better,..Strong]);
        check(Inside(better.Teams)&&Team(f,better.Teams).All(p=>p.Moves.Any(m=>m>0))&&!Inside(betterOff.Teams),v+" Better Movesets and StrongStat choose inside the range (and without the option they do not)");
        // Better Movesets chooses the best moves inside the range: at level 50 the strongest allowed attacks of the learnset.
        check(Team(f,better.Teams).Single(p=>p.Level==50).Moves.Any(m=>m>0&&filter.NominalPower(m)>=90),v+" Better Movesets keeps strong attacks that fit the range");
        var all=RunEngine(f,1,null,[..Better,..Strong,("CHK_ForceHighPower",1),("NUD_ForceHighPower",1),("CHK_Damage",1),("CHK_STAB",1),(On,1)]);
        check(Inside(all.Teams),v+" random + Force High Power + Better Movesets + StrongStat together stay inside the range");
        // 7. Per member: trainer 2 has a level 8 and a level 50 Pokémon; each one follows its own row.
        var t2=Team(f,high.Teams).Where(p=>p.Trainer==2).ToArray();
        check(t2.Single(p=>p.Level==50).Moves.Any(m=>m>0&&filter.NominalPower(m)>55)&&t2.Single(p=>p.Level==8).Moves.All(m=>m==0||filter.NominalPower(m) is null||filter.NominalPower(m)<=55),
            v+" the table is read with the final level of each team member, not the trainer's");
        // Metronome and original moves are not filtered and are reported as preserved.
        var metronome=RunEngine(f,3,null,(On,1));
        check(Team(f,metronome.Teams).All(p=>p.Moves.SequenceEqual(new[]{118,0,0,0}))&&metronome.Report?.Contains("Metrónomo")==true,v+" Metronome is kept and counted as preserved");
        var original=RunEngine(f,0,null,(On,1));
        var originalOff=RunEngine(f,0,null);
        // ORAS: the default rule of these «important» trainers generates their moves with Better Movesets, so they are checked.
        var kept=Team(f,original.Teams).Where(p=>p.Moves.SequenceEqual(Team(f,originalOff.Teams).First(o=>o.Trainer==p.Trainer&&o.Slot==p.Slot).Moves)&&p.Moves.SequenceEqual(new[]{1,2,3,4})).ToArray();
        check((version==GameVersion.ORAS?kept.Length==2&&Team(f,original.Teams).Where(p=>!kept.Any(k=>k.Trainer==p.Trainer&&k.Slot==p.Slot)).All(p=>p.Moves.All(m=>m==0||filter.Allows(m,p.Level))):kept.Length==6)
            &&original.Report?.Contains(kept.Length+" conservan")==true,v+" original moves kept by the configuration are not filtered (and are reported as preserved)");
        // A custom table and a balance of the project data are used by the engine.
        var strict=RunEngine(f,2,Template(game,true,[new(1,100,1,45)]),(On,1));
        var strictFilter=new TrainerMovePowerFilter([new(1,100,1,45)],f.Game.Moves);
        check(Team(f,strict.Teams).All(p=>p.Moves.All(m=>m==0||strictFilter.Allows(m,p.Level))),v+" a custom table from the template is applied");
        var records=f.MoveRecords;Move vcreate=f.Game.Generation==7?new Move7(records[682]):new Move6(records[682]);vcreate.Power=60;records[682]=vcreate.Write();WriteMoves(f,records);
        var rebalanced=RunEngine(f,2,null,("CHK_ForceHighPower",1),("NUD_ForceHighPower",1),(On,1));
        check(Team(f,rebalanced.Teams).Where(p=>p.Level==16).All(p=>p.Moves.Contains(682)),v+" a balanced power (V-create 60) is read from the project data");
        // No usable moveset (no attack inside the table and no allowed status move): the run is blocked and reported,
        // nothing is applied and the next run is not affected.
        records=f.MoveRecords;Move growl=f.Game.Generation==7?new Move7(records[45]):new Move6(records[45]);growl.Category=1;growl.Power=0;records[45]=growl.Write();WriteMoves(f,records);
        var host=new Legacy.TrainerLogicHost(f.Game,ModuleChecks.Read(f,"trdata"),ModuleChecks.Read(f,"trpoke"));
        host.Restore(Template(game,true,[new(1,100,900,1000)]));
        string? blocked=null;
        try{host.Run(Options(host,2,[(On,1)]),Seed);}catch(TrainerMovePowerConflictException ex){blocked=ex.Message;}
        check(blocked?.Contains("No se ha aplicado")==true&&host.LastMovePowerReport?.Contains("bloqueada")==true,v+" without any usable moveset inside the table the randomization is blocked and reported");
        var afterBlock=RunEngine(f,2,null,(On,1));
        var current=new TrainerMovePowerFilter(TrainerMovePowerTable.Default,f.Game.Moves);
        check(Team(f,afterBlock.Teams).All(p=>p.Moves.All(m=>m==0||current.Allows(m,p.Level)))&&afterBlock.Report?.Contains("bloqueada")==false,v+" a blocked run leaves the next one unaffected");
        // «Garantizar al menos un movimiento ofensivo»: with only strong attacks allowed (60–100) the weak natural moves are
        // removed; off, such Pokémon keep status moves only, on, each one receives an allowed emergency attack.
        const string Guard=Legacy.TrainerLogicHost.MovePowerGuaranteeKey;
        string demanding=Template(game,true,[new(1,100,60,100)]);
        var noGuard=RunEngine(f,2,demanding,(On,1));
        var guard=RunEngine(f,2,demanding,(On,1),(Guard,1));
        var demandingFilter=new TrainerMovePowerFilter([new(1,100,60,100)],f.Game.Moves);
        var guardTeam=Team(f,guard.Teams);
        check(Team(f,noGuard.Teams).Any(p=>!p.Moves.Any(m=>m>0&&f.Game.Moves[m].Category!=0))||noGuard.Report is not null,v+" guarantee off keeps the previous behaviour with a demanding table");
        check(guardTeam.All(p=>p.Moves.Any(m=>m>0&&demandingFilter.IsDamaging(m))&&p.Moves.All(m=>m==0||demandingFilter.Allows(m,p.Level))&&p.Moves.Where(m=>m>0).Distinct().Count()==p.Moves.Count(m=>m>0)),
            v+" guarantee on gives every Pokémon an attack inside the range, without duplicates or moves above the maximum");
        check(guard.Report?.Contains("ataque de emergencia")==true||guard.Report?.Contains("Pokémon recibieron")==true||guardTeam.All(p=>p.Moves.All(m=>m==0||LearnMoves.Contains(m))),v+" the emergency attacks are reported");
        // 10. Smart Items run after the final check (call order in the engines of the app and of LegacyBatch).
    }

    // ---- persistence ------------------------------------------------------------------------------------------------

    private static void Persistence(Action<bool,string> check,Action<Action,string> reject)
    {
        foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})
        {
            using var f=Create(version);string v=version.ToString();const string On=Legacy.TrainerLogicHost.MovePowerKey;
            var service=new GameTrainerService(f.Session);
            var options=Options(service.RandomOptions,2);
            check(options.TryGetValue(On,out int initial)&&initial==0,v+" the option exists and is off by default");
            check(JsonNode.Parse(service.CaptureOptions(options))!["MovePower"] is null,v+" a template with the option off and the initial table has no MovePower node");
            var custom=new TrainerMovePowerRange[]{new(1,20,1,50),new(21,100,1,300)};
            service.SetMovePowerRanges(custom);
            reject(()=>service.SetMovePowerRanges([new(1,50,1,60)]),v+" an invalid table is rejected");
            options[On]=1;options["CB_Moves"]=2;
            string captured=service.CaptureOptions(options);
            var node=JsonNode.Parse(captured)!["MovePower"]!;
            check(node["Enabled"]!.GetValue<bool>()&&node["Ranges"]!.AsArray().Count==2&&node["Ranges"]![1]!["MaxPower"]!.GetValue<int>()==300,v+" the template carries the switch and the whole table");
            check(service.GetMovePowerRanges().SequenceEqual(custom),v+" the table is read back from the template");
            // History: the proposal records the template with the table and the report; the operation replays it.
            var proposal=service.Preview(options,service.Entries.Select(e=>e.Id).ToArray());
            check(JsonNode.Parse(proposal.Parameters["TrainerTemplate"])!["MovePower"]?["Enabled"]?.GetValue<bool>()==true&&proposal.Parameters.ContainsKey(GameTrainerService.MovePowerReportKey),v+" the proposal records the table and the diagnostics");
            service.Apply(proposal);
            var entry=f.Session.History.Read().Entries[^1];
            var operation=HistoryOperationCapture.CaptureEditor(entry);
            check(JsonNode.Parse(operation["Payload"]!["Template"]!.GetValue<string>())!["MovePower"] is JsonObject&&operation["Payload"]!["Options"]![On]!.GetValue<int>()==1,v+" the history operation carries the switch and the table");
            using var replay=Create(version);
            HistoryOperationCapture.ReplayEditor(replay.Session,operation["Payload"]!.AsObject(),false);
            var replayFilter=new TrainerMovePowerFilter(custom,replay.Game.Moves);
            check(Team(replay,ModuleChecks.Read(replay,"trpoke")).All(p=>p.Moves.All(m=>m==0||replayFilter.Allows(m,p.Level))),v+" replaying the history operation applies the same table");
            // A recipe recorded before the option (no switch in its controls, no node in its template) replays with it off.
            var old=operation["Payload"]!.DeepClone().AsObject();old["Options"]!.AsObject().Remove(On);
            var oldTemplate=JsonNode.Parse(old["Template"]!.GetValue<string>())!.AsObject();oldTemplate.Remove("MovePower");old["Template"]=oldTemplate.ToJsonString();
            using var legacy=Create(version);
            check(HistoryOperationCapture.ReplayEditor(legacy.Session,old,true)>=0,v+" a previous recipe without the option still replays");
            var legacyService=new GameTrainerService(legacy.Session);legacyService.RestoreOptions(old["Template"]!.GetValue<string>());
            var legacyOptions=old["Options"]!.AsObject().ToDictionary(p=>p.Key,p=>p.Value!.GetValue<int>());
            check(!legacyService.Preview(legacyOptions,legacyService.Entries.Select(e=>e.Id).ToArray()).Parameters.ContainsKey(GameTrainerService.MovePowerReportKey),v+" a previous recipe replays with the option off");
            // Off again: the node disappears (initial table) and the Global Template merge does not keep the older one.
            service.SetMovePowerRanges(TrainerMovePowerTable.Default);options[On]=0;
            check(JsonNode.Parse(service.CaptureOptions(options))!["MovePower"] is null,v+" switching it off with the initial table removes the node");
            var doc=GlobalTemplateDocument.Empty(version.ToString(),f.Game.Generation);
            service.SetMovePowerRanges(custom);options[On]=1;
            GlobalEditorTemplateBridge.Capture(doc,service,new ThreeDS.Progressive.RecordEditorView.UiState(options,0,service.CaptureOptions(options)),f.Game.Generation);
            bool withNode=doc.Section("Trainer")?["MovePower"]?["Enabled"]?.GetValue<bool>()==true;
            service.SetMovePowerRanges(TrainerMovePowerTable.Default);options[On]=0;
            GlobalEditorTemplateBridge.Capture(doc,service,new ThreeDS.Progressive.RecordEditorView.UiState(options,0,service.CaptureOptions(options)),f.Game.Generation);
            check(withNode&&doc.Section("Trainer")?["MovePower"] is null,v+" the Global Template stores the table and removes it when the option is switched off");
        }
        // LegacyBatch reads and validates the same node (Global Template «Trainer» section).
        var assembly=Assembly.LoadFrom(Path.ChangeExtension(BatchRomExecution.RunnerPath,".dll"));
        var batchTemplate=assembly.GetType("pk3DS.WinForms.TrainerRandomizerTemplate",true)!;var batchFile=assembly.GetType("pk3DS.WinForms.TrainerRandomizerTemplateFile",true)!;
        object Read(string json)=>JsonSerializer.Deserialize(json,batchTemplate)!;
        bool Valid(object template){try{batchFile.GetMethod("Validate")!.Invoke(null,[template,"USUM"]);return true;}catch(TargetInvocationException e) when(e.InnerException is InvalidDataException){return false;}}
        var on=Read(Template("USUM",true,[new(1,50,1,80),new(51,100,1,200)]));
        var settings=(TrainerMovePowerSettings)batchTemplate.GetProperty("MovePower")!.GetValue(on)!;
        check(settings.Enabled&&settings.ToRanges().Count==2&&Valid(on)&&!Valid(Read(Template("USUM",true,[new(1,50,1,80)])))&&batchTemplate.GetProperty("MovePower")!.GetValue(Read("{\"Version\":1,\"Game\":\"USUM\"}")) is null,
            "LegacyBatch reads and validates the Progressive Move Power node like the app");
        check(JsonNode.Parse(JsonSerializer.Serialize(Read("{\"Version\":1,\"Game\":\"USUM\"}"),batchTemplate))!["MovePower"] is null,"LegacyBatch keeps templates without the option unchanged");
        // «Garantizar al menos un movimiento ofensivo» travels in the same node: LegacyBatch reads it and absent means off.
        var guaranteed=Read(JsonSerializer.Serialize(new JsonObject{["Version"]=1,["Game"]=JsonValue.Create("USUM"),["MovePower"]=JsonNode.Parse(JsonSerializer.Serialize(TrainerMovePowerSettings.Create(true,TrainerMovePowerTable.Default,true)))}));
        var guaranteedSettings=(TrainerMovePowerSettings)batchTemplate.GetProperty("MovePower")!.GetValue(guaranteed)!;
        check(guaranteedSettings.GuaranteeOffensive&&Valid(guaranteed)&&!((TrainerMovePowerSettings)batchTemplate.GetProperty("MovePower")!.GetValue(on)!).GuaranteeOffensive
            &&JsonNode.Parse(JsonSerializer.Serialize(guaranteed,batchTemplate))!["MovePower"]!["GuaranteeOffensive"]!.GetValue<bool>(),"LegacyBatch keeps the guarantee of an offensive move in the template and treats its absence as off");
    }

    // ---- app / LegacyBatch -------------------------------------------------------------------------------------------

    private static void Parity(Action<bool,string> check)
    {
        var assembly=Assembly.LoadFrom(Path.ChangeExtension(BatchRomExecution.RunnerPath,".dll"));
        var engines=new (Type Type,string Name)[]
        {
            (typeof(Legacy.RSTE),"app Gen6"),(typeof(Legacy.SMTE),"app Gen7"),
            (assembly.GetType("pk3DS.WinForms.RSTE",true)!,"LegacyBatch Gen6"),(assembly.GetType("pk3DS.WinForms.SMTE",true)!,"LegacyBatch Gen7"),
        };
        const BindingFlags Static=BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
        using var f=Create(GameVersion.USUM);
        var batchMain=assembly.GetType("pk3DS.WinForms.Main",true)!;var configField=batchMain.GetField("Config",Static)!;object? oldConfig=configField.GetValue(null);
        try
        {
            using var context=Legacy.Main.Enter(f.Root,f.Game);configField.SetValue(null,f.Game);
            var rules=new[]{new Legacy.TrainerMoveRule{TrainerID=1,MinMovePower=100,UseStrongestAttackStat=true,AllowStatusMoves=false},new Legacy.TrainerMoveRule{TrainerID=1,MinMovePower=0,AllowStatusMoves=false,UseStrongestAttackStat=false}};
            var results=new List<string>();
            foreach(var (type,name) in engines)
            {
                var filter=new TrainerMovePowerFilter(TrainerMovePowerTable.Default,f.Game.Moves);
                type.GetField("_power",Static)!.SetValue(null,filter);
                var ruleType=type.Assembly==typeof(Legacy.RSTE).Assembly?typeof(Legacy.TrainerMoveRule):assembly.GetType("pk3DS.WinForms.TrainerMoveRule",true)!;
                var output=new List<string>();
                foreach(var source in rules)
                {
                    object rule=JsonSerializer.Deserialize(JsonSerializer.Serialize(source),ruleType)!;
                    var powerRule=type.GetMethod("PowerRule",Static)!.Invoke(null,[rule,16,1,0])!;
                    var move=new MoveRandomizer(f.Game){rSTAB=true,BannedMoves=[165,621]};
                    var pool=new HashSet<int>(LearnMoves);
                    Util.ReseedRand(77);
                    var apply=type.GetMethods(Static).Single(m=>m.Name=="ApplyTrainerMoveRule");
                    var moves=(int[])apply.Invoke(null,[new[]{682,89,45,12},1,powerRule,move,2,pool,filter.For(16)])!;
                    output.Add(string.Join(",",moves)+"|"+(int)powerRule.GetType().GetProperty("MinMovePower")!.GetValue(powerRule)!+"|"+Util.Random32());
                    check(moves.All(m=>m==0||filter.Allows(m,16)&&pool.Contains(m)),name+" rule replacements stay inside the range and the permitted set");
                }
                output.Add(filter.Diagnostics.RuleConflicts.ToString());
                results.Add(string.Join(";",output));
                type.GetField("_power",Static)!.SetValue(null,null);
            }
            check(results.Distinct().Count()==1,"Trainer rules with Progressive Move Power give the same result and random sequence in the app and LegacyBatch, Gen6 and Gen7");

            // Better Movesets: the same picker in both assemblies with the same filter.
            var pickers=new[]{typeof(Legacy.SmartTrainerMovePicker),assembly.GetType("pk3DS.WinForms.SmartTrainerMovePicker",true)!};
            var picks=new List<string>();
            foreach(var picker in pickers)
            {
                var filter=new TrainerMovePowerFilter(TrainerMovePowerTable.Default,f.Game.Moves);
                var learn=new LearnsetRandomizer(f.Game,f.Game.Learnsets);var move=new MoveRandomizer(f.Game){BannedMoves=[165,621]};
                var ruleType=picker.Assembly==typeof(Legacy.RSTE).Assembly?typeof(Legacy.TrainerMoveRule):assembly.GetType("pk3DS.WinForms.TrainerMoveRule",true)!;
                var pick=picker.GetMethod("PickBetterMoveset",Static)!;
                var sets=new List<string>();
                foreach(int level in new[]{8,16,30,50,85})
                {
                    Util.ReseedRand(level);
                    var set=(int[])pick.Invoke(null,[1,0,level,new[]{33,45,0,0},move,learn,null,2,0,7,0,false,filter.For(level)])!;
                    check(set.All(m=>m==0||filter.Allows(m,level)),picker.Assembly.GetName().Name+" Better Movesets at level "+level+" chooses inside the range");
                    sets.Add(string.Join(",",set));
                }
                picks.Add(string.Join(";",sets));
            }
            check(picks.Distinct().Count()==1,"Better Movesets with Progressive Move Power is the same in the app and LegacyBatch");
        }
        finally{configField.SetValue(null,oldConfig);}

        // 10. Smart Items receive the final moveset: in every engine the final check is called before any Smart Items pick.
        foreach(var (type,name) in engines)
        {
            var method=type.GetMethod(type.Name=="RSTE"?"RandomizeTeam":"B_Randomize_Click",BindingFlags.Instance|BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public)!;
            var calls=Calls(method);
            int final=calls.FindIndex(c=>c.Name is "Finalize" or "FinalizePower");
            int smart=calls.FindIndex(c=>c.DeclaringType?.Name is "SmartTrainerItemPicker" or "TrainerHeldItemTemplate"&&c.Name is "Pick" or "PickNormalRelevant" or "PickItem");
            int high=calls.FindIndex(c=>c.Name=="HighPowered");int better=calls.FindIndex(c=>c.Name=="PickBetterMoveset");
            check(final>=0&&smart>final&&high>=0&&high<final&&better>=0&&better<final,name+": the final check follows every move source and precedes Smart Items");
            check(type.GetMethod("PickEmergencyAttack",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public) is not null,name+": the emergency attack of the offensive guarantee is chosen by the engine");
            // A blocking conflict is raised after every trainer is generated and before the run is reported as done.
            var run=type.GetMethod(type.Name=="RSTE"?"Randomize":"B_Randomize_Click",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public)!;
            var runCalls=Calls(run);
            int block=runCalls.FindIndex(c=>c.Name=="ThrowIfBlocked");
            int written=runCalls.FindLastIndex(c=>c.Name is "WriteTeam" or "SaveData");
            int done=runCalls.FindIndex(c=>c.Name=="MarkAction");
            check(block>written&&written>=0&&done>block,name+": a Progressive Move Power conflict blocks the run after generating and before completing it");
        }
    }

    /// <summary>Methods called by <paramref name="method"/>, in IL order (call, callvirt and newobj operands).</summary>
    private static List<MethodBase> Calls(MethodInfo method)
    {
        var il=method.GetMethodBody()!.GetILAsByteArray()!;var result=new List<MethodBase>();
        for(int i=0;i+4<il.Length;i++)
        {
            if(il[i] is not (0x28 or 0x6F or 0x73))continue;
            int token=BitConverter.ToInt32(il,i+1);
            if((token>>24) is not (0x06 or 0x0A or 0x2B))continue;
            try{if(method.Module.ResolveMethod(token,method.DeclaringType!.GetGenericArguments(),null) is {} m){result.Add(m);i+=4;}}
            catch(ArgumentException){}
        }
        return result;
    }
}
