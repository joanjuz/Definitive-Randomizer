using System.Text.Json;
using System.IO;
using pk3DS.Core.NDS;
using pk3DS.Core.NX;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.ProgressiveLegacy;
using ThreeDS.Progressive.Services.Switch;
using Stage=ThreeDS.Progressive.Services.ProgressiveLegacy.SMTE.USUMTrainerStoryStage;

/// <summary>The chronology by access (synthetic, CI): each trainer at the first point of the story where it can be reached, without moving older recipes.</summary>
internal static class TrainerStoryAccessChecks
{
    internal static void Run(Action<bool,string> check)
    {
        foreach(string key in new[]{"DP","Pt","HGSS","BW","B2W2","XY","ORAS","SM","SWSH","BDSP"})
        {
            int last=TrainerStoryProfile.LatestVersion(key);
            var old=TrainerStoryProfile.Load(key)!;var access=TrainerStoryProfile.Load(key,last)!;
            static string Bosses(TrainerStoryProfile p)=>string.Join(";",p.Stages.Select(s=>s.Name+s.BaseCap+string.Join(",",s.Milestones)));
            check(!ReferenceEquals(old,access)&&old.Points.Keys.All(access.Points.ContainsKey)&&old.Points.Any(p=>access.Points[p.Key].Stage!=p.Value.Stage)
                &&(key=="XY"||Bosses(old)==Bosses(access)&&access.Version==1)&&access.KeepLevels==old.KeepLevels,$"StoryAccess_SameBossesAndEveryTrainer ({key})");
            check(access.Stages.Select((s,i)=>(s,i)).All(x=>x.s.Milestones.All(m=>access.Points[m].Stage==x.i&&access.Points.Values.Where(p=>p.Stage==x.i).Max(p=>p.Order)==access.Points[m].Order||key=="XY"||x.i>=access.Stages.Count-2)),
                $"StoryAccess_TheLeaderClosesItsPart ({key})");
            // Without a version, and with the first one, it is the chronology of always.
            check(new[]{0,1}.All(v=>TrainerStoryProfile.Load(key,v)!.Points.All(p=>old.Points[p.Key]==p.Value))&&TrainerStoryProfile.Load(key,99)!.Points.All(p=>access.Points[p.Key]==p.Value),
                $"StoryAccess_RecipesWithoutVersionKeepTheFirstOne ({key})");
        }
        int At(string key,int id)=>TrainerStoryProfile.Load(key,9)!.Points[id].Stage;int Order(string key,int id)=>TrainerStoryProfile.Load(key,9)!.Points[id].Order;
        check(new[]{264,267,5,6,7}.All(i=>At("BDSP",i)==0&&Order("BDSP",i)<Order("BDSP",176))&&new[]{342,345}.All(i=>At("DP",i)==0&&Order("DP",i)<Order("DP",247)),"StoryAccess_TheSchoolAndRoute204BeforeTheRival");
        check(Order("DP",1)<Order("DP",342)&&Order("DP",247)<Order("DP",4)&&Order("DP",322)<Order("DP",265)&&Order("BDSP",1)<Order("BDSP",264)&&Order("BDSP",176)<Order("BDSP",4)&&Order("BDSP",246)<Order("BDSP",189)
            &&Order("Pt",1)<Order("Pt",342)&&Order("Pt",247)<Order("Pt",4)&&At("ORAS",174)==5,"StoryAccess_Routes202To203InOrder");
        check(new[]{64,65,250}.All(i=>At("BDSP",i)==1)&&new[]{92,95,369,88}.All(i=>At("BDSP",i)==2)&&new[]{84,118,670}.All(i=>At("BDSP",i)==5)&&At("BDSP",60)==7,"StoryAccess_SinnohRoadsSurfAndRockClimb");
        check(new[]{387,142,281,304}.All(i=>At("B2W2",i)==8),"StoryAccess_UnovaBehindTheWaterfall");
        check(new[]{28,37,96,95}.All(i=>At("ORAS",i)==5)&&new[]{308,309}.All(i=>At("ORAS",i)==2)&&At("ORAS",173)==3&&new[]{354,649}.All(i=>At("ORAS",i)==10),"StoryAccess_HoennSeaDesertAndPostgame");
        check(new[]{34,35,36,38,66,74}.All(i=>At("SM",i)==1)&&new[]{107,217,460}.All(i=>At("SM",i)==2)&&new[]{306,262}.All(i=>At("SM",i)==4),"StoryAccess_AlolaIslandsAfterTheirKahuna");
        // Terminus Cave is open from Route 18, before the end of the story.
        var v2=TrainerStoryProfile.Load("XY",2)!;var v3=TrainerStoryProfile.Load("XY",3)!;int[] cave=[370,371,376,377,378,400,401,420,421,425];
        check(cave.All(i=>v2.Points[i].Stage==10&&v3.Points[i].Stage==7&&v3.Optional.Contains(i))&&v3.Version==2&&v2.Points.All(p=>cave.Contains(p.Key)||v3.Points[p.Key]==p.Value),"StoryAccess_XYOnlyMovesTerminusCave");

        // Ultra Sun and Ultra Moon: the audited table and its second version.
        var a=SMTE.USUMTrainerStoryPoints;var b=SMTE.USUMAccessStoryPoints;
        check(a.Count<b.Count&&a.Keys.All(b.ContainsKey)&&a[96].Stage==Stage.HalaToAraquanid&&new[]{96,102,104}.All(i=>b[i].Stage==Stage.MarowakToLurantis)
            &&a[185].Stage==Stage.HalaToAraquanid&&b[185].Stage==b[81].Stage&&new[]{34,38,509}.All(i=>b[i].Stage==Stage.HalaToAraquanid)&&b[508].Stage==Stage.UltraNecrozmaToRibombee
            &&a.Count(p=>b[p.Key]!=p.Value)==14,"StoryAccess_UsumTable "+a.Count(p=>b[p.Key]!=p.Value));

        // What is stored: nothing for the first chronology, so older recipes keep their bytes.
        string ds=JsonSerializer.Serialize(new NdsTrainerOptions(1){StoryScaling=true}),sw=JsonSerializer.Serialize(new SwordShieldTrainerOptions{StoryScaling=true});
        check(!ds.Contains("StoryVersion",StringComparison.Ordinal)&&!sw.Contains("StoryVersion",StringComparison.Ordinal)
            &&JsonSerializer.Deserialize<NdsTrainerOptions>(JsonSerializer.Serialize(new NdsTrainerOptions(1){StoryVersion=2}))!.StoryVersion==2
            &&JsonSerializer.Deserialize<SwordShieldTrainerOptions>(JsonSerializer.Serialize(new SwordShieldTrainerOptions{StoryVersion=2}))!.StoryVersion==2,"StoryAccess_TheVersionIsOnlyStoredWhenUsed");
        // The same field in every game, on the latest by default.
        var field=StoryVersions.Field("K","DP");var kalos=StoryVersions.Field("K","XY");
        check(field is{Value:2,Min:1,Max:2,Choices.Count:2}&&kalos is{Value:3,Max:3,Choices.Count:3}&&StoryVersions.Field("K","XY",1).Value==1&&StoryVersions.Of(1)==0&&StoryVersions.Of(3)==3,"StoryAccess_OneFieldForEveryGame");
        // A Sword template of before loads with the first chronology, a new one with its own.
        EditorGroup[] groups=[new("Niveles",[new EditorField("StoryScaling","",1,0,1),StoryVersions.Field("StoryVersion","SWSH")])];
        int Restored(Dictionary<string,int> options){var store=new SwordShieldOptionsStore("T");store.Restore(JsonSerializer.Serialize(new{Format="DefinitiveRandomizer.SwitchOptions",Version=1,Section="T",Options=options}),groups);return store.Apply(groups)[0].Fields.First(f=>f.Key=="StoryVersion").Value;}
        check(Restored(new(){["StoryScaling"]=1})==1&&Restored(new(){["StoryScaling"]=1,["StoryVersion"]=2})==2,"StoryAccess_OldSwordTemplatesKeepTheirChronology");
    }
}
