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
    private readonly NdsSession _project;
    private readonly Action _changed;
    private readonly ProfileLibrary _library;
    private readonly string _game;
    private readonly ListBox _list=new(){BorderThickness=new Thickness(0),HorizontalContentAlignment=HorizontalAlignment.Stretch};
    private readonly ContentControl _detail=new(){HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
    private readonly TextBlock _status=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0)};
    private readonly TextBox _master=new(){MinWidth=220};
    private readonly ListBox _officialList=new(){BorderThickness=new Thickness(0),HorizontalContentAlignment=HorizontalAlignment.Stretch};
    private readonly System.Windows.Controls.TabControl _sourceTabs;
    private readonly OfficialCatalogState _catalog;
    private OfficialSelection? _official;
    private ProfileLibraryEntry? _selected;
    private NdsProfilePlan? _plan;
    private bool _syncing,_busy;
    internal bool Busy{get=>_busy||Analysis is {Working:true};private set=>_busy=value;}
    internal NdsRomAnalysisPanel? Analysis{get;private set;}
    internal IReadOnlyList<ProfileLibraryEntry> Entries{get;private set;}=[];
    internal ProfileLibraryEntry? Selected=>_selected;
    internal IReadOnlyList<OfficialSelection> Officials{get;private set;}=[];
    internal OfficialSelection? CurrentOfficial=>_official;
    internal System.Windows.Controls.TabControl SourceTabs=>_sourceTabs;
    private ProfileV2Document? Document=>_official?.Document??_selected?.Document;
    internal string StatusText=>_status.Text;

    internal NdsProfilesView(NdsSession project,Action changed,ProfileLibrary? library=null,OfficialCatalogState? officialCatalog=null)
    {
        _project=project;_changed=changed;_catalog=officialCatalog??OfficialCatalogResources.Current;_library=library??new ProfileLibrary(ProfileLibrary.DefaultRoot);_game=NdsProfiles.GameOf(project.GameCode);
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
        bool mods=project is Services.Bdsp.BdspSession;Act(create,mods?"Crear desde un mod…":"Crear desde una ROM…",()=>OpenAnalysis(),tip:mods?"Analiza un mod ya hecho de este juego, lo compara con el original y crea un perfil para repetirlo. Solo lee el mod.":"Analiza una ROM ya hecha de este juego, la compara con la limpia y crea un perfil para repetirla. Solo lee la ROM.");
        Act(create,"Importar…",Import,tip:"Importa un perfil de este juego. El archivo original no cambia.");
        var folder=new DockPanel{Margin=new Thickness(0,8,0,0)};DockPanel.SetDock(folder,Dock.Bottom);side.Children.Add(folder);
        var open=Act(null,"Abrir carpeta",()=>{Directory.CreateDirectory(_library.Root);Process.Start(new ProcessStartInfo(_library.Root){UseShellExecute=true});},EditorPresentation.ActionRole.Tertiary,"Abre la carpeta de la biblioteca de perfiles.");DockPanel.SetDock(open,Dock.Right);folder.Children.Add(open);
        var where=Soft("Biblioteca: "+_library.Root);where.FontSize=11;where.TextTrimming=TextTrimming.CharacterEllipsis;where.TextWrapping=TextWrapping.NoWrap;where.ToolTip=_library.Root;where.VerticalAlignment=VerticalAlignment.Center;folder.Children.Add(where);
        AutomationProperties.SetName(_list,"Perfiles de la biblioteca");
        _list.SelectionChanged+=(_,_)=>{if(!_syncing&&_list.SelectedItem is ListBoxItem {Tag:ProfileLibraryEntry entry}){_official=null;_selected=entry;_plan=null;Clear(_officialList);ShowDetail();}};
        AutomationProperties.SetName(_officialList,"Perfiles oficiales");
        _officialList.SelectionChanged+=(_,_)=>{if(!_syncing&&_officialList.SelectedItem is ListBoxItem {Tag:OfficialSelection s})ShowOfficial(s);};
        _sourceTabs=ProfileSourceTabs.Create(this,_list,"Crea uno desde el historial del proyecto, desde "+(mods?"un mod ya hecho":"una ROM ya hecha")+" o importa un perfil.",_officialList,_catalog.Catalog is null?"El catálogo oficial no está disponible ("+_catalog.Code+").":null);side.Children.Add(_sourceTabs);
        grid.Children.Add(side);Grid.SetColumn(_detail,2);grid.Children.Add(_detail);
        _status.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");Grid.SetRow(_status,1);Grid.SetColumnSpan(_status,3);grid.Children.Add(_status);
        Unloaded+=(_,_)=>Analysis?.Close();
        FillOfficials();Refresh();ShowDetail();
    }
    private string GameName=>NdsProfiles.NameOf(_game);

    /// <summary>Profiles of this game in the shared library; those of other games are there too and are not listed.</summary>
    internal void Refresh()
    {
        Entries=_library.List().Where(e=>e.Document is {} d&&NdsProfiles.IsFor(d,_game)).ToArray();_syncing=true;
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

    private void Clear(ListBox list){_syncing=true;try{list.SelectedItem=null;}finally{_syncing=false;}}
    private void FillOfficials()
    {
        Officials=OfficialsOf(_catalog,_game);_officialList.Items.Clear();
        foreach(var s in Officials)_officialList.Items.Add(OfficialItem(s));
    }
    /// <summary>The official profiles of a DS game with their default selection, and their list item; the Batch page shows the same ones.</summary>
    internal static IReadOnlyList<OfficialSelection> OfficialsOf(OfficialCatalogState state,string game)
    {
        var list=new List<OfficialSelection>();
        if(state.Catalog is {} catalog)foreach(var p in catalog.Manifest.Profiles.Where(p=>p.Families.Any(f=>f.Family==NdsProfiles.OfficialFamily(game))))try{list.Add(NdsProfiles.Select(catalog,p.Key,game,[]));}catch(OfficialCatalogException){}
        return list;
    }
    internal static ListBoxItem OfficialItem(OfficialSelection s)
    {
        var item=new ListBoxItem{Tag=s,Content=new StackPanel{Margin=new Thickness(2,4,2,4),Children={new TextBlock{Text=s.Profile.Name+" ("+s.Profile.Key+")",FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis},Soft(s.Selection.Count+" operaciones · "+(s.Reduced?"reducido":"completo"))}}};
        AutomationProperties.SetName(item,"Perfil oficial "+s.Profile.Name);return item;
    }
    /// <summary>Shows an official profile, read-only, with the operations of its add-ons.</summary>
    internal void ShowOfficial(OfficialSelection s)
    {
        if(Busy)return;
        if(_official?.Profile.Key!=s.Profile.Key)_master.Text="";
        _official=s;_selected=null;_plan=null;Clear(_list);_sourceTabs.SelectedIndex=1;ShowDetail();
        _status.Text="Perfil oficial «"+s.Profile.Name+"»"+(s.Addons.Count>0?" con "+string.Join(", ",s.Addons.Select(k=>s.Profile.Addons.First(a=>a.Key==k).Name)):"")+". El proyecto no cambia hasta que lo planifiques y apliques.";
    }
    /// <summary>Chooses the add-ons of the official profile shown; a refused combination keeps the selection as it was.</summary>
    internal void SetAddons(IReadOnlyCollection<string> addons)
    {
        if(Busy||_official is not {} s||_catalog.Catalog is not {} catalog)return;
        try{ShowOfficial(NdsProfiles.Select(catalog,s.Profile.Key,_game,addons));}
        catch(OfficialCatalogException e){ShowDetail();_status.Text="No se puede usar esa combinación: "+e.Message;}
    }
    /// <summary>State, warnings and add-ons of an official profile of a DS game.</summary>
    internal static void OfficialCards(StackPanel stack,OfficialSelection s,string game,bool enabled,Action<string[]> choose)
    {
        foreach(string w in s.Warnings){var warning=new TextBlock{Text="⚠  "+w,FontSize=12.5,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,0)};AutomationProperties.SetName(warning,w);stack.Children.Add(warning);}
        void Heading(string title){var t=new TextBlock{Text=title,Margin=new Thickness(0,14,0,4)};t.SetResourceReference(StyleProperty,"SectionHeading");stack.Children.Add(t);}
        Heading("Estado en "+NdsProfiles.NameOf(game));
        stack.Children.Add(new TextBlock{Text=s.Reduced?"Reducido: en este juego le faltan piezas del perfil.":"Completo: incluye todas las piezas del perfil.",TextWrapping=TextWrapping.Wrap});
        foreach(string m in s.Family.Missing)stack.Children.Add(Soft("• Falta: "+m,2));
        var addons=s.Profile.Addons.Where(a=>a.Families.Contains(NdsProfiles.OfficialFamily(game))).ToArray();if(addons.Length==0)return;
        Heading("Complementos");
        foreach(var a in addons)
        {
            string key=a.Key;var box=new System.Windows.Controls.CheckBox{Content=a.Name,IsChecked=s.Addons.Contains(key),IsEnabled=enabled,Margin=new Thickness(0,6,0,2)};AutomationProperties.SetName(box,"Complemento "+a.Name);
            box.Click+=(_,_)=>choose(box.IsChecked==true?[..s.Addons,key]:[..s.Addons.Where(k=>k!=key)]);stack.Children.Add(box);
            foreach(string w in a.Warnings)stack.Children.Add(Soft(w,1));
        }
    }
    internal void DuplicateOfficial()
    {
        if(_official is not {} s||Busy)return;
        ShowSaved(_library.Save(NdsProfiles.CopyOf(s,DateTime.UtcNow)));_status.Text="Copia guardada en tu biblioteca con las operaciones elegidas. El perfil oficial no cambia.";
    }

    private void ShowDetail()
    {
        Analysis?.Close();Analysis=null;_sourceTabs.IsEnabled=!Busy;
        if(Document is not {} d)
        {
            var empty=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,MaxWidth=460};
            empty.Children.Add(new TextBlock{Text="Elige un perfil",FontSize=17,FontWeight=FontWeights.SemiBold});empty.Children.Add(Soft("Selecciona un perfil de tu biblioteca o uno oficial para ver sus operaciones y aplicarlo a este proyecto.",4));_detail.Content=Card(empty);return;
        }
        var stack=new StackPanel();var title=new DockPanel();var badge=Soft(_official is null?"En la biblioteca":"Oficial · solo lectura");badge.FontSize=11.5;badge.VerticalAlignment=VerticalAlignment.Center;DockPanel.SetDock(badge,Dock.Right);title.Children.Add(badge);
        title.Children.Add(new TextBlock{Text=d.Name,FontSize=20,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis});stack.Children.Add(title);
        if(!string.IsNullOrWhiteSpace(d.Description))stack.Children.Add(Soft(d.Description,4));
        bool fixedSeed=d.Seed.Policy==ProfileV2.Fixed;stack.Children.Add(Soft("Juego: "+GameName+" · "+(fixedSeed?"semilla fija "+d.Seed.Master:"semilla nueva en cada ejecución"),6));
        if(_official is not null)OfficialCards(stack,_official,_game,!Busy,SetAddons);
        var ops=new StackPanel{Margin=new Thickness(0,12,0,0)};ops.Children.Add(new TextBlock{Text="Operaciones",Style=(Style)FindResource("SectionHeading"),Margin=new Thickness(0,0,0,4)});
        foreach(var (o,i) in d.Operations.Where(o=>_official is null||_official.Selection.Contains(o.Id)).Select((o,i)=>(o,i)))ops.Children.Add(new TextBlock{Text=(i+1)+". "+o.Title,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,2,0,2)});
        stack.Children.Add(ops);
        var seed=new StackPanel{Margin=new Thickness(0,14,0,0)};seed.Children.Add(new TextBlock{Text=fixedSeed?"Semilla maestra fija del perfil":"Semilla maestra · vacía = nueva",Margin=new Thickness(0,0,0,5)});
        _master.Text=fixedSeed?d.Seed.Master??"":_master.Text;_master.IsEnabled=!fixedSeed;AutomationProperties.SetName(_master,"Semilla maestra del perfil");(_master.Parent as Panel)?.Children.Remove(_master);_master.HorizontalAlignment=HorizontalAlignment.Left;seed.Children.Add(_master);stack.Children.Add(seed);
        var actions=new WrapPanel{Margin=new Thickness(0,14,0,0)};stack.Children.Add(actions);
        Act(actions,"Planificar",()=>_=PlanAsync(),EditorPresentation.ActionRole.Primary,"Prepara el resultado sobre una copia, sin tocar el proyecto.").IsEnabled=!Busy;
        Act(actions,"Aplicar al proyecto",Apply,EditorPresentation.ActionRole.Primary,"Aplica el plan preparado. Cada operación queda en el historial.").IsEnabled=_plan is not null&&!Busy;
        if(_official is not null)Act(actions,"Duplicar para editar",DuplicateOfficial,tip:"Guarda en tu biblioteca una copia con las operaciones y los complementos elegidos. El perfil oficial no cambia.").IsEnabled=!Busy;
        Act(actions,"Exportar…",Export,tip:"Guarda una copia del perfil en otra carpeta.");
        if(_official is null)Act(actions,"Retirar de la biblioteca…",Remove,EditorPresentation.ActionRole.Tertiary).IsEnabled=!Busy;
        if(_plan is not null)stack.Children.Add(Soft($"Plan listo: {_plan.Operations} operaciones y {_plan.Changes} cambios. Revísalo y pulsa «Aplicar al proyecto».",10));
        if(_plan is {Levels.Count:>0})stack.Children.Add(Soft("Nivel más alto de cada jefe con este plan:\n"+string.Join("\n",_plan.Levels.Select(l=>"• "+l)),8));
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
        _selected=null;_official=null;_plan=null;Clear(_list);Clear(_officialList);
        Analysis?.Close();Analysis=new NdsRomAnalysisPanel(_project,(d,missing)=>
        {
            ShowSaved(_library.Save(d));_status.Text="Perfil creado y guardado en la biblioteca. El proyecto no cambia. Aplícalo sobre el juego sin otros cambios."+(missing>0?" "+missing+" archivos "+(_project.Output=="ROM"?"de la ROM":"del mod")+" tienen cambios que el perfil no puede repetir del todo.":"");
        },anyBase);
        _detail.Content=Card(Analysis);_status.Text=(_project is Services.Bdsp.BdspSession?"El mod":"La ROM")+" y el juego limpio solo se leen.";
    }
    private void ShowSaved(ProfileV2Document doc){_official=null;Clear(_officialList);_sourceTabs.SelectedIndex=0;_selected=new ProfileLibraryEntry(_library.PathOf(doc),doc,null,DateTime.UtcNow);_plan=null;Refresh();ShowDetail();}

    private void Import()
    {
        if(Busy)return;
        var picker=new Microsoft.Win32.OpenFileDialog{Filter="Perfil de Definitive Randomizer (*"+ProfileV2.Extension+")|*"+ProfileV2.Extension};if(picker.ShowDialog(Window.GetWindow(this))!=true)return;
        var doc=ProfileV2.Load(picker.FileName);if(!NdsProfiles.IsFor(doc,_game))throw new InvalidDataException("Este perfil no es de "+GameName+". Ábrelo desde un proyecto de su juego.");
        ShowSaved(_library.Save(doc));_status.Text="Perfil importado a la biblioteca. El archivo original no cambia.";
    }
    internal async Task PlanAsync()
    {
        if(Busy||Document is not {} d)return;var selection=_official?.Selection;
        ulong master;try{master=d.Seed.Policy==ProfileV2.Fixed?DrSeed.Parse(d.Seed.Master!):string.IsNullOrWhiteSpace(_master.Text)?DrSeed.NewMaster():DrSeed.TryParse(_master.Text.Trim(),out ulong typed)?typed:throw new ArgumentException("Semilla no válida. Escribe una semilla de Definitive Randomizer o deja el campo vacío.");}
        catch(ArgumentException e){_status.Text=e.Message;return;}
        Busy=true;_plan=null;ShowDetail();_status.Text="Planificando sobre una copia…";
        try{_plan=await Task.Run(()=>NdsProfiles.Plan(_project,d,master,selection));_master.Text=DrSeed.Format(master);_status.Text="Plan preparado con la semilla maestra "+DrSeed.Format(master)+". El proyecto no ha cambiado.";}
        catch(Exception ex)when(ex is not OutOfMemoryException){_status.Text=ex.Message;if(!StudioDialog.AutomatedChecks)StudioDialog.Error(Window.GetWindow(this),"Perfiles",ex.Message);}
        finally{Busy=false;ShowDetail();}
    }
    internal void Apply()
    {
        if(_plan is null||Busy)return;NdsProfiles.Apply(_project,_plan);_plan=null;_changed();ShowDetail();
        _status.Text="Perfil aplicado al proyecto. Cada operación está en el historial; exporta "+(_project.Output=="ROM"?"la ROM cuando quieras jugarla.":"el mod cuando quieras jugarlo.")+"";
    }
    private void Export()
    {
        if(Document is not {} d)return;
        var picker=new Microsoft.Win32.SaveFileDialog{Filter="Perfil de Definitive Randomizer (*"+ProfileV2.Extension+")|*"+ProfileV2.Extension,FileName=(_project.Output=="ROM"?"perfil-ds":"perfil-bdsp")+ProfileV2.Extension};if(picker.ShowDialog(Window.GetWindow(this))!=true)return;ProfileV2.Save(d,picker.FileName);_status.Text="Perfil exportado.";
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
