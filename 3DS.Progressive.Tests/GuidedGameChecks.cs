using System.IO;
using System.Reflection;
using pk3DS.Core.NDS;
using pk3DS.Core.NX;
using ThreeDS.Progressive;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Bdsp;
using ThreeDS.Progressive.Services.Nds;
using ThreeDS.Progressive.Services.Switch;

/// <summary>The guided randomization on a real DS game, Sword/Shield, Brilliant Diamond or Shining Pearl: every section, its window and its recipe.</summary>
internal static class GuidedGameChecks
{
    internal static void Run(string path,Action<bool,string> check)
    {
        if(path.EndsWith(".nds",StringComparison.OrdinalIgnoreCase)||pk3DS.Core.BDSP.BdspProject.LooksLike(path))
        {
            NdsSession Open()=>path.EndsWith(".nds",StringComparison.OrdinalIgnoreCase)?NdsProject.Open(path,false):BdspSession.Open(path,null);
            int[] All(NdsSession p)=>[..Enum.GetValues<NdsSection>().Where(s=>s!=NdsSection.Learnsets&&p.SectionProblem(s) is null).SelectMany(p.Read).Select(c=>c.Value),..p.ReadAllLearnsets().SelectMany(l=>l.Value).SelectMany(m=>new[]{m.Move,m.Level})];
            using var project=Open();Whole(new NdsGuidedPlan(project),project.Game+": ",check);var now=All(project);
            using var again=Open();again.ApplyGlobal(project.CaptureGlobal(),newSeeds:false);check(All(again).SequenceEqual(now),project.Game+": la receta repite el randomizado guiado");
            using var other=Open();Window(new NdsGuidedPlan(other),other.Game+": ",check);return;
        }
        int[] Every(SwordShieldProject p)=>[..Enum.GetValues<SwordShieldDataSection>().Where(s=>s!=SwordShieldDataSection.Learnsets).SelectMany(s=>p.ReadData(s)).Select(c=>c.Value),..p.ReadAllLearnsets().SelectMany(l=>l.Value).SelectMany(m=>new[]{m.Move,m.Level}),
            ..p.ReadWorld(true).Concat(p.ReadWorld(false)).Select(c=>c.Value),..p.Entries.SelectMany(e=>e.Values)];
        var sword=SwordShieldProject.Open(path);Whole(new SwitchGuidedPlan(sword),"Espada: ",check);var made=Every(sword);
        var repeated=SwordShieldProject.Open(path);repeated.ApplyGlobal(repeated.PreviewGlobal(sword.CaptureGlobal(),default,true));check(Every(repeated).SequenceEqual(made),"Espada: la receta repite el randomizado guiado");
        Window(new SwitchGuidedPlan(SwordShieldProject.Open(path)),"Espada: ",check);
    }

    private static void Whole(SessionGuidedPlan plan,string title,Action<bool,string> check)
    {
        check(plan.Choices.Count>=13&&plan.Choices.All(c=>c.Module.Title.Length>0&&c.Module.Description.Length>0),$"{title}{plan.Choices.Count} secciones: {string.Join(", ",plan.Choices.Select(c=>c.Module.Title))}");
        foreach(var choice in plan.Choices)
        {
            choice.Selected=true;plan.Initialize(choice.Module.Key);
            if(choice.Module.Key=="Personal")foreach(string k in new[]{"Stats","Types","Abilities","Items"})if(choice.Values.ContainsKey(k))choice.Values[k]=1;
            check(choice.Groups!.Count>0&&plan.Acts(choice),$"{title}{choice.Module.Title}: {choice.Values.Count} opciones");
        }
        int before=plan.Operations;var done=plan.Run();
        foreach(var step in done)check(step.Problem is null&&step.Changes>0,$"{title}{step.Title}: {step.Changes} cambios {step.Problem}");
        check(done.Count==plan.Choices.Count&&plan.Operations-before==done.Count,title+"cada sección es una operación del historial");
    }

    /// <summary>The same through the window, off-screen: two sections, going back, the summary and applying.</summary>
    private static void Window(SessionGuidedPlan plan,string title,Action<bool,string> check)
    {
        Exception? failed=null;var thread=new Thread(()=>
        {
            try
            {
                StudioDialog.AutomatedChecks=true;var app=new App();app.InitializeComponent();
                var window=new GuidedRandomizationWindow(plan);int applied=0;window.Applied+=()=>applied++;
                string Text(string name)=>((System.Windows.Controls.TextBlock)Field(window,name)).Text;object Next()=>((System.Windows.Controls.Button)Field(window,"_next")).Content;
                window.NextAsync().GetAwaiter().GetResult();check(Text("_status").Contains("al menos una"),title+"sin secciones no avanza");
                plan.Get("Wild").Selected=true;plan.Get("Moves").Selected=true;window.NextAsync().GetAwaiter().GetResult();check(Text("_heading")=="Movimientos",title+"el primer paso es Movimientos");
                window.NextAsync().GetAwaiter().GetResult();check(Text("_heading")=="Encuentros",title+"el segundo es Encuentros");
                var inputs=(Dictionary<string,System.Windows.FrameworkElement>)Field(window,"_inputs");((System.Windows.Controls.CheckBox)inputs["Progressive"]).IsChecked=true;
                window.NextAsync().GetAwaiter().GetResult();check(Text("_heading").Contains("rangos BST"),title+"BST progresivo pide sus rangos: "+Text("_status"));
                window.BackAsync().GetAwaiter().GetResult();check(((System.Windows.Controls.CheckBox)((Dictionary<string,System.Windows.FrameworkElement>)Field(window,"_inputs"))["Progressive"]).IsChecked==true,title+"volver atrás conserva lo elegido");
                window.NextAsync().GetAwaiter().GetResult();window.NextAsync().GetAwaiter().GetResult();check(Text("_heading").StartsWith("Revisa",StringComparison.Ordinal)&&(string)Next()=="Aplicar al proyecto"&&plan.Operations==0,title+"el resumen no aplica nada: "+Text("_status"));
                window.NextAsync().GetAwaiter().GetResult();check(applied==1&&plan.Operations==2&&(string)Next()=="Cerrar",title+"aplica las dos secciones: "+Text("_position")+" "+Text("_status"));
            }
            catch(Exception e){failed=e;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failed is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failed).Throw();
    }
    private static object Field(object from,string name)=>from.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(from)!;
}
