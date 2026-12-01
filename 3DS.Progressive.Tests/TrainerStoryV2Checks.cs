using System.IO;
using pk3DS.Core.Randomizers;
using Template = ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerRandomizerTemplate;

/// <summary>Trainer Scaling V2 (synthetic, CI): the Kalos chronology placed by evidence (XY.v2) and its window and team rules.</summary>
internal static class TrainerStoryV2Checks
{
    internal static void Run(Action<bool,string> check)
    {
        var v1=TrainerStoryProfile.Load("XY")!;
        var v2=TrainerStoryProfile.Load("XY.v2")!;
        check(v2.Version==2&&v2.FirstWindowStart==3&&v2.Stages.Select(s=>(s.BaseCap,string.Join(",",s.Milestones))).SequenceEqual(v1.Stages.Select(s=>(s.BaseCap,string.Join(",",s.Milestones))))
            &&v2.Stages.SelectMany(s=>s.Milestones).All(v2.Points.ContainsKey)&&v2.Points.Keys.All(id=>v2.OriginalTeam(id) is {Length:>0}),
            "StoryV2_ProfileLoadsWithTheSameBossesAndOriginalTeams");
        int Stage(int id)=>v2.Points[id].Stage;
        int post=v2.Stages.Count;
        // Cases found while playing X/Y and in the previous audits.
        check(Stage(151)==3&&Stage(248)==5&&Stage(403)==6&&Stage(344)==7&&Stage(536)==8&&new[]{341,342,343,593,594,595}.All(id=>Stage(id)==8),
            "StoryV2_KnownPlaythroughCasesAfterTheirBoss");
        // Route 22: its first trainers are reachable from Santalune City; the ones behind Surf and Waterfall only from Route 19.
        check(new[]{46,47,50,53,59,61}.All(id=>Stage(id)==0)&&Stage(65)==7&&Stage(66)==7,"StoryV2_Route22FollowsItsAccess");
        // Azure Bay needs Surf (Shalour): Ramos' window, not the Elite Four's.
        check(new[]{98,482,483,524}.All(id=>Stage(id)==3),"StoryV2_AzureBayAfterSurf");
        // Battle Château: optional, outside the denominators; Dukes and the Elite Four nobles only after the Champion.
        check(v2.Optional.Count>0&&v2.Optional.All(id=>Stage(id)<post)&&new[]{272,273,274,275,277}.All(id=>Stage(id)==post)&&v2.Optional.Contains(189)&&Stage(189)==1,
            "StoryV2_BattleChateauOptionalAndRankGated");
        // Terminus Cave and the Lumiose back alleys of the postgame keep their levels.
        check(new[]{370,371,376,496,503,602}.All(id=>Stage(id)==post),"StoryV2_PostgameAreasStayPostgame");
        // The seven signatures version 1 could not separate: placed by the map or kept together in one window.
        check(Stage(152)==3&&Stage(171)==6&&Stage(398)==6&&Stage(311)==Stage(553)&&Stage(552)==Stage(610)&&Stage(552)==7&&Stage(314)==Stage(346),
            "StoryV2_FormerAmbiguousSignaturesResolved");
        check(v2.Floors.SetEquals(v1.Floors.Where(id=>Stage(id)<post)),"StoryV2_AuditedFloorsKept");

        // Windows: every relation between caps is explicit.
        static int? Caps(IReadOnlyList<int> m,int[] caps)=>m[0] switch{100=>caps[0],200=>caps[1],300=>caps[2],_=>null};
        var stages=new[]{new TrainerStoryStage("A",[100],20),new TrainerStoryStage("B",[200],30),new TrainerStoryStage("C",[300],50)};
        var points=new Dictionary<int,TrainerStoryPoint>{[1]=new(0,1,true),[2]=new(0,2,true),[100]=new(0,4,true),[4]=new(1,10,true),[5]=new(1,11,true),[6]=new(1,12,true),
            [7]=new(1,11,true),[200]=new(1,13,true),[8]=new(2,20,true),[300]=new(2,21,true),[9]=new(3,30,true)};
        var p=new TrainerStoryProfile("Test",stages,points,new HashSet<int>{8},2,3,new HashSet<int>{7},new Dictionary<int,int[]>{[4]=[15,18]});
        TrainerStoryWindow W(int stage,params int[] caps)=>p.Window(stage,m=>Caps(m,caps),2);
        check(W(0,20,30,50) is {Start:3,End:18,Kind:TrainerStoryWindowKind.First}&&p.Window(0,m=>Caps(m,[20,30,50]),2,5) is {Start:5,End:18},"StoryV2_FirstWindowStartsAtTheRecordedLevel");
        check(W(1,20,30,50) is {Start:20,End:28,Kind:TrainerStoryWindowKind.Rising},"StoryV2_RisingWindow");
        check(W(1,20,21,50) is {Start:20,End:20,Kind:TrainerStoryWindowKind.Narrow},"StoryV2_NarrowWindowStaysAtThePreviousCap");
        check(W(1,20,20,50) is {Start:18,End:18,Kind:TrainerStoryWindowKind.Equal},"StoryV2_EqualCapsStaySeparatedBelowThem");
        check(W(1,30,20,50) is {Start:18,End:18,Kind:TrainerStoryWindowKind.Decreasing},"StoryV2_DecreasingCapNeverExceeded");
        check(p.Window(1,m=>Caps(m,[20,30,50]),0) is {End:29},"StoryV2_EndAlwaysBelowTheNextBoss");
        // Targets: in order, inside the window; optional trainers take a position without adding one.
        int?[] T(params int[] ids)=>ids.Select(id=>p.TargetV2(id,m=>Caps(m,[20,30,50]),2,out _)).ToArray();
        var line=T(4,5,6);
        check(line.All(l=>l is >=20 and <=28)&&line.SequenceEqual(line.Order())&&line[0]==20&&T(7)[0]==line[1],"StoryV2_TargetsFollowTheOrderAndOptionalAddsNoPosition");
        check(T(100)[0]==20&&p.TargetV2(100,_=>null,2,out _) is null&&T(9)[0] is null&&T(77)[0] is null,"StoryV2_BossesPostgameAndUnknown");
        // Team model: ace on the target, spread kept when it fits, compressed in order when it does not, never under the floor.
        check(TrainerStoryProfile.DistributeTeam([27,29],32,30).SequenceEqual([30,32])&&TrainerStoryProfile.DistributeTeam([20,29,25],40,30).SequenceEqual([31,40,36]),
            "StoryV2_TeamKeepsItsSpreadWhenItFits");
        var wide=TrainerStoryProfile.DistributeTeam([5,29,17],32,28);
        check(wide.SequenceEqual([28,32,30])&&wide.Min()>=28&&wide.Max()==32,"StoryV2_WideSpreadIsCompressedInOrder");
        check(TrainerStoryProfile.DistributeTeam([10],7,5).SequenceEqual([7])&&TrainerStoryProfile.DistributeTeam([3,3],1,5).SequenceEqual([1,1])&&TrainerStoryProfile.DistributeTeam([],10,5).Length==0,
            "StoryV2_TeamEdgeCases");
        check(p.MemberFloor(4,W(1,20,30,50),2)==18&&p.MemberFloor(4,W(1,20,30,50),5)==15&&p.MemberFloor(8,W(2,20,30,50),2)==30&&p.MemberFloor(1,W(0,20,30,50),2)==3
            &&p.MemberFloor(4,W(1,20,30,50),2,19)==19,"StoryV2_MemberFloors");
        check(p.OriginalTeam(4)!.SequenceEqual([15,18])&&p.OriginalTeam(5) is null,"StoryV2_OriginalTeams");
        // Invalid profiles are rejected.
        static TrainerStoryProfile Parse(string json)=>TrainerStoryProfile.Parse(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)));
        const string Base="\"game\":\"T\",\"stages\":[{\"name\":\"A\",\"milestones\":[1],\"cap\":10}],\"points\":{\"1\":[0,1,1],\"2\":[0,0,1],\"3\":[1,0,1]}";
        check(Parse("{"+Base+",\"version\":2,\"start\":4,\"optional\":[2],\"teams\":{\"2\":[3,4]}}") is {Version:2,FirstWindowStart:4},"StoryV2_ParseAcceptsVersion2");
        static bool Rejected(string json){try{Parse(json);return false;}catch(InvalidDataException){return true;}}
        check(Rejected("{"+Base+",\"version\":3,\"start\":4}")&&Rejected("{"+Base+",\"version\":2}")&&Rejected("{"+Base+",\"version\":2,\"start\":4,\"optional\":[3]}")
            &&Rejected("{"+Base+",\"version\":2,\"start\":4,\"teams\":{\"2\":[0]}}"),"StoryV2_ParseRejectsInvalidProfiles");

        // Templates: the version travels with LevelCaps; a template without it replays version 1; other values are rejected.
        var template=new Template{Game="XY",LevelCaps=new(){StoryScaling=true,StoryScalingVersion=2}};
        string json=System.Text.Json.JsonSerializer.Serialize(template);
        var back=System.Text.Json.JsonSerializer.Deserialize<Template>(json)!;
        check(back.LevelCaps.StoryScalingVersion==2&&new ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerLevelCapsTemplate().StoryScalingVersion is null
            &&System.Text.Json.JsonSerializer.Deserialize<Template>("{\"Game\":\"XY\",\"LevelCaps\":{\"StoryScaling\":true}}")!.LevelCaps.StoryScalingVersion is null,
            "StoryV2_VersionTravelsWithTheTemplate");
        bool Valid(int? version)
        {
            template.LevelCaps.StoryScalingVersion=version;
            try{ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerRandomizerTemplateFile.Validate(template,"XY");return true;}catch(InvalidDataException){return false;}
        }
        check(Valid(null)&&Valid(1)&&Valid(2)&&!Valid(3)&&!Valid(0),"StoryV2_UnknownVersionRejected");
    }
}
