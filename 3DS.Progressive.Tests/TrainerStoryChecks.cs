using System.IO;
using pk3DS.Core;
using pk3DS.Core.NX;
using pk3DS.Core.Randomizers;
using pk3DS.Core.Structures;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services.Switch;

/// <summary>Story chronology (TrainerStoryProfile): the shipped WikiDex profiles and the USUM-style scaling rules.</summary>
internal static class TrainerStoryChecks
{
    internal static void Run(Action<bool,string> check)
    {
        foreach(string key in new[]{"DP","Pt","HGSS","BW","B2W2","XY","ORAS","SM","SWSH"})
        {
            var profile=TrainerStoryProfile.Load(key);
            check(profile is not null&&profile.Stages.Count>=5&&profile.Stages.Zip(profile.Stages.Skip(1)).All(p=>p.First.BaseCap<=p.Second.BaseCap)
                &&profile.Stages.SelectMany(s=>s.Milestones).All(profile.Points.ContainsKey)&&profile.Points.Values.Any(p=>p.Stage==profile.Stages.Count)
                &&profile.Points.Values.Count(p=>p.FromWalkthrough)>profile.Points.Count/4,$"Story_ProfileLoadsWithOrderedBossesAndPostgame ({key})");
        }
        check(TrainerStoryProfile.Load("USUM") is null,"Story_UsumKeepsItsAuditedTable");

        // Synthetic game: windows end at 20, 30 and 50 (Champion); trainer 9 is postgame.
        var stages=new[]{new TrainerStoryStage("Líder · A",[100],20),new TrainerStoryStage("Líder · B",[200],30),new TrainerStoryStage("Final · C",[300],50)};
        var points=new Dictionary<int,TrainerStoryPoint>{[1]=new(0,1,true),[2]=new(0,2,true),[3]=new(0,3,true),[100]=new(0,4,true),
            [4]=new(1,10,true),[5]=new(1,11,false),[6]=new(1,12,true),[200]=new(1,13,true),[300]=new(2,20,true),[9]=new(3,30,true)};
        var profile2=new TrainerStoryProfile("Test",stages,points);
        var aces=new Dictionary<int,int>{[1]=5,[2]=8,[3]=12,[100]=20,[4]=18,[5]=22,[6]=25,[200]=30,[300]=50,[9]=60};
        int? Ace(int id)=>aces.TryGetValue(id,out int a)?a:null;
        int? None(IReadOnlyList<int> _)=>null;
        // P2.2-F: the cap of the window after a trainer's own (story guard of Gen7).
        check(profile2.FollowingCap(1,None)==30&&profile2.FollowingCap(4,None)==50&&profile2.FollowingCap(300,None) is null&&profile2.FollowingCap(9,None) is null&&
            profile2.FollowingCap(77,None) is null&&profile2.FollowingCap(1,m=>m.Contains(200)?28:null)==28,"Story_FollowingCapIsTheNextWindowsCap");
        {
            // The template field is optional: absent (null or off) it is not written, so earlier templates keep their bytes.
            var caps=new ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerLevelCapsTemplate();
            string off=System.Text.Json.JsonSerializer.Serialize(caps);caps.StoryGuard=true;string on=System.Text.Json.JsonSerializer.Serialize(caps);
            check(!off.Contains("StoryGuard",StringComparison.Ordinal)&&on.Contains("\"StoryGuard\":true",StringComparison.Ordinal)&&
                System.Text.Json.JsonSerializer.Deserialize<ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerLevelCapsTemplate>(on)!.StoryGuard==true&&
                System.Text.Json.JsonSerializer.Deserialize<ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerLevelCapsTemplate>(off)!.StoryGuard is null,
                "Story_GuardIsOptionalInTheTrainerTemplate");
        }
        var window0=new[]{1,2,3}.Select(id=>profile2.Target(id,None,Ace,2)!.Value).ToArray();
        var window1=new[]{4,5,6}.Select(id=>profile2.Target(id,None,Ace,2)!.Value).ToArray();
        check(window0[0]==5&&window0.SequenceEqual(window0.Order())&&window0.All(l=>l<=18),"Story_FirstWindowStartsAtItsLowestAceAndStaysBelowTheNextBoss");
        // The boss holds the last position of its window (as in USUM), so the last regular trainer stays below cap − gap.
        check(window1[0]==20&&window1.All(l=>l is >=20 and <=28)&&window1.SequenceEqual(window1.Order())&&window1[^1]>window1[0],"Story_WindowGoesFromThePreviousCapToJustBelowTheNext");
        check(profile2.Target(100,None,Ace,2) is null&&profile2.Target(300,None,Ace,2) is null&&profile2.Target(9,None,Ace,2) is null&&profile2.Target(77,None,Ace,2) is null,
            "Story_BossesWithoutRulePostgameAndUnknownKeepTheirLevel");
        // A Level Cap rule on the boss moves its window: the cap and the scaled trainers follow it.
        int? Rule(IReadOnlyList<int> m)=>m.Contains(200)?40:null;
        check(profile2.Target(200,Rule,Ace,2)==40&&profile2.Target(6,Rule,Ace,2)>window1[^1]&&profile2.Target(6,Rule,Ace,2)<=38&&profile2.Target(4,Rule,Ace,2)==20,"Story_LevelCapRuleOfTheBossDrivesItsWindow");
        // A lower later cap never pushes a trainer over its next boss.
        int? Lower(IReadOnlyList<int> m)=>m.Contains(200)?15:null;
        check(new[]{4,5,6}.All(id=>profile2.Target(id,Lower,Ace,2)<15),"Story_LowerLaterCapKeepsTrainersBelowIt");
        check(profile2.Matches(Ace)&&!profile2.Matches(id=>id==200?31:Ace(id)),"Story_RomhackWithOtherBossLevelsFallsBackToCapsByLevel");
        // Structural recognition: the same roster with re-levelled bosses keeps the chronology; a different roster does not.
        check(profile2.MatchesLayout(10,10,id=>aces.ContainsKey(id))&&!profile2.MatchesLayout(11,10,id=>aces.ContainsKey(id))&&!profile2.MatchesLayout(10,10,id=>id!=5&&aces.ContainsKey(id)),
            "Story_LayoutRecognitionIgnoresLevelsButNotTheRoster");
        check(profile2.Target(5,None,Ace,2,out int start)!=null&&start==20&&profile2.Target(9,None,Ace,2,out int none) is null&&none==0,"Story_WindowStartIsThePreviousCap");
        check(profile2.Target(1,None,Ace,2,out _,5)>=5,"Story_MinimumLevelAppliesToTheFirstWindow");
        // Audited X/Y placements (tools/story-chronology/xy_audit.py) and their floors.
        var xy=TrainerStoryProfile.Load("XY")!;
        check(xy.Points[151].Stage==3&&xy.Points[248].Stage==5&&xy.Points[403].Stage==6&&xy.Points[344].Stage==7&&xy.Points[536].Stage==8
            &&new[]{341,342,343,593,594,595}.All(id=>xy.Points[id].Stage==8&&xy.Floors.Contains(id)),"Story_XYAuditedPlacementsAfterTheirBoss");
        check(xy.Floors.Count==59&&xy.Floors.All(id=>xy.Points[id].Stage is 7 or 8)&&TrainerStoryProfile.LayoutCount("XY")==785&&TrainerStoryProfile.LayoutCount("ORAS") is null,
            "Story_XYFloorsOnlyAfterABossAndLayoutOnlyForXY");
        check(new[]{"ORAS","SM","DP","Pt","HGSS","BW","B2W2","SWSH"}.All(k=>TrainerStoryProfile.Load(k)!.Floors.Count==0),"Story_OtherGamesUnchangedByTheXYAudit");
        check(new[]{"XY","ORAS","SM","DP","Pt","HGSS","BW","B2W2","SWSH"}.All(k=>TrainerStoryProfile.Load(k)!.Version==1),"Story_ShippedProfilesKeepVersion1");
        TrainerStoryV2Checks.Run(check);
        TrainerStoryAccessChecks.Run(check);
    }

    /// <summary>
    /// --story-probe: the scaling on real games, in memory (3DS extractions through GameConfig, a Sword extraction through its
    /// project; nothing is written). Every placed trainer ends below the final level of the boss that closes its window, in
    /// walkthrough order, and postgame trainers keep their level.
    /// </summary>
    internal static void Probe(IReadOnlyList<string> sources,Action<bool,string> check)
    {
        foreach(var (source,version) in sources.SelectMany(s=>new[]{(s,1),(s,2)}))
        {
            var (key,original,scaled)=Directory.Exists(Path.Combine(source,"romfs","bin","trainer"))?Sword(source,version):ThreeDs(source,version);
            if(key=="USUM"){Usum(original,scaled,version,check);continue;}
            // X/Y: its second version has a team model of its own (--xy-scaling-report).
            if(key=="XY"&&version==2)continue;
            var story=TrainerStoryProfile.Load(key,version)!;
            int? Ace(int id)=>original.TryGetValue(id,out int a)?a:null;
            var regular=story.Points.Where(p=>p.Value.Stage<story.Stages.Count&&!story.IsMilestone(p.Key)&&scaled.ContainsKey(p.Key)).ToArray();
            int BossLevel(int stage)=>story.Stages[stage].Milestones.Where(scaled.ContainsKey).Select(id=>scaled[id]).Min();
            bool below=regular.All(p=>scaled[p.Key]<BossLevel(p.Value.Stage));
            bool ordered=regular.GroupBy(p=>p.Value.Stage).All(g=>{var o=g.OrderBy(p=>p.Value.Order).Select(p=>scaled[p.Key]).ToArray();return o.Zip(o.Skip(1)).All(z=>z.First<=z.Second);});
            bool postgame=story.Points.Where(p=>p.Value.Stage==story.Stages.Count&&original.ContainsKey(p.Key)).All(p=>scaled[p.Key]==original[p.Key]);
            int changed=regular.Count(p=>scaled[p.Key]!=original[p.Key]);
            if(!(story.Matches(Ace)&&below&&ordered&&postgame))
            {
                Console.WriteLine($"  matches={story.Matches(Ace)} below={below} ordered={ordered} postgame={postgame}");
                foreach(var p in regular.Where(p=>scaled[p.Key]>=BossLevel(p.Value.Stage)).Take(6))Console.WriteLine($"  above #{p.Key} ventana {p.Value.Stage} {original[p.Key]}->{scaled[p.Key]} jefe {BossLevel(p.Value.Stage)}");
                foreach(var p in story.Points.Where(p=>p.Value.Stage==story.Stages.Count&&original.ContainsKey(p.Key)&&scaled[p.Key]!=original[p.Key]).Take(6))Console.WriteLine($"  postgame #{p.Key} {original[p.Key]}->{scaled[p.Key]}");
            }
            check(story.Matches(Ace)&&below&&ordered&&postgame&&changed>regular.Length/3,$"Story_Real_ScalingFollowsTheWalkthrough ({key} v{version}: {regular.Length} entrenadores, {changed} cambian)");
        }
    }

    private static Dictionary<int,int>? _usum;
    /// <summary>USUM: the second version of its table only moves the trainers it changes, and those end in the levels of their new part.</summary>
    private static void Usum(Dictionary<int,int> original,Dictionary<int,int> scaled,int version,Action<bool,string> check)
    {
        if(version==1){_usum=scaled;return;}
        var a=ThreeDS.Progressive.Services.ProgressiveLegacy.SMTE.USUMTrainerStoryPoints;var b=ThreeDS.Progressive.Services.ProgressiveLegacy.SMTE.USUMAccessStoryPoints;
        var parts=b.Where(p=>!a.TryGetValue(p.Key,out var before)||before.Stage!=p.Value.Stage).Select(p=>p.Value.Stage).Concat(a.Where(p=>b[p.Key].Stage!=p.Value.Stage).Select(p=>p.Value.Stage)).ToHashSet();
        var outside=scaled.Where(p=>_usum![p.Key]!=p.Value&&!(b.TryGetValue(p.Key,out var at)&&parts.Contains(at.Stage))).Select(p=>p.Key).ToArray();
        var ordered=b.Where(p=>!original.Keys.All(k=>k!=p.Key)&&scaled.ContainsKey(p.Key)).GroupBy(p=>p.Value.Stage).All(g=>{var boss=new[]{23,90,154,497,508}.ToHashSet();var o=g.Where(p=>!boss.Contains(p.Key)).OrderBy(p=>p.Value.Order).Select(p=>scaled[p.Key]).ToArray();return o.Zip(o.Skip(1)).All(z=>z.First<=z.Second+1);});
        check(outside.Length==0&&ordered&&scaled[96]>=_usum![96]&&scaled.Count(p=>_usum![p.Key]!=p.Value)>5,$"Story_Real_UsumTableByAccess (fuera de sitio {string.Join(",",outside.Take(8))}; orden {ordered}; cambian {scaled.Count(p=>_usum![p.Key]!=p.Value)}; 96 {_usum![96]}->{scaled[96]}; 185 {_usum[185]}->{scaled[185]}; 508 {_usum[508]}->{scaled[508]})");
    }

    private static (string Key,Dictionary<int,int> Original,Dictionary<int,int> Scaled) ThreeDs(string root,int version)
    {
        string romfs=Directory.GetDirectories(root).First(d=>Path.GetFileName(d).Contains("rom",StringComparison.OrdinalIgnoreCase)&&Directory.Exists(Path.Combine(d,"a")));
        string exefs=Directory.GetDirectories(root).First(d=>Path.GetFileName(d).Contains("exe",StringComparison.OrdinalIgnoreCase));
        var config=new GameConfig(Directory.EnumerateFiles(Path.Combine(romfs,"a"),"*",SearchOption.AllDirectories).Count(f=>Path.GetFileName(f).Length==1));
        config.Initialize(romfs,exefs,2);
        string key=config.Version switch{GameVersion.XY=>"XY",GameVersion.ORAS=>"ORAS",GameVersion.SM=>"SM",_=>"USUM"};
        byte[][] headers=config.GetGARCData("trdata").Files,teams=config.GetGARCData("trpoke").Files;
        Dictionary<int,int> Aces(byte[][] h,byte[][] t)=>Enumerable.Range(1,h.Length-1).Where(i=>t[i].Length>0).ToDictionary(i=>i,i=>config.Generation==7
            ?new TrainerData7(h[i],t[i]).Pokemon.Select(p=>p.Level).DefaultIfEmpty(0).Max():new TrainerData6(h[i],t[i],config.ORAS).Team.Select(p=>(int)p.Level).DefaultIfEmpty(0).Max());
        var original=Aces(headers,teams);
        var host=new ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerLogicHost(config,headers,teams);
        var values=EditorValues.Flatten(host.Options()).ToDictionary(p=>p.Key,p=>p.Value);
        // Only the levels move: no species, no level boost; Level Caps on with the scaling and the chronology.
        foreach(var (k,v) in new[]{("CHK_RandomPKM",0),("CHK_Level",0),("CHK_LevelCaps",1),("GlobalCaps.ApplyPrevious",1),("GlobalCaps.Story",1),("GlobalCaps.StoryVersion",version),("GlobalCaps.PreviousGap",2)})
            if(values.ContainsKey(k))values[k]=v;
        var (h2,t2)=host.Run(values,12345);
        return (key,original,Aces(h2,t2));
    }

    private static (string Key,Dictionary<int,int> Original,Dictionary<int,int> Scaled) Sword(string root,int version)
    {
        var project=SwordShieldProject.Open(root);
        if(project.Identity.TitleId!="0100ABF008968000")throw new NotSupportedException("La cronología de Galar solo se aplica a Espada.");
        Dictionary<int,int> Aces()=>project.ReadData(SwordShieldDataSection.TrainerTeams).Where(c=>c.Field=="Nivel").GroupBy(c=>c.Entry).ToDictionary(g=>g.Key,g=>g.Max(c=>c.Value));
        var original=Aces();
        var editor=new SwordShieldRecordEditor(project,SwordShieldDataSection.TrainerTeams);
        var values=EditorValues.Flatten(editor.RandomOptions).ToDictionary(p=>p.Key,p=>p.Value);
        values["Species"]=0;SwitchParityChecks.NoTrainerExtras(values);values["StoryScaling"]=1;values["StoryVersion"]=version;values["StoryGap"]=2;
        editor.Apply(editor.Preview(values,editor.Entries.Select(e=>e.Id).ToArray()));
        return ("SWSH",original,Aces());
    }
}
