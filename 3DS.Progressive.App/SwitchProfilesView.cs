using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Switch;
using Button=System.Windows.Controls.Button;
using ListBox=System.Windows.Controls.ListBox;
using TextBox=System.Windows.Controls.TextBox;
using UserControl=System.Windows.Controls.UserControl;
using HorizontalAlignment=System.Windows.HorizontalAlignment;
using TabControl=System.Windows.Controls.TabControl;
using Panel=System.Windows.Controls.Panel;
namespace ThreeDS.Progressive;

/// <summary>
/// «Perfiles» of Sword/Shield with the layout of the 3DS profile manager: the shared profile library (switch documents of this game),
/// «Mi biblioteca» and «Oficiales» tabs, the profile detail with plan and apply, and the classic Global Template as a second tab.
/// Creating, importing or planning never changes the project: only «Aplicar al proyecto», after planning.
/// </summary>
internal sealed class SwitchProfilesView:UserControl
{
    private readonly SwordShieldProject _project;
    private readonly Action _changed;
    private readonly ProfileLibrary _library;
    private readonly string _game;
    private readonly ListBox _list=new(){BorderThickness=new Thickness(0),HorizontalContentAlignment=HorizontalAlignment.Stretch};
    private readonly ListBox _officialList=new(){BorderThickness=new Thickness(0),HorizontalContentAlignment=HorizontalAlignment.Stretch};
    private readonly TabControl _sourceTabs=new();
    private readonly ContentControl _detail=new(){HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
    private readonly TextBlock _status=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0)};
    private readonly TextBox _master=new(){MinWidth=220};
    private ProfileLibraryEntry? _selected;
    private SwitchGlobalPreview? _plan;
    private bool _syncing;
    internal bool Busy{get;private set;}
    internal TabControl Tabs{get;}
    internal TabControl SourceTabs=>_sourceTabs;
    internal IReadOnlyList<ProfileLibraryEntry> Entries{get;private set;}=[];
    internal ProfileLibraryEntry? Selected=>_selected;
    internal string StatusText=>_status.Text;

    internal SwitchProfilesView(SwordShieldProject project,UIElement classic,Action changed,ProfileLibrary? library=null)
    {
        _project=project;_changed=changed;_library=library??new ProfileLibrary(ProfileLibrary.DefaultRoot);_game=SwitchProfiles.GameOf(project.Identity.TitleId);
        SetResourceReference(BackgroundProperty,"Bg");SetResourceReference(ForegroundProperty,"TextMain");
        var root=new DockPanel{Margin=new Thickness(20,18,20,14)};Content=root;
        var header=new StackPanel{Margin=new Thickness(0,0,0,8)};DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        header.Children.Add(new TextBlock{Text="Perfiles",Style=(Style)FindResource("PageHeading")});
        header.Children.Add(Soft("Un perfil reúne las operaciones de una randomización para repetirla, compartirla o aplicarla a otra copia del juego. Crear, importar o planificar un perfil no modifica el proyecto: solo «Aplicar al proyecto», después de planificar.",0,4));
        Tabs=new TabControl{Style=(Style)FindResource("UnderlineTabControl")};root.Children.Add(Tabs);
        Tabs.Items.Add(new TabItem{Header="Mis perfiles",Style=(Style)FindResource("UnderlineTabItem"),Content=BuildLibrary()});
        var classicHost=new DockPanel();
        var note=Soft("Receta clásica: la receta Global de Espada/Escudo de versiones anteriores. Para compartir y repetir una randomización usa «Mis perfiles».",0,0);note.Margin=new Thickness(20,12,20,0);DockPanel.SetDock(note,Dock.Top);classicHost.Children.Add(note);classicHost.Children.Add(classic);
        Tabs.Items.Add(new TabItem{Header="Receta clásica (Global Template)",Style=(Style)FindResource("UnderlineTabItem"),Content=classicHost});
        Refresh();ShowDetail();
    }

    private FrameworkElement BuildLibrary()
    {
        var grid=new Grid{Margin=new Thickness(0,12,0,0)};
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(310),MinWidth=240});grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(16)});grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        grid.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var side=new DockPanel();
        var create=new WrapPanel{Margin=new Thickness(0,0,0,8)};DockPanel.SetDock(create,Dock.Top);side.Children.Add(create);
        Act(create,"Crear desde el historial",CreateFromHistory,EditorPresentation.ActionRole.Primary,"Crea un perfil con las operaciones registradas en el historial de este proyecto.");
        Act(create,"Importar…",Import,tip:"Importa un perfil de Espada/Escudo. El archivo original no cambia.");
        var folder=new DockPanel{Margin=new Thickness(0,8,0,0)};DockPanel.SetDock(folder,Dock.Bottom);side.Children.Add(folder);
        var open=Act(null,"Abrir carpeta",()=>{Directory.CreateDirectory(_library.Root);Process.Start(new ProcessStartInfo(_library.Root){UseShellExecute=true});},EditorPresentation.ActionRole.Tertiary,"Abre la carpeta de la biblioteca de perfiles.");DockPanel.SetDock(open,Dock.Right);folder.Children.Add(open);
        var where=Soft("Biblioteca: "+_library.Root,0,0);where.FontSize=11;where.TextTrimming=TextTrimming.CharacterEllipsis;where.TextWrapping=TextWrapping.NoWrap;where.ToolTip=_library.Root;where.VerticalAlignment=VerticalAlignment.Center;folder.Children.Add(where);
        side.Children.Add(_sourceTabs);AutomationProperties.SetName(_sourceTabs,"Origen de los perfiles");
        foreach(var list in new[]{_list,_officialList}){ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);list.SetResourceReference(BackgroundProperty,"ListSurface");list.SetResourceReference(ForegroundProperty,"TextMain");}
        AutomationProperties.SetName(_list,"Perfiles de la biblioteca");AutomationProperties.SetName(_officialList,"Perfiles oficiales");
        _list.SelectionChanged+=(_,_)=>{if(!_syncing&&_list.SelectedItem is ListBoxItem {Tag:ProfileLibraryEntry entry}){_selected=entry;_plan=null;ShowDetail();}};
        var mine=Panel(EditorPresentation.EmptyState(_list,"Aún no tienes perfiles de "+GameName,"Crea uno desde el historial del proyecto o importa un perfil de Espada/Escudo."));mine.Padding=new Thickness(4);mine.Margin=new Thickness(0,8,0,0);
        var official=Panel(EditorPresentation.EmptyState(_officialList,"Sin perfiles oficiales","El catálogo oficial todavía no incluye Espada/Escudo. Tus perfiles están en «Mi biblioteca»."));official.Padding=new Thickness(4);official.Margin=new Thickness(0,8,0,0);
        _sourceTabs.Items.Add(new TabItem{Header="Mi biblioteca",Style=(Style)FindResource("UnderlineTabItem"),Content=mine});
        _sourceTabs.Items.Add(new TabItem{Header="Oficiales",Style=(Style)FindResource("UnderlineTabItem"),Content=official});
        grid.Children.Add(side);Grid.SetColumn(_detail,2);grid.Children.Add(_detail);
        _status.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");Grid.SetRow(_status,1);Grid.SetColumnSpan(_status,3);grid.Children.Add(_status);
        return grid;
    }

    private string GameName=>_game=="SH"?"Escudo":"Espada";

    /// <summary>Switch profiles of this game in the shared library (3DS and DS profiles live there too and are not listed).</summary>
    internal void Refresh()
    {
        Entries=_library.List().Where(e=>e.Document is {} d&&d.Target.Platform==SwitchProfiles.Platform&&d.Target.Games.Contains(_game)).ToArray();
        _syncing=true;
        try
        {
            _list.Items.Clear();
            foreach(var e in Entries){var item=new ListBoxItem{Tag=e,Content=new StackPanel{Children={new TextBlock{Text=e.Name,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis},Soft(e.Document!.Operations.Count()+" operaciones · "+e.ModifiedUtc.ToLocalTime().ToString("g"),0,2)}}};_list.Items.Add(item);if(_selected is not null&&e.Path==_selected.Path)_list.SelectedItem=item;}
            if(_selected is not null&&!Entries.Any(e=>e.Path==_selected.Path))_selected=null;
        }
        finally{_syncing=false;}
    }

    private void ShowDetail()
    {
        if(_selected?.Document is not {} d)
        {
            var empty=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,MaxWidth=460};
            empty.Children.Add(new TextBlock{Text="Elige un perfil",FontSize=17,FontWeight=FontWeights.SemiBold});
            empty.Children.Add(Soft("Selecciona un perfil de la biblioteca para ver sus operaciones y aplicarlo a este proyecto. También puedes crearlo desde el historial o importarlo.",0,4));
            _detail.Content=Panel(empty);return;
        }
        var stack=new StackPanel();
        var title=new DockPanel();var badge=new TextBlock{Text="En la biblioteca",FontSize=11.5,VerticalAlignment=VerticalAlignment.Center};badge.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");DockPanel.SetDock(badge,Dock.Right);title.Children.Add(badge);
        title.Children.Add(new TextBlock{Text=d.Name,FontSize=20,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis});stack.Children.Add(title);
        if(!string.IsNullOrWhiteSpace(d.Description))stack.Children.Add(Soft(d.Description,0,4));
        bool fixedSeed=d.Seed.Policy==ProfileV2.Fixed;
        stack.Children.Add(Soft("Juego: "+string.Join(", ",d.Target.Games.Select(g=>g=="SH"?"Escudo":"Espada"))+" · "+(fixedSeed?"semilla fija "+d.Seed.Master:"semilla nueva en cada ejecución (dr-seed-1)"),0,6));
        var ops=new StackPanel{Margin=new Thickness(0,12,0,0)};ops.Children.Add(new TextBlock{Text="Operaciones",Style=(Style)FindResource("SectionHeading"),Margin=new Thickness(0,0,0,4)});
        foreach(var (o,i) in d.Operations.Select((o,i)=>(o,i)))ops.Children.Add(new TextBlock{Text=(i+1)+". "+o.Title,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,2,0,2)});
        stack.Children.Add(ops);
        var seed=new StackPanel{Margin=new Thickness(0,14,0,0)};seed.Children.Add(new TextBlock{Text=fixedSeed?"Semilla maestra fija del perfil":"Semilla maestra · vacía = nueva",Margin=new Thickness(0,0,0,5)});
        _master.Text=fixedSeed?d.Seed.Master??"":_master.Text;_master.IsEnabled=!fixedSeed;AutomationProperties.SetName(_master,"Semilla maestra del perfil");(_master.Parent as System.Windows.Controls.Panel)?.Children.Remove(_master);seed.Children.Add(_master);stack.Children.Add(seed);
        var actions=new WrapPanel{Margin=new Thickness(0,14,0,0)};stack.Children.Add(actions);
        Act(actions,"Planificar",()=>_ = PlanAsync(),EditorPresentation.ActionRole.Primary,"Prepara el resultado sobre una copia, sin tocar el proyecto.");
        var apply=Act(actions,"Aplicar al proyecto",Apply,EditorPresentation.ActionRole.Primary,"Aplica el plan preparado. Cada operación queda en el historial.");apply.IsEnabled=_plan is not null&&!Busy;
        Act(actions,"Exportar…",Export,tip:"Guarda una copia del perfil en otra carpeta.");
        Act(actions,"Retirar de la biblioteca…",Remove,EditorPresentation.ActionRole.Tertiary);
        if(_plan is not null)stack.Children.Add(Soft($"Plan listo: {_plan.Actions} operaciones y {_plan.Changes} cambios. Revísalo y pulsa «Aplicar al proyecto».",0,10));
        _detail.Content=Panel(new ScrollViewer{Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
    }

    private void CreateFromHistory()
    {
        var recipe=_project.CaptureGlobal();
        if(recipe["Actions"] is not System.Text.Json.Nodes.JsonArray {Count:>0})throw new InvalidOperationException("El historial de este proyecto no tiene operaciones que guardar en un perfil.");
        var doc=_library.Save(SwitchProfiles.FromRecipe(recipe,"Perfil de "+GameName,DateTime.UtcNow));
        _selected=new ProfileLibraryEntry(_library.PathOf(doc),doc,null,DateTime.UtcNow);_plan=null;Refresh();_sourceTabs.SelectedIndex=0;ShowDetail();_status.Text="Perfil creado desde el historial y guardado en la biblioteca. El proyecto no cambia.";
    }

    private void Import()
    {
        var picker=new Microsoft.Win32.OpenFileDialog{Filter="Perfil de Definitive Randomizer (*"+ProfileV2.Extension+")|*"+ProfileV2.Extension};if(picker.ShowDialog(Window.GetWindow(this))!=true)return;
        var doc=ProfileV2.Load(picker.FileName);
        if(doc.Target.Platform!=SwitchProfiles.Platform)throw new InvalidDataException("Este perfil no es de Espada/Escudo. Los perfiles de 3DS se usan desde su propio proyecto.");
        if(!doc.Target.Games.Contains(_game))throw new InvalidDataException("Este perfil es de "+(_game=="SH"?"Espada":"Escudo")+"; abre una extracción de ese juego para usarlo.");
        doc=_library.Save(doc);_selected=new ProfileLibraryEntry(_library.PathOf(doc),doc,null,DateTime.UtcNow);_plan=null;Refresh();_sourceTabs.SelectedIndex=0;ShowDetail();_status.Text="Perfil importado a la biblioteca. El archivo original no cambia.";
    }

    internal async Task PlanAsync()
    {
        if(Busy||_selected?.Document is not {} d)return;
        ulong master;try{master=d.Seed.Policy==ProfileV2.Fixed?DrSeed.Parse(d.Seed.Master!):string.IsNullOrWhiteSpace(_master.Text)?DrSeed.NewMaster():DrSeed.TryParse(_master.Text.Trim(),out ulong typed)?typed:throw new ArgumentException("Semilla maestra inválida.");}catch(ArgumentException ex){_status.Text=ex.Message;return;}
        Busy=true;_plan=null;_status.Text="Planificando sobre una copia…";
        try{_plan=await Task.Run(()=>SwitchProfiles.Preview(_project,d,master));_master.Text=DrSeed.Format(master);_status.Text="Plan preparado con la semilla maestra "+DrSeed.Format(master)+". El proyecto no ha cambiado.";}
        catch(Exception ex) when (ex is not OutOfMemoryException){_status.Text=ex.Message;StudioDialog.Error(Window.GetWindow(this),"Perfiles",ex.Message);}
        finally{Busy=false;ShowDetail();}
    }

    internal void Apply()
    {
        if(_plan is null||Busy)return;_project.ApplyGlobal(_plan);_plan=null;_changed();ShowDetail();
        _status.Text="Perfil aplicado al proyecto. Cada operación está en el historial; usa «Exportar mod…» cuando quieras generar el mod.";
    }

    private void Export()
    {
        if(_selected?.Document is not {} d)return;
        var picker=new Microsoft.Win32.SaveFileDialog{Filter="Perfil de Definitive Randomizer (*"+ProfileV2.Extension+")|*"+ProfileV2.Extension,FileName="perfil-swsh"+ProfileV2.Extension};
        if(picker.ShowDialog(Window.GetWindow(this))!=true)return;ProfileV2.Save(d,picker.FileName);_status.Text="Perfil exportado.";
    }

    private void Remove()
    {
        if(_selected is null)return;
        if(!StudioDialog.Confirm(Window.GetWindow(this),"Retirar perfil","¿Retirar «"+_selected.Name+"» de la biblioteca? El proyecto no cambia."))return;
        _library.Remove(_selected.Path);_selected=null;_plan=null;Refresh();ShowDetail();_status.Text="Perfil retirado de la biblioteca.";
    }

    private Button Act(Panel? parent,string label,Action action,EditorPresentation.ActionRole role=EditorPresentation.ActionRole.Secondary,string? tip=null)
    {
        var b=new Button{Content=label,Margin=new Thickness(0,0,8,8),ToolTip=tip};EditorPresentation.StyleAction(b,role);
        b.Click+=(_,_)=>{try{action();}catch(Exception ex) when (ex is not OutOfMemoryException){_status.Text=ex.Message;StudioDialog.Error(Window.GetWindow(this),"Perfiles",ex.Message);}};
        parent?.Children.Add(b);return b;
    }
    private static TextBlock Soft(string text,double left,double top){var t=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(left,top,0,0)};t.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");return t;}
    private static Border Panel(UIElement child){var b=new Border{Child=child,Padding=new Thickness(14)};b.SetResourceReference(StyleProperty,"EditorPanel");return b;}
}
