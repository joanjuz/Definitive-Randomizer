using System.IO;
using System.Text.Json;
using pk3DS.Core.NX;
using ThreeDS.Progressive;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.RomAnalysis;
using ThreeDS.Progressive.Services.Switch;

/// <summary>Analysis of a Sword/Shield mod with synthetic tables: whole trainers, machines, layers, runtime configuration and both profiles.</summary>
internal static class SwitchRomAnalysisChecks
{
    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        string temp=Path.Combine(Path.GetTempPath(),"swsh-analysis-"+Guid.NewGuid().ToString("N"));
        try
        {
            string clean=SwordShieldChecks.Fixture(temp,"clean");foreach(var p in SwitchParityChecks.Inputs())Write(Path.Combine(clean,"romfs",p.Key),p.Value);
            Write(Path.Combine(clean,"romfs",SwordShieldTables.EvolutionPath(1)),new byte[72]);
            string mods=Path.Combine(temp,"mods");byte[] In(string relative)=>File.ReadAllBytes(Path.Combine(clean,"romfs",relative));
            // Two folders: one with the trainers, with a larger team, and another with the Pokémon.
            byte[] header=In(SwordShieldTables.HeaderPath(1)),team=In(SwordShieldTables.TeamPath(1));header[3]=2;header[12]=71;var second=(byte[])team.Clone();second[10]=30;second[12]=3;
            Write(Path.Combine(mods,"A","romfs",SwordShieldTables.HeaderPath(1)),header);Write(Path.Combine(mods,"A","romfs",SwordShieldTables.TeamPath(1)),[..team,..second]);
            byte[] personal=In(SwordShieldProject.PersonalRelativePath);personal[176+0x28]^=0xFF;personal[176+0xAA]^=3;personal[176]=99;
            Write(Path.Combine(mods,"B","romfs",SwordShieldProject.PersonalRelativePath),personal);
            var evolution=new byte[72];evolution[0]=4;evolution[4]=2;evolution[7]=16;Write(Path.Combine(mods,"B","romfs",SwordShieldTables.EvolutionPath(1)),evolution);
            Write(Path.Combine(mods,"B","romfs","bin/message/x.dat"),[1]);
            var before=Snapshot(temp);

            check(SwitchRomAnalysis.Layers(mods).Count==2&&SwitchRomAnalysis.Layers(Path.Combine(mods,"A")).Count==1,"SwitchAnalysis_FindsEveryFolderOfTheMod");
            reject(()=>SwitchRomAnalysis.Layers(Path.Combine(mods,"A","romfs","bin")),"SwitchAnalysis_RejectsAFolderWithoutAMod");
            check(SwitchRomAnalysis.Changed(clean).Count>0,"SwitchAnalysis_UnknownTablesAreNotTheCleanGame");
            using var a=new SwitchRomAnalysis(clean,mods);var report=a.Run();SwitchChanges Part(string key)=>report.Parts.Single(p=>p.Key==key);
            check(Part("trainers") is {Values:1,Excluded.Count:0}&&Part("evolutions").Values==1&&Part("pokemon").Values==1&&Part("machines").Values==10,"SwitchAnalysis_FindsTheChangesOfEveryPart "+string.Join(", ",report.Parts.Select(p=>p.Key+" "+p.Values)));
            check(report.Files.Any(f=>f.Path=="romfs/bin/message/x.dat"&&f.State==AnalysisFileState.NotIncluded)&&report.Files.Any(f=>f.Path.EndsWith("trainer_poke_001.bin",StringComparison.Ordinal)&&f.State==AnalysisFileState.Same),"SwitchAnalysis_ReportsEveryFile");
            check(Same(before,Snapshot(temp)),"SwitchAnalysis_OnlyReads");

            var d=SwitchAnalysisProfile.Faithful(a,report,"Copia",DateTime.UtcNow);var project=SwordShieldProject.Open(clean);project.ApplyGlobal(SwitchProfiles.Preview(project,d,1));
            foreach(string relative in new[]{SwordShieldTables.HeaderPath(1),SwordShieldTables.TeamPath(1),SwordShieldTables.EvolutionPath(1),SwordShieldProject.PersonalRelativePath})
                check(File.ReadAllBytes(Directory.GetFiles(mods,Path.GetFileName(relative),SearchOption.AllDirectories).Single()).AsSpan().SequenceEqual(project.CurrentFile(relative)),"SwitchAnalysis_FaithfulBytes_"+Path.GetFileName(relative));
            check(d.Operations.All(o=>o.Rng.Mode==ProfileOperationRegistry.RngNone),"SwitchAnalysis_FaithfulNeverDraws");
            // The recorded recipe repeats it too: the new actions travel in a Global Template.
            var again=SwordShieldProject.Open(clean);again.ApplyGlobal(again.PreviewGlobal(project.CaptureGlobal()));check(again.RevisionHash==project.RevisionHash,"SwitchAnalysis_HistoryRepeatsTheTables");
            var only=SwitchAnalysisProfile.Faithful(a,report,"Copia",DateTime.UtcNow,new HashSet<string>{"trainers"});check(only.Operations.Count()==1&&only.Operations.First().Type=="nx.tables.manual","SwitchAnalysis_OnlyTheChosenParts");
            reject(()=>SwitchAnalysisProfile.Faithful(a,report,"Copia",DateTime.UtcNow,new HashSet<string>()),"SwitchAnalysis_RejectsAnEmptyProfile");

            // Whole tables are checked as an edit is.
            void Refuse(SwordShieldTableValues v,string name)=>reject(()=>SwordShieldProject.Open(clean).PreviewTables("tables.manual",v),"SwitchTables_Refuses_"+name);
            string Mon(Action<byte[]> edit){var m=(byte[])team.Clone();edit(m);return Convert.ToHexString(m);}string Head(int n){var h=(byte[])header.Clone();h[3]=(byte)n;return Convert.ToHexString(h);}
            Refuse(new(){Trainers=new Dictionary<int,SwordShieldTrainerRow>{[1]=new(Head(2),[Convert.ToHexString(team)])}},"AnotherCount");
            Refuse(new(){Trainers=new Dictionary<int,SwordShieldTrainerRow>{[1]=new(Head(1),[Mon(m=>m[10]=0)])}},"LevelZero");
            Refuse(new(){Trainers=new Dictionary<int,SwordShieldTrainerRow>{[1]=new(Head(1),[Mon(m=>{m[12]=0x82;m[13]=3;})])}},"AbsentSpecies");
            Refuse(new(){Trainers=new Dictionary<int,SwordShieldTrainerRow>{[1]=new(Head(1),[Mon(m=>m[14]=9)])}},"AbsentForm");
            Refuse(new(){Trainers=new Dictionary<int,SwordShieldTrainerRow>{[9]=new(Head(1),[Convert.ToHexString(team)])}},"UnknownTrainer");
            Refuse(new(){Machines=new Dictionary<int,string>{[1]="00"}},"ShortRow");
            Refuse(new(),"Nothing");
            var world=SwitchWorldReplay.Pack(true,[new("zona","Zona 0 · visible 1","Objeto",5),new("zona","Zona 0 · visible 2","Objeto",6),new("otra","x","Objeto",7)]);
            check(JsonSerializer.Deserialize<SwitchWorldReplay>(JsonSerializer.Serialize(world))!.All().SequenceEqual([new("zona","Zona 0 · visible 1","Objeto",5),new("zona","Zona 0 · visible 2","Objeto",6),new("otra","x","Objeto",7)]),"SwitchTables_CompactWorldRoundTrips");
            reject(()=>new SwitchWorldReplay(true,[]){Compact=new Dictionary<string,string>{["zona"]="sin valor"}}.All(),"SwitchTables_CompactWorldRejectsText");

            // The configuration of the runtime module, as the app writes it.
            int[] pool=[1,2,3];var options=new PokeFeurOptions{Seed=7,Randomizer=true,Visible=PokeFeurVisibleMode.Random,Battle=PokeFeurBattleMode.Zone,VisiblePool=[1,2],BattlePool=[1,3],Caps=true,CapMode=PokeFeurCapMode.StoryGymLeague,ExpRuntime=true,ExpMultiplier=2}.Normalize(pool);
            var read=PokeFeurConfig.Read(options.Config(),pool,out var ignored);
            check(ignored.Count==0&&JsonSerializer.Serialize(read)==JsonSerializer.Serialize(options with{Seed=0}),"SwitchAnalysis_RuntimeConfigurationRoundTrips");
            reject(()=>PokeFeurConfig.Read("[randomizer]\nactive = quizás",pool,out _),"SwitchAnalysis_RuntimeConfigurationRejectsBadValues");

            // Structure: nothing here looks random, so everything is kept.
            var traits=SwitchRuleInference.Deduce(a,report);check(traits.Count==4&&traits.All(t=>t.Default==TraitChoice.Keep&&t.Kept.Count>0),"SwitchAnalysis_FewChangesAreNotRandom");
            var structure=SwitchAnalysisProfile.Structure(a,report,traits,new Dictionary<string,TraitChoice>{["pokemon"]=TraitChoice.Omit},"Estructura",DateTime.UtcNow);
            var kept=SwordShieldProject.Open(clean);kept.ApplyGlobal(SwitchProfiles.Preview(kept,structure,1));check(kept.CurrentFile(SwordShieldTables.TeamPath(1))!.Length==64&&kept.Read(1).Values[0]!=99,"SwitchAnalysis_StructureKeepsAndLeavesOut");
            RomAnalysisChecks.Ui(()=>{Panel(clean,mods,temp,check);return Task.CompletedTask;});
        }
        finally{if(Directory.Exists(temp))Directory.Delete(temp,true);}
    }
    private static void Panel(string clean,string mods,string temp,Action<bool,string> check)
    {
        var project=SwordShieldProject.Open(clean);var library=new ProfileLibrary(Path.Combine(temp,"library"));
        var view=new SwitchProfilesView(project,new System.Windows.Controls.Grid(),()=>{},library);
        view.OpenAnalysis(_=>[]);var panel=view.Analysis!;ProfileManagerChecks.Wait(panel.Started);
        check(panel.CleanText.Contains("se usa como base")&&!panel.AnalyzeButton.IsEnabled,"SwitchPanel_UsesTheOpenGame");
        ProfileManagerChecks.Wait(panel.SetModAsync(mods));check(panel.AnalyzeButton.IsEnabled,"SwitchPanel_ReadyWithBoth");
        ProfileManagerChecks.Wait(panel.AnalyzeAsync());check(panel.Report is {HasChanges:true}&&panel.Traits.Count==4,"SwitchPanel_Analyzes "+panel.ProgressText);
        ProfileManagerChecks.Capture(view,1180,900,"swsh-analysis-faithful");panel.SetMode(false);ProfileManagerChecks.Capture(view,1180,900,"swsh-analysis-structure");
        string revision=project.RevisionHash;ProfileManagerChecks.Wait(panel.CreateAsync());
        check(view.Analysis is null&&view.Entries.Count==1&&view.Selected is not null&&project.RevisionHash==revision,"SwitchPanel_SavesTheProfileAndLeavesTheProject "+view.StatusText);
        view.OpenAnalysis(_=>["tabla"]);ProfileManagerChecks.Wait(view.Analysis!.Started);check(view.Analysis.CleanText.Contains("no está limpia"),"SwitchPanel_AsksForACleanGame");
    }
    private static void Write(string path,byte[] data){Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllBytes(path,data);}
    private static Dictionary<string,string> Snapshot(string root)=>Directory.GetFiles(root,"*",SearchOption.AllDirectories).ToDictionary(f=>f,f=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))));
    private static bool Same(Dictionary<string,string> a,Dictionary<string,string> b)=>a.Count==b.Count&&a.All(p=>b.TryGetValue(p.Key,out var v)&&v==p.Value);
}
