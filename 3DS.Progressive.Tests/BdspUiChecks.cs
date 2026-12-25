using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using pk3DS.Core.BDSP;
using ThreeDS.Progressive;
using ThreeDS.Progressive.Services.ProjectDetection;
using Button=System.Windows.Controls.Button;
using CheckBox=System.Windows.Controls.CheckBox;
using ComboBox=System.Windows.Controls.ComboBox;
using TextBox=System.Windows.Controls.TextBox;

/// <summary>Workspace of Brilliant Diamond and Shining Pearl, rendered off-screen.</summary>
internal static class BdspUiChecks
{
    private static readonly string[] Routes=["Home","Encounters","Trainers","Starters","Pokemon","Moves","Items"];
    internal static void Run(Action<bool,string> check)
    {
        var view=new BdspWorkspaceView(new Window(),null,[..Enumerable.Range(0,494).Select(i=>"Especie "+i)]);
        check(view.PaletteEntries("BDSP").Count==Routes.Length&&view.CurrentRoute=="Home","BdspUi_SectionsAreInTheSidebar");
        check(Controls<Button>(view).Single(b=>b.Content as string=="Generar mod…").IsEnabled==false,"BdspUi_WithoutAGameNothingIsGenerated");
        // Every option of the engine can be reached and changed from the interface.
        var touched=new HashSet<string>();var properties=typeof(BdspOptions).GetProperties(BindingFlags.Public|BindingFlags.Instance);
        foreach(string route in Routes)
        {
            view.Navigate(route);Capture(view,"bdsp-"+route.ToLowerInvariant());
            check(Controls<FrameworkElement>(view).Where(e=>e is Button or CheckBox or ComboBox or TextBox).All(e=>AutomationProperties.GetName(e).Length>0),"BdspUi_EveryControlHasAName_"+route);
            for(int pass=0;pass<2;pass++)
            {
                int count=Controls<FrameworkElement>(view).Count(e=>e is CheckBox or ComboBox or TextBox);
                for(int i=0;i<count;i++)
                {
                    var control=Controls<FrameworkElement>(view).Where(e=>e is CheckBox or ComboBox or TextBox).ElementAtOrDefault(i);if(control is null)break;var before=view.Options;
                    switch(control)
                    {
                        case CheckBox c:c.IsChecked=c.IsChecked!=true;c.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));break;
                        case ComboBox c when c.Items.Count>1:c.SelectedIndex=c.SelectedIndex==1?2%c.Items.Count:1;break;
                        case TextBox t when AutomationProperties.GetName(t)!="Semilla":t.Text="77";break;
                    }
                    foreach(var p in properties)if(!Equals(p.GetValue(before),p.GetValue(view.Options)))touched.Add(p.Name);
                }
            }
        }
        check(properties.All(p=>touched.Contains(p.Name)),"BdspUi_EveryOptionIsInTheInterface "+string.Join(",",properties.Select(p=>p.Name).Except(touched)));
        string temp=Path.Combine(Path.GetTempPath(),"bdsp-ui-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try
        {
            string file=Path.Combine(temp,"r.json");File.WriteAllText(file,new BdspRecipe(1,"x",99,BdspChecks.Everything).Save());
            check(view.LoadRecipeFrom(file)&&view.SeedText=="99"&&view.Options.Machines,"BdspUi_ARecipeSetsOptionsAndSeed");
            File.WriteAllText(file,"{}");check(!view.LoadRecipeFrom(file)&&view.SeedText=="99","BdspUi_ABadRecipeChangesNothing");
            string game=Path.Combine(temp,"juego"),table=Path.Combine(game,"RomFS/Data/StreamingAssets/AssetAssistant/Pml/personal_masterdatas");Directory.CreateDirectory(Path.GetDirectoryName(table)!);File.WriteAllBytes(table,[1]);
            check(ProjectDetector.Detect(game) is{Status:DetectionStatus.Incomplete,Kind:DetectedKind.BdspExtraction},"BdspUi_WithoutExeFsItIsIncomplete");
            Directory.CreateDirectory(Path.Combine(game,"ExeFS"));byte[] nso=new byte[0x100];"NSO0"u8.CopyTo(nso);File.WriteAllBytes(Path.Combine(game,"ExeFS/main"),nso);
            check(ProjectDetector.Detect(game) is{Status:DetectionStatus.Unsupported} other&&other.Message.Contains("1.3.0"),"BdspUi_AnotherVersionIsRefused");
            Convert.FromHexString(BdspGame.Pearl.BuildId).CopyTo(nso,0x40);File.WriteAllBytes(Path.Combine(game,"ExeFS/main"),nso);
            check(ProjectDetector.Detect(game).Status==DetectionStatus.Unsupported,"BdspUi_ChangedDataAreRefused");
        }
        finally{Directory.Delete(temp,true);}
    }

    /// <summary><c>--bdsp-ui-probe</c>: opens the real extraction like a dropped folder and generates a mod from the workspace.</summary>
    internal static void Probe(string root,string output,Action<bool,string> check)
    {
        var main=new MainWindow();var opened=Wait(main.OpenPathAsync(root));check(opened.Opened&&main.BdspWorkspace?.Project is not null,"BdspUiReal_TheFolderOpens "+opened.Message);
        var view=main.BdspWorkspace!;Capture(view,"bdsp-real-home");view.SeedText="5";
        check(!Wait(view.ExportToAsync(output))&&!Directory.Exists(output),"BdspUiReal_WithoutChangesNothingIsWritten "+view.StatusText);
        string recipe=output+".json";File.WriteAllText(recipe,new BdspRecipe(1,"x",5,BdspChecks.Everything).Save());
        try{check(view.LoadRecipeFrom(recipe),"BdspUiReal_RecipeLoads");}finally{File.Delete(recipe);}
        check(Wait(view.ExportToAsync(output)),"BdspUiReal_TheModIsWritten "+view.StatusText.Split('\n')[0]);
        var saved=BdspRecipe.Load(File.ReadAllText(Path.Combine(output,BdspRecipe.FileName)));string other=output+"-2";
        check(view.LoadRecipeFrom(Path.Combine(output,BdspRecipe.FileName))&&saved.Seed==5&&Wait(view.ExportToAsync(other))&&Sums(output)==Sums(other),"BdspUiReal_TheSavedRecipeRepeatsTheMod");
        check(!Wait(view.ExportToAsync(output)),"BdspUiReal_AnExistingModIsNeverOverwritten");
        check(!Wait(view.ExportToAsync(Path.Combine(root,"mod")))&&!Directory.Exists(Path.Combine(root,"mod")),"BdspUiReal_NothingIsWrittenInTheExtraction");
        main.Close();
    }

    private static string Sums(string folder)=>string.Join("|",Directory.EnumerateFiles(folder,"*",SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(f=>Path.GetRelativePath(folder,f)+Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))));
    private static T Wait<T>(Task<T> task)
    {
        var time=System.Diagnostics.Stopwatch.StartNew();while(!task.IsCompleted){if(time.Elapsed.TotalSeconds>120)throw new TimeoutException();System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.Background);Thread.Sleep(5);}
        return task.GetAwaiter().GetResult();
    }
    private static IEnumerable<T> Controls<T>(DependencyObject root) where T:DependencyObject
    {
        foreach(object o in LogicalTreeHelper.GetChildren(root))if(o is DependencyObject child){if(child is T t)yield return t;foreach(var x in Controls<T>(child))yield return x;}
    }
    private static void Capture(FrameworkElement view,string name)
    {
        const int width=1180,height=900;view.Measure(new System.Windows.Size(width,height));view.Arrange(new Rect(0,0,width,height));view.UpdateLayout();
        if(Environment.GetEnvironmentVariable("PROGRESSIVE_UI_CAPTURE_DIR") is not {Length:>0} folder)return;
        var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);bitmap.Render(view);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(folder);using var file=File.Create(Path.Combine(folder,name+".png"));encoder.Save(file);
    }
}
