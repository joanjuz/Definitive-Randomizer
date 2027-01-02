using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using pk3DS.Core.BDSP;
using pk3DS.Core.NDS;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Bdsp;
using ThreeDS.Progressive.Services.Nds;
using ThreeDS.Progressive.Services.ProjectDetection;
using Button=System.Windows.Controls.Button;
using CheckBox=System.Windows.Controls.CheckBox;
using ComboBox=System.Windows.Controls.ComboBox;
using TextBox=System.Windows.Controls.TextBox;

/// <summary>Workspace of Brilliant Diamond and Shining Pearl, rendered off-screen.</summary>
internal static class BdspUiChecks
{
    private static readonly string[] BdspMechanicsKeys=["Experience","Obedience","Battle","Text","Catching","Endless","Held","Center","Digging","Underground","Legends","Events","Wild","Menu","Info","Breeding","Trades","Graphics"];
    private static readonly string[] Routes=["Home","Pokemon","Moves","Learnsets","Evolutions","MoveLists","Machines","EggMoves","Trainers","Encounters","Statics","Starters","Trades","FieldItems","Maps","Shops","Items","Pickup","Facilities","Texts","Guided","Mechanics","Templates","Profiles","Template","History"];
    internal static void Run(Action<bool,string> check)
    {
        var view=new BdspWorkspaceView(new Window(),null);
        check(BdspSmallChange.All.All(c=>BdspMechanicsKeys.Contains(c.Mechanic)),"BdspUi_EverySmallChangeHasItsMechanic");
        check(view.PaletteEntries("BDSP").Select(p=>p.Title).Distinct().Count()==Routes.Length&&view.CurrentRoute=="Home","BdspUi_SectionsAreInTheSidebar");
        Wait(view.NavigateAsync("Trainers"));check(view.CurrentRoute=="Home"&&view.StatusText.Length>0,"BdspUi_WithoutAGameNothingIsEdited");
        var levelUp=new ProgressiveMovePowerTable(TrainerMovePowerTable.Default,levelUp:true);
        check(levelUp.Capture().SequenceEqual(TrainerMovePowerTable.Default)&&Controls<DataGrid>(levelUp).Single().Columns.Select(c=>c.Header as string).SequenceEqual(new[]{"Desde","Hasta","Pot. máx."}),"BdspUi_LevelUpUsesTheSameTableWithoutTheLowestPower");
        string temp=Path.Combine(Path.GetTempPath(),"bdsp-ui-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try
        {
            string game=Path.Combine(temp,"juego"),table=Path.Combine(game,"RomFS/Data/StreamingAssets/AssetAssistant/Pml/personal_masterdatas");Directory.CreateDirectory(Path.GetDirectoryName(table)!);File.WriteAllBytes(table,[1]);
            check(ProjectDetector.Detect(game) is{Status:DetectionStatus.Incomplete,Kind:DetectedKind.BdspExtraction},"BdspUi_WithoutExeFsItIsIncomplete");
            Directory.CreateDirectory(Path.Combine(game,"ExeFS"));byte[] nso=new byte[0x100];"NSO0"u8.CopyTo(nso);File.WriteAllBytes(Path.Combine(game,"ExeFS/main"),nso);
            check(ProjectDetector.Detect(game) is{Status:DetectionStatus.Unsupported} other&&other.Message.Contains("1.3.0"),"BdspUi_AnotherVersionIsRefused");
            Convert.FromHexString(BdspGame.Pearl.BuildId).CopyTo(nso,0x40);File.WriteAllBytes(Path.Combine(game,"ExeFS/main"),nso);
            check(ProjectDetector.Detect(game).Status==DetectionStatus.Unsupported,"BdspUi_ChangedDataAreRefused");
        }
        finally{Directory.Delete(temp,true);}
    }

    /// <summary><c>--bdsp-ui-probe</c>: opens the real extraction like a dropped folder and uses every section of the workspace.</summary>
    internal static void Probe(string root,string output,Action<bool,string> check)
    {
        var clock=System.Diagnostics.Stopwatch.StartNew();void C(bool ok,string n)=>check(ok,$"BdspUiReal_{n} [{clock.Elapsed.TotalSeconds:0} s]");
        var main=new MainWindow();var opened=Wait(main.OpenPathAsync(root));C(opened.Opened&&main.BdspWorkspace?.Session is not null,"TheFolderOpens "+opened.Message);
        var view=main.BdspWorkspace!;var session=view.Session!;Capture(view,"bdsp-home");
        C(!Wait(view.ExportToAsync(output))&&!Directory.Exists(output),"WithoutChangesNothingIsWritten "+view.StatusText);
        // The guide opens a window of its own, which nobody would close here.
        foreach(string route in Routes.Where(r=>r!=SessionGuide.Route))
        {
            Wait(view.NavigateAsync(route));Capture(view,"bdsp-"+route.ToLowerInvariant());C(view.CurrentRoute==route&&view.PageContent is FrameworkElement,"Opens_"+route);
            // The randomizer of each section with the options it opens with.
            if(view.PageContent is not RecordEditorView record||record.Editor is not NdsRecordEditor {RandomOptions.Count:>0} editor)continue;
            var options=editor.RandomOptions.SelectMany(g=>g.Fields).ToDictionary(f=>f.Key,f=>f.Value);
            Console.WriteLine("  "+route+": "+string.Join(" / ",editor.RandomOptions.Select(g=>g.Name+": "+string.Join(", ",g.Fields.Select(f=>f.Label)))));
            if(route=="Pokemon")options["Types"]=1;if(route=="Moves")options["Power"]=1;
            var proposal=editor.Preview(options,[..editor.Entries.Select(e=>e.Id)]);C(proposal.Changes.Count>0,$"Randomizes_{route} {proposal.Changes.Count} · {proposal.Changes[proposal.Changes.Count/2].Name} {proposal.Changes[proposal.Changes.Count/2].Field}: {proposal.Changes[proposal.Changes.Count/2].Before} → {proposal.Changes[proposal.Changes.Count/2].After}");editor.Apply(proposal);
        }
        C(session.History.Count==14&&Controls<ListBox>(view).Any(l=>l.Items.Count>100),"TheHistoryHasThem "+session.History.Count);
        // «Mecánicas»: every card opens its page, nothing is chosen when it opens, and what is applied stays marked there.
        foreach(var mechanic in BdspMechanics.Of(session).Where(m=>m.Section is null)){Wait(view.NavigateAsync(mechanic.Route));Capture(view,"bdsp-mechanic-"+mechanic.Key.ToLowerInvariant());C(view.CurrentRoute==mechanic.Route&&view.PageContent is MechanicView{AppliedCount:0}shown&&shown.Options==new NdsTweakOptions(),"Mechanic_"+mechanic.Key);}
        C(BdspSmallChange.All.Select(c=>c.Mechanic).Distinct().All(k=>BdspMechanics.Of(session).Any(m=>m.Key==k)),"EverySmallChangeHasItsPage");
        Wait(view.NavigateAsync("Mechanics/Endless"));foreach(var box in Controls<CheckBox>(view).Where(b=>b.IsEnabled&&b.Content is string t&&(t.StartsWith("Cura",StringComparison.Ordinal)||t.StartsWith("MT",StringComparison.Ordinal))))box.IsChecked=true;
        Controls<Button>(view).Single(b=>b.Content as string=="Aplicar").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        C(session.AppliedTweaks is [{EndlessCure:true,SwitchChanges:BdspChange.EndlessMachines}]&&view.PageContent is MechanicView{AppliedCount:2}marked&&marked.Options==new NdsTweakOptions()&&marked.ResultText.StartsWith("Aplicado",StringComparison.Ordinal)&&view.CurrentRoute=="Mechanics/Endless","AMechanicIsAppliedAndMarked");Capture(view,"bdsp-mechanic-applied");
        // The badge shop: the recommended share, applied once, and the page shows it afterwards.
        Wait(view.NavigateAsync("Mechanics/Prices"));Controls<Button>(view).Single(b=>b.Content as string=="Usar el reparto recomendado").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Controls<Button>(view).Single(b=>b.Content as string=="Aplicar").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));Capture(view,"bdsp-mechanic-prices-applied");
        C(session.Data.SoldByBadges=="2,4,5,6"&&view.PageContent is MechanicView{AppliedCount:1}shop&&shop.Options==new NdsTweakOptions(),"TheBadgeShopIsAppliedAndShown");view.Undo();C(session.Data.SoldByBadges is null,"TheBadgeShopIsUndone");
        Wait(view.NavigateAsync("Mechanics/SinglePurchase"));Capture(view,"bdsp-mechanic-single-purchase");var picker=Controls<BdspSinglePurchasePicker>(view).Single();void Press()=>Controls<Button>(view).Single(b=>b.Content as string=="Aplicar").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        picker.Boxes.First(b=>b.Item==50).Box.IsChecked=true;Press();C(!session.Data.Extras.SinglePurchase&&view.PageContent is MechanicView{ResultText:var said}&&said.Contains("Activa también",StringComparison.Ordinal),"TheListAloneIsRefused");
        Controls<CheckBox>(view).First().IsChecked=true;Press();Capture(view,"bdsp-mechanic-single-purchase-applied");C(session.Data.Extras is{SinglePurchase:true,Unlimited:"50"}&&view.PageContent is MechanicView{AppliedCount:1}single&&single.Options==new NdsTweakOptions(),"TheSinglePurchaseIsAppliedAndShown");
        Controls<BdspSinglePurchasePicker>(view).Single().Boxes.First(b=>b.Item==50).Box.IsChecked=false;Press();C(session.Data.Extras is{SinglePurchase:true,Unlimited:""},"TheListIsEmptiedInItsPage");view.Undo();view.Undo();C(!session.Data.Extras.SinglePurchase,"TheSinglePurchaseIsUndone");
        foreach(string page in new[]{"Items","Pickup"}){Wait(view.NavigateAsync(page));Capture(view,"bdsp-"+page.ToLowerInvariant());C(view.PageContent is RecordEditorView editor&&Controls<System.Windows.Controls.TextBox>(editor).Count()+Controls<System.Windows.Controls.ComboBox>(editor).Count()>3&&view.StatusText.IndexOf("rror",StringComparison.Ordinal)<0,"ThePageOpens_"+page+" "+view.StatusText);}
        Wait(view.NavigateAsync("Mechanics"));Capture(view,"bdsp-mechanics-applied");C(Controls<TextBlock>(view).Count(t=>t.Text=="2 cambios aplicados")==1,"TheCardSaysWhatIsApplied");view.Undo();Wait(view.NavigateAsync("Mechanics"));C(!Controls<TextBlock>(view).Any(t=>t.Text.EndsWith("aplicados",StringComparison.Ordinal)),"UndoTakesTheMark");Wait(view.NavigateAsync("History"));
        int before=session.History.Count;view.Undo();C(session.History.Count==before-1&&view.CurrentRoute=="History","UndoTakesTheLastOne");
        PowerTable(session,output,(ok,n)=>C(ok,"MovePower_"+n));
        Digging(session,output,(ok,n)=>C(ok,"Digging_"+n));
        Wait(view.NavigateAsync("Trainers"));Capture(view,"bdsp-trainers-changed");
        C(Wait(view.ExportToAsync(output)),"TheModIsWritten "+view.StatusText.Split('\n')[0]);
        view.LoadTemplate(Path.Combine(output,BdspSession.RecipeName));C(view.LoadedTemplate!["Operations"]!.AsArray().Count==session.History.Count,"TheRecipeIsATemplate");
        C(!Wait(view.ExportToAsync(output)),"AnExistingModIsNeverOverwritten");
        // «Crear desde un mod» from the profiles page, saved in a library of its own.
        var library=new ProfileLibrary(output+"-perfiles");var profiles=new NdsProfilesView(session,()=>{},library);profiles.OpenAnalysis();var panel=profiles.Analysis!;Wait(panel.Started);Wait(panel.SetRomAsync(output));Wait(panel.AnalyzeAsync());Capture(profiles,"bdsp-analysis");
        C(panel.Report is {HasChanges:true},"AModIsAnalyzed "+panel.ProgressText);Wait(panel.CreateAsync());C(profiles.Entries.Count==1&&profiles.Selected is not null,"TheProfileIsSaved");Capture(profiles,"bdsp-profile");
        C(profiles.Officials.Count==0||profiles.Officials.All(o=>o.Document.Target.Family=="BDSP"),"OfficialsAreOfThisGame "+profiles.Officials.Count);
        main.Close();
    }

    /// <summary>The Move Power table of 3DS in the trainer randomizer of DS and BDSP: shown with its option, used by the preview, kept in the template and read from older ones.</summary>
    private static void Digging(BdspSession opened,string output,Action<bool,string> check)
    {
        var data=opened.Clean().Data;var view=new BdspDiggingPicker(data);
        check(view.Enabled.IsChecked==false&&view.Bans is null&&view.Boxes.Count==69&&view.Boxes.Count(b=>b.Box.IsChecked==true)==60&&view.Presets.SelectedIndex==0,"NothingIsAskedAtTheStart");
        view.Enabled.IsChecked=true;check(view.Bans=="0"&&view.Adds=="0","AllOfThemIsNoBan");
        view.Presets.SelectedIndex=1;check(view.Boxes.Count(b=>b.Box.IsChecked==true)==21&&view.Adds=="23,62,63,64,65"&&view.Share.Contains("piedras evolutivas")&&view.Share.Contains("gemas"),"GemsAndStones "+view.Share.Replace('\n',' '));
        view.Presets.SelectedIndex=2;check(view.Boxes.Count(b=>b.Box.IsChecked==true)==11&&data.Tweaks(new(){DiggingBans=view.Bans,DiggingAdds=view.Adds}).Changes.Count==59,"OnlyStones "+view.Share.Replace('\n',' '));
        view.Boxes.First(b=>b.Item.Item==0).Box.IsChecked=true;check(view.Presets.SelectedIndex==3,"OneMoreIsAChoiceOfTheirOwn");
        foreach(var (_,box) in view.Boxes)box.IsChecked=false;check(view.Share.StartsWith("Deja al menos",StringComparison.Ordinal),"NothingLeftIsExplained");
        var after=opened.Clean();after.Apply(after.PreviewTweaks(new(){DiggingBans="11,12",DiggingAdds="64"}));var again=new BdspDiggingPicker(after.Data);
        check(again.Enabled.IsChecked==true&&again.Bans=="11,12"&&again.Adds=="64"&&again.Presets.SelectedIndex==3,"ThePageShowsWhatIsApplied");
    }
    internal static void PowerTable(NdsSession opened,string output,Action<bool,string> check)
    {
        using var session=opened.Twin();        var editor=new NdsRecordEditor(session,NdsSection.Trainers);var view=new RecordEditorView(editor);var ranges=new[]{new TrainerMovePowerRange(1,50,0,91),new TrainerMovePowerRange(51,100,0,250)};
        var fields=editor.RandomOptions.SelectMany(g=>g.Fields).ToDictionary(f=>f.Key,f=>f.Value);
        check(editor is ITrainerMovePowerEditor{MovePowerOption:"CHK_MovePower"}&&!fields.Keys.Any(k=>k.StartsWith("MovePower.",StringComparison.Ordinal))&&TrainerMovePowerTable.IsDefault(editor.GetMovePowerRanges()),"TheTableReplacesTheLooseFields");
        var toggle=Tree<CheckBox>(view).FirstOrDefault(c=>c.Tag is EditorField{Key:"CHK_MovePower"}||AutomationProperties.GetName(c).StartsWith("Progressive Move Power",StringComparison.Ordinal)||c.Content is string s&&s.StartsWith("Progressive Move Power",StringComparison.Ordinal));
        var table=Tree<ProgressiveMovePowerTable>(view).SingleOrDefault();check(toggle is not null&&table is {Visibility:Visibility.Collapsed}or{IsEnabled:false},"TheTableWaitsForItsOption");
        if(toggle is not null&&table is not null){toggle.IsChecked=true;check(table.Visibility==Visibility.Visible&&table.IsEnabled&&table.Count==TrainerMovePowerTable.Default.Count,"TheOptionShowsTheTable "+table.Count);}
        editor.SetMovePowerRanges(ranges);fields["CHK_MovePower"]=fields["CHK_MovePowerGuarantee"]=1;var trainers=editor.Entries.Select(e=>e.Id).ToArray();
        var proposal=editor.Preview(fields,trainers);editor.Apply(proposal);string recipe=session.CaptureGlobal().ToJsonString();
        check(recipe.Contains("\"MaxPower\": 91")||recipe.Contains("\"MaxPower\":91"),"TheHistoryKeepsTheTable");
        string path=output+"-potencia.json";editor.ExportOptions(path,fields);var again=new NdsRecordEditor(session,NdsSection.Trainers);again.ImportOptions(path);
        check(again.GetMovePowerRanges().SequenceEqual(ranges)&&again.RandomOptions.SelectMany(g=>g.Fields).Single(f=>f.Key=="CHK_MovePower").Value==1,"TheTemplateKeepsTheTable");
        var old=System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;old.AsObject().Remove("MovePower");old["Options"]!["MovePower.0"]=33;File.WriteAllText(path,old.ToJsonString());again.ImportOptions(path);File.Delete(path);
        check(again.GetMovePowerRanges()[0].MaxPower==33&&again.GetMovePowerRanges().Skip(1).SequenceEqual(TrainerMovePowerTable.Default.Skip(1)),"AnOlderTemplateIsRead");
        bool refused=false;try{again.SetMovePowerRanges([new(1,50,0,60)]);}catch(ArgumentException){refused=true;}check(refused,"AnIncompleteTableIsRefused");
    }
    /// <summary>The option with its initial table on the untouched game: which teams it cannot serve.</summary>
    internal static void PowerDefaults(NdsSession opened)
    {
        using var session=opened.Clean();var editor=new NdsRecordEditor(session,NdsSection.Trainers);var all=editor.Entries.Select(e=>e.Id).ToArray();
        foreach(int species in new[]{0,1})foreach(int guarantee in new[]{0,1})for(int seed=0;seed<3;seed++)
        {
            var o=editor.RandomOptions.SelectMany(g=>g.Fields).ToDictionary(f=>f.Key,f=>f.Value);o["CHK_RandomPKM"]=species;o["CHK_MovePower"]=1;o["CHK_MovePowerGuarantee"]=guarantee;string text;
            try{text="ok "+editor.Preview(o,all).Changes.Count;}catch(TrainerMovePowerConflictException e){text=string.Join(" / ",e.Message.Split('\n').Select(l=>l.Length>130?l[..130]:l).Take(9));}
            Console.WriteLine($"MEDIDA {session.GameCode} especies={species} garantia={guarantee}: {text}");
        }
    }
    private static IEnumerable<T> Tree<T>(DependencyObject root) where T:DependencyObject=>Controls<T>(root);

    private static T Wait<T>(Task<T> task){Wait((Task)task);return task.GetAwaiter().GetResult();}
    private static void Wait(Task task)
    {
        var time=System.Diagnostics.Stopwatch.StartNew();while(!task.IsCompleted){if(time.Elapsed.TotalSeconds>120)throw new TimeoutException();System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.Background);Thread.Sleep(5);}
        task.GetAwaiter().GetResult();
    }
    private static IEnumerable<T> Controls<T>(DependencyObject root) where T:DependencyObject
    {
        foreach(object o in LogicalTreeHelper.GetChildren(root))if(o is DependencyObject child){if(child is T t)yield return t;foreach(var x in Controls<T>(child))yield return x;}
    }
    private static void Capture(FrameworkElement view,string name)
    {
        const int width=1280,height=900;view.Measure(new System.Windows.Size(width,height));view.Arrange(new Rect(0,0,width,height));view.UpdateLayout();
        if(Environment.GetEnvironmentVariable("PROGRESSIVE_UI_CAPTURE_DIR") is not {Length:>0} folder)return;
        var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);bitmap.Render(view);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(folder);using var file=File.Create(Path.Combine(folder,name+".png"));encoder.Save(file);
    }
}
