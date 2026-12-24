using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.RomAnalysis;
using Button=System.Windows.Controls.Button;
using CheckBox=System.Windows.Controls.CheckBox;
using ComboBox=System.Windows.Controls.ComboBox;
using Orientation=System.Windows.Controls.Orientation;
using RadioButton=System.Windows.Controls.RadioButton;
using TextBox=System.Windows.Controls.TextBox;
using UserControl=System.Windows.Controls.UserControl;

namespace ThreeDS.Progressive;

/// <summary>
/// «Crear desde una ROM»: pick a finished ROM and the clean game, compare them and create a profile that repeats it, exactly or keeping its
/// design and drawing its random part again. The ROM and the clean game are only read; the project never changes here.
/// </summary>
internal sealed class RomAnalysisPanel:UserControl
{
    private readonly GameProjectSession _project;
    private readonly string _family;
    private readonly Func<DateTime> _clock;
    private readonly Action<ProfileV2Document,IReadOnlyList<string>> _created;
    private readonly TextBlock _romText=Text(""),_cleanText=Text(""),_progress=Text("");
    private readonly CheckBox _declare=new(){Content="Es el juego limpio aunque no se reconozca (otra región o versión)",Margin=new Thickness(0,4,0,4),Visibility=Visibility.Collapsed};
    private readonly StackPanel _inputs=new(),_result=new();
    private readonly Button _analyze,_cancel;
    private readonly RadioButton _faithful=new(){Content="Copia fiel",GroupName="rom-mode",IsChecked=true,FontWeight=FontWeights.SemiBold},_structure=new(){Content="Misma estructura",GroupName="rom-mode",FontWeight=FontWeights.SemiBold};
    private readonly StackPanel _tables=new();
    private TextBox? _name;
    private GameProjectSession? _rom,_clean;
    private CleanCheck? _cleanCheck;
    private CancellationTokenSource? _run;
    private readonly HashSet<string> _included=[];
    private readonly Dictionary<string,TraitChoice> _choices=[];

    internal bool Working=>_run is not null;
    internal void Stop()=>_run?.Cancel();
    internal RomAnalysisReport? Report {get;private set;}
    internal IReadOnlyList<TableTraits> Traits {get;private set;}=[];
    internal string RomText=>_romText.Text;
    internal string CleanText=>_cleanText.Text;
    internal string ProgressText=>_progress.Text;
    internal Button AnalyzeButton=>_analyze;
    internal CheckBox Declare=>_declare;
    internal IDictionary<string,TraitChoice> Choices=>_choices;
    internal ISet<string> Included=>_included;

    internal RomAnalysisPanel(GameProjectSession project,Func<DateTime> clock,Action<ProfileV2Document,IReadOnlyList<string>> created)
    {
        _project=project;_family=CleanReference.FamilyOf(project)??throw new NotSupportedException("Este juego no admite el análisis de una ROM.");_clock=clock;_created=created;
        var root=new StackPanel{Margin=new Thickness(0,0,12,0)};
        Content=new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
        root.Children.Add(Heading("Crear un perfil desde una ROM",18));
        root.Children.Add(Text("Compara una ROM ya hecha de "+CleanReference.TextOf(_family)+" con el juego limpio y crea un perfil para repetirla cuando quieras. Sirve cualquier ROM descifrada, la haya hecho quien la haya hecho."));
        root.Children.Add(_inputs);
        _inputs.Children.Add(Heading("1. La ROM que quieres analizar"));_inputs.Children.Add(_romText);
        var rom=new WrapPanel();_inputs.Children.Add(rom);
        Act(rom,"Elegir carpeta extraída…",()=>{if(Folder("Carpeta con RomFS y ExeFS de la ROM") is {} f)_=Guard(()=>SetRomAsync(f));});
        Act(rom,"Extraer un .3ds o .cxi…",()=>_=Guard(async()=>{if(await ExtractAsync() is {} f)await SetRomAsync(f);}));
        Act(rom,"Usar el proyecto abierto",()=>_=Guard(()=>SetRomAsync(_project.ProjectRoot)),EditorPresentation.ActionRole.Tertiary);
        _inputs.Children.Add(Heading("2. El mismo juego, limpio"));_inputs.Children.Add(_cleanText);_inputs.Children.Add(_declare);
        _declare.SetResourceReference(ForegroundProperty,"TextMain");_declare.Checked+=(_,_)=>Ready();_declare.Unchecked+=(_,_)=>Ready();
        var clean=new WrapPanel();_inputs.Children.Add(clean);
        Act(clean,"Elegir carpeta extraída…",()=>{if(Folder("Carpeta con RomFS y ExeFS del juego limpio") is {} f)_=Guard(()=>SetCleanAsync(f));});
        Act(clean,"Extraer un .3ds o .cxi…",()=>_=Guard(async()=>{if(await ExtractAsync() is {} f)await SetCleanAsync(f);}));
        var bar=new WrapPanel{Margin=new Thickness(0,12,0,0)};root.Children.Add(bar);
        _analyze=Act(bar,"Analizar",()=>_=Guard(AnalyzeAsync),EditorPresentation.ActionRole.Primary);_analyze.IsEnabled=false;
        _cancel=Act(bar,"Cancelar",()=>_run?.Cancel(),EditorPresentation.ActionRole.Tertiary);_cancel.Visibility=Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(_progress,AutomationLiveSetting.Polite);root.Children.Add(_progress);root.Children.Add(_result);
        foreach(var mode in new[]{_faithful,_structure}){mode.SetResourceReference(ForegroundProperty,"TextMain");mode.Checked+=(_,_)=>ShowTables();}
        _romText.Text="Todavía no has elegido una ROM.";_cleanText.Text="Comprobando el proyecto abierto…";
        Started=Guard(FindCleanAsync);
    }
    /// <summary>The first check of the open project; the tests wait for it.</summary>
    internal Task Started {get;}

    // ---- inputs ------------------------------------------------------------------------------------------------------------

    /// <summary>The open project when it is clean; otherwise the clean game used the last time.</summary>
    private async Task FindCleanAsync()
    {
        var own=await Task.Run(()=>CleanReference.Check(_project));
        if(own.IsClean){Clean(_project,own,"El proyecto abierto es "+own.GameName+" limpio: se usa como base.");return;}
        string? game=own.Game;
        if(game is not null&&AppPreferences.Load().CleanGameFolders.TryGetValue(game,out string? folder)&&Directory.Exists(folder))
        {
            var (session,check)=await Task.Run(()=>{var s=Open(folder);return(s,CleanReference.Check(s));});
            if(check.IsClean){Clean(session,check,check.GameName+" limpio, el que usaste la última vez: "+folder);return;}
        }
        _cleanText.Text=own.State==CleanState.Modified?"El proyecto abierto es "+own.GameName+" con cambios, así que no sirve de base. Elige una copia limpia del juego.":_project.GameConfiguration.Limits.Expanded?"El juego lleva USUM Expansion. Elige como base una copia de ese mismo mod sin randomizar, de la misma versión, y confirma que está limpia.":"No se reconoce el proyecto abierto como un juego limpio. Elige una copia limpia.";
    }
    /// <summary>The base and the ROM are of the open project's family: the profile is for it.</summary>
    private void Same(GameProjectSession s){if(CleanReference.FamilyOf(s)!=_family)throw new InvalidDataException("La carpeta no es de "+CleanReference.TextOf(_family)+".");}
    private static GameProjectSession Open(string folder)=>GameProjectSession.Open(folder,recoverInterruptedSave:false);
    private void Clean(GameProjectSession session,CleanCheck check,string text){_clean=session;_cleanCheck=check;_cleanText.Text=text;_declare.Visibility=check.State==CleanState.Unknown?Visibility.Visible:Visibility.Collapsed;Ready();}
    internal async Task SetCleanAsync(string folder)
    {
        _cleanText.Text="Comprobando…";_clean=null;Ready();
        (GameProjectSession Session,CleanCheck Check) read;
        try{read=await Task.Run(()=>{var s=Open(folder);Same(s);return(s,CleanReference.Check(s));});}
        catch{_cleanText.Text="Elige una copia limpia del juego.";throw;}
        var (session,check)=read;
        if(check.State==CleanState.Modified){_cleanText.Text="Esa copia de "+check.GameName+" no está limpia: "+check.Changed.Count+" tablas tienen cambios. Elige otra.";return;}
        Clean(session,check,check.IsClean?check.GameName+" limpio: "+folder:(session.GameConfiguration.Limits.Expanded?check.GameName+". Confirma que es el mod sin randomizar: ":"No se reconoce esta versión del juego: ")+folder);
        if(check.IsClean)Remember(check.Game!,folder);
    }
    internal static void Remember(string game,string folder)
    {
        try{var p=AppPreferences.Load();p.CleanGameFolders[game]=folder;p.Save();}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException){}// Only a convenience.
    }
    internal async Task SetRomAsync(string folder)
    {
        _romText.Text="Comprobando…";_rom=null;Ready();
        try
        {
            var (session,check)=await Task.Run(()=>{var s=Open(folder);Same(s);return(s,CleanReference.Check(s));});
            _rom=session;_romText.Text=(check.Game is null?CleanReference.TextOf(_family)+" (título sin identificar)":check.GameName)+(check.IsClean?" sin cambios en las tablas que se analizan":"")+": "+folder;Ready();
        }
        catch{_romText.Text="Todavía no has elegido una ROM.";throw;}
    }
    private void Ready(){Report=null;_result.Children.Clear();_analyze.IsEnabled=_run is null&&_rom is not null&&_clean is not null&&(_cleanCheck!.IsClean||_declare.IsChecked==true);}
    private string? Folder(string title){var picker=new Microsoft.Win32.OpenFolderDialog{Title=title};return picker.ShowDialog(Window.GetWindow(this))==true?picker.FolderName:null;}
    /// <summary>Extracts a ROM to a new folder the user chooses: it stays there as a normal extraction.</summary>
    private async Task<string?> ExtractAsync()
    {
        var file=new Microsoft.Win32.OpenFileDialog{Title="ROM descifrada o reconstruida",Filter="CXI / 3DS|*.cxi;*.3ds|Todos los archivos|*.*"};
        if(file.ShowDialog(Window.GetWindow(this))!=true||Folder("Carpeta donde se creará la extracción (unos 2 GB)") is not {} parent)return null;
        string target=Path.Combine(parent,Path.GetFileNameWithoutExtension(file.FileName)+"_extraido");
        if(Directory.Exists(target))throw new InvalidOperationException("Ya existe la carpeta "+target+".");
        await Work("Extrayendo la ROM…",(report,token)=>new GameRomExtractionService(_project.ProjectRoot).ExtractAsync(file.FileName,target,token));
        return target;
    }

    // ---- work --------------------------------------------------------------------------------------------------------------

    private async Task<T> Work<T>(string title,Func<Action<string>,CancellationToken,Task<T>> work)
    {
        using var run=_run=new CancellationTokenSource();_inputs.IsEnabled=_result.IsEnabled=_analyze.IsEnabled=false;_cancel.Visibility=Visibility.Visible;_progress.Text=title;
        try{return await Task.Run(()=>work(m=>Dispatcher.BeginInvoke(()=>{if(_run==run)_progress.Text=m;}),run.Token),run.Token);}
        finally{_run=null;_inputs.IsEnabled=_result.IsEnabled=true;_cancel.Visibility=Visibility.Collapsed;_progress.Text="";_analyze.IsEnabled=_rom is not null&&_clean is not null&&(_cleanCheck!.IsClean||_declare.IsChecked==true);}
    }
    private async Task Guard(Func<Task> action)
    {
        if(Working)return;
        try{await action();}
        catch(OperationCanceledException){_progress.Text="Cancelado. No se creó nada.";}
        catch(Exception e)when(e is IOException or InvalidDataException or InvalidOperationException or ArgumentException or NotSupportedException or UnauthorizedAccessException or IndexOutOfRangeException)
        {_progress.Text=e.Message;if(Window.GetWindow(this) is {} window)StudioDialog.Error(window,"Analizar una ROM",e.Message);}
    }
    internal async Task AnalyzeAsync()
    {
        if(_rom is null||_clean is null)return;
        var rom=_rom;var clean=_clean;bool declared=_declare.IsChecked==true;Ready();
        var (report,traits)=await Work("Analizando…",(progress,token)=>
        {
            var r=RomAnalyzer.Run(clean,rom,declared,progress,token);progress("Distinguiendo lo que caracteriza la ROM de lo aleatorio…");
            return Task.FromResult((r,RuleInference.Deduce(r,clean,rom)));
        });
        Report=report;Traits=traits;_included.Clear();_included.UnionWith(report.Tables.Where(t=>t.Records>0).Select(t=>t.Table.Key));
        _choices.Clear();foreach(var t in traits)_choices[t.Table]=t.Default;
        ShowResult();
    }
    private void ShowResult()
    {
        var report=Report!;_result.Children.Clear();
        _result.Children.Add(Heading("3. Qué quieres repetir"));
        if(!report.HasChanges){_result.Children.Add(Text("La ROM no cambia ninguna de las tablas que se pueden llevar a un perfil."));Missing(report);return;}
        foreach(string note in report.Notes)_result.Children.Add(Text(note));
        _result.Children.Add(_faithful);_result.Children.Add(Text("El perfil deja un juego limpio con los mismos valores que la ROM, siempre iguales.",20));
        _result.Children.Add(_structure);_result.Children.Add(Text("El perfil conserva lo que caracteriza a la ROM, como los niveles o los métodos de evolución, y vuelve a sortear su parte aleatoria cada vez que lo aplicas.",20));
        (_tables.Parent as System.Windows.Controls.Panel)?.Children.Remove(_tables);_result.Children.Add(_tables);ShowTables();
        _result.Children.Add(Heading("4. Crear el perfil"));
        _name=new TextBox{Text="Perfil de una ROM de "+report.GameName,MaxLength=120,Margin=new Thickness(0,0,0,8)};AutomationProperties.SetName(_name,"Nombre del perfil");_result.Children.Add(_name);
        var bar=new WrapPanel();_result.Children.Add(bar);
        Act(bar,"Crear perfil",()=>_=Guard(CreateAsync),EditorPresentation.ActionRole.Primary);
        if(_rom!.History.Read().Entries.Count>0&&_rom.ProjectRoot!=_project.ProjectRoot)
        {
            Act(bar,"Usar su historial",UseHistory);
            _result.Children.Add(Text("Esta ROM conserva su historial de Definitive Randomizer. Un perfil creado desde él lleva las operaciones originales, sin deducir nada."));
        }
        Missing(report);
    }
    internal static readonly (TraitChoice Choice,string Text)[] ChoiceTexts=[(TraitChoice.Keep,"Mantener como en la ROM"),(TraitChoice.Randomize,"Randomizar"),(TraitChoice.Omit,"No incluir")];
    private void ShowTables()
    {
        if(Report is null)return;
        _tables.Children.Clear();bool faithful=_faithful.IsChecked==true;_tables.Margin=new Thickness(0,10,0,4);
        foreach(var t in Report.Tables.Where(t=>t.Records>0))
        {
            string key=t.Table.Key;var card=new StackPanel();
            var border=new Border{Child=card,Padding=new Thickness(12,8,12,8),Margin=new Thickness(0,0,0,8),CornerRadius=new CornerRadius(6),BorderThickness=new Thickness(1)};
            border.SetResourceReference(Border.BackgroundProperty,"ListSurface");border.SetResourceReference(Border.BorderBrushProperty,"Stroke");_tables.Children.Add(border);
            string count=t.Changes.Fields+(t.Changes.Fields==1?" valor cambia":" valores cambian");
            if(faithful)
            {
                var box=new CheckBox{Content=t.Table.Title+" · "+count,IsChecked=_included.Contains(key)};box.SetResourceReference(ForegroundProperty,"TextMain");
                box.Checked+=(_,_)=>_included.Add(key);box.Unchecked+=(_,_)=>_included.Remove(key);card.Children.Add(box);
            }
            else if(Traits.FirstOrDefault(x=>x.Table==key) is {} trait)
            {
                var row=new DockPanel();card.Children.Add(row);
                var choices=ChoiceTexts.Where(c=>c.Choice!=TraitChoice.Randomize||trait.Rule is not null).ToArray();
                var combo=new ComboBox{Width=220,VerticalAlignment=VerticalAlignment.Center};foreach(var c in choices)combo.Items.Add(c.Text);
                AutomationProperties.SetName(combo,t.Table.Title);DockPanel.SetDock(combo,Dock.Right);row.Children.Add(combo);
                var title=Text(t.Table.Title);title.FontWeight=FontWeights.SemiBold;title.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");title.VerticalAlignment=VerticalAlignment.Center;row.Children.Add(title);
                var detail=new StackPanel{Margin=new Thickness(0,4,0,0)};card.Children.Add(detail);
                void Detail()
                {
                    detail.Children.Clear();var choice=_choices[key];
                    if(choice==TraitChoice.Omit){detail.Children.Add(Text("Se queda como en el juego limpio."));return;}
                    bool draw=choice==TraitChoice.Randomize;
                    if(trait.Kept.Count>0)detail.Children.Add(Text("Se mantiene: "+string.Join(" ",trait.Kept)));
                    if(trait.Rule is {} rule)
                    {
                        detail.Children.Add(Text((draw?"Se vuelve a sortear: ":"También se copia: ")+char.ToLower(rule.Title[0])+rule.Title[1..]+". "+string.Join(" ",rule.Evidence)));
                        if(rule.Confidence!=RuleConfidence.High)detail.Children.Add(Text(rule.Confidence==RuleConfidence.Medium?"No está claro que sea aleatorio: revisa si quieres mantenerlo.":"En la ROM no parece aleatorio."));
                    }
                }
                combo.SelectedIndex=Array.FindIndex(choices,c=>c.Choice==_choices[key]);
                combo.SelectionChanged+=(_,_)=>{if(combo.SelectedIndex>=0){_choices[key]=choices[combo.SelectedIndex].Choice;Detail();}};
                Detail();
            }
            if(t.Excluded.Count>0)card.Children.Add(Text(t.Excluded.Count+" sin incluir: "+string.Join(" ",t.Excluded.Take(3))+(t.Excluded.Count>3?" …":"")));
        }
    }
    private void Missing(RomAnalysisReport report)
    {
        var files=report.Files.Where(f=>f.State!=AnalysisFileState.Same).ToArray();var problems=report.Tables.Where(t=>t.Problem is not null||t.Records==0&&t.Excluded.Count>0).ToArray();
        if(files.Length==0&&problems.Length==0)return;
        var list=new StackPanel();
        foreach(var t in problems)list.Children.Add(Text(t.Table.Title+": "+(t.Problem??t.Excluded.Count+" registros con cambios que el juego limpio no admite. "+t.Excluded[0])));
        foreach(var f in files)list.Children.Add(Text(f.What+" ("+f.Path+"): "+(f.State==AnalysisFileState.Partial?"incluido en parte. ":"no incluido. ")+f.Detail));
        var expander=new Expander{Header="Lo que el perfil no puede repetir ("+(files.Length+problems.Length)+")",Content=list,Margin=new Thickness(0,14,0,0)};
        expander.SetResourceReference(ForegroundProperty,"TextMain");_result.Children.Add(expander);
        _result.Children.Add(Text("Un perfil no lleva modelos, textos, mapas ni código de la ROM, porque son contenido del juego. Si la ROM los cambia, esa parte no se repetirá."));
    }
    internal async Task CreateAsync()
    {
        if(Report is not {} report||_clean is not {} clean)return;
        string name=_name!.Text.Trim();if(name.Length==0)throw new InvalidOperationException("Escribe un nombre para el perfil.");
        bool faithful=_faithful.IsChecked==true;var included=_included.ToHashSet();var choices=new Dictionary<string,TraitChoice>(_choices);var traits=Traits;var now=_clock();
        var d=await Work("Creando el perfil…",(progress,token)=>Task.FromResult(faithful?AnalysisProfile.Faithful(report,name,now,included):AnalysisProfile.Structure(report,clean,traits,choices,name,now,progress,token)));
        var notes=new List<string>{"Aplícalo sobre un juego limpio de "+report.GameName+": sobre una copia ya modificada se rechaza."};
        int missing=report.Files.Count(f=>f.State!=AnalysisFileState.Same);if(missing>0)notes.Add(missing+" archivos de la ROM tienen cambios que el perfil no puede repetir del todo.");
        _created(d,notes);
    }
    internal void SetMode(bool faithful){_faithful.IsChecked=faithful;_structure.IsChecked=!faithful;}
    private void UseHistory()
    {
        var result=ProfileV2FromHistory.FromProject(_rom!.History,new(_clock(),Name:_name!.Text.Trim() is {Length:>0} n?n:"Perfil de una ROM"));
        _created(result.Document,result.Notes.Concat(result.Diagnostics.Where(x=>!x.Informational).Select(x=>x.Message)).ToArray());
    }

    // ---- presentation ------------------------------------------------------------------------------------------------------

    internal static TextBlock Text(string text,double indent=0)
    {var t=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(indent,2,0,4)};t.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");return t;}
    internal static TextBlock Heading(string text,double size=15)
    {var t=new TextBlock{Text=text,FontSize=size,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,size>15?0:14,0,4)};t.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");return t;}
    private Button Act(System.Windows.Controls.Panel panel,string title,Action action,EditorPresentation.ActionRole role=EditorPresentation.ActionRole.Secondary)
    {
        var b=new Button{Content=title,Margin=new Thickness(0,4,8,6)};
        b.Click+=(_,_)=>{try{action();}catch(Exception e)when(e is IOException or InvalidOperationException or UnauthorizedAccessException){_progress.Text=e.Message;}};
        EditorPresentation.StyleAction(b,role);panel.Children.Add(b);return b;
    }
}
