using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Nds;
using Button=System.Windows.Controls.Button;
using HorizontalAlignment=System.Windows.HorizontalAlignment;
using ListBox=System.Windows.Controls.ListBox;
using Panel=System.Windows.Controls.Panel;
using TextBox=System.Windows.Controls.TextBox;
using UserControl=System.Windows.Controls.UserControl;
namespace ThreeDS.Progressive;

/// <summary>
/// «Perfiles» of the DS games, with the layout of the Sword/Shield page: the shared profile library (documents of the open game), the
/// profile detail with plan and apply, and the analysis of a ROM. Only «Aplicar al proyecto», after planning, changes the project.
/// </summary>
internal sealed class NdsProfilesView:UserControl
{
    private readonly NdsProject _project;
    private readonly Action _changed;
    private readonly ProfileLibrary _library;
    private readonly string _game;
    private readonly ListBox _list=new(){BorderThickness=new Thickness(0),HorizontalContentAlignment=HorizontalAlignment.Stretch};
    private readonly ContentControl _detail=new(){HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
    private readonly TextBlock _status=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0)};
    private readonly TextBox _master=new(){MinWidth=220};
    private ProfileLibraryEntry? _selected;
    private NdsProfilePlan? _plan;
    private bool _syncing,_busy;
    internal bool Busy{get=>_busy||Analysis is {Working:true};private set=>_busy=value;}
    internal NdsRomAnalysisPanel? Analysis{get;private set;}
    internal IReadOnlyList<ProfileLibraryEntry> Entries{get;private set;}=[];
    internal ProfileLibraryEntry? Selected=>_selected;
    internal string StatusText=>_status.Text;

    internal NdsProfilesView(NdsProject project,Action changed,ProfileLibrary? library=null)
    {
        _project=project;_changed=changed;_library=library??new ProfileLibrary(ProfileLibrary.DefaultRoot);_game=NdsProfiles.GameOf(project.Identity.Profile.GameCode);
        SetResourceReference(BackgroundProperty,"Bg");SetResourceReference(ForegroundProperty,"TextMain");
        var root=new DockPanel{Margin=new Thickness(20,18,20,14)};Content=root;
        var header=new StackPanel{Margin=new Thickness(0,0,0,8)};DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        header.Children.Add(new TextBlock{Text="Perfiles",Style=(Style)FindResource("PageHeading")});
        header.Children.Add(Soft("Un perfil reúne las operaciones de una randomización para repetirla, compartirla o aplicarla a otra copia del juego. Crear, importar o planificar un perfil no modifica el proyecto: solo «Aplicar al proyecto»."));
        var grid=new Grid{Margin=new Thickness(0,12,0,0)};root.Children.Add(grid);
        grid.ColumnDefinitions.Add(new(){Width=new GridLength(310),MinWidth=240});grid.ColumnDefinitions.Add(new(){Width=new GridLength(16)});grid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        grid.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var side=new DockPanel();var create=new WrapPanel{Margin=new Thickness(0,0,0,8)};DockPanel.SetDock(create,Dock.Top);side.Children.Add(create);
        Act(create,"Crear desde el historial",CreateFromHistory,EditorPresentation.ActionRole.Primary,"Crea un perfil con las operaciones registradas en el historial de este proyecto.");
        Act(create,"Crear desde una ROM…",()=>OpenAnalysis(),tip:"Analiza una ROM ya hecha de este juego, la compara con la limpia y crea un perfil para repetirla. Solo lee la ROM.");
        Act(create,"Importar…",Import,tip:"Importa un perfil de este juego. El archivo original no cambia.");
        var folder=new DockPanel{Margin=new Thickness(0,8,0,0)};DockPanel.SetDock(folder,Dock.Bottom);side.Children.Add(folder);
        var open=Act(null,"Abrir carpeta",()=>{Directory.CreateDirectory(_library.Root);Process.Start(new ProcessStartInfo(_library.Root){UseShellExecute=true});},EditorPresentation.ActionRole.Tertiary,"Abre la carpeta de la biblioteca de perfiles.");DockPanel.SetDock(open,Dock.Right);folder.Children.Add(open);
        var where=Soft("Biblioteca: "+_library.Root);where.FontSize=11;where.TextTrimming=TextTrimming.CharacterEllipsis;where.TextWrapping=TextWrapping.NoWrap;where.ToolTip=_library.Root;where.VerticalAlignment=VerticalAlignment.Center;folder.Children.Add(where);
        ScrollViewer.SetHorizontalScrollBarVisibility(_list,ScrollBarVisibility.Disabled);_list.SetResourceReference(BackgroundProperty,"ListSurface");_list.SetResourceReference(ForegroundProperty,"TextMain");AutomationProperties.SetName(_list,"Perfiles de la biblioteca");
        _list.SelectionChanged+=(_,_)=>{if(!_syncing&&_list.SelectedItem is ListBoxItem {Tag:ProfileLibraryEntry entry}){_selected=entry;_plan=null;ShowDetail();}};
        var mine=Card(EditorPresentation.EmptyState(_list,"Aún no tienes perfiles de "+GameName,"Crea uno desde el historial del proyecto, desde una ROM ya hecha o importa un perfil."));mine.Padding=new Thickness(4);side.Children.Add(mine);
        grid.Children.Add(side);Grid.SetColumn(_detail,2);grid.Children.Add(_detail);
        _status.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");Grid.SetRow(_status,1);Grid.SetColumnSpan(_status,3);grid.Children.Add(_status);
        Unloaded+=(_,_)=>Analysis?.Close();
        Refresh();ShowDetail();
    }
    private string GameName=>NdsProfiles.NameOf(_game);

    /// <summary>Profiles of this game in the shared library; those of other games are there too and are not listed.</summary>
    internal void Refresh()
    {
        Entries=_library.List().Where(e=>e.Document is {} d&&d.Target.Platform==NdsProfiles.Platform&&d.Target.Games.Contains(_game)).ToArray();_syncing=true;
        try
        {
            _list.Items.Clear();
            foreach(var e in Entries)
            {
                var item=new ListBoxItem{Tag=e,Content=new StackPanel{Children={new TextBlock{Text=e.Name,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis},Soft(e.Document!.Operations.Count()+" operaciones")}}};
                AutomationProperties.SetName(item,"Perfil "+e.Name);_list.Items.Add(item);if(_selected?.Path==e.Path)_list.SelectedItem=item;
            }
            if(_selected is not null&&!Entries.Any(e=>e.Path==_selected.Path))_selected=null;
        }
        finally{_syncing=false;}
    }

    private void ShowDetail()
    {
        Analysis?.Close();Analysis=null;
        if(_selected?.Document is not {} d)
        {
            var empty=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,MaxWidth=460};
            empty.Children.Add(new TextBlock{Text="Elige un perfil",FontSize=17,FontWeight=FontWeights.SemiBold});empty.Children.Add(Soft("Selecciona un perfil de la biblioteca para ver sus operaciones y aplicarlo a este proyecto.",4));_detail.Content=Card(empty);return;
        }
        var stack=new StackPanel();stack.Children.Add(new TextBlock{Text=d.Name,FontSize=20,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis});
        if(!string.IsNullOrWhiteSpace(d.Description))stack.Children.Add(Soft(d.Description,4));
        bool fixedSeed=d.Seed.Policy==ProfileV2.Fixed;stack.Children.Add(Soft("Juego: "+GameName+" · "+(fixedSeed?"semilla fija "+d.Seed.Master:"semilla nueva en cada ejecución"),6));
        var ops=new StackPanel{Margin=new Thickness(0,12,0,0)};ops.Children.Add(new TextBlock{Text="Operaciones",Style=(Style)FindResource("SectionHeading"),Margin=new Thickness(0,0,0,4)});
        foreach(var (o,i) in d.Operations.Select((o,i)=>(o,i)))ops.Children.Add(new TextBlock{Text=(i+1)+". "+o.Title,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,2,0,2)});
        stack.Children.Add(ops);
        var seed=new StackPanel{Margin=new Thickness(0,14,0,0)};seed.Children.Add(new TextBlock{Text=fixedSeed?"Semilla maestra fija del perfil":"Semilla maestra · vacía = nueva",Margin=new Thickness(0,0,0,5)});
        _master.Text=fixedSeed?d.Seed.Master??"":_master.Text;_master.IsEnabled=!fixedSeed;AutomationProperties.SetName(_master,"Semilla maestra del perfil");(_master.Parent as Panel)?.Children.Remove(_master);_master.HorizontalAlignment=HorizontalAlignment.Left;seed.Children.Add(_master);stack.Children.Add(seed);
        var actions=new WrapPanel{Margin=new Thickness(0,14,0,0)};stack.Children.Add(actions);
        Act(actions,"Planificar",()=>_=PlanAsync(),EditorPresentation.ActionRole.Primary,"Prepara el resultado sobre una copia, sin tocar el proyecto.").IsEnabled=!Busy;
        Act(actions,"Aplicar al proyecto",Apply,EditorPresentation.ActionRole.Primary,"Aplica el plan preparado. Cada operación queda en el historial.").IsEnabled=_plan is not null&&!Busy;
        Act(actions,"Exportar…",Export,tip:"Guarda una copia del perfil en otra carpeta.");Act(actions,"Retirar de la biblioteca…",Remove,EditorPresentation.ActionRole.Tertiary).IsEnabled=!Busy;
        if(_plan is not null)stack.Children.Add(Soft($"Plan listo: {_plan.Operations} operaciones y {_plan.Changes} cambios. Revísalo y pulsa «Aplicar al proyecto».",10));
        _detail.Content=Card(new ScrollViewer{Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
    }

    private void CreateFromHistory()
    {
        if(Busy)return;
        if(!_project.HasChanges)throw new InvalidOperationException("El historial de este proyecto no tiene operaciones que guardar en un perfil.");
        ShowSaved(_library.Save(NdsProfiles.FromRecipe(_project.CaptureGlobal(),"Perfil de "+GameName,DateTime.UtcNow)));_status.Text="Perfil creado desde el historial y guardado en la biblioteca. El proyecto no cambia.";
    }
    /// <summary>The analysis takes the place of the detail; choosing a profile closes it.</summary>
    internal void OpenAnalysis(bool anyBase=false)
    {
        if(Busy)return;
        _selected=null;_plan=null;_syncing=true;try{_list.SelectedItem=null;}finally{_syncing=false;}
        Analysis?.Close();Analysis=new NdsRomAnalysisPanel(_project,(d,missing)=>
        {
            ShowSaved(_library.Save(d));_status.Text="Perfil creado y guardado en la biblioteca. El proyecto no cambia. Aplícalo sobre el juego sin otros cambios."+(missing>0?" "+missing+" archivos de la ROM tienen cambios que el perfil no puede repetir del todo.":"");
        },anyBase);
        _detail.Content=Card(Analysis);_status.Text="La ROM y el juego limpio solo se leen.";
    }
    private void ShowSaved(ProfileV2Document doc){_selected=new ProfileLibraryEntry(_library.PathOf(doc),doc,null,DateTime.UtcNow);_plan=null;Refresh();ShowDetail();}

    private void Import()
    {
        if(Busy)return;
        var picker=new Microsoft.Win32.OpenFileDialog{Filter="Perfil de Definitive Randomizer (*"+ProfileV2.Extension+")|*"+ProfileV2.Extension};if(picker.ShowDialog(Window.GetWindow(this))!=true)return;
        var doc=ProfileV2.Load(picker.FileName);if(doc.Target.Platform!=NdsProfiles.Platform||!doc.Target.Games.Contains(_game))throw new InvalidDataException("Este perfil no es de "+GameName+". Ábrelo desde un proyecto de su juego.");
        ShowSaved(_library.Save(doc));_status.Text="Perfil importado a la biblioteca. El archivo original no cambia.";
    }
    internal async Task PlanAsync()
    {
        if(Busy||_selected?.Document is not {} d)return;
        ulong master;try{master=d.Seed.Policy==ProfileV2.Fixed?DrSeed.Parse(d.Seed.Master!):string.IsNullOrWhiteSpace(_master.Text)?DrSeed.NewMaster():DrSeed.TryParse(_master.Text.Trim(),out ulong typed)?typed:throw new ArgumentException("Semilla no válida. Escribe una semilla de Definitive Randomizer o deja el campo vacío.");}
        catch(ArgumentException e){_status.Text=e.Message;return;}
        Busy=true;_plan=null;ShowDetail();_status.Text="Planificando sobre una copia…";
        try{_plan=await Task.Run(()=>NdsProfiles.Plan(_project,d,master));_master.Text=DrSeed.Format(master);_status.Text="Plan preparado con la semilla maestra "+DrSeed.Format(master)+". El proyecto no ha cambiado.";}
        catch(Exception ex)when(ex is not OutOfMemoryException){_status.Text=ex.Message;if(!StudioDialog.AutomatedChecks)StudioDialog.Error(Window.GetWindow(this),"Perfiles",ex.Message);}
        finally{Busy=false;ShowDetail();}
    }
    internal void Apply()
    {
        if(_plan is null||Busy)return;NdsProfiles.Apply(_project,_plan);_plan=null;_changed();ShowDetail();
        _status.Text="Perfil aplicado al proyecto. Cada operación está en el historial; exporta la ROM cuando quieras jugarla.";
    }
    private void Export()
    {
        if(_selected?.Document is not {} d)return;
        var picker=new Microsoft.Win32.SaveFileDialog{Filter="Perfil de Definitive Randomizer (*"+ProfileV2.Extension+")|*"+ProfileV2.Extension,FileName="perfil-ds"+ProfileV2.Extension};if(picker.ShowDialog(Window.GetWindow(this))!=true)return;ProfileV2.Save(d,picker.FileName);_status.Text="Perfil exportado.";
    }
    private void Remove()
    {
        if(_selected is null||!StudioDialog.Confirm(Window.GetWindow(this),"Retirar perfil","¿Retirar «"+_selected.Name+"» de la biblioteca? El proyecto no cambia."))return;
        _library.Remove(_selected.Path);_selected=null;_plan=null;Refresh();ShowDetail();_status.Text="Perfil retirado de la biblioteca.";
    }
    private Button Act(Panel? parent,string label,Action action,EditorPresentation.ActionRole role=EditorPresentation.ActionRole.Secondary,string? tip=null)
    {
        var b=new Button{Content=label,Margin=new Thickness(0,0,8,8),ToolTip=tip};EditorPresentation.StyleAction(b,role);
        b.Click+=(_,_)=>{try{action();}catch(Exception ex)when(ex is not OutOfMemoryException){_status.Text=ex.Message;if(!StudioDialog.AutomatedChecks)StudioDialog.Error(Window.GetWindow(this),"Perfiles",ex.Message);}};parent?.Children.Add(b);return b;
    }
    private static TextBlock Soft(string text,double top=0){var t=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,top,0,0)};t.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");return t;}
    private static Border Card(UIElement child){var b=new Border{Child=child,Padding=new Thickness(14)};b.SetResourceReference(StyleProperty,"EditorPanel");return b;}
}
