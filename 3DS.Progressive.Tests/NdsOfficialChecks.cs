using System.IO;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using pk3DS.Core.NDS;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Nds;

/// <summary>DS official profiles and Batch by profile: the catalog, a batch of a synthetic game and the two pages. No original data.</summary>
internal static class NdsOfficialChecks
{
    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        NdsOfficialAuthoring.Check(check);
        string temp=Path.Combine(Path.GetTempPath(),"nds-official-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try
        {
            string rom=Path.Combine(temp,"B.nds");File.WriteAllBytes(rom,NdsGen5RandomizerChecks.SyntheticBlackRomhack());
            Batch(temp,rom,check,reject);RomAnalysisChecks.Ui(()=>{Pages(temp,rom,check);return Task.CompletedTask;});
        }
        finally{Directory.Delete(temp,true);}
    }
    private static ProfileV2Document Profile(NdsProject project)
    {
        using var twin=project.Twin();twin.Apply(twin.PreviewTrainers("Entrenadores",new Gen5RandomizerOptions(5){Trainers=Gen5SpeciesMode.Random},new NdsTrainerOptions(5){MaxIvs=true}));
        twin.Apply(twin.PreviewRandom("Salvajes",new Gen5RandomizerOptions(5){Wild=Gen5SpeciesMode.Random}));return NdsProfiles.FromRecipe(twin.CaptureGlobal(),"Lote DS",new DateTime(2026,12,22,0,0,0,DateTimeKind.Utc));
    }
    private static string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    private static string Folder(string temp,string name){string f=Path.Combine(temp,name);Directory.CreateDirectory(f);return f;}
    private static void Batch(string temp,string rom,Action<bool,string> check,Action<Action,string> reject)
    {
        using var project=NdsProject.Open(rom,true);var d=Profile(project);string source=Hash(rom),one=Folder(temp,"one"),two=Folder(temp,"two"),three=Folder(temp,"three");
        var a=NdsProfiles.Batch(project,d,42,3,one,"lote");var b=NdsProfiles.Batch(project,d,42,3,two,"lote");var c=NdsProfiles.Batch(project,d,43,1,three,"lote");
        check(a.Count==3&&a.Select(Hash).Distinct().Count()==3,"NdsBatch_EveryRomIsDifferent");
        check(a.Select(Hash).SequenceEqual(b.Select(Hash))&&Hash(c[0])!=Hash(a[0]),"NdsBatch_TheSameMasterRepeatsTheWholeBatch");
        using(var single=NdsProject.Open(rom,true)){NdsProfiles.Apply(single,NdsProfiles.Plan(single,d,42));string path=Path.Combine(temp,"single.nds");single.Export(path);check(Hash(path)==Hash(a[0]),"NdsBatch_TheFirstRomIsTheRunOfTheProfilesPage");}
        check(Hash(rom)==source&&!project.HasChanges,"NdsBatch_TheOpenRomAndItsSessionDoNotChange");
        var report=JsonNode.Parse(File.ReadAllText(Path.Combine(one,"lote-lote.json")))!;
        check(report["Format"]!.GetValue<string>()==NdsProfiles.BatchFormat&&report["Seed"]!["Master"]!.GetValue<string>()==DrSeed.Format(42)&&report["Profile"]!["Id"]!.GetValue<string>()==d.Id&&
            report["Roms"]!.AsArray().Select(r=>r!["Sha256"]!.GetValue<string>()).SequenceEqual(a.Select(Hash))&&!report.ToJsonString().Contains(temp.Replace("\\","\\\\"),StringComparison.OrdinalIgnoreCase),"NdsBatch_TheReportRepeatsItWithoutPaths");
        reject(()=>NdsProfiles.Batch(project,d,42,1,one,"lote"),"NdsBatch_NeverReplacesABatch");reject(()=>NdsProfiles.Batch(project,d,42,21,three,"otro"),"NdsBatch_RefusesTooManyRoms");
        reject(()=>NdsProfiles.Batch(project,d with{Target=d.Target with{Family="D",Generation=4,Games=["D"]}},42,1,three,"otro"),"NdsBatch_RefusesAnotherGame");check(Directory.GetFiles(three).Length==3,"NdsBatch_ARefusedBatchWritesNothing "+Directory.GetFiles(three).Length);
    }
    private static void Pages(string temp,string rom,Action<bool,string> check)
    {
        using var project=NdsProject.Open(rom,true);var library=new ProfileLibrary(Path.Combine(temp,"library"));var saved=library.Save(Profile(project));
        var view=new NdsProfilesView(project,()=>{},library);
        check(view.SourceTabs.Items.OfType<TabItem>().Select(t=>t.Header as string).SequenceEqual(["Mi biblioteca","Oficiales"])&&view.Officials.Count==10&&view.Entries.Count==1,"NdsOfficialUi_LibraryAndOfficialsShareTheSpace");
        view.ShowOfficial(view.Officials.Single(o=>o.Profile.Key=="OF-04"));check(view.SourceTabs.SelectedIndex==1&&view.CurrentOfficial is {Reduced:true}&&!project.HasChanges,"NdsOfficialUi_ShowsAnOfficialProfile "+view.StatusText);ProfileManagerChecks.Capture(view,1180,900,"nds-official-of04");
        view.ShowOfficial(view.Officials.Single(o=>o.Profile.Key=="OF-06"));view.SetAddons(["random-species"]);check(view.CurrentOfficial!.Addons.SequenceEqual(["random-species"]),"NdsOfficialUi_ChoosesAddons");
        view.SetAddons(["no-dynamax"]);check(view.CurrentOfficial!.Addons.SequenceEqual(["random-species"])&&view.StatusText.StartsWith("No se puede usar",StringComparison.Ordinal),"NdsOfficialUi_RefusesAnAddonOfAnotherGame");
        view.DuplicateOfficial();check(view.CurrentOfficial is null&&view.SourceTabs.SelectedIndex==0&&view.Entries.Count==2&&view.Selected?.Document?.Name.EndsWith("(copia)",StringComparison.Ordinal)==true,"NdsOfficialUi_DuplicatesToTheLibrary");
        var panel=new NdsBatchPanel(project,()=>null,(_,work)=>Task.FromResult(work(new Progress<string>())),library);
        check(panel.SourceTabs.Items.Count==2&&panel.CurrentProfile is null,"NdsBatchUi_LibraryAndOfficialsShareTheSpace");
        ProfileManagerChecks.Wait(panel.BuildAsync(Folder(temp,"none")));check(panel.ResultText.StartsWith("Elige un perfil",StringComparison.Ordinal),"NdsBatchUi_AsksForAProfileOrATemplate");
        var official=view.Officials.Single(o=>o.Profile.Key=="OF-05");panel.Use(official.Document,official);check(panel.CurrentOfficial?.Profile.Key=="OF-05"&&panel.SourceTabs.SelectedIndex==1,"NdsBatchUi_TakesAnOfficialProfile");
        var page=new Border{Child=panel,Padding=new Thickness(24)};page.SetResourceReference(Border.BackgroundProperty,"Bg");ProfileManagerChecks.Capture(page,1180,760,"nds-batch-official");
        panel.Use(saved,null);check(panel.CurrentOfficial is null&&panel.SourceTabs.SelectedIndex==0,"NdsBatchUi_TakesALibraryProfile");
        string output=Folder(temp,"ui");ProfileManagerChecks.Wait(panel.BuildAsync(output));check(Directory.GetFiles(output,"*.nds").Length==3&&File.Exists(Path.Combine(output,"Definitive-IRBO-lote.json")),"NdsBatchUi_BuildsTheBatch "+panel.ResultText);
    }
}
