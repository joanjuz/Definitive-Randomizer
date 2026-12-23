using System.Buffers.Binary;
using System.IO;
using pk3DS.Core.NDS;
using ThreeDS.Progressive;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Nds;
using ThreeDS.Progressive.Services.RomAnalysis;

/// <summary>Analysis of DS ROMs and DS profiles with synthetic games of both generations; no original data.</summary>
internal static class NdsRomAnalysisChecks
{
    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        string temp=Path.Combine(Path.GetTempPath(),"nds-analysis-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try
        {
            Archives(check,reject);Locator(check);Records(check,reject);
            foreach(var (code,bytes) in new[]{("PT",NdsGen4Checks.SyntheticRom(Gen4Profile.All.Single(p=>p.GameCode=="CPUE"),true)),("B",NdsGen5RandomizerChecks.SyntheticBlackRomhack())})Game(temp,code,bytes,check,reject);
            RomAnalysisChecks.Ui(()=>{Panel(temp,check);return Task.CompletedTask;});
        }
        finally{Directory.Delete(temp,true);}
    }

    private static void Archives(Action<bool,string> check,Action<Action,string> reject)
    {
        byte[] good=NdsGen5RandomizerChecks.BuildNarc([[1,2,3,4],[5,6,7,8,9,10,11,12]]),stale=(byte[])good.Clone();int image=stale.AsSpan().IndexOf("GMIF"u8);
        BinaryPrimitives.WriteUInt32LittleEndian(stale.AsSpan(image+4),12);
        reject(()=>Narc.Read(stale),"NdsNarc_AStaleSizeIsStillAnErrorInAnOriginal");
        var read=Narc.Read(stale,romhack:true);check(read.Files.Count==2&&read.Files[1].Length==8&&read.Write().AsSpan().SequenceEqual(good),"NdsNarc_ARomhackIsReadByItsTableAndWrittenRight");
    }
    private static void Records(Action<bool,string> check,Action<Action,string> reject)
    {
        foreach(int g in new[]{4,5})
        {
            int type=g==5?2:16;string T(string n)=>"NdsRecords_Gen"+g+"_"+n;
            byte[] Head(int count,int battle){var h=new byte[20];h[3]=(byte)count;h[type]=(byte)battle;return h;}
            Narc Heads(params byte[][] r)=>Narc.Read(NdsGen5RandomizerChecks.BuildNarc([new byte[20],..r]));
            var now=Heads(Head(2,2),Head(2,0),Head(1,0));var wanted=Heads(Head(2,0),Head(2,2),Head(1,2));
            var edits=NdsRecordFields.Differences(g,493,"TrainerData",now,wanted,out int left);
            check(edits.Count==2&&edits["1:"+type]==0&&edits["2:"+type]==2&&left==1,T("CarriesTheBattleTypeOfTeamsOfTwo"));
            reject(()=>NdsRecordFields.Write(g,493,"TrainerData",now,"x",new Dictionary<string,int>{["3:"+type]=2}),T("ADoubleBattleNeedsTwo"));
            // A form's second ability is one the game only gives as a first ability.
            int second=g==5?25:23;Narc Stats(byte value){var r=Enumerable.Range(0,3).Select(_=>new byte[76]).ToArray();r[1][second-1]=8;r[2][second]=value;return Narc.Read(NdsGen5RandomizerChecks.BuildNarc(r));}
            check(NdsRecordFields.Differences(g,1,"PokemonStats",Stats(0),Stats(8),out left).Count==1&&left==0&&NdsRecordFields.Differences(g,1,"PokemonStats",Stats(0),Stats(9),out left).Count==0&&left==1,T("AbilitiesAreOneList"));
        }
    }
    private static void Locator(Action<bool,string> check)
    {
        byte[] clean=Enumerable.Range(0,120).Select(i=>(byte)(i*37)).ToArray();clean[60]=25;clean[61]=0;clean[62]=30;clean[63]=0;
        byte[] hack=[..clean[..20],9,9,9,9,9,..clean[20..]];hack[65]=150;hack[67]=44;
        int at=NdsScriptLocator.Find(clean,hack,60);check(at==65&&hack[at]==150,"NdsLocator_FindsAValueThatMoved");
        check(NdsScriptLocator.Find(clean,new byte[120],60)==-1&&NdsScriptLocator.Find(clean,[..hack,..hack],60)==-1,"NdsLocator_NeverGuesses");
        check(NdsScriptLocator.Find(clean,clean,60)==60&&NdsScriptLocator.Find(clean,hack,119)==-1,"NdsLocator_SameScriptAndLimits");
    }

    private static string Rom(string temp,string code)=>Path.Combine(temp,code+".nds");
    private static void Game(string temp,string code,byte[] bytes,Action<bool,string> check,Action<Action,string> reject)
    {
        string clean=Rom(temp,code),hack=Path.Combine(temp,code+"-hack.nds");File.WriteAllBytes(clean,bytes);bool g5=code=="B";string T(string n)=>"NdsAnalysis_"+code+"_"+n;
        Dictionary<string,string> paths;int[] ends;using(var p=NdsProject.Open(clean,true)){paths=p.TablePaths.ToDictionary(x=>x.Key,x=>x.Value);ends=[p.LearnsetLimit];}
        using(var rom=NdsRom.Open(clean))
        {
            Narc N(string key)=>Narc.Read(rom.ReadFile(paths[key]));
            Narc stats=N("PokemonStats"),heads=N("TrainerData"),teams=N("TrainerPokemon"),wild=N("WildPokemon"),sets=N("Learnsets"),evolutions=N("Evolutions"),moves=N("Moves"),trades=N("Trades");
            // A species: a stat, its ability and its effort values (no editor shows these).
            stats.Files[1][0]=77;stats.Files[1][g5?24:22]=34;stats.Files[1][10]=3;
            // A trainer: another Pokémon, levels and AI; and a new trainer no map of the clean game uses, in another format.
            int size=teams.Files[1].Length/heads.Files[1][3];teams.Files[1]=[..teams.Files[1],..teams.Files[1][..size]];heads.Files[1][3]++;teams.Files[1][2]=44;heads.Files[1][12]=7;heads.Files.Add(new byte[18]);teams.Files.Add([]);teams.Files[1]=[..teams.Files[1],9,8,7,6];
            wild.Files[0][g5?10:4]=9;if(g5)wild.Files[0][11]=9;wild.Files[0][0]=33;
            // A list longer than any of the game, another with new levels, and an evolution by level.
            var entries=Enumerable.Range(0,ends[0]+1).Select(i=>new NdsLearnsetMove(10+i,i<2?1:5+i)).ToArray();sets.Files[1]=NdsLearnsets.Encode(entries,g5?5:4,467);sets.Files[2]=NdsLearnsets.Encode([new(40,7)],g5?5:4,467);sets.Files[2]=[..sets.Files[2],1,2,3,4];
            evolutions.Files[1][2]=20;moves.Files[5][3]=88;BinaryPrimitives.WriteUInt32LittleEndian(trades.Files[0].AsSpan(g5?4:0),133);
            var files=new Dictionary<string,Narc>{["PokemonStats"]=stats,["TrainerData"]=heads,["TrainerPokemon"]=teams,["WildPokemon"]=wild,["Learnsets"]=sets,["Evolutions"]=evolutions,["Moves"]=moves,["Trades"]=trades};
            rom.Save(hack,files.ToDictionary(f=>rom.File(paths[f.Key]).Id,f=>f.Value.Write()));
        }
        string before=Hash(clean)+Hash(hack);
        check(!NdsRomAnalysis.IsClean(clean,NdsRomAnalysis.CodeOf(clean)),T("OnlyTheOriginalTablesAreClean"));reject(()=>new NdsRomAnalysis(clean,hack).Dispose(),T("RejectsABaseThatIsNotClean"));
        using var a=new NdsRomAnalysis(clean,hack,anyBase:true);var report=a.Run();NdsChanges Part(string key)=>report.Parts.Single(p=>p.Key==key);
        check(report.Parts.Where(p=>p.Values>0).Select(p=>p.Key).SequenceEqual(["pokemon","moves","evolutions","learnsets","trainers","encounters","trades"]),T("FindsTheChangedParts")+" "+string.Join(", ",report.Parts.Select(p=>p.Key+" "+p.Values+" "+string.Join("|",p.Excluded))));
        check(Part("trainers").Excluded is [var added]&&added.StartsWith("1 entrenadores nuevos",StringComparison.Ordinal),T("SaysThereAreNewTrainers"));check(Part("learnsets").Excluded is [var cut]&&cut.Contains("máximo",StringComparison.Ordinal),T("SaysAListWasShortened"));
        check(Hash(clean)+Hash(hack)==before,T("OnlyReads"));

        var d=NdsAnalysisProfile.Faithful(a,report,"Copia",DateTime.UtcNow);
        check(d.Target is {Platform:"nds"}&&d.Target.Family==code&&d.Operations.All(o=>o.Rng.Mode==ProfileOperationRegistry.RngNone)&&ProfileV2.Read(ProfileV2.Write(d)).Id==d.Id,T("FaithfulProfileNeverDraws"));
        using var project=NdsProject.Open(clean,true);int revision=project.Revision;var plan=NdsProfiles.Plan(project,d,1);check(project.Revision==revision&&!project.HasChanges&&plan.Changes>0,T("PlanLeavesTheProject"));
        NdsProfiles.Apply(project,plan);foreach(var (key,wrong,all) in a.Compare(project))check(wrong==0,T("Faithful_"+key)+$" {all-wrong}/{all}");
        // The members a Platinum trainer gains have no Ball capsule, which no editor shows: their bytes are only compared in Gen5.
        foreach(var t in a.CompareTables(project).Where(t=>t.Table is "PokemonStats" or "TrainerData" or "WildPokemon" or "Evolutions" or "Moves"||g5&&t.Table=="TrainerPokemon"))check(t.Different==0,T("FaithfulBytes_"+t.Table)+" "+t.Different);
        check(a.CompareTables(project).Single(t=>t.Table=="Learnsets").Different==1,T("WhatFollowsTheEndOfAListDoesNotCount"));
        var list=project.ReadLearnset(1);check(list.Count==ends[0]&&list[0].Move==11&&list[^1].Move==10+ends[0],T("ShortensFromTheOldestMoveOfLevelOne"));
        reject(()=>NdsProfiles.Apply(project,plan),T("AnOldPlanIsRefused"));
        string rom2=Path.Combine(temp,code+"-made.nds");project.Export(rom2);using(var exported=NdsProject.Open(rom2,true))check(a.Compare(exported).All(c=>c.Wrong==0),T("ExportedRomHasIt"));

        // The history gives the same profile, and a recipe with the additional data replays.
        var again=NdsProfiles.FromRecipe(project.CaptureGlobal(),"Historial",DateTime.UtcNow);using(var other=NdsProject.Open(clean,true)){NdsProfiles.Apply(other,NdsProfiles.Plan(other,again,9));check(a.Compare(other).All(c=>c.Wrong==0),T("ProfileFromHistoryRepeatsIt"));}
        var wrongGame=d with{Target=d.Target with{Family="D",Generation=4,Games=["D"]}};reject(()=>NdsProfiles.Plan(project,wrongGame,1),T("AnotherGameIsRefused"));

        void Fields(string table,string key,int value,string name)=>reject(()=>project.PreviewFields(table,new Dictionary<string,int>{[key]=value}),"NdsFields_"+code+"_Refuses_"+name);
        Fields("PokemonStats","1:0",9,"WhatHasAnEditor");Fields("PokemonStats","9999:10",1,"AnUnknownRecord");Fields("PokemonStats","1:10",300,"ALargeValue");Fields("TrainerData",g5?"1:2":"1:16",1,"TheBattleType");Fields("Moves",g5?"1:16":"1:0",250,"AnEffectTheGameLacks");Fields("Learnsets","1:0",1,"AnotherTable");

        // Structure: little changes, so all is kept; what the user chooses is drawn over it.
        var traits=NdsRuleInference.Deduce(a,report);check(traits.All(t=>t.Default==TraitChoice.Keep)&&traits.Single(t=>t.Key=="trainers").Rule is not null&&traits.Single(t=>t.Key=="encounters").Rule is not null&&traits.Single(t=>t.Key=="evolutions").Rule is null,T("KeepsByDefaultAndOffersToDraw"));
        var s=NdsAnalysisProfile.Structure(a,report,traits,new Dictionary<string,TraitChoice>{["trainers"]=TraitChoice.Randomize,["encounters"]=TraitChoice.Randomize,["moves"]=TraitChoice.Omit},"Estructura",DateTime.UtcNow);
        check(s.Operations.Count(o=>o.Rng.Mode==ProfileOperationRegistry.RngDerived)==2&&s.Seed.Policy==ProfileV2.PerRun,T("StructureDrawsWhatWasChosen"));
        string Teams(ulong master,out NdsProject made){made=NdsProject.Open(clean,true);NdsProfiles.Apply(made,NdsProfiles.Plan(made,s,master));return string.Join(";",made.Trainers().SelectMany(t=>t.Team.Select(m=>m.Species)))+string.Join(";",made.Read(NdsSection.Encounters).Select(c=>c.Value));}
        string one=Teams(1,out var first),same=Teams(1,out var second),two=Teams(2,out var third);
        using(first)using(second)using(third)
        {
            check(one==same&&one!=two,T("SameSeedSameRom"));
            check(first.Trainers()[0].Team.Select(m=>m.Level).SequenceEqual(a.Hack.Trainers()[0].Team.Select(m=>m.Level))&&first.Table("TrainerData").Files[1][12]==7,T("StructureKeepsLevelsSizesAndAi"));
            check(first.Table("Moves").Files[5][3]!=88&&first.Table("Evolutions").Files[1][2]==20,T("OmitsAndKeepsAsChosen"));
        }
    }

    private static void Panel(string temp,Action<bool,string> check)
    {
        var library=new ProfileLibrary(Path.Combine(temp,"library"));using var project=NdsProject.Open(Rom(temp,"B"),true);int changed=0;var view=new NdsProfilesView(project,()=>changed++,library);
        view.OpenAnalysis();ProfileManagerChecks.Wait(view.Analysis!.Started);check(view.Analysis.CleanText.Contains("no está limpia")&&!view.Analysis.AnalyzeButton.IsEnabled,"NdsPanel_AsksForACleanGame");
        ProfileManagerChecks.Wait(view.Analysis.SetCleanAsync(Rom(temp,"PT")));check(view.Analysis.CleanText.Contains("no es una ROM limpia"),"NdsPanel_RefusesAnotherGame");
        view.OpenAnalysis(anyBase:true);var panel=view.Analysis!;ProfileManagerChecks.Wait(panel.Started);check(panel.CleanText.Contains("se usa como base")&&!panel.AnalyzeButton.IsEnabled,"NdsPanel_UsesTheOpenGame");
        ProfileManagerChecks.Wait(panel.SetRomAsync(Path.Combine(temp,"B-hack.nds")));check(panel.AnalyzeButton.IsEnabled,"NdsPanel_ReadyWithBoth "+panel.ProgressText);
        ProfileManagerChecks.Wait(panel.AnalyzeAsync());check(panel.Report is {HasChanges:true}&&panel.Traits.Count==7,"NdsPanel_Analyzes "+panel.ProgressText);
        ProfileManagerChecks.Capture(view,1180,900,"nds-analysis-faithful");panel.SetMode(false);ProfileManagerChecks.Capture(view,1180,900,"nds-analysis-structure");panel.SetMode(true);
        ProfileManagerChecks.Wait(panel.CreateAsync());check(view.Analysis is null&&view.Entries.Count==1&&view.Selected is not null&&!project.HasChanges,"NdsPanel_SavesTheProfileAndLeavesTheProject "+view.StatusText);
        ProfileManagerChecks.Wait(view.PlanAsync());check(!project.HasChanges&&view.StatusText.StartsWith("Plan preparado",StringComparison.Ordinal),"NdsProfiles_PlanChangesNothing "+view.StatusText);ProfileManagerChecks.Capture(view,1180,900,"nds-profile-planned");
        view.Apply();check(project.HasChanges&&changed==1,"NdsProfiles_AppliesToTheProject "+view.StatusText);
    }
    private static string Hash(string path){using var f=File.OpenRead(path);return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(f));}
}
