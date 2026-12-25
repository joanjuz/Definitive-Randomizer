using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Nds;
using ThreeDS.Progressive.Services.RomAnalysis;
using static ThreeDS.Progressive.RomAnalysisPanel;
using Button=System.Windows.Controls.Button;
using CheckBox=System.Windows.Controls.CheckBox;
using ComboBox=System.Windows.Controls.ComboBox;
using RadioButton=System.Windows.Controls.RadioButton;
using TextBox=System.Windows.Controls.TextBox;
using UserControl=System.Windows.Controls.UserControl;

namespace ThreeDS.Progressive;

/// <summary>«Crear desde una ROM» of the DS games: the panel of <see cref="RomAnalysisPanel"/> for .nds files. Nothing it reads changes.</summary>
internal sealed class NdsRomAnalysisPanel:UserControl
{
    private readonly NdsSession _project;
    // Brilliant Diamond and Shining Pearl: a mod folder over the open extraction, which is always the original game.
    private readonly Services.Bdsp.BdspSession? _bdsp;
    private readonly bool _anyBase;
    private readonly string _code,_game;
    private readonly Action<ProfileV2Document,int> _created;
    private readonly TextBlock _romText=Text(""),_cleanText=Text("Comprobando el proyecto abierto…"),_progress=Text("");
    private readonly StackPanel _inputs=new(),_result=new(),_parts=new();
    private readonly RadioButton _faithful=new(){Content="Copia fiel",GroupName="nds-mode",IsChecked=true,FontWeight=FontWeights.SemiBold},_structure=new(){Content="Misma estructura",GroupName="nds-mode",FontWeight=FontWeights.SemiBold};
    private readonly Button _analyze,_cancel;
    private readonly HashSet<string> _included=[];
    private readonly Dictionary<string,TraitChoice> _choices=[];
    private TextBox? _name;
    private string? _rom,_clean;
    private NdsRomAnalysis? _analysis;
    private CancellationTokenSource? _run;

    internal bool Working=>_run is not null;
    internal void Stop()=>_run?.Cancel();
    /// <summary>The page no longer shows it: what is running stops and both ROMs are released.</summary>
    internal void Close(){_closed=true;Stop();if(!Working)Release();}
    private bool _closed;
    private void Release(){_analysis?.Dispose();_analysis=null;}
    internal NdsRomReport? Report {get;private set;}
    internal IReadOnlyList<NdsTrait> Traits {get;private set;}=[];
    internal string CleanText=>_cleanText.Text;
    internal string ProgressText=>_progress.Text;
    internal Button AnalyzeButton=>_analyze;
    internal IDictionary<string,TraitChoice> Choices=>_choices;
    /// <summary>The first check of the open project; the tests wait for it.</summary>
    internal Task Started {get;}

    /// <param name="created">The profile and how many files of the ROM it does not repeat in full.</param>
    /// <param name="anyBase">Only the tests: the open game counts as the clean one.</param>
    internal NdsRomAnalysisPanel(NdsSession project,Action<ProfileV2Document,int> created,bool anyBase=false)
    {
        _project=project;_anyBase=anyBase;_bdsp=project as Services.Bdsp.BdspSession;_code=project.GameCode;_game=NdsProfiles.GameOf(_code);_created=created;_romText.Text=None;
        var root=new StackPanel{Margin=new Thickness(0,0,12,0)};
        Content=new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
        root.Children.Add(Heading("Crear un perfil desde "+A,18));
        root.Children.Add(Text(_bdsp is null?"Compara una ROM ya hecha de "+GameName+" con el juego limpio y crea un perfil para repetirla cuando quieras. Sirve cualquier ROM de esta misma versión, sea aleatoria o un romhack.":
            "Compara un mod ya hecho de "+GameName+" con el juego original y crea un perfil para repetirlo cuando quieras. Sirve cualquier mod de datos de la 1.3.0, hecho con este programa o con otro."));
        root.Children.Add(_inputs);
        _inputs.Children.Add(Heading("1. "+(_bdsp is null?"La ROM":"El mod")+" que quieres analizar"));_inputs.Children.Add(_romText);
        var rom=new WrapPanel();_inputs.Children.Add(rom);Act(rom,_bdsp is null?"Elegir ROM…":"Elegir carpeta del mod…",()=>{if(Pick((_bdsp is null?"ROM":"Mod")+" que quieres analizar") is {} f)_=Guard(()=>SetRomAsync(f));});
        _inputs.Children.Add(Heading("2. El mismo juego, limpio"));_inputs.Children.Add(_cleanText);
        var clean=new WrapPanel();if(_bdsp is null)_inputs.Children.Add(clean);Act(clean,"Elegir ROM limpia…",()=>{if(Pick("ROM limpia de "+GameName) is {} f)_=Guard(()=>SetCleanAsync(f));});
        var bar=new WrapPanel{Margin=new Thickness(0,12,0,0)};root.Children.Add(bar);
        _analyze=Act(bar,"Analizar",()=>_=Guard(AnalyzeAsync),EditorPresentation.ActionRole.Primary);_analyze.IsEnabled=false;
        _cancel=Act(bar,"Cancelar",Stop,EditorPresentation.ActionRole.Tertiary);_cancel.Visibility=Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(_progress,AutomationLiveSetting.Polite);root.Children.Add(_progress);root.Children.Add(_result);
        foreach(var mode in new[]{_faithful,_structure}){mode.SetResourceReference(ForegroundProperty,"TextMain");mode.Checked+=(_,_)=>ShowParts();}
        Started=Guard(FindCleanAsync);
    }
    /// <summary>The game is itself a hack: there are no fingerprints that tell its original ROM.</summary>
    private bool Hack=>_game=="BB2";
    private string GameName=>"Pokémon "+NdsProfiles.NameOf(_game);
    // «una ROM», «la ROM», «repetirla»: the mods of Switch are masculine.
    private string A=>_bdsp is null?"una ROM":"un mod";
    private string The=>_bdsp is null?"la ROM":"el mod";
    private string None=>"Todavía no has elegido "+A+".";

    private async Task FindCleanAsync()
    {
        if(_bdsp is not null){_clean=_bdsp.Files.Root;_cleanText.Text="La extracción abierta es "+GameName+" original: se usa como base. Los cambios que tengas en el proyecto no cuentan.";Ready();return;}
        if(!_project.IsRomhack||_anyBase){_clean=((NdsProject)_project).SourcePath;_cleanText.Text="La ROM del proyecto abierto es "+GameName+" limpia: se usa como base. Los cambios que tengas sin exportar no cuentan.";Ready();return;}
        if(AppPreferences.Load().CleanGameFolders.TryGetValue("NDS-"+_game,out string? file)&&File.Exists(file)&&await Task.Run(()=>NdsRomAnalysis.IsClean(file,_code)))
        {_clean=file;_cleanText.Text=GameName+" limpia, la que usaste la última vez: "+file;Ready();return;}
        _cleanText.Text=Hack?"Elige como base la ROM original de "+GameName+", sin randomizar y de la misma versión que la que analizas. La aplicación no puede distinguir una ya randomizada.":"La ROM del proyecto abierto no está limpia. Elige una ROM limpia de "+GameName+".";
    }
    internal async Task SetCleanAsync(string file)
    {
        _clean=null;_cleanText.Text="Comprobando…";Ready();
        if(!await Task.Run(()=>NdsRomAnalysis.IsClean(file,_code))){_cleanText.Text="Ese archivo no es una ROM limpia de "+GameName+", o es de otra versión. Elige otra.";return;}
        _clean=file;_cleanText.Text=(Hack?"Base elegida, que debe ser la original sin randomizar: ":GameName+" limpia: ")+file;Remember("NDS-"+_game,file);Ready();
    }
    internal async Task SetRomAsync(string file)
    {
        _rom=null;_romText.Text="Comprobando…";Ready();
        try
        {
            if(_bdsp is {} game){await Task.Run(()=>game.OpenOver(file));_rom=file;_romText.Text="Mod: "+file;Ready();return;}
            string code=await Task.Run(()=>NdsRomAnalysis.CodeOf(file));
            if(code!=_code)throw new InvalidDataException("Esa ROM es de Pokémon "+NdsProfiles.NameOf(NdsProfiles.GameOf(code))+", y el proyecto abierto es de "+GameName+".");
            _rom=file;_romText.Text="ROM: "+file;Ready();
        }
        catch{_romText.Text=None;throw;}
    }
    private void Ready(){Report=null;_result.Children.Clear();_analyze.IsEnabled=_run is null&&_rom is not null&&_clean is not null;}
    private string? Pick(string title)
    {
        if(_bdsp is not null){var folder=new Microsoft.Win32.OpenFolderDialog{Title=title};return folder.ShowDialog(Window.GetWindow(this))==true?folder.FolderName:null;}
        var picker=new Microsoft.Win32.OpenFileDialog{Title=title,Filter="ROM de Nintendo DS (*.nds)|*.nds"};return picker.ShowDialog(Window.GetWindow(this))==true?picker.FileName:null;
    }

    private async Task<T> Work<T>(string title,Func<Action<string>,CancellationToken,T> work)
    {
        using var run=_run=new CancellationTokenSource();_inputs.IsEnabled=_result.IsEnabled=_analyze.IsEnabled=false;_cancel.Visibility=Visibility.Visible;_progress.Text=title;
        try{return await Task.Run(()=>work(m=>Dispatcher.BeginInvoke(()=>{if(_run==run)_progress.Text=m;}),run.Token),run.Token);}
        finally{_run=null;_inputs.IsEnabled=_result.IsEnabled=true;_cancel.Visibility=Visibility.Collapsed;_progress.Text="";_analyze.IsEnabled=_rom is not null&&_clean is not null;if(_closed)Release();}
    }
    private async Task Guard(Func<Task> action)
    {
        if(Working)return;
        try{await action();}
        catch(OperationCanceledException){_progress.Text="Cancelado. No se creó nada.";}
        catch(Exception e)when(NdsRomAnalysis.Expected(e)||e is UnauthorizedAccessException or ProfileV2Exception)
        {_progress.Text=e.Message;if(!StudioDialog.AutomatedChecks&&Window.GetWindow(this) is {} window)StudioDialog.Error(window,"Analizar "+A,e.Message);}
    }
    internal async Task AnalyzeAsync()
    {
        if(_rom is not {} rom||_clean is not {} clean)return;
        Ready();Release();
        var (analysis,report,traits)=await Work(_bdsp is null?"Abriendo las dos ROM…":"Leyendo el mod…",(progress,token)=>
        {
            var a=_bdsp is {} game?new NdsRomAnalysis(game,rom):new NdsRomAnalysis(clean,rom,_anyBase);
            try{var r=a.Run(progress,token);progress("Distinguiendo lo que caracteriza "+The+" de lo aleatorio…");return (a,r,NdsRuleInference.Deduce(a,r));}
            catch{a.Dispose();throw;}
        });
        if(_closed){analysis.Dispose();return;}
        _analysis=analysis;Report=report;Traits=traits;_included.Clear();_included.UnionWith(report.Parts.Where(p=>p.Values>0).Select(p=>p.Key));
        _choices.Clear();foreach(var t in traits)_choices[t.Key]=t.Default;
        ShowResult();
    }
    private void ShowResult()
    {
        var report=Report!;_result.Children.Clear();_result.Children.Add(Heading("3. Qué quieres repetir"));
        if(!report.HasChanges){_result.Children.Add(Text((_bdsp is null?"La ROM":"El mod")+" no cambia ninguna de las tablas que se pueden llevar a un perfil."));Missing(report);return;}
        foreach(string note in report.Notes)_result.Children.Add(Text(note));
        _result.Children.Add(_faithful);_result.Children.Add(Text("El perfil deja un juego limpio con los mismos valores que "+The+", siempre iguales.",20));
        _result.Children.Add(_structure);_result.Children.Add(Text("El perfil conserva lo que caracteriza "+(_bdsp is null?"a la ROM":"al mod")+", como los niveles o los métodos de evolución, y vuelve a sortear cada vez lo que elijas.",20));
        (_parts.Parent as System.Windows.Controls.Panel)?.Children.Remove(_parts);_result.Children.Add(_parts);ShowParts();
        _result.Children.Add(Heading("4. Crear el perfil"));
        _name=new TextBox{Text="Perfil de "+A+" de "+GameName,MaxLength=120,Margin=new Thickness(0,0,0,8)};AutomationProperties.SetName(_name,"Nombre del perfil");_result.Children.Add(_name);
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
                var box=new CheckBox{Content=p.Title+" · "+p.Values+(p.Key=="learnsets"?p.Values==1?" Pokémon cambia":" Pokémon cambian":p.Values==1?" valor cambia":" valores cambian"),IsChecked=_included.Contains(p.Key)};box.SetResourceReference(ForegroundProperty,"TextMain");
                box.Checked+=(_,_)=>_included.Add(p.Key);box.Unchecked+=(_,_)=>_included.Remove(p.Key);card.Children.Add(box);
            }
            else if(Traits.FirstOrDefault(t=>t.Key==p.Key) is {} trait)
            {
                var row=new DockPanel();card.Children.Add(row);var choices=ChoiceTexts.Where(c=>c.Choice!=TraitChoice.Randomize||trait.Rule is not null).ToArray();
                var combo=new ComboBox{Width=220,VerticalAlignment=VerticalAlignment.Center};foreach(var c in choices)combo.Items.Add(c.Text);
                AutomationProperties.SetName(combo,p.Title);DockPanel.SetDock(combo,Dock.Right);row.Children.Add(combo);
                var title=Text(p.Title);title.FontWeight=FontWeights.SemiBold;title.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");title.VerticalAlignment=VerticalAlignment.Center;row.Children.Add(title);
                var detail=new StackPanel{Margin=new Thickness(0,4,0,0)};card.Children.Add(detail);
                void Detail()
                {
                    detail.Children.Clear();var choice=_choices[p.Key];if(choice==TraitChoice.Omit){detail.Children.Add(Text("Se queda como en el juego limpio."));return;}
                    if(trait.Kept.Count>0)detail.Children.Add(Text("Se mantiene: "+string.Join(" ",trait.Kept)));
                    if(trait.Rule is not {} rule)return;
                    detail.Children.Add(Text((choice==TraitChoice.Randomize?"Se vuelve a sortear: ":"También se copia, y puedes volver a sortearlo: ")+char.ToLower(rule[0])+rule[1..]+". "+string.Join(" ",trait.Evidence)));
                    if(trait.Confidence!=RuleConfidence.High)detail.Children.Add(Text("No parece aleatorio en "+The+": por defecto se mantiene."));
                }
                combo.SelectedIndex=Array.FindIndex(choices,c=>c.Choice==_choices[p.Key]);
                combo.SelectionChanged+=(_,_)=>{if(combo.SelectedIndex>=0){_choices[p.Key]=choices[combo.SelectedIndex].Choice;Detail();}};Detail();
            }
            if(p.Excluded.Count>0)card.Children.Add(Text((p.Excluded.Count==1?"":p.Excluded.Count+" avisos: ")+string.Join(" ",p.Excluded.Take(3))+(p.Excluded.Count>3?" …":"")));
        }
    }
    private void Missing(NdsRomReport report)
    {
        var files=report.Files.Where(f=>f.State!=AnalysisFileState.Same).ToArray();var problems=report.Parts.Where(p=>p.Values==0&&p.Excluded.Count>0).ToArray();if(files.Length==0&&problems.Length==0)return;
        var list=new StackPanel();foreach(var p in problems)list.Children.Add(Text(p.Title+": "+p.Excluded[0]));
        foreach(var g in files.GroupBy(f=>(f.What,f.State,f.Detail)))list.Children.Add(Text(g.Key.What+" ("+g.First().Path+(g.Count()>1?" y "+(g.Count()-1)+" más":"")+"): "+(g.Key.State==AnalysisFileState.Partial?"incluido en parte. ":"no incluido. ")+g.Key.Detail));
        var expander=new Expander{Header="Lo que el perfil no puede repetir ("+(files.Length+problems.Length)+")",Content=list,Margin=new Thickness(0,14,0,0)};expander.SetResourceReference(ForegroundProperty,"TextMain");_result.Children.Add(expander);
        _result.Children.Add(Text("Un perfil no lleva textos, mapas, gráficos ni código"+(_bdsp is null?" de la ROM. Si la ROM":" del mod. Si el mod")+" añade tipos, objetos, efectos o entrenadores nuevos, esa parte no se repetirá."));
    }
    internal async Task CreateAsync()
    {
        if(Report is not {} report||_analysis is not {} analysis)return;
        string name=_name!.Text.Trim();if(name.Length==0)throw new InvalidOperationException("Escribe un nombre para el perfil.");
        bool faithful=_faithful.IsChecked==true;var included=_included.ToHashSet();var choices=new Dictionary<string,TraitChoice>(_choices);var traits=Traits;var now=DateTime.UtcNow;
        var d=await Work("Creando el perfil…",(_,_)=>faithful?NdsAnalysisProfile.Faithful(analysis,report,name,now,included):NdsAnalysisProfile.Structure(analysis,report,traits,choices,name,now));
        _created(d,report.Files.Count(f=>f.State!=AnalysisFileState.Same));
    }
    internal void SetMode(bool faithful){_faithful.IsChecked=faithful;_structure.IsChecked=!faithful;}
    private Button Act(System.Windows.Controls.Panel panel,string title,Action action,EditorPresentation.ActionRole role=EditorPresentation.ActionRole.Secondary)
    {
        var b=new Button{Content=title,Margin=new Thickness(0,4,8,6)};b.Click+=(_,_)=>{try{action();}catch(Exception e)when(e is IOException or InvalidOperationException or UnauthorizedAccessException){_progress.Text=e.Message;}};
        EditorPresentation.StyleAction(b,role);panel.Children.Add(b);return b;
    }
}
