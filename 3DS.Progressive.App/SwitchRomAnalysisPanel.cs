using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.RomAnalysis;
using ThreeDS.Progressive.Services.Switch;
using static ThreeDS.Progressive.RomAnalysisPanel;
using Button=System.Windows.Controls.Button;
using CheckBox=System.Windows.Controls.CheckBox;
using ComboBox=System.Windows.Controls.ComboBox;
using RadioButton=System.Windows.Controls.RadioButton;
using TextBox=System.Windows.Controls.TextBox;
using UserControl=System.Windows.Controls.UserControl;

namespace ThreeDS.Progressive;

/// <summary>«Crear desde un mod» of Sword/Shield: the panel of <see cref="RomAnalysisPanel"/> for a mod folder. Nothing it reads changes.</summary>
internal sealed class SwitchRomAnalysisPanel:UserControl
{
    private readonly SwordShieldProject _project;
    private readonly string _game;
    private readonly Action<ProfileV2Document,int> _created;
    private readonly Func<string,IReadOnlyList<string>> _changed;
    private readonly TextBlock _modText=Text("Todavía no has elegido un mod."),_cleanText=Text("Comprobando el proyecto abierto…"),_progress=Text("");
    private readonly StackPanel _inputs=new(),_result=new(),_parts=new();
    private readonly RadioButton _faithful=new(){Content="Copia fiel",GroupName="mod-mode",IsChecked=true,FontWeight=FontWeights.SemiBold},_structure=new(){Content="Misma estructura",GroupName="mod-mode",FontWeight=FontWeights.SemiBold};
    private readonly Button _analyze,_cancel;
    private readonly HashSet<string> _included=[];
    private readonly Dictionary<string,TraitChoice> _choices=[];
    private TextBox? _name;
    private string? _mod,_clean;
    private SwitchRomAnalysis? _analysis;
    private CancellationTokenSource? _run;

    internal bool Working=>_run is not null;
    internal void Stop()=>_run?.Cancel();
    internal SwitchRomReport? Report {get;private set;}
    internal IReadOnlyList<SwitchTrait> Traits {get;private set;}=[];
    internal string CleanText=>_cleanText.Text;
    internal string ProgressText=>_progress.Text;
    internal Button AnalyzeButton=>_analyze;
    internal IDictionary<string,TraitChoice> Choices=>_choices;
    /// <summary>The first check of the open project; the tests wait for it.</summary>
    internal Task Started {get;}

    /// <param name="created">The profile and how many files of the mod it does not repeat in full.</param>
    /// <param name="changed">Tables of a folder that are not those of the game; only the tests replace it.</param>
    internal SwitchRomAnalysisPanel(SwordShieldProject project,Action<ProfileV2Document,int> created,Func<string,IReadOnlyList<string>>? changed=null)
    {
        _project=project;_game=SwitchProfiles.GameOf(project.Identity.TitleId);_created=created;_changed=changed??SwitchRomAnalysis.Changed;
        var root=new StackPanel{Margin=new Thickness(0,0,12,0)};
        Content=new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
        root.Children.Add(Heading("Crear un perfil desde un mod",18));
        root.Children.Add(Text("Compara un mod ya hecho de "+GameName+" con el juego limpio y crea un perfil para repetirlo cuando quieras. Sirve cualquier mod con las carpetas romfs o exefs, lo haya hecho quien lo haya hecho."));
        root.Children.Add(_inputs);
        _inputs.Children.Add(Heading("1. El mod que quieres analizar"));_inputs.Children.Add(_modText);
        var mod=new WrapPanel();_inputs.Children.Add(mod);
        Act(mod,"Elegir carpeta…",()=>{if(Folder("Carpeta del mod, o la que reúne varios") is {} f)_=Guard(()=>SetModAsync(f));});
        _inputs.Children.Add(Text("Si el mod reparte sus cambios en varias carpetas, elige la que las contiene todas. Incluye también la carpeta sdcard si usa el módulo de ejecución."));
        _inputs.Children.Add(Heading("2. El mismo juego, limpio"));_inputs.Children.Add(_cleanText);
        var clean=new WrapPanel();_inputs.Children.Add(clean);
        Act(clean,"Elegir carpeta extraída…",()=>{if(Folder("Carpeta con romfs y exefs del juego limpio") is {} f)_=Guard(()=>SetCleanAsync(f));});
        var bar=new WrapPanel{Margin=new Thickness(0,12,0,0)};root.Children.Add(bar);
        _analyze=Act(bar,"Analizar",()=>_=Guard(AnalyzeAsync),EditorPresentation.ActionRole.Primary);_analyze.IsEnabled=false;
        _cancel=Act(bar,"Cancelar",Stop,EditorPresentation.ActionRole.Tertiary);_cancel.Visibility=Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(_progress,AutomationLiveSetting.Polite);root.Children.Add(_progress);root.Children.Add(_result);
        foreach(var mode in new[]{_faithful,_structure}){mode.SetResourceReference(ForegroundProperty,"TextMain");mode.Checked+=(_,_)=>ShowParts();}
        Started=Guard(FindCleanAsync);
    }
    private string GameName=>_game=="SH"?"Pokémon Escudo":"Pokémon Espada";

    private async Task FindCleanAsync()
    {
        if((await Task.Run(()=>_changed(_project.Root))).Count==0){_clean=_project.Root;_cleanText.Text="La extracción del proyecto abierto es "+GameName+" limpio: se usa como base. Los cambios que tengas sin exportar no cuentan.";Ready();return;}
        if(AppPreferences.Load().CleanGameFolders.TryGetValue(_game,out string? folder)&&Directory.Exists(folder)&&await Task.Run(()=>Clean(folder)))
        {_clean=folder;_cleanText.Text=GameName+" limpio, el que usaste la última vez: "+folder;Ready();return;}
        _cleanText.Text="La extracción del proyecto abierto no está limpia. Elige una copia limpia de "+GameName+".";
    }
    private bool Clean(string folder)=>SwordShieldProject.Open(folder).Identity.TitleId==_project.Identity.TitleId&&_changed(folder).Count==0;
    internal async Task SetCleanAsync(string folder)
    {
        _clean=null;_cleanText.Text="Comprobando…";Ready();
        try
        {
            if(!await Task.Run(()=>Clean(folder))){_cleanText.Text="Esa carpeta no es una copia limpia de "+GameName+" 1.3.2. Elige otra.";return;}
        }
        catch{_cleanText.Text="Elige una copia limpia de "+GameName+".";throw;}
        _clean=folder;_cleanText.Text=GameName+" limpio: "+folder;Remember(_game,folder);Ready();
    }
    internal async Task SetModAsync(string folder)
    {
        _mod=null;_modText.Text="Comprobando…";Ready();
        try{var layers=await Task.Run(()=>SwitchRomAnalysis.Layers(folder));_mod=folder;_modText.Text=(layers.Count==1?"Mod: ":"Mod con "+layers.Count+" carpetas: ")+folder;Ready();}
        catch{_modText.Text="Todavía no has elegido un mod.";throw;}
    }
    private void Ready(){Report=null;_result.Children.Clear();_analyze.IsEnabled=_run is null&&_mod is not null&&_clean is not null;}
    private string? Folder(string title){var picker=new Microsoft.Win32.OpenFolderDialog{Title=title};return picker.ShowDialog(Window.GetWindow(this))==true?picker.FolderName:null;}

    private async Task<T> Work<T>(string title,Func<Action<string>,CancellationToken,T> work)
    {
        using var run=_run=new CancellationTokenSource();_inputs.IsEnabled=_result.IsEnabled=_analyze.IsEnabled=false;_cancel.Visibility=Visibility.Visible;_progress.Text=title;
        try{return await Task.Run(()=>work(m=>Dispatcher.BeginInvoke(()=>{if(_run==run)_progress.Text=m;}),run.Token),run.Token);}
        finally{_run=null;_inputs.IsEnabled=_result.IsEnabled=true;_cancel.Visibility=Visibility.Collapsed;_progress.Text="";_analyze.IsEnabled=_mod is not null&&_clean is not null;}
    }
    private async Task Guard(Func<Task> action)
    {
        if(Working)return;
        try{await action();}
        catch(OperationCanceledException){_progress.Text="Cancelado. No se creó nada.";}
        catch(Exception e)when(SwitchRomAnalysis.Expected(e)||e is UnauthorizedAccessException or ProfileV2Exception)
        {_progress.Text=e.Message;if(Window.GetWindow(this) is {} window)StudioDialog.Error(window,"Analizar un mod",e.Message);}
    }
    internal async Task AnalyzeAsync()
    {
        if(_mod is not {} mod||_clean is not {} clean)return;
        Ready();
        var (analysis,report,traits)=await Work("Analizando…",(progress,token)=>
        {
            // Its private copy of the tables is only needed to compare: what remains is in memory.
            using var a=new SwitchRomAnalysis(clean,mod,progress,token);var r=a.Run(progress,token);progress("Distinguiendo lo que caracteriza el mod de lo aleatorio…");
            return (a,r,SwitchRuleInference.Deduce(a,r));
        });
        _analysis=analysis;Report=report;Traits=traits;_included.Clear();_included.UnionWith(report.Parts.Where(p=>p.Values>0).Select(p=>p.Key));
        _choices.Clear();foreach(var t in traits)_choices[t.Key]=t.Default;
        ShowResult();
    }
    private void ShowResult()
    {
        var report=Report!;_result.Children.Clear();_result.Children.Add(Heading("3. Qué quieres repetir"));
        if(!report.HasChanges){_result.Children.Add(Text("El mod no cambia ninguna de las tablas que se pueden llevar a un perfil."));Missing(report);return;}
        foreach(string note in report.Notes)_result.Children.Add(Text(note));
        _result.Children.Add(_faithful);_result.Children.Add(Text("El perfil deja un juego limpio con los mismos valores que el mod, siempre iguales.",20));
        _result.Children.Add(_structure);_result.Children.Add(Text("El perfil conserva lo que caracteriza al mod, como los niveles o los métodos de evolución, y vuelve a sortear su parte aleatoria cada vez que lo aplicas.",20));
        (_parts.Parent as System.Windows.Controls.Panel)?.Children.Remove(_parts);_result.Children.Add(_parts);ShowParts();
        _result.Children.Add(Heading("4. Crear el perfil"));
        _name=new TextBox{Text="Perfil de un mod de "+GameName,MaxLength=120,Margin=new Thickness(0,0,0,8)};AutomationProperties.SetName(_name,"Nombre del perfil");_result.Children.Add(_name);
        var bar=new WrapPanel();_result.Children.Add(bar);Act(bar,"Crear perfil",()=>_=Guard(CreateAsync),EditorPresentation.ActionRole.Primary);
        Missing(report);
    }
    private void ShowParts()
    {
        if(Report is null)return;
        _parts.Children.Clear();bool faithful=_faithful.IsChecked==true;_parts.Margin=new Thickness(0,10,0,4);
        foreach(var p in Report.Parts.Where(p=>p.Values>0))
        {
            var card=new StackPanel();var border=new Border{Child=card,Padding=new Thickness(12,8,12,8),Margin=new Thickness(0,0,0,8),CornerRadius=new CornerRadius(6),BorderThickness=new Thickness(1)};
            border.SetResourceReference(Border.BackgroundProperty,"ListSurface");border.SetResourceReference(Border.BorderBrushProperty,"Stroke");_parts.Children.Add(border);
            if(faithful)
            {
                var box=new CheckBox{Content=p.Title+(p.Key=="runtime"?"":" · "+p.Values+(p.Values==1?" valor cambia":" valores cambian")),IsChecked=_included.Contains(p.Key)};box.SetResourceReference(ForegroundProperty,"TextMain");
                box.Checked+=(_,_)=>_included.Add(p.Key);box.Unchecked+=(_,_)=>_included.Remove(p.Key);card.Children.Add(box);
            }
            else if(Traits.FirstOrDefault(t=>t.Key==p.Key) is {} trait)
            {
                var row=new DockPanel();card.Children.Add(row);var choices=ChoiceTexts.Where(c=>c.Choice!=TraitChoice.Randomize||trait.Rule is not null).ToArray();
                var combo=new ComboBox{Width=220,VerticalAlignment=VerticalAlignment.Center};foreach(var c in choices)combo.Items.Add(c.Choice==TraitChoice.Keep?"Mantener como en el mod":c.Text);
                AutomationProperties.SetName(combo,p.Title);DockPanel.SetDock(combo,Dock.Right);row.Children.Add(combo);
                var title=Text(p.Title);title.FontWeight=FontWeights.SemiBold;title.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");title.VerticalAlignment=VerticalAlignment.Center;row.Children.Add(title);
                var detail=new StackPanel{Margin=new Thickness(0,4,0,0)};card.Children.Add(detail);
                void Detail()
                {
                    detail.Children.Clear();var choice=_choices[p.Key];if(choice==TraitChoice.Omit){detail.Children.Add(Text("Se queda como en el juego limpio."));return;}
                    if(trait.Kept.Count>0)detail.Children.Add(Text("Se mantiene: "+string.Join(" ",trait.Kept)));
                    if(trait.Rule is not {} rule)return;
                    detail.Children.Add(Text((choice==TraitChoice.Randomize?"Se vuelve a sortear: ":"También se copia: ")+char.ToLower(rule[0])+rule[1..]+". "+string.Join(" ",trait.Evidence)));
                    if(trait.Confidence!=RuleConfidence.High)detail.Children.Add(Text("No está claro que sea aleatorio: revisa si quieres mantenerlo."));
                }
                combo.SelectedIndex=Array.FindIndex(choices,c=>c.Choice==_choices[p.Key]);
                combo.SelectionChanged+=(_,_)=>{if(combo.SelectedIndex>=0){_choices[p.Key]=choices[combo.SelectedIndex].Choice;Detail();}};Detail();
            }
            if(p.Excluded.Count>0)card.Children.Add(Text(p.Excluded.Count+" sin incluir: "+string.Join(" ",p.Excluded.Take(3))+(p.Excluded.Count>3?" …":"")));
        }
    }
    private void Missing(SwitchRomReport report)
    {
        var files=report.Files.Where(f=>f.State!=AnalysisFileState.Same).ToArray();var problems=report.Parts.Where(p=>p.Values==0&&p.Excluded.Count>0).ToArray();if(files.Length==0&&problems.Length==0)return;
        var list=new StackPanel();
        foreach(var p in problems)list.Children.Add(Text(p.Title+": "+p.Excluded[0]));
        // A mod may carry thousands of graphics: one line each would hide the rest.
        foreach(var g in files.GroupBy(f=>(f.What,f.State,f.Detail)))list.Children.Add(Text(g.Key.What+" ("+g.First().Path+(g.Count()>1?" y "+(g.Count()-1)+" más":"")+"): "+(g.Key.State==AnalysisFileState.Partial?"incluido en parte. ":"no incluido. ")+g.Key.Detail));
        var expander=new Expander{Header="Lo que el perfil no puede repetir ("+(files.Length+problems.Length)+")",Content=list,Margin=new Thickness(0,14,0,0)};expander.SetResourceReference(ForegroundProperty,"TextMain");_result.Children.Add(expander);
        _result.Children.Add(Text("Un perfil no lleva modelos, textos, mapas ni código del mod. Si el mod los cambia, esa parte no se repetirá."));
    }
    internal async Task CreateAsync()
    {
        if(Report is not {} report||_analysis is not {} analysis)return;
        string name=_name!.Text.Trim();if(name.Length==0)throw new InvalidOperationException("Escribe un nombre para el perfil.");
        bool faithful=_faithful.IsChecked==true;var included=_included.ToHashSet();var choices=new Dictionary<string,TraitChoice>(_choices);var traits=Traits;var now=DateTime.UtcNow;
        var d=await Work("Creando el perfil…",(_,_)=>faithful?SwitchAnalysisProfile.Faithful(analysis,report,name,now,included):SwitchAnalysisProfile.Structure(analysis,report,traits,choices,name,now));
        _created(d,report.Files.Count(f=>f.State!=AnalysisFileState.Same));
    }
    internal void SetMode(bool faithful){_faithful.IsChecked=faithful;_structure.IsChecked=!faithful;}
    private Button Act(System.Windows.Controls.Panel panel,string title,Action action,EditorPresentation.ActionRole role=EditorPresentation.ActionRole.Secondary)
    {
        var b=new Button{Content=title,Margin=new Thickness(0,4,8,6)};b.Click+=(_,_)=>{try{action();}catch(Exception e)when(e is IOException or InvalidOperationException or UnauthorizedAccessException){_progress.Text=e.Message;}};
        EditorPresentation.StyleAction(b,role);panel.Children.Add(b);return b;
    }
}
