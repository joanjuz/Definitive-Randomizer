using System.IO;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Services.Switch;

/// <summary>Trainers with several teams on a real Sword or Shield 1.3.2 (read-only; exports go to a temporary folder). SWSH_TWEAKS_KEEP keeps the exported mod for the emulation.</summary>
internal static class SwitchTeamsRealChecks
{
    internal static void Run(string root,Action<bool,string> check)
    {
        bool Refuses(Action a){try{a();return false;}catch(Exception e) when(e is ArgumentException or InvalidDataException or InvalidOperationException){return true;}}
        string temp=Path.Combine(Path.GetTempPath(),"swsh-teams-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try
        {
            var project=SwordShieldProject.Open(root);project.UndoEnabled=true;string before=project.RevisionHash,title=project.Identity.TitleId,tag="SwshTeams_"+title+"_";
            int[] bosses=[..Enumerable.Range(1,436).Where(id=>project.TrainerKind(id)!="Normal"&&File.ReadAllBytes(Path.Combine(root,"romfs",SwordShieldTables.HeaderPath(id)))[3]>0)];
            SwordShieldGameplayOptions Options(uint seed,int teams,IReadOnlyList<int>? scope=null)=>new(seed,Trainers:true){TrainerExtras=new(){RandomClass=true,IgnoreSpecialClasses=false},TrainerRules=new(){DoubleBattleChance=60,LevelPercent=110},TrainerScope=scope,TeamVariants=teams==0?null:new(teams,bosses)};
            Dictionary<int,(byte[] Header,byte[] Team)> All(SwordShieldProject p){var d=new Dictionary<int,(byte[],byte[])>();foreach(int id in Enumerable.Range(1,1747)){string h=SwordShieldTables.HeaderPath(id),t=SwordShieldTables.TeamPath(id);byte[]? H=p.CurrentFile(h)??(File.Exists(Path.Combine(root,"romfs",h))?File.ReadAllBytes(Path.Combine(root,"romfs",h)):null),T=p.CurrentFile(t)??(File.Exists(Path.Combine(root,"romfs",t))?File.ReadAllBytes(Path.Combine(root,"romfs",t)):null);if(H is {Length:20}&&T is not null)d[id]=(H,T);}return d;}
            var game=All(project);
            check(bosses.Length is >60 and <250&&!project.HasSeveralTeams,tag+"Bosses "+bosses.Length);
            check(Refuses(()=>project.PreviewGameplay(Options(1,5)))&&Refuses(()=>project.PreviewGameplay(Options(1,1)))&&Refuses(()=>project.PreviewGameplay(Options(1,3) with{RandomizeTrainerSpecies=false}))&&Refuses(()=>project.PreviewGameplay(Options(1,3) with{TeamVariants=new(2,[437])})),tag+"WrongOptionsAreRefused");
            project.ApplyGameplay(project.PreviewGameplay(Options(7,4)));var made=All(project);
            bool Right(Dictionary<int,(byte[] Header,byte[] Team)> now,int teams)=>bosses.All(id=>now[id].Header[19]==teams-1&&Enumerable.Range(2,3).All(n=>now.ContainsKey(SwordShieldTeams.Id(id,n))==(n<=teams)))
                &&bosses.SelectMany(id=>Enumerable.Range(2,teams-1).Select(n=>(Id:id,Extra:now[SwordShieldTeams.Id(id,n)]))).All(x=>x.Extra.Team.Length==32*x.Extra.Header[3]&&x.Extra.Header[18]==0&&x.Extra.Header[19]==0&&Enumerable.Range(0,18).Where(i=>i!=3).All(i=>x.Extra.Header[i]==now[x.Id].Header[i]));
            check(project.HasSeveralTeams&&Right(made,4)&&made.Count==game.Count+3*bosses.Length,tag+"FourTeams "+(made.Count-game.Count));
            check(bosses.Count(id=>Enumerable.Range(1,4).Select(n=>Convert.ToHexString(made[SwordShieldTeams.Id(id,n)].Team)).Distinct().Count()==4)>bosses.Length*9/10,tag+"TheyAreDifferent");
            check(game.Keys.Where(id=>!bosses.Contains(id)).All(id=>made[id].Header[19]==0),tag+"OnlyTheBosses");
            // Without the option the result of the same seed is the one of always.
            var plain=SwordShieldProject.Open(root);plain.ApplyGameplay(plain.PreviewGameplay(Options(7,0)));var single=All(plain);
            check(game.Keys.All(id=>single[id].Team.AsSpan().SequenceEqual(made[id].Team)&&single[id].Header.AsSpan(0,18).SequenceEqual(made[id].Header.AsSpan(0,18)))&&!plain.HasSeveralTeams,tag+"TheFirstTeamDoesNotChange");
            string mod=Path.Combine(temp,"mod"),patch=Path.Combine("exefs",SwordShieldExeFs.FileName(title));project.Export(mod,SwitchModLayout.Ryujinx);
            check(File.ReadAllBytes(Path.Combine(mod,patch)).SequenceEqual(SwordShieldCodeTweaks.Build(title,File.ReadAllBytes(Path.Combine(root,"exefs/main")),new(){SeveralTeams=true})!)&&File.Exists(Path.Combine(mod,"romfs",SwordShieldTables.TeamPath(SwordShieldTeams.Id(bosses[^1],4)))),tag+"Exported");
            string sd=Path.Combine(temp,"sd");project.Export(sd,SwitchModLayout.Atmosphere);check(Directory.GetFiles(sd,Path.GetFileName(patch),SearchOption.AllDirectories).Length==1,tag+"ExportedForTheConsole");
            if(Environment.GetEnvironmentVariable("SWSH_TWEAKS_KEEP") is {} keep){Directory.CreateDirectory(keep);File.Copy(Path.Combine(mod,patch),Path.Combine(keep,"teams-"+title+".ips"),true);}
            var recipe=project.CaptureGlobal();var profile=SwitchProfiles.FromRecipe(recipe,"Equipos",DateTime.UtcNow);var again=SwordShieldProject.Open(root);again.ApplyGlobal(again.PreviewGlobal(recipe,keepSeeds:true));
            check(profile.Operations.Any()&&again.RevisionHash==project.RevisionHash&&again.HasSeveralTeams,tag+"ProfileRepeatsIt");
            // Later operations and edits know the other teams.
            var cells=project.ReadData(SwordShieldDataSection.TrainerTeams);int extra=SwordShieldTeams.Id(bosses[0],3);
            check(cells.Select(c=>c.Entry).Distinct().Count(SwordShieldTeams.IsExtra)==3*bosses.Length&&project.TrainerName(extra)==project.TrainerName(bosses[0])+" · equipo 3"&&project.TrainerKind(extra)==project.TrainerKind(bosses[0]),tag+"TheyAreInTheEditor");
            var cell=cells.First(c=>c.Entry==extra&&c.Field=="Nivel");project.ApplyData(project.PreviewData(SwordShieldDataSection.TrainerTeams,[new(cell.Key,77)]));check(project.ReadData(SwordShieldDataSection.TrainerTeams).Single(c=>c.Key==cell.Key).Value==77,tag+"ByHand");
            project.ApplyGameplay(project.PreviewGameplay(Options(9,0)));var later=All(project);check(Right(later,4)&&bosses.Count(id=>!later[SwordShieldTeams.Id(id,2)].Team.AsSpan().SequenceEqual(made[SwordShieldTeams.Id(id,2)].Team))>bosses.Length*9/10,tag+"RandomizedAgain");
            project.ApplyGameplay(project.PreviewGameplay(Options(11,2)));check(Right(All(project),2),tag+"FewerTeams");
            var editor=new SwordShieldRecordEditor(project,SwordShieldDataSection.TrainerTeams);check(editor.RandomOptions.SelectMany(g=>g.Fields).Count(f=>f.Key=="TeamVariants")==1,tag+"Option");
            project.Undo();project.Undo();project.Undo();project.Undo();check(project.RevisionHash==before&&!project.HasChanges&&!project.HasSeveralTeams,tag+"Undo");
        }
        finally{Directory.Delete(temp,true);}
    }
}
