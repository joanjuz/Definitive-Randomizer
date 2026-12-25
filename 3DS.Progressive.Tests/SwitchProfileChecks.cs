using System.IO;
using System.Text.Json.Nodes;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Switch;

/// <summary>SWSH-009: Sword/Shield recipes as Profile V2 documents and their dr-seed-1 runs (synthetic; not gameplay).</summary>
internal static class SwitchProfileChecks
{
    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        string temp=Path.Combine(Path.GetTempPath(),"swsh-profile-"+Guid.NewGuid().ToString("N"));
        try
        {
            string Root(string name,bool shield=false){string root=SwordShieldChecks.Fixture(temp,name,shield);foreach(var p in SwitchParityChecks.Inputs()){string path=Path.Combine(root,"romfs",p.Key);Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllBytes(path,p.Value);}return root;}
            var source=SwordShieldProject.Open(Root("source"));
            source.Apply(source.PreviewRandom(new SwordShieldRandomOptions(11,true,true)));
            source.ApplyData(source.PreviewData(SwordShieldDataSection.Moves,null,new SwordShieldDataOptions(12){ClassicMoves=true}));
            var recipe=source.CaptureGlobal();
            var profile=SwitchProfiles.FromRecipe(recipe,"Perfil de prueba",new DateTime(2026,12,21,0,0,0,DateTimeKind.Utc));
            check(profile.Target.Platform=="switch"&&profile.Target.Family=="SWSH"&&profile.Target.Games.SequenceEqual(["SW"])&&profile.Operations.Select(o=>o.Type).SequenceEqual(["nx.data.random","nx.personal.random"])
                &&profile.Seed.Scheme=="dr-seed-1"&&profile.Seed.Policy=="per-run","SwshProfile_RecipeBecomesProfileV2");
            var reread=ProfileV2.Read(ProfileV2.Write(profile));
            check(reread.Integrity.DocumentSha256==profile.Integrity.DocumentSha256&&profile.Operations.All(o=>o.Config["parameters"]!.ToJsonString().Contains("\"Seed\":0")),"SwshProfile_ValidatesAndLeavesSeedsToEachRun");
            string Run(ulong master,string name){var project=SwordShieldProject.Open(Root(name));var preview=SwitchProfiles.Preview(project,reread,master);project.ApplyGlobal(preview);return project.RevisionHash;}
            string a=Run(42,"a"),b=Run(42,"b"),c=Run(43,"c");
            check(a==b&&a!=c,"SwshProfile_SameMasterSameMod");
            var recipeA=SwitchProfiles.ToRecipe(reread,SwordShieldProject.Open(Root("d")).Identity,42);
            check(recipeA["Actions"]!.AsArray().Select(n=>n!["Parameters"]!.ToJsonString()).All(p=>!p.Contains("\"Seed\":0")),"SwshProfile_EachOperationGetsItsDerivedSeed");
            // The runtime seed is a signed 64-bit TOML integer: every master must give a valid one.
            var runtime=profile with{Operations=[profile.Operations[0] with{Type="nx.runtime.options",Algo="nx.runtime.options@1",Config=new JsonObject{["parameters"]=System.Text.Json.JsonSerializer.SerializeToNode(new PokeFeurOptions{Caps=true})}}]};var identity=SwordShieldProject.Open(Root("runtime")).Identity;
            check(Enumerable.Range(1,64).Select(m=>SwitchProfiles.ToRecipe(runtime,identity,(ulong)m)["Actions"]![0]!["Parameters"]!["Seed"]!.GetValue<ulong>()).All(s=>s is >0 and <=long.MaxValue),"SwshProfile_RuntimeSeedsFitTheConfiguration");
            var chosen=new[]{reread.Operations[1].Id};var partial=SwitchProfiles.ToRecipe(reread,identity,42,selection:chosen)["Actions"]!.AsArray();var whole=SwitchProfiles.ToRecipe(reread,identity,42)["Actions"]!.AsArray();
            check(partial.Count==1&&partial[0]!.ToJsonString()==whole[1]!.ToJsonString(),"SwshProfile_SelectionKeepsOperationsAndSeeds");
            reject(()=>SwitchProfiles.ToRecipe(reread,identity,42,selection:["otra"]),"SwshProfile_UnknownSelectionRefused");
            var fixedProfile=SwitchProfiles.FromRecipe(recipe,"Fijo",DateTime.UtcNow,fixedMaster:7);
            var fixedRecipe=SwitchProfiles.ToRecipe(fixedProfile,SwordShieldProject.Open(Root("e")).Identity,999);
            check(fixedProfile.Seed.Policy=="fixed"&&fixedRecipe.ToJsonString()==SwitchProfiles.ToRecipe(fixedProfile with{Operations=fixedProfile.Operations},SwordShieldProject.Open(Root("f")).Identity,1).ToJsonString(),"SwshProfile_FixedMasterIgnoresTheRunMaster");
            reject(()=>SwitchProfiles.Preview(SwordShieldProject.Open(Root("shield",true)),reread,42),"SwshProfile_SwordProfileRefusedOnShield");
            // Profile Batch: mod i is ROM i of the master; the same master repeats every mod.
            string Out(string name){string dir=Path.Combine(temp,"out-"+name);Directory.CreateDirectory(dir);return dir;}
            var batchProject=SwordShieldProject.Open(Root("batch"));
            var first=SwitchProfiles.Batch(batchProject,reread,42,2,Out("1"),"perfil",SwitchModLayout.Ryujinx);var second=SwitchProfiles.Batch(batchProject,reread,42,2,Out("2"),"perfil",SwitchModLayout.Ryujinx);
            string Mod(SwitchBatchOutput o)=>string.Join("|",Directory.GetFiles(o.Folder,"*",SearchOption.AllDirectories).Where(f=>f.Contains("romfs")).OrderBy(f=>f[o.Folder.Length..],StringComparer.Ordinal).Select(f=>f[o.Folder.Length..]+"="+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f)))));
            var manifest=JsonNode.Parse(File.ReadAllText(Path.Combine(Out("1"),"perfil_switch-batch-manifest.json")))!;
            check(Mod(first[0])==Mod(second[0])&&Mod(first[1])==Mod(second[1])&&Mod(first[0])!=Mod(first[1])&&manifest["Profile"]?["Master"]?.GetValue<string>()=="42"&&manifest["Outputs"]![1]!["Rom"]!.GetValue<int>()==1,"SwshProfile_BatchModsFollowRomSeeds");
            check(ProfileOperationRegistry.Default.All.Where(c=>c.Id.StartsWith("nx.",StringComparison.Ordinal)).All(c=>c.Platforms.SetEquals(["switch"])&&c.Families.SetEquals(["SWSH"]))
                &&ProfileOperationRegistry.Default.All.Where(c=>!c.Id.StartsWith("nx.",StringComparison.Ordinal)&&!c.Id.StartsWith("bdsp.",StringComparison.Ordinal)).All(c=>!c.Platforms.Contains("switch")),"SwshProfile_NxTypesOnlyOnSwitch");
        }
        finally{try{Directory.Delete(temp,true);}catch(IOException){}}
    }
    // The Global Template page offers the profile actions and the master seed field (off-screen render).
    internal static void RunUi(Action<bool,string> check)
    {
        string temp=Path.Combine(Path.GetTempPath(),"swsh-profile-ui-"+Guid.NewGuid().ToString("N"));
        try
        {
            var project=SwordShieldProject.Open(SwordShieldChecks.Fixture(temp,"Espada"));var view=new ThreeDS.Progressive.SwitchAutomationView(project,false,()=>{});
            var labels=Descendants(view).OfType<System.Windows.Controls.Button>().Select(b=>b.Content as string).ToArray();
            check(labels.Contains("Exportar como perfil…")&&labels.Contains("Cargar perfil…")&&Descendants(view).OfType<System.Windows.Controls.TextBox>().Any(t=>System.Windows.Automation.AutomationProperties.GetName(t)=="Semilla maestra del perfil"),"SwshProfile_GlobalTemplateOffersProfiles");
            var batch=new ThreeDS.Progressive.SwitchAutomationView(project,true,()=>{});
            var batchLabels=Descendants(batch).OfType<System.Windows.Controls.Button>().Select(b=>b.Content as string).ToArray();
            check(batchLabels.Contains("Cargar perfil…")&&!batchLabels.Contains("Exportar como perfil…"),"SwshProfile_BatchLoadsProfiles");
            // «Perfiles» page with the layout of the 3DS manager: shared library (switch profiles of this game), library and official tabs, classic recipe as a tab.
            project.Apply(project.PreviewRandom(new SwordShieldRandomOptions(11,true,true)));
            var library=new ThreeDS.Progressive.Services.ProfileLibrary(Path.Combine(temp,"library"));
            var saved=library.Save(SwitchProfiles.FromRecipe(project.CaptureGlobal(),"Perfil UI",new DateTime(2026,12,21,0,0,0,DateTimeKind.Utc)));
            var page=new ThreeDS.Progressive.SwitchProfilesView(project,new System.Windows.Controls.Grid(),()=>{},library);
            check(page.Tabs.Items.OfType<System.Windows.Controls.TabItem>().Select(t=>t.Header as string).SequenceEqual(["Mis perfiles","Receta clásica (Global Template)"])
                &&page.SourceTabs.Items.OfType<System.Windows.Controls.TabItem>().Select(t=>t.Header as string).SequenceEqual(["Mi biblioteca","Oficiales"]),"SwshProfiles_PageHasTheLayoutOf3ds");
            check(page.Entries.Count==1&&page.Entries[0].Document?.Id==saved.Id,"SwshProfiles_LibraryListsSwitchProfilesOfThisGame");
            var list=Descendants(page).OfType<System.Windows.Controls.ListBox>().Single(l=>System.Windows.Automation.AutomationProperties.GetName(l)=="Perfiles de la biblioteca");list.SelectedIndex=0;
            var detail=Descendants(page).OfType<System.Windows.Controls.Button>().ToArray();
            check(page.Selected?.Document?.Id==saved.Id&&detail.Any(b=>b.Content as string=="Planificar")&&detail.Single(b=>b.Content as string=="Aplicar al proyecto").IsEnabled==false,"SwshProfiles_ApplyNeedsAPlanFirst");
            // The seed field moves to each new detail: choosing again, planning and applying never leave it in two places.
            list.SelectedIndex=-1;list.SelectedIndex=0;SwitchVisualChecks.Pump(page.PlanAsync());
            bool planned=Descendants(page).OfType<System.Windows.Controls.Button>().Single(b=>b.Content as string=="Aplicar al proyecto").IsEnabled;int before=project.CaptureGlobal()["Actions"]!.AsArray().Count;page.Apply();
            check(planned&&project.CaptureGlobal()["Actions"]!.AsArray().Count==before+1&&page.StatusText.StartsWith("Perfil aplicado",StringComparison.Ordinal),"SwshProfiles_PlanAndApplyFromTheLibrary");
            // «Oficiales»: the catalog of this build, its add-ons, a refused combination, the copy of a selection and the batch.
            check(page.Officials.Select(o=>o.Profile.Key).SequenceEqual(Enumerable.Range(1,8).Select(n=>"OF-0"+n))&&Descendants(page).OfType<System.Windows.Controls.ListBox>().Single(l=>System.Windows.Automation.AutomationProperties.GetName(l)=="Perfiles oficiales").Items.Count==8,"SwshOfficial_PageOffersEightProfiles");
            page.ShowOfficial(page.Officials[3]);var texts=Descendants(page).OfType<System.Windows.Controls.TextBlock>().Select(t=>t.Text).ToArray();var boxes=Descendants(page).OfType<System.Windows.Controls.CheckBox>().Select(b=>b.Content as string).ToArray();
            check(page.Selected is null&&texts.Contains("Oficial · solo lectura")&&texts.Any(t=>t.StartsWith("• Falta: ",StringComparison.Ordinal))&&boxes.SequenceEqual(["Sin afecto en combate","Entrenadores sin Dinamax ni Gigamax","Incursiones y recompensas aleatorias","Aventuras Dinamax aleatorias","Sin módulo de ejecución (Atmosphère)"])
                &&!Descendants(page).OfType<System.Windows.Controls.Button>().Any(b=>b.Content as string=="Retirar de la biblioteca…"),"SwshOfficial_DetailIsReadOnlyWithStateAndAddons ("+string.Join(", ",boxes)+")");
            page.SetAddons(["no-runtime"]);var noRuntime=page.CurrentOfficial!;
            check(SwitchProfiles.NeedsRuntime(page.Officials[3].Document,page.Officials[3].Selection)&&!SwitchProfiles.NeedsRuntime(noRuntime.Document,noRuntime.Selection)&&noRuntime.Selection.Count==page.Officials[3].Selection.Count,"SwshOfficial_VariantReplacesTheRuntime");
            page.SetAddons(["otro"]);check(page.CurrentOfficial==noRuntime&&page.StatusText.StartsWith("No se puede usar esa combinación",StringComparison.Ordinal),"SwshOfficial_RefusedAddonsKeepTheSelection");
            page.DuplicateOfficial();var copy=page.Selected!.Document!;
            check(page.CurrentOfficial is null&&copy.Id!=noRuntime.Document.Id&&copy.Operations.Select(o=>o.Id).SequenceEqual(noRuntime.Document.Operations.Where(o=>noRuntime.Selection.Contains(o.Id)).Select(o=>o.Id))
                &&SwitchProfiles.ToRecipe(copy,project.Identity,9)["Actions"]!.ToJsonString()==SwitchProfiles.ToRecipe(noRuntime.Document,project.Identity,9,selection:noRuntime.Selection)["Actions"]!.ToJsonString(),"SwshOfficial_CopyRunsTheSameRecipe");
            check(Descendants(batch).OfType<System.Windows.Controls.ListBox>().Single(c=>System.Windows.Automation.AutomationProperties.GetName(c)=="Perfiles oficiales para el lote").Items.Count==8&&batch.SourceTabs!.Items.Count==2,"SwshOfficial_BatchOffersTheCatalog");
            batch.ChooseOfficial("OF-05",[]);var five=batch.CurrentOfficial!;
            check(LayoutProblem(five,SwitchModLayout.Atmosphere) is not null&&LayoutProblem(five,SwitchModLayout.Ryujinx) is null,"SwshOfficial_BatchChecksTheFormatFirst");
            batch.ChooseOfficial("OF-05",["no-runtime"]);check(LayoutProblem(batch.CurrentOfficial!,SwitchModLayout.Atmosphere) is null&&Descendants(batch).OfType<System.Windows.Controls.CheckBox>().Single(b=>b.IsChecked==true).Content as string=="Sin módulo de ejecución (Atmosphère)","SwshOfficial_BatchTakesTheAddons");
            var broken=new ThreeDS.Progressive.SwitchProfilesView(project,new System.Windows.Controls.Grid(),()=>{},library,new(null,"document-hash-mismatch","dañado"));check(broken.Officials.Count==0&&broken.Entries.Count==2,"SwshOfficial_WithoutCatalogTheLibraryStillWorks");
            var shieldPage=new ThreeDS.Progressive.SwitchProfilesView(SwordShieldProject.Open(SwordShieldChecks.Fixture(temp,"Escudo",true)),new System.Windows.Controls.Grid(),()=>{},library);
            check(shieldPage.Entries.Select(e=>e.Document!.Id).SequenceEqual([copy.Id]),"SwshProfiles_ShieldListsOnlyProfilesOfBothEditions");
        }
        finally{try{Directory.Delete(temp,true);}catch(IOException){}}
    }
    private static string? LayoutProblem(ThreeDS.Progressive.Services.OfficialSelection s,SwitchModLayout layout)=>ThreeDS.Progressive.SwitchAutomationView.LayoutProblem(s.Document,s.Selection,layout);
    private static IEnumerable<System.Windows.DependencyObject> Descendants(System.Windows.DependencyObject root)
    {
        foreach(var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>()){yield return child;foreach(var inner in Descendants(child))yield return inner;}
    }
}

/// <summary>SWSH-009 (I08): undo and redo by operation on the project the user works on (synthetic; not gameplay).</summary>
internal static class SwitchUndoChecks
{
    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        string temp=Path.Combine(Path.GetTempPath(),"swsh-undo-"+Guid.NewGuid().ToString("N"));
        try
        {
            string root=SwordShieldChecks.Fixture(temp,"Espada");foreach(var p in SwitchParityChecks.Inputs()){string path=Path.Combine(root,"romfs",p.Key);Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllBytes(path,p.Value);}
            var project=SwordShieldProject.Open(root);project.UndoEnabled=true;string clean=project.RevisionHash;
            project.Apply(project.PreviewRandom(new SwordShieldRandomOptions(11,true,true)));string afterPersonal=project.RevisionHash;
            project.ApplyData(project.PreviewData(SwordShieldDataSection.Moves,null,new SwordShieldDataOptions(12){ClassicMoves=true}));string afterMoves=project.RevisionHash;
            check(project.UndoCount==2&&!project.CanRedo&&afterMoves!=afterPersonal&&afterPersonal!=clean,"SwshUndo_EachOperationIsAStep");
            project.Undo();check(project.RevisionHash==afterPersonal&&project.DataHistory.Count==0&&project.CanRedo,"SwshUndo_UndoRestoresThePreviousState");
            project.Undo();check(project.RevisionHash==clean&&project.Randomizations.Count==0&&!project.CanUndo,"SwshUndo_UndoToTheCleanProject");
            reject(()=>project.Undo(),"SwshUndo_NothingMoreToUndo");
            project.Redo();project.Redo();check(project.RevisionHash==afterMoves&&project.DataHistory.Count==1&&!project.CanRedo,"SwshUndo_RedoRestoresBoth");
            var stale=project.PreviewData(SwordShieldDataSection.Moves,null,new SwordShieldDataOptions(13){ClassicMoves=true});project.Undo();
            reject(()=>project.ApplyData(stale),"SwshUndo_PreviewFromAnotherStateIsRejected");
            project.Apply(project.PreviewRandom(new SwordShieldRandomOptions(14,true,false)));check(!project.CanRedo,"SwshUndo_NewOperationClearsRedo");
            var recipe=project.CaptureGlobal();check(recipe["Actions"]!.AsArray().Count==2,"SwshUndo_RecipeFollowsTheUndoneJournal");
            for(int i=0;i<SwordShieldProject.UndoLimit+2;i++)project.ApplyData(project.PreviewData(SwordShieldDataSection.Moves,null,new SwordShieldDataOptions((uint)(100+i)){ClassicMoves=true}));
            check(project.UndoCount==SwordShieldProject.UndoLimit,"SwshUndo_KeepsTheLastTenSteps");
            var isolated=SwordShieldProject.Open(root);isolated.Apply(isolated.PreviewRandom(new SwordShieldRandomOptions(11,true,true)));check(!isolated.CanUndo,"SwshUndo_OnlyTheWorkingProjectKeepsSteps");
        }
        finally{try{Directory.Delete(temp,true);}catch(IOException){}}
    }
}
