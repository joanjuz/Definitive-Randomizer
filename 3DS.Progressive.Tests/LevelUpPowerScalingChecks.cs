using System.IO;
using System.Reflection;
using System.Text.Json.Nodes;
using pk3DS.Core;
using pk3DS.Core.CTR;
using pk3DS.Core.Randomizers;
using pk3DS.Core.Structures;
using ThreeDS.Progressive.Services;

/// <summary>
/// «Escalar potencia según el nivel» of Level Up Moves (3DS): synthetic move and learnset tables, in memory.
/// Previous behaviour with the option off, ascending power, same moves and levels, status spread, STAB and exclusions,
/// powers from a balance, persistence in history/recipes/profiles and WPF–Batch equivalence.
/// </summary>
internal static class LevelUpPowerScalingChecks
{
    private const int Seed=4242,Count=25,Stab=40;

    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        using var state=new TestState();
        foreach(var version in new[]{GameVersion.XY,GameVersion.ORAS,GameVersion.SM,GameVersion.USUM})Engine(version,check);
        foreach(var version in new[]{GameVersion.XY,GameVersion.ORAS,GameVersion.USUM})Balance(version,check);
        foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})Persistence(version,check,reject);
        Surfaces(check);
        foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})SmallLearnsets(version,check,reject);
        foreach(var version in new[]{GameVersion.XY,GameVersion.SM,GameVersion.USUM})Caps(version,check,reject);
    }

    // ---- fixtures -------------------------------------------------------------------------------------------------

    /// <summary>Varied powers, categories, types and hits; fixed-damage and variable-power moves get misleading powers.</summary>
    private static void VariedMoves(Fixture f)
    {
        var records=f.MoveRecords;bool g7=f.Game.Generation==7;
        for(int i=1;i<records.Length;i++)
        {
            Move m=g7?new Move7(records[i]):new Move6(records[i]);
            int category=i%3;m.Category=category;m.Type=i%18;m.HitMin=0;m.HitMax=0;
            m.Power=category==0?0:10+i*37%141;
            if(category!=0&&i%25==7){m.HitMin=2;m.HitMax=5;m.Power=15+i%10;}
            if(LevelUpPowerScaling.FixedDamageMoves.Contains(i)){m.Category=1;m.Power=i%2==0?0:200;}
            if(LevelUpPowerScaling.VariablePowerMoves.Contains(i)){m.Category=2;m.Power=i%2==0?1:250;}
            records[i]=m.Write();
        }
        WriteMoves(f,records);
    }
    private static void WriteMoves(Fixture f,byte[][] records,bool refresh=true)
    {
        f.WriteGarc(f.MovePath,f.Game.XY?records:[Mini.PackMini(records,"WD")],f.Game.GetGARCReference("move"));
        if(refresh)f.Game.InitializeMoves();
    }
    private static Fixture Create(GameVersion version){var f=new Fixture(version);ModuleChecks.CreateArchives(f);VariedMoves(f);return f;}
    private static Move[] DiskMoves(Fixture f)=>f.MoveRecords.Select(b=>f.Game.Generation==7?(Move)new Move7(b):new Move6(b)).ToArray();

    private static LevelUpRandomSettings Settings(Fixture f,bool scale,bool expand=true)=>
        new(false,true,Stab,expand,Count,expand,expand,79,true,scale);
    private static LevelUpBatchPreview Prepare(Fixture f,LevelUpRandomSettings settings,int seed=Seed)
    {
        Util.ReseedRand(seed);return new GameLevelUpService(f.Session).PrepareRandomization(settings);
    }
    private static Learnset6[] Sets(byte[] garc)=>new GARC.MemGARC(garc).Files.Select(b=>new Learnset6(b)).ToArray();
    private static int[] Banned(Fixture f,bool allowHms)
    {
        var banned=new HashSet<int>([165,166,226,621]);banned.UnionWith(Legal.Z_Moves);banned.UnionWith(MoveRandomizer.FixedDamageMoves);
        if(!allowHms&&f.Game.Generation==6)banned.UnionWith([15,19,57,70,127,249,291]);
        return banned.ToArray();
    }
    private static bool Ascending(int[] moves,IReadOnlyList<Move> data)
    {
        var powers=moves.Where(m=>LevelUpPowerScaling.IsScalable(m,data)).Select(m=>LevelUpPowerScaling.EffectivePower(m,data)).ToArray();
        return powers.Zip(powers.Skip(1)).All(p=>p.First<=p.Second);
    }

    // ---- power caps by learn level (P2.2-F) --------------------------------------------------------------------------

    private static int Cap(IReadOnlyList<TrainerMovePowerRange> caps,int level)=>caps.First(r=>level>=r.MinLevel&&level<=r.MaxLevel).MaxPower;
    private static int OverCap(Learnset6[] sets,IReadOnlyList<Move> data,IReadOnlyList<TrainerMovePowerRange> caps)=>
        sets.Skip(1).Sum(s=>s.Moves.Where((m,k)=>LevelUpPowerScaling.IsScalable(m,data)&&LevelUpPowerScaling.EffectivePower(m,data)>Cap(caps,s.Levels[k])).Count());

    private static void Caps(GameVersion version,Action<bool,string> check,Action<Action,string> reject)
    {
        using var f=Create(version);string v=version.ToString()+" caps:";var data=DiskMoves(f);
        var caps=TrainerMovePowerTable.Default;
        foreach(bool scale in new[]{true,false})
        {
            var off=Prepare(f,Settings(f,scale));var on=Prepare(f,Settings(f,scale) with {PowerCaps=caps});
            var offSets=Sets(off.Output);var onSets=Sets(on.Output);
            string s=scale?" (power order)":" (random order)";
            check(OverCap(offSets,data,caps)>0,v+s+" (control) without caps some moves are above the Standard cap of their level");
            check(OverCap(onSets,data,caps)==0,v+s+" no offensive move is above the Standard cap of the level it is learned at");
            check(Enumerable.Range(1,onSets.Length-1).All(i=>onSets[i].Levels.SequenceEqual(offSets[i].Levels)&&onSets[i].Moves.Length==offSets[i].Moves.Length&&onSets[i].Moves.Distinct().Count()==onSets[i].Moves.Length),
                v+s+" the learn levels and the number of moves stay; no move repeats");
            check(Enumerable.Range(1,onSets.Length-1).All(i=>onSets[i].Moves.Where((m,k)=>!LevelUpPowerScaling.IsScalable(m,data)).SequenceEqual(offSets[i].Moves.Where((m,k)=>!LevelUpPowerScaling.IsScalable(m,data)))),
                v+s+" status, fixed-damage and variable-power moves are never replaced");
            var banned=new GameLevelUpService(f.Session).Exclusions(Settings(f,scale)).ToHashSet();
            check(onSets.Skip(1).All(x=>!x.Moves.Any(banned.Contains)),v+s+" replacements never use an excluded move");
            if(scale)check(Enumerable.Range(1,onSets.Length-1).All(i=>Ascending(onSets[i].Moves,data)),v+" with the power order the learnsets stay ascending");
            else check(Enumerable.Range(1,onSets.Length-1).All(i=>offSets[i].Moves.Select((m,k)=>LevelUpPowerScaling.IsScalable(m,data)&&LevelUpPowerScaling.EffectivePower(m,data)>Cap(caps,offSets[i].Levels[k])||onSets[i].Moves[k]==m).All(x=>x)),
                v+" only the moves above the cap change: the randomizer's own draws are the same as without caps");
            check(Prepare(f,Settings(f,scale) with {PowerCaps=caps}).Output.AsSpan().SequenceEqual(on.Output),v+s+" same seed, same result");
            // The capture records the caps only when there are some, so a randomization without them records what it recorded before.
            var settingsOff=off.Capture!.Config["Settings"]!.AsObject();var settingsOn=on.Capture!.Config["Settings"]!.AsObject();
            check(!settingsOff.ContainsKey("PowerCaps")&&settingsOn["PowerCaps"] is JsonArray {Count:10} list&&list[0]!["MaxPower"]!.GetValue<int>()==55&&
                LevelUpPowerCaps.FromJson(list).SequenceEqual(caps),v+s+" the operation records Settings.PowerCaps only with caps");
            check(!LevelUpRandomizationRecipe.HistoryParameters(off.Settings!).ContainsKey("PowerCaps")&&
                LevelUpRandomizationRecipe.HistoryParameters(on.Settings!)["PowerCaps"]==LevelUpPowerCaps.ToText(caps)&&LevelUpPowerCaps.FromText(LevelUpPowerCaps.ToText(caps)).SequenceEqual(caps),
                v+s+" the history parameter «PowerCaps» only with caps, and it reads back");
        }
        // A tight single cap: everything offensive within 40.
        TrainerMovePowerRange[] tight=[new(1,100,1,40)];
        var low=Sets(Prepare(f,Settings(f,true) with {PowerCaps=tight}).Output);
        check(low.Skip(1).All(x=>x.Moves.All(m=>!LevelUpPowerScaling.IsScalable(m,data)||LevelUpPowerScaling.EffectivePower(m,data)<=40)),v+" a single 1–100 row caps the whole learnset");
        // Invalid tables are rejected: a gap, an overlap, a reversed row.
        foreach(var (label,bad) in new (string,TrainerMovePowerRange[])[]{("gap",[new(1,10,1,55),new(12,100,1,250)]),("overlap",[new(1,50,1,55),new(40,100,1,250)]),("zero cap",[new(1,100,1,0)])})
        {
            reject(()=>Prepare(f,Settings(f,true) with {PowerCaps=bad}),v+" the service rejects a table with a "+label);
            reject(()=>LevelUpPowerCaps.FromJson(LevelUpPowerCaps.ToJson(bad)),v+" «PowerCaps» with a "+label+" is not valid");
        }
        reject(()=>LevelUpPowerCaps.FromJson(new JsonArray(new JsonObject{["MinLevel"]=1,["MaxLevel"]=100,["MaxPower"]=55,["Extra"]=1})),v+" a row with an unknown field is not valid");
        reject(()=>LevelUpPowerCaps.FromText("1-100:x"),v+" a history parameter that does not parse is not valid");
        // A recipe replays the caps it recorded: same seed, same learnsets as the editor.
        var payload=new JsonObject{["Options"]=new JsonObject(LevelUpRandomizationRecipe.HistoryParameters(Settings(f,true) with {PowerCaps=caps})
            .Where(p=>int.TryParse(p.Value,out _)).Select(p=>KeyValuePair.Create(p.Key,(JsonNode?)JsonValue.Create(int.Parse(p.Value))))),["Scope"]="All",
            ["PowerCaps"]=LevelUpPowerCaps.ToText(caps)};
        check(LevelUpRandomizationRecipe.Caps(payload) is {} replayed&&replayed.SequenceEqual(caps)&&LevelUpRandomizationRecipe.Caps(new JsonObject()) is null,v+" a recipe reads the recorded caps; without them, none");
    }

    // ---- engine ---------------------------------------------------------------------------------------------------

    private static void Engine(GameVersion version,Action<bool,string> check)
    {
        using var f=Create(version);string v=version.ToString();var data=DiskMoves(f);
        byte[] original=File.ReadAllBytes(ModuleChecks.PathFor(f,"levelup"));

        // 1. Off: the default record value is «off» and the result is the previous algorithm (shuffle, no order), same RNG.
        var off=Prepare(f,Settings(f,false));
        var implicitOff=Prepare(f,new LevelUpRandomSettings(false,true,Stab,true,Count,true,true,79,true));
        check(off.Output.AsSpan().SequenceEqual(implicitOff.Output),v+" a setting without the new option is the option off");
        Util.ReseedRand(Seed);
        var reference=Sets(original);
        var legacy=new MoveRandomizer(f.Game){rSTAB=true,rSTABPercent=Stab,BannedMoves=Banned(f,false)};
        for(int i=0;i<reference.Length;i++)
        {
            int[] moves=legacy.GetRandomLearnset(i,Count);Util.Shuffle(moves);
            int[] levels=new int[Count];levels[0]=1;decimal step=79/(decimal)Count;
            for(int k=1;k<Count;k++)levels[k]=(int)(k*step);
            for(int k=0;k<4;k++)levels[k]=1;
            reference[i].Moves=moves;reference[i].Levels=levels;
        }
        var offSets=Sets(off.Output);
        check(Enumerable.Range(1,offSets.Length-1).All(i=>offSets[i].Write().AsSpan().SequenceEqual(reference[i].Write())),
            v+" option off reproduces the previous random order and its RNG sequence exactly");
        check(File.ReadAllBytes(ModuleChecks.PathFor(f,"levelup")).SequenceEqual(original),v+" the previews do not write the ROM");

        // 2–5. On, same seed.
        var on=Prepare(f,Settings(f,true));var onSets=Sets(on.Output);
        var species=Enumerable.Range(1,onSets.Length-1).ToArray();
        check(species.All(i=>Ascending(onSets[i].Moves,data)),v+" offensive moves go from lower to higher effective power in every learnset");
        check(species.Count(i=>!Ascending(offSets[i].Moves,data))>species.Length/2,v+" (control) the random order is not ascending");
        check(species.All(i=>onSets[i].Moves.Order().SequenceEqual(offSets[i].Moves.Order())&&onSets[i].Levels.SequenceEqual(offSets[i].Levels)),
            v+" the option keeps every selected move, the count and the learn levels");
        check(species.All(i=>onSets[i].Levels.Take(4).All(l=>l==1)),v+" «Comenzar con 4 movimientos» keeps four moves at level 1");
        check(species.All(i=>Enumerable.Range(0,Count).All(k=>LevelUpPowerScaling.IsScalable(offSets[i].Moves[k],data)||onSets[i].Moves[k]==offSets[i].Moves[k])),
            v+" status, fixed-damage and variable-power moves keep their random position");
        check(species.All(i=>offSets[i].Moves.Select((m,k)=>LevelUpPowerScaling.IsScalable(m,data)?m:-1).Where(m=>m>=0).ToArray() is var scal&&
            scal.Order().SequenceEqual(onSets[i].Moves.Where(m=>LevelUpPowerScaling.IsScalable(m,data)).Order())),v+" only offensive moves change places among themselves");

        // Status moves are spread over the learnset, not stacked at the beginning.
        var statusPositions=species.SelectMany(i=>onSets[i].Moves.Select((m,k)=>(m,k)).Where(p=>data[p.m].Category==0).Select(p=>p.k/(double)(Count-1))).ToArray();
        double mean=statusPositions.Average();
        check(statusPositions.Length>species.Length*3&&mean is >0.4 and <0.6,v+$" status moves are spread across the levels (mean position {mean:0.00})");
        check(species.Count(i=>onSets[i].Moves.Skip(Count*2/3).Any(m=>data[m].Category==0))>species.Length*3/4,v+" most learnsets still learn status moves at high levels");

        // Variable-power and fixed-damage moves are explicitly outside the order even with a misleading power.
        var anchored=species.SelectMany(i=>onSets[i].Moves.Select((m,k)=>(i,m,k))).Where(p=>LevelUpPowerScaling.FixedDamageMoves.Contains(p.m)||LevelUpPowerScaling.VariablePowerMoves.Contains(p.m)).ToArray();
        check(anchored.Length>0&&anchored.All(p=>offSets[p.i].Moves[p.k]==p.m),v+$" {anchored.Length} fixed-damage/variable-power placements keep their position");
        check(!LevelUpPowerScaling.IsScalable(67,data)&&!LevelUpPowerScaling.IsScalable(69,data)&&data[67].Power==250,v+" Low Kick (power 250 in data) and Seismic Toss are not scaled");
        int multi=Enumerable.Range(1,data.Length-1).First(i=>data[i].HitMax==5);
        check(LevelUpPowerScaling.EffectivePower(multi,data)==data[multi].Power*3.5m,v+" multi-hit moves count their average hits");

        // 5. STAB and exclusions are those of the selection.
        var types=f.Game.Personal.Table;var banned=Banned(f,false).ToHashSet();
        check(species.All(i=>onSets[i].Moves.Count(m=>types[i].Types.Contains(data[m].Type))>=Stab*Count/100&&
            onSets[i].Moves.Count(m=>types[i].Types.Contains(data[m].Type))==offSets[i].Moves.Count(m=>types[i].Types.Contains(data[m].Type))),v+" the requested STAB share is kept");
        check(species.All(i=>!onSets[i].Moves.Any(banned.Contains)),v+" exclusions (HM, fixed damage, Z-Moves, Struggle…) are kept");

        // Determinism and «Expandir» off: the original levels stay.
        check(Prepare(f,Settings(f,true)).Output.AsSpan().SequenceEqual(on.Output),v+" same seed, same result");
        var keep=Sets(Prepare(f,Settings(f,true,expand:false)).Output);var keepOff=Sets(Prepare(f,Settings(f,false,expand:false)).Output);
        check(species.All(i=>keep[i].Levels.SequenceEqual(new[]{1,1,1,1,5,10})&&keep[i].Moves.Order().SequenceEqual(keepOff[i].Moves.Order())&&Ascending(keep[i].Moves,data)),
            v+" without expanding or spreading, the original levels are kept and only the order changes");

        // Metronome is unchanged by the option.
        Util.ReseedRand(Seed);var metronome=new GameLevelUpService(f.Session).PrepareRandomization(Settings(f,true),metronome:true);
        check(metronome.Settings is null&&Sets(metronome.Output).Skip(1).All(s=>s.Moves.SequenceEqual(new[]{118})),v+" Metronome mode is not affected");

        // 8. Batch (original engine): same core, same option. Gen7 bans are identical to the editor's: exact equality.
        if(f.Game.Generation==7)
        {
            Util.ReseedRand(Seed);
            var batch=Sets(original);
            var banned7=new List<int>(new[]{165,621,166,226}.Concat(Legal.Z_Moves));banned7.AddRange(MoveRandomizer.FixedDamageMoves);
            new LearnsetRandomizer(f.Game,batch){Expand=true,ExpandTo=Count,Spread=true,SpreadTo=79,STAB=true,STABPercent=Stab,STABFirst=true,BannedMoves=banned7,Learn4Level1=true,OrderByPower=true}.Execute();
            check(species.All(i=>batch[i].Write().AsSpan().SequenceEqual(onSets[i].Write())),v+" Batch (LevelUpEditor7 configuration) and the WPF editor give identical learnsets");
        }
        else
        {
            // Gen6 Batch keeps its own exclusions (Sketch/Baton Pass); the order step is the same function on both.
            Util.ReseedRand(Seed);var batchOff=Sets(original);
            new LearnsetRandomizer(f.Game,batchOff){Expand=true,ExpandTo=Count,Spread=true,SpreadTo=79,STAB=true,STABPercent=Stab,BannedMoves=[165,621,15,19,57,70,127,249,291,49,82],Learn4Level1=true}.Execute();
            Util.ReseedRand(Seed);var batchOn=Sets(original);
            new LearnsetRandomizer(f.Game,batchOn){Expand=true,ExpandTo=Count,Spread=true,SpreadTo=79,STAB=true,STABPercent=Stab,BannedMoves=[165,621,15,19,57,70,127,249,291,49,82],Learn4Level1=true,OrderByPower=true}.Execute();
            check(species.All(i=>{var copy=batchOff[i].Moves.ToArray();LevelUpPowerScaling.Order(copy,data);return copy.SequenceEqual(batchOn[i].Moves)&&batchOn[i].Levels.SequenceEqual(batchOff[i].Levels);}),
                v+" Batch (LevelUpEditor6 configuration) applies the same order to its own selection");
        }
    }

    // ---- 6. powers of a balance -----------------------------------------------------------------------------------

    private static void Balance(GameVersion version,Action<bool,string> check)
    {
        using var f=Create(version);string v=version.ToString();
        var before=DiskMoves(f);
        const int strong=100,weak=101;
        check(before[strong].Category!=0&&before[weak].Category!=0&&before[strong].Power<before[weak].Power,v+" balance fixture: two offensive moves");
        var template=AuthoredTemplate.Create(f.Session,"Moves");
        template.Rows.Add(new Dictionary<string,string>{["Move"]=strong.ToString(),["Power"]="250",["BattlePatch"]=""});
        template.Rows.Add(new Dictionary<string,string>{["Move"]=weak.ToString(),["Power"]="2",["BattlePatch"]=""});
        string folder=Path.Combine(f.Root,"external-templates");Directory.CreateDirectory(folder);string csv=Path.Combine(folder,"balance.csv");template.Export(csv);
        var moves=new GameMoveService(f.Session);
        moves.ApplyMovePreview(moves.PreviewMoves(ThreeDS.Progressive.Models.BatchAction.MoveBalance,new ThreeDS.Progressive.Models.BatchSettings{Seed=0,TemplatePath=csv},moves.Entries.Select(e=>e.Id).ToArray()));
        var balanced=DiskMoves(f);
        check(balanced[strong].Power==250&&balanced[weak].Power==2,v+" the CSV balance changed the powers");

        // A later change on disk that the cached configuration has not seen yet (stale cache) is also used.
        int late=Enumerable.Range(102,80).First(i=>balanced[i].Category!=0&&balanced[i].HitMax==0&&LevelUpPowerScaling.IsScalable(i,balanced));
        var records=f.MoveRecords;Move edit=f.Game.Generation==7?new Move7(records[late]):new Move6(records[late]);edit.Power=240;records[late]=edit.Write();
        WriteMoves(f,records,refresh:false);
        check(f.Game.Moves[late].Power!=240,v+" (control) the cached move data is stale");
        var effective=DiskMoves(f);

        var sets=Sets(Prepare(f,Settings(f,true)).Output);var species=Enumerable.Range(1,sets.Length-1).ToArray();
        check(species.All(i=>Ascending(sets[i].Moves,effective)),v+" the order follows the effective powers (balance and later edits)");
        check(species.Any(i=>sets[i].Moves.Contains(strong)&&!Ascending(sets[i].Moves,before)),v+" a learnset with the balanced move would be out of order with the original powers");
        var withLate=species.Where(i=>sets[i].Moves.Contains(late)).ToArray();
        check(withLate.Length>0&&withLate.All(i=>sets[i].Moves.Where(m=>LevelUpPowerScaling.IsScalable(m,effective)).SkipWhile(m=>m!=late).Skip(1).All(m=>LevelUpPowerScaling.EffectivePower(m,effective)>=240)),
            v+" a move edited on disk after the cache takes its new power (240)");
    }

    // ---- 7. history, recipes, profiles and replay ------------------------------------------------------------------

    private static void Persistence(GameVersion version,Action<bool,string> check,Action<Action,string> reject)
    {
        string game=version.ToString();
        using var source=Create(version);int gen=source.Game.Generation;
        var service=new GameLevelUpService(source.Session);
        Util.ReseedRand(Seed);service.ApplyRandomization(service.PrepareRandomization(Settings(source,true)));
        var entry=source.Session.History.Read().Entries.Last();
        check(entry.Module=="Level Up Moves"&&entry.Parameters.GetValueOrDefault("ScalePowerByLevel")=="1"&&entry.Parameters.GetValueOrDefault("ActionId")=="level-up-moves.randomize"&&entry.Parameters.GetValueOrDefault("ExpandTo")=="25",
            game+" the history records the option with every Level Up setting");

        var recipe=GlobalTemplateDocument.FromHistory(source.Session.History.Read(),game,gen,null);
        var op=ManualOperations.Read(recipe).SingleOrDefault(o=>o["Kind"]!.GetValue<string>()==HistoryOperationCapture.EditorKind);
        check(op?["Payload"]?["Options"]?["ScalePowerByLevel"]?.GetValue<int>()==1&&op["Payload"]!["Module"]!.GetValue<string>()=="Level Up Moves",game+" a recipe from the history replays it as an ordered editor operation with the option");
        check(!recipe.HistoryCoverageNotes.Any(n=>n.Contains("Level Up",StringComparison.Ordinal)),game+" the Level Up randomization is covered by the recipe");
        recipe.VerifyCoverage(source.Session);
        check(ManualOperations.Read(recipe).Any(o=>o["Payload"]?["ActionId"]?.GetValue<string>()=="level-up-moves.randomize")&&recipe.HistoryCoverageNotes.Count==0,game+" the project confirms the operation");
        string path=Path.Combine(source.Root,"portable","receta.json");Directory.CreateDirectory(Path.GetDirectoryName(path)!);recipe.Save(path);
        var loaded=GlobalTemplateDocument.Load(path,game,gen);
        check(ManualOperations.Read(loaded).Any(o=>o["Payload"]?["Options"]?["ScalePowerByLevel"]?.GetValue<int>()==1),game+" the saved Global Template keeps the option");

        // Profile.
        var profile=ShareableProfile.Parse(ShareableProfile.Create(source.Session,recipe,"Potencia por nivel","Autor","Level Up").ToJson());
        using(var other=Create(version))
        {
            var report=profile.Evaluate(other.Session);
            var selected=profile.Select(report,report.Sections.Where(r=>r.Selectable).Select(r=>r.Section.Id).ToArray());
            check(ManualOperations.Read(selected).Any(o=>o["Payload"]?["Options"]?["ScalePowerByLevel"]?.GetValue<int>()==1),game+" the shareable profile carries the option");
        }

        // Replay (Global Template application / Batch): seed per run, deterministic; ascending; old records stay random.
        var old=JsonNode.Parse(loaded.ToJson())!.AsObject();
        foreach(var o in old["ProgressiveApp"]!["ManualEdits"]!["Operations"]!.AsArray())o!["Payload"]!["Options"]!.AsObject().Remove("ScalePowerByLevel");
        var oldRecipe=GlobalTemplateDocument.Parse(old.ToJsonString(),game,gen);
        check(LevelUpRandomizationRecipe.Read(ManualOperations.Read(oldRecipe).Single(o=>o["Kind"]!.GetValue<string>()==HistoryOperationCapture.EditorKind)["Payload"]!["Options"]!.AsObject()).ScalePowerByLevel==false,
            game+" a record without the option reads as off");
        byte[] Replay(GlobalTemplateDocument doc,int seed)
        {
            using var target=Create(version);
            ManualEditTemplate.ValidateSession(target.Session,doc);
            string? previous=Environment.GetEnvironmentVariable("DEFINITIVE_TEMPLATE_SEED");Environment.SetEnvironmentVariable("DEFINITIVE_TEMPLATE_SEED",seed.ToString());
            try{ManualEditTemplate.Apply(target.Session,doc);}finally{Environment.SetEnvironmentVariable("DEFINITIVE_TEMPLATE_SEED",previous);}
            var last=target.Session.History.Read().Entries.Last(e=>e.Module=="Level Up Moves");
            check(last.Parameters.GetValueOrDefault("ScalePowerByLevel")==(ReferenceEquals(doc,oldRecipe)?"0":"1"),game+" the replay records the option it ran with");
            return File.ReadAllBytes(ModuleChecks.PathFor(target,"levelup"));
        }
        byte[] a=Replay(loaded,101),b=Replay(loaded,101),c=Replay(loaded,202),d=Replay(oldRecipe,101);
        var data=DiskMoves(source);var sa=Sets(a);var sd=Sets(d);var all=Enumerable.Range(1,sa.Length-1).ToArray();
        check(a.SequenceEqual(b)&&!a.SequenceEqual(c),game+" Batch replay: same seed, same learnsets; another seed, others");
        check(all.All(i=>Ascending(sa[i].Moves,data)),game+" the replayed learnsets are scaled");

        // Effective exclusions travel with the operation (Gen6: Sketch, Baton Pass and HMs) and the replay uses them.
        var excluded=LevelUpRandomizationRecipe.Exclusions(ManualOperations.Read(loaded).Single(o=>o["Kind"]!.GetValue<string>()==HistoryOperationCapture.EditorKind)["Payload"]!.AsObject());
        check(excluded is not null&&excluded.ToHashSet().SetEquals(new GameLevelUpService(source.Session).Exclusions(Settings(source,true)))&&excluded.Contains(166)&&excluded.Contains(226)&&(gen==7||excluded.Contains(57)),
            game+" the operation records the effective exclusions (Sketch, Baton Pass"+(gen==6?", HMs":", Z-Moves")+")");
        check(all.All(i=>!sa[i].Moves.Any(excluded!.Contains)),game+" the replayed learnsets (Batch seed) never contain an excluded move");
        GlobalTemplateDocument Variant(Action<JsonObject> change)
        {
            var json=JsonNode.Parse(loaded.ToJson())!.AsObject();
            foreach(var o in json["ProgressiveApp"]!["ManualEdits"]!["Operations"]!.AsArray())change(o!["Payload"]!.AsObject());
            return GlobalTemplateDocument.Parse(json.ToJsonString(),game,gen);
        }
        check(Replay(Variant(p=>p.Remove("Exclusions")),101).SequenceEqual(a),game+" an operation without recorded exclusions keeps the editor's list and its random sequence");
        int frequent=all.SelectMany(i=>sa[i].Moves).GroupBy(m=>m).OrderByDescending(g=>g.Count()).First().Key;
        var tightened=Sets(Replay(Variant(p=>p["Exclusions"]!.AsArray().Add(frequent)),101));
        check(all.All(i=>!tightened[i].Moves.Contains(frequent)),game+" the replay applies the recorded list, not one recomputed by the current editor");
        check(all.All(i=>{var copy=sd[i].Moves.ToArray();LevelUpPowerScaling.Order(copy,data);return copy.SequenceEqual(sa[i].Moves)&&sd[i].Levels.SequenceEqual(sa[i].Levels);})&&all.Count(i=>!Ascending(sd[i].Moves,data))>all.Length/2,
            game+" an earlier recipe without the option replays the random order with the same selection");

        // Merging into a loaded template keeps the previous semantics: reported, never run with the legacy form's settings.
        var classic=GlobalTemplateDocument.Empty(game,gen);classic.MergeHistoryActions(source.Session.History.Read(),ordered:false);
        check(!classic.Actions.Contains("level-up-moves.randomize")&&classic.HistoryCoverageNotes.Any(n=>n.StartsWith("Level Up Moves",StringComparison.Ordinal)),game+" a classic merge reports the editor randomization instead of inventing RandSettings");
        var bad=JsonNode.Parse(loaded.ToJson())!.AsObject();
        foreach(var o in bad["ProgressiveApp"]!["ManualEdits"]!["Operations"]!.AsArray())o!["Payload"]!["Options"]!["ScalePowerByLevel"]=2;
        reject(()=>{using var target=Create(version);ManualEditTemplate.Apply(target.Session,GlobalTemplateDocument.Parse(bad.ToJsonString(),game,gen));},game+" an out-of-range option is rejected");
    }

    // ---- 9. learnsets of any size always honour the exclusions ----------------------------------------------------------

    private static void SmallLearnsets(GameVersion version,Action<bool,string> check,Action<Action,string> reject)
    {
        using var f=Create(version);string v=version.ToString();f.Game.InitializeMoves();f.Game.InitializePersonal();
        var service=new GameLevelUpService(f.Session);var banned=service.Exclusions(Settings(f,true)).ToArray();
        Learnset6 Set(int count)=>new(new byte[4]){Count=count,Moves=Enumerable.Range(1,count).ToArray(),Levels=Enumerable.Repeat(1,count).ToArray()};
        var moves=f.Game.Moves;
        // 0, 1, 2 and several moves, many seeds: no banned or repeated move and the attacks the size allows.
        int invalid=0,sets=0;
        foreach(int count in new[]{0,1,2,3,6,25})
            for(int seed=1;seed<=200;seed++)
            {
                Util.ReseedRand(seed);
                var learn=new[]{Set(count)};
                new LearnsetRandomizer(f.Game,learn){Expand=false,Spread=false,STAB=true,BannedMoves=banned,STABPercent=52.3m}.Execute();
                var m=learn[0].Moves;sets++;
                if(m.Length!=count||m.Any(banned.Contains)||m.Distinct().Count()!=count||m.Count(x=>moves[x].Category!=0)<Math.Min(2,count))invalid++;
            }
        check(invalid==0,v+" learnsets of 0, 1, 2 and several moves never contain an excluded or repeated move and keep the attacks the size allows ("+invalid+" of "+sets+" invalid)");
        // Previous behaviour kept for sizes that already worked: the draws equal the plain moveset draws.
        var plain=new MoveRandomizer(f.Game){BannedMoves=banned,rSTAB=true,rSTABPercent=100};
        Util.ReseedRand(77);var viaLearnset=plain.GetRandomLearnset(new[]{0,0},4);
        var reference=new MoveRandomizer(f.Game){BannedMoves=banned,rSTAB=true,rSTABCount=4};
        Util.ReseedRand(77);var direct=reference.GetRandomMoveset(new[]{0,0},4);
        check(viaLearnset.SequenceEqual(direct),v+" learnsets of 2 or more moves keep the previous random draws");
        // Attempts exhausted: a valid set is built from the allowed moves; without any valid set the conflict is reported.
        var onlyFew=Enumerable.Range(1,moves.Length-1).Where(m=>m>3).Concat(banned).Distinct().ToArray();
        var scarce=new MoveRandomizer(f.Game){BannedMoves=onlyFew,rSTAB=false};
        Util.ReseedRand(5);var rescued=scarce.GetRandomLearnset(new[]{0,0},3);
        check(rescued.Length==3&&rescued.Distinct().Count()==3&&rescued.All(m=>m<=3&&!onlyFew.Contains(m)),v+" when the random attempts run out the set is built only from allowed moves");
        var noAttacks=Enumerable.Range(1,moves.Length-1).Where(m=>moves[m].Category!=0).Concat(banned).Distinct().ToArray();
        reject(()=>new MoveRandomizer(f.Game){BannedMoves=noAttacks,rSTAB=false}.GetRandomLearnset(new[]{0,0},1),v+" a learnset with no valid combination reports the conflict");
        // The alternative route honours the configured STAB share when a viable combination exists, and relaxes it (never
        // the exclusions or the attack minimum) when it does not.
        int[] types=[0,0];
        int[] StabAttacks()=>Enumerable.Range(1,moves.Length-1).Where(m=>moves[m].Type==0&&moves[m].Category!=0&&!banned.Contains(m)).ToArray();
        int[] Others()=>Enumerable.Range(1,moves.Length-1).Where(m=>moves[m].Type!=0&&!banned.Contains(m)).Take(8).ToArray();
        foreach(int stabAvailable in new[]{3,1,0})
        {
            var keep=StabAttacks().Take(stabAvailable).Concat(Others()).ToHashSet();
            var allBanned=Enumerable.Range(1,moves.Length-1).Where(m=>!keep.Contains(m)).ToArray();
            int worst=0,stabMin=int.MaxValue;
            for(int seed=1;seed<=100;seed++)
            {
                var m4=new MoveRandomizer(f.Game){BannedMoves=allBanned,rSTAB=true,rSTABPercent=50};
                Util.ReseedRand(seed);var set4=m4.GetRandomLearnset(types,4);
                if(set4.Length!=4||set4.Any(allBanned.Contains)||set4.Distinct().Count()!=4||set4.Count(x=>moves[x].Category!=0)<2)worst++;
                stabMin=Math.Min(stabMin,set4.Count(x=>moves[x].Type==0));
            }
            check(worst==0&&stabMin>=Math.Min(2,stabAvailable),v+" the alternative route keeps the STAB share when "+stabAvailable+" STAB moves are allowed (fewest STAB "+stabMin+", invalid "+worst+")");
        }
        // Trainer movesets keep their own requirement (rDMGCount is restored).
        var restore=new MoveRandomizer(f.Game){BannedMoves=banned,rSTAB=false};restore.GetRandomLearnset(new[]{0,0},1);
        check(restore.rDMGCount==2,v+" the attack minimum of trainer movesets is not changed by a learnset");
    }

    // ---- 8. editors and legacy forms -------------------------------------------------------------------------------

    private static void Surfaces(Action<bool,string> check)
    {
        foreach(var version in new[]{GameVersion.ORAS,GameVersion.SM})
        {
            using var f=new Fixture(version);ModuleChecks.CreateArchives(f);
            string form=f.Game.Generation==6?"LevelUpEditor6":"LevelUpEditor7";
            string Rows(bool on)
            {
                var plan=new GuidedRandomizationPlan(f.Session);plan.Get("LevelUp").Selected=true;plan.Initialize("LevelUp");
                if(on)plan.Get("LevelUp").Values["CHK_ScalePower"]=1;
                return plan.BuildDocument().Section("RandSettings")!.ToJsonString();
            }
            check(Rows(false).Contains("CHK_ScalePower\\tFalse")&&Rows(true).Contains("CHK_ScalePower\\tTrue")&&Rows(true).Contains(form),version+" guided Global Template writes the option to "+form+" (off by default)");
        }
        // The default exclusions only name moves that exist in the game (X/Y and ORAS have 617 moves, not the Z-Moves of Gen 7).
        foreach(var version in new[]{GameVersion.XY,GameVersion.ORAS,GameVersion.SM,GameVersion.USUM})
        {
            using var f=new Fixture(version);ModuleChecks.CreateArchives(f);var service=new GameLevelUpService(f.Session);
            var banned=service.Exclusions(Settings(f,true));
            check(banned.Count>0&&banned.All(id=>id>=1&&id<service.Moves.Count),version+" default exclusions only name moves that exist in the game");
            check(f.Game.Generation!=6||banned.Contains(166)&&banned.Contains(226)&&banned.Contains(57),version+" default exclusions keep Struggle, Relay-like moves and the HMs in Gen 6");
        }
        // The packaged original engine (Batch) has the option on both forms, inside the group its RandSettings restore.
        var assembly=Assembly.LoadFrom(Path.ChangeExtension(BatchRomExecution.RunnerPath,".dll"));
        foreach(string form in new[]{"LevelUpEditor6","LevelUpEditor7"})
        {
            var type=assembly.GetType("pk3DS.WinForms."+form,true)!;
            check(type.GetField("CHK_ScalePower",BindingFlags.Instance|BindingFlags.NonPublic)?.FieldType.Name=="CheckBox",form+" (Batch engine) has CHK_ScalePower");
        }
    }
}
