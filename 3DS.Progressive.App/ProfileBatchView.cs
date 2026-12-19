using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using ThreeDS.Progressive.Services;
using Brush=System.Windows.Media.Brush;
using Button=System.Windows.Controls.Button;
using CheckBox=System.Windows.Controls.CheckBox;
using HorizontalAlignment=System.Windows.HorizontalAlignment;
using ListBox=System.Windows.Controls.ListBox;
using ProgressBar=System.Windows.Controls.ProgressBar;
using RadioButton=System.Windows.Controls.RadioButton;
using TabControl=System.Windows.Controls.TabControl;
using TextBox=System.Windows.Controls.TextBox;
using UserControl=System.Windows.Controls.UserControl;

namespace ThreeDS.Progressive;

/// <summary>
/// Batch ROM Builder section: the profile-based Batch (P1.6) and, in its own tab, the classic Global Template Batch exactly as before.
/// </summary>
internal sealed class BatchHubView : UserControl
{
    internal TabControl Tabs {get;}
    internal ProfileBatchView Profiles {get;}
    internal BatchRomBuilderView Classic {get;}
    private readonly TabItem _profileTab,_classicTab;
    private bool _reverting;
    internal BatchHubView(GameProjectSession project,BatchRomBuilderView classic,ProfileLibrary? library=null,ProfileExecutorRegistry? executors=null,ProfileBatch.RebuildRom? rebuild=null)
    {
        Classic=classic;Profiles=new ProfileBatchView(project,library,executors,rebuild){OtherBusy=()=>classic.Busy};
        SetResourceReference(BackgroundProperty,"Bg");
        Tabs=new TabControl{Style=(Style)FindResource("UnderlineTabControl"),Margin=new Thickness(0,6,0,0)};
        Tabs.Items.Add(_profileTab=new TabItem{Header="Desde un perfil",Style=(Style)FindResource("UnderlineTabItem"),Content=Profiles});
        Tabs.Items.Add(_classicTab=new TabItem{Header="Receta clásica (Global Template)",Style=(Style)FindResource("UnderlineTabItem"),Content=classic});
        // While a batch generates, its tab stays in front: its progress and «Cancelar» are always in view, and the other tab cannot start
        // another generation. The other tab is disabled and any selection of it (keyboard, code) is reverted.
        Profiles.RunningChanged+=running=>_classicTab.IsEnabled=!running;
        Tabs.SelectionChanged+=(_,e)=>
        {
            if(!ReferenceEquals(e.Source,Tabs)||_reverting)return;
            var locked=Profiles.Running?_profileTab:classic.Busy?_classicTab:null;
            if(locked is null||ReferenceEquals(Tabs.SelectedItem,locked))return;
            _reverting=true;
            try{Tabs.SelectedItem=locked;}
            finally{_reverting=false;}
            if(Profiles.Running)Profiles.Notice("Hay un lote en curso: la receta clásica estará disponible cuando termine o lo canceles.");
        };
        Content=Tabs;
    }
    internal bool ConfirmLeave()=>Profiles.ConfirmLeave();
}

/// <summary>
/// Profile-based Batch: choose a profile of the library (or import one), its operations, how many ROMs and how seeds are used, plan the
/// batch, then build it. Planning reads the project and writes nothing; building works on one isolated copy per ROM through
/// <see cref="ProfileBatch"/> (which runs the existing <see cref="ProfileRunner"/>). The source project never changes.
/// </summary>
internal sealed class ProfileBatchView : UserControl
{
    private readonly GameProjectSession _project;
    private readonly ProfileLibrary _library;
    private readonly ProfileBatch _engine;
    private readonly ListBox _list=new(){BorderThickness=new Thickness(0),HorizontalContentAlignment=HorizontalAlignment.Stretch};
    private readonly StackPanel _profileInfo=new(),_operations=new(),_planList=new(),_results=new();
    private readonly TextBlock _status=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0)},_planHeadline=new(){TextWrapping=TextWrapping.Wrap,FontWeight=FontWeights.SemiBold},
        _selectionText=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,0)},_seedHelp=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,6)},
        _overallLabel=new(){Text="Lote · esperando",FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,6)},_romLabel=new(){Text="ROM actual · esperando",Margin=new Thickness(0,10,0,6)},
        _step=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0)};
    private readonly TextBox _count=new(){Text="3",MinHeight=34},_master=new(){MinHeight=34},_only=new(){MinHeight=34},_destination=new(){MinHeight=34},_baseName=new(){Text="Perfil_Randomized",MinHeight=34};
    private readonly RadioButton _seedsProfile=new(){Content="Semillas del perfil",IsChecked=true,Margin=new Thickness(0,2,16,2)},
        _seedsNew=new(){Content="Nuevas semillas, mismas reglas",Margin=new Thickness(0,2,0,2)};
    private readonly CheckBox _trimmed=new(){Content="Trimmed .3DS (reducir tamaño)",Margin=new Thickness(0,8,0,4)},_keep=new(){Content="Conservar también el proyecto extraído de cada ROM",Margin=new Thickness(0,0,0,4)};
    private readonly ProgressBar _overall,_rom;
    private Button? _planButton,_buildButton,_cancelButton;
    private FrameworkElement? _settings;

    private ProfileV2Document? _doc;
    private string _origin="";
    // P2.2-J: the official catalog of this build, its profiles for the open project, and the official selection chosen (null for a user profile).
    private readonly OfficialCatalogState _catalog;
    private readonly ListBox _officialList=new(){BorderThickness=new Thickness(0),HorizontalContentAlignment=HorizontalAlignment.Stretch,MaxHeight=220};
    private IReadOnlyList<OfficialSelection> _officials=[];
    private OfficialSelection? _official;
    private HashSet<string> _selection=new(StringComparer.Ordinal);
    private ProfileBatchPlan? _plan;
    private CancellationTokenSource? _run;
    private IReadOnlyDictionary<int,string>? _repeatOf;
    private bool _syncing,_planning;
    /// <summary>Every change of the batch's configuration counts here: a plan applies only to the configuration it was made for.</summary>
    private int _version,_planVersion=-1;

    internal ProfileV2Document? Current=>_doc;
    internal ProfileBatchPlan? LastPlan=>_plan;
    internal ProfileBatchResult? LastResult {get;private set;}
    internal IReadOnlySet<string> Selection=>_selection;
    internal IReadOnlyList<OfficialSelection> Officials=>_officials;
    internal OfficialSelection? CurrentOfficial=>_official;
    internal string StatusText=>_status.Text;
    internal bool Running=>_run is not null;
    internal Button? BuildButton=>_buildButton;
    internal Button? CancelButton=>_cancelButton;
    internal void CancelRun()=>_run?.Cancel();
    internal TextBox CountBox=>_count;
    internal TextBox MasterBox=>_master;
    internal TextBox OnlyBox=>_only;
    internal TextBox DestinationBox=>_destination;
    internal TextBox BaseNameBox=>_baseName;
    internal RadioButton NewSeeds=>_seedsNew;
    internal TextBlock PlanHeadline=>_planHeadline;
    internal bool Planning=>_planning;
    /// <summary>True while another generation (the classic Batch) runs: this one does not start.</summary>
    internal Func<bool>? OtherBusy {get;init;}
    /// <summary>Raised when a generation starts (true) and when it ends (false).</summary>
    internal event Action<bool>? RunningChanged;
    internal void Notice(string text)=>_status.Text=text;

    internal ProfileBatchView(GameProjectSession project,ProfileLibrary? library=null,ProfileExecutorRegistry? executors=null,ProfileBatch.RebuildRom? rebuild=null,
        OfficialCatalogState? officialCatalog=null)
    {
        _project=project;_catalog=officialCatalog??OfficialCatalogResources.Current;_library=library??new ProfileLibrary(ProfileLibrary.DefaultRoot);_engine=new ProfileBatch(project,executors,null,rebuild);
        _overall=Bar();_rom=Bar();
        SetResourceReference(BackgroundProperty,"Bg");
        foreach(var t in new[]{_status,_selectionText,_seedHelp,_step})t.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");
        foreach(var t in new[]{_planHeadline,_overallLabel,_romLabel})t.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");
        _destination.Text=Path.Combine(Directory.GetParent(project.ProjectRoot)?.FullName??project.ProjectRoot,Path.GetFileName(project.ProjectRoot)+"_BatchROMs");

        var root=new DockPanel{Margin=new Thickness(20,14,20,14)};Content=root;
        var header=new StackPanel{Margin=new Thickness(0,0,0,8)};DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        header.Children.Add(new TextBlock{Text="Batch desde un perfil",Style=(Style)FindResource("PageHeading")});
        header.Children.Add(Soft("Genera varias ROMs .3ds aplicando un perfil a copias independientes del proyecto. Cada ROM tiene su propia semilla, derivada de la semilla del lote, y todas se pueden volver a generar con el informe del lote. El proyecto de origen no cambia.",0,4));

        var grid=new Grid();root.Children.Add(grid);
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(250),MinWidth=200});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(16)});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        grid.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});

        // Left: the profile.
        var side=new DockPanel();grid.Children.Add(side);
        var sideActions=new WrapPanel{Margin=new Thickness(0,0,0,8)};DockPanel.SetDock(sideActions,Dock.Top);side.Children.Add(sideActions);
        Act(sideActions,"Importar…",Import,tip:"Usa un perfil, un Global Template o un historial exportado sin guardarlo en la biblioteca. El archivo no cambia.");
        Act(sideActions,"Repetir un lote…",RepeatBatch,tip:"Carga el informe de un lote anterior: mismo perfil, operaciones, número de ROMs y semillas.");
        Act(sideActions,"Actualizar",Refresh,EditorPresentation.ActionRole.Tertiary);
        ScrollViewer.SetHorizontalScrollBarVisibility(_list,ScrollBarVisibility.Disabled);
        _list.SetResourceReference(BackgroundProperty,"ListSurface");_list.SetResourceReference(ForegroundProperty,"TextMain");
        AutomationProperties.SetName(_list,"Perfiles de la biblioteca para el lote");
        _list.SelectionChanged+=(_,_)=>{if(!_syncing&&_list.SelectedItem is ListBoxItem {Tag:ProfileLibraryEntry {Document:{} d}})Show(d,"library");};
        // P2.2-J: the official profiles of this project, above the library (read-only; the add-ons are chosen in the «Perfil» card).
        var officials=new StackPanel{Margin=new Thickness(0,0,0,8)};DockPanel.SetDock(officials,Dock.Top);side.Children.Add(officials);
        officials.Children.Add(Caption("Oficiales"));
        _officialList.SetResourceReference(BackgroundProperty,"ListSurface");_officialList.SetResourceReference(ForegroundProperty,"TextMain");
        ScrollViewer.SetHorizontalScrollBarVisibility(_officialList,ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(_officialList,"Perfiles oficiales para el lote");
        _officialList.SelectionChanged+=(_,_)=>{if(!_syncing&&_officialList.SelectedItem is ListBoxItem {Tag:OfficialSelection o})ShowOfficial(o);};
        var officialPanel=Panel(_officialList);officialPanel.Padding=new Thickness(4);officials.Children.Add(officialPanel);
        officials.Children.Add(Caption("Biblioteca"));
        var listPanel=Panel(EditorPresentation.EmptyState(_list,"No hay perfiles en la biblioteca","Crea perfiles en la sección Perfiles o importa uno aquí."));listPanel.Padding=new Thickness(4);
        side.Children.Add(listPanel);

        // Right: settings, plan, progress and results.
        var right=new DockPanel();Grid.SetColumn(right,2);grid.Children.Add(right);
        var bottom=new StackPanel();DockPanel.SetDock(bottom,Dock.Bottom);right.Children.Add(bottom);
        var progressCard=new StackPanel();bottom.Children.Add(Panel(progressCard));
        progressCard.Children.Add(_overallLabel);progressCard.Children.Add(_overall);progressCard.Children.Add(_romLabel);progressCard.Children.Add(_rom);progressCard.Children.Add(_step);
        _step.Text="El progreso del lote y de cada ROM aparece aquí durante la generación.";
        var bar=new WrapPanel{Margin=new Thickness(0,10,0,0)};bottom.Children.Add(bar);
        _planButton=Act(bar,"Planificar lote",()=>_=PlanAsync());
        _buildButton=Act(bar,"Generar ROMs",()=>_=BuildAsync(),EditorPresentation.ActionRole.Primary);_buildButton.IsEnabled=false;
        _cancelButton=Act(bar,"Cancelar",()=>{_run?.Cancel();_step.Text="Cancelando: el lote se detiene en el siguiente punto seguro. Una reconstrucción ya iniciada termina y se verifica.";},EditorPresentation.ActionRole.Tertiary);
        _cancelButton.Visibility=Visibility.Collapsed;

        // Settings on the left; the plan and the results beside them, always in view.
        var columns=new Grid();right.Children.Add(columns);
        columns.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star),MinWidth=380});
        columns.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(14)});
        columns.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(0.8,GridUnitType.Star),MinWidth=300});
        var stack=new StackPanel{Margin=new Thickness(0,0,6,10)};
        var scroll=new ScrollViewer{Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
        columns.Children.Add(scroll);_settings=stack;
        var report=new StackPanel{Margin=new Thickness(0,0,6,10)};
        var reportScroll=new ScrollViewer{Content=report,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
        Grid.SetColumn(reportScroll,2);columns.Children.Add(reportScroll);
        Card(stack,"Perfil").Children.Add(_profileInfo);
        var ops=Card(stack,"Operaciones del lote");ops.Children.Add(Soft("Marca las operaciones que se aplicarán. Las dependencias y los flujos heredados se marcan y desmarcan juntos.",0,6));ops.Children.Add(_operations);ops.Children.Add(_selectionText);

        var seeds=Card(stack,"ROMs y semillas");
        var two=new Grid();two.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(0.6,GridUnitType.Star)});two.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(12)});two.ColumnDefinitions.Add(new ColumnDefinition());seeds.Children.Add(two);
        var countGroup=Group("Número de ROMs (1–"+ProfileBatch.MaxRoms+")",_count);two.Children.Add(countGroup);
        var masterGroup=Group("Semilla del lote (vacío = nueva)",_master);Grid.SetColumn(masterGroup,2);two.Children.Add(masterGroup);
        var modes=new WrapPanel{Margin=new Thickness(0,8,0,0)};modes.Children.Add(_seedsProfile);modes.Children.Add(_seedsNew);seeds.Children.Add(modes);
        foreach(var b in new[]{_seedsProfile,_seedsNew}){b.SetResourceReference(ForegroundProperty,"TextMain");b.Checked+=(_,_)=>{Invalidate();UpdateSeedHelp();};}
        seeds.Children.Add(_seedHelp);
        seeds.Children.Add(Group("Solo estas ROMs (opcional, p. ej. 2, 5)",_only));
        AutomationProperties.SetName(_count,"Número de ROMs");AutomationProperties.SetName(_master,"Semilla del lote");AutomationProperties.SetName(_only,"Solo estas ROMs");

        var output=Card(stack,"Salida");
        var row=new DockPanel();output.Children.Add(Caption("Carpeta de salida · fuera del proyecto de origen"));output.Children.Add(row);
        var choose=Act(null,"Elegir…",ChooseFolder);DockPanel.SetDock(choose,Dock.Right);row.Children.Add(choose);row.Children.Add(_destination);
        output.Children.Add(Group("Nombre base",_baseName));
        foreach(var c in new[]{_trimmed,_keep}){c.SetResourceReference(ForegroundProperty,"TextMain");c.Click+=(_,_)=>Invalidate();output.Children.Add(c);}
        output.Children.Add(Soft("No se reemplaza ningún archivo existente. Si una ROM falla o se cancela, no se presenta como válida; las ROMs ya completadas se conservan junto al informe del lote.",6,0));
        AutomationProperties.SetName(_destination,"Carpeta de salida");AutomationProperties.SetName(_baseName,"Nombre base");
        foreach(var box in new[]{_count,_master,_only,_destination,_baseName})box.TextChanged+=(_,_)=>Invalidate();

        var planCard=Card(report,"Plan del lote");planCard.Children.Add(_planHeadline);planCard.Children.Add(_planList);
        _planHeadline.Text="Planifica el lote para comprobar el perfil en este proyecto y ver las semillas de cada ROM.";
        var resultCard=Card(report,"Resultados");resultCard.Children.Add(_results);
        _results.Children.Add(Soft("Aún no se ha generado ningún lote en esta sesión.",0,0));

        Grid.SetRow(_status,1);Grid.SetColumnSpan(_status,3);grid.Children.Add(_status);
        Refresh();ShowProfile();UpdateSeedHelp();
    }

    internal bool ConfirmLeave()
    {
        if(_run is null)return true;
        _status.Text="Hay un lote en curso: espera a que termine o cancélalo antes de salir.";
        return false;
    }

    // ---- profile ---------------------------------------------------------------------------------------------------------

    internal void Refresh()
    {
        if(Busy())return;
        _syncing=true;
        try
        {
            FillOfficials();
            _list.Items.Clear();
            foreach(var e in _library.List().Where(e=>e.Document is not null))
            {
                var d=e.Document!;bool compatible=d.Target.Platform=="3ds"&&d.Target.Family.Equals(_project.GameName,StringComparison.OrdinalIgnoreCase);
                var item=new StackPanel{Margin=new Thickness(4,3,4,3)};
                item.Children.Add(Text(d.Name,13,true));
                item.Children.Add(Soft(ShareableProfile.GameTitle(d.Target.Family)+" · "+d.Operations.Length+(d.Operations.Length==1?" operación":" operaciones")+(compatible?"":" · otro juego"),0,0));
                var entry=new ListBoxItem{Content=item,Tag=e,IsEnabled=compatible};AutomationProperties.SetName(entry,d.Name+(compatible?"":", de otro juego"));
                _list.Items.Add(entry);
                if(_doc is not null&&d.Id==_doc.Id&&_origin=="library")_list.SelectedItem=entry;
            }
        }
        finally{_syncing=false;}
    }

    /// <summary>The official profiles of the open project's family and title, each with its default selection (as in the profile manager).</summary>
    private void FillOfficials()
    {
        var list=new List<OfficialSelection>();
        if(_catalog.Catalog is {} catalog)
        {
            string family="";
            try{family=ProfileTarget.Of(_project).Family;}catch(Exception e)when(e is InvalidOperationException or IOException){}
            ulong? title=OfficialCatalog.TitleIdOf(_project);
            foreach(var p in catalog.Manifest.Profiles.Where(p=>p.Families.Any(f=>f.Family==family)))
                try{list.Add(catalog.Select(p.Key,family,title,[]));}
                catch(OfficialCatalogException){}
        }
        _officials=list;
        _officialList.Items.Clear();
        foreach(var o in list)
        {
            var item=new StackPanel{Margin=new Thickness(4,3,4,3)};
            item.Children.Add(Text(o.Profile.Name,13,true));
            item.Children.Add(Soft(o.Profile.Key+" · "+o.Selection.Count+" operaciones"+(o.Reduced?" · reducido":""),0,0));
            var entry=new ListBoxItem{Content=item,Tag=o};AutomationProperties.SetName(entry,o.Profile.Name+" (oficial)");
            _officialList.Items.Add(entry);
            if(_official?.Profile.Key==o.Profile.Key)_officialList.SelectedItem=entry;
        }
        if(_officialList.Parent is FrameworkElement panel&&panel.Parent is FrameworkElement host)host.Visibility=list.Count>0?Visibility.Visible:Visibility.Collapsed;
    }

    /// <summary>
    /// An official profile for the batch (P2.2-J): its default selection, or the one of the add-ons chosen, read-only; a new batch seed each
    /// time (D-02), and the profile's own seeds, as the profile manager runs it.
    /// </summary>
    internal void ShowOfficial(OfficialSelection s)
    {
        if(Busy())return;
        _doc=s.Document;_origin="official";_repeatOf=null;_official=s;
        _selection=s.Selection.ToHashSet(StringComparer.Ordinal);
        _master.Text="";_master.IsEnabled=true;_seedsProfile.IsChecked=true;_seedsNew.IsEnabled=false;
        _baseName.Text=SafeName(s.Profile.Name);
        _syncing=true;try{_list.SelectedItem=null;}finally{_syncing=false;}
        ShowProfile();Invalidate();UpdateSeedHelp();
        _status.Text="Perfil oficial «"+s.Profile.Name+"» elegido"+(s.Addons.Count>0?" con "+string.Join(", ",AddonNames(s)):"")+". Planifica el lote antes de generar.";
    }

    /// <summary>Chooses the add-ons of the official profile shown; a refused combination keeps the selection as it was.</summary>
    internal void SetAddons(IReadOnlyCollection<string> addons)
    {
        if(Busy()||_official is not {} s||_catalog.Catalog is not {} catalog)return;
        try{ShowOfficial(catalog.Select(s.Profile.Key,s.Family.Family,OfficialCatalog.TitleIdOf(_project),addons));}
        catch(OfficialCatalogException e){ShowProfile();_status.Text="No se puede usar esa combinación ("+e.Code+"): "+e.Message;}
    }
    private static IEnumerable<string> AddonNames(OfficialSelection s)=>s.Addons.Select(k=>s.Profile.Addons.FirstOrDefault(a=>a.Key==k)?.Name??k);

    internal void Show(ProfileV2Document d,string origin)
    {
        if(Busy())return;
        _doc=d;_origin=origin;_repeatOf=null;_official=null;
        _syncing=true;try{_officialList.SelectedItem=null;}finally{_syncing=false;}
        _selection=d.Operations.Where(o=>ProfileExecutorRegistry.Default.Find(o.Type) is not null).Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
        // A selection that the profile itself forbids starts complete; the user narrows it with the dependency-aware toggle.
        if(ProfileV2.SelectionProblem(d,_selection) is not null)_selection=d.Operations.Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
        bool fixedDr=d.Seed.Scheme==pk3DS.Core.Randomizers.DrSeed.Scheme&&d.Seed.Policy==ProfileV2.Fixed;
        _master.Text=fixedDr?d.Seed.Master!:"";_master.IsEnabled=!fixedDr;
        _seedsNew.IsEnabled=d.Seed.Scheme==pk3DS.Core.Randomizers.DrSeed.Scheme;if(!_seedsNew.IsEnabled)_seedsProfile.IsChecked=true;
        _baseName.Text=SafeName(d.Name);
        ShowProfile();Invalidate();UpdateSeedHelp();
        _status.Text="Perfil «"+d.Name+"» elegido. Planifica el lote antes de generar.";
    }

    private void ShowProfile()
    {
        _profileInfo.Children.Clear();_operations.Children.Clear();
        if(_doc is null)
        {
            _profileInfo.Children.Add(Soft("Elige un perfil de la biblioteca o importa uno.",0,0));
            _selectionText.Text="";if(_planButton is not null)_planButton.IsEnabled=false;return;
        }
        var d=_doc;
        _profileInfo.Children.Add(Text(d.Name,16,true));
        _profileInfo.Children.Add(Soft(string.Join(" · ",ShareableProfile.GameTitle(d.Target.Family),d.Operations.Length+(d.Operations.Length==1?" operación":" operaciones"),
            "Cobertura "+(d.Coverage.Level=="complete"?"completa":"parcial"),"Semilla: "+SeedPolicy(d),_origin=="library"?"Biblioteca":_origin=="manifest"?"Informe de un lote":_origin=="official"?"Oficial":"Importado sin guardar"),0,4));
        bool compatible=d.Target.Platform=="3ds"&&d.Target.Family.Equals(_project.GameName,StringComparison.OrdinalIgnoreCase);
        if(_official is {} official)OfficialInfo(official);
        if(!compatible)_profileInfo.Children.Add(Problem("Este perfil es de "+ShareableProfile.GameTitle(d.Target.Family)+" y el proyecto es "+ShareableProfile.GameTitle(_project.GameName)+": no se puede usar en este lote."));
        if(_planButton is not null)_planButton.IsEnabled=compatible&&_run is null&&!_planning;
        int order=0;
        foreach(var op in d.Operations)
        {
            bool runnable=ProfileExecutorRegistry.Default.Find(op.Type) is not null;
            // An official profile's operations follow its add-ons: they are shown, not toggled one by one.
            var box=new CheckBox{IsChecked=_selection.Contains(op.Id),Tag=op.Id,Margin=new Thickness(0,2,0,2),IsEnabled=runnable&&_official is null};
            var label=new StackPanel();label.Children.Add(Text($"{++order}. {op.Title}",13,false));
            label.Children.Add(Soft(SeedKind(op)+(runnable?"":" · sin ejecutor en esta versión"),0,0));
            box.Content=label;box.SetResourceReference(ForegroundProperty,"TextMain");
            AutomationProperties.SetName(box,op.Title);
            box.Click+=(_,_)=>Toggle(op.Id,box.IsChecked==true);
            _operations.Children.Add(box);
        }
        UpdateSelectionText(null);
    }

    /// <summary>The catalog, the add-ons with their check boxes and the warnings of the official selection (reduced family, H-01, add-ons).</summary>
    private void OfficialInfo(OfficialSelection s)
    {
        _profileInfo.Children.Add(Soft("Oficial · catálogo "+(_catalog.Catalog?.Manifest.CatalogVersion??"")+" · documento "+s.Entry.File+" · solo lectura: las operaciones dependen de los complementos.",0,4));
        foreach(string w in s.Warnings)_profileInfo.Children.Add(Warning("⚠  "+w));
        var applicable=s.Profile.Addons.Where(a=>a.Families.Contains(s.Family.Family)).ToArray();
        if(applicable.Length==0){_profileInfo.Children.Add(Soft("Sin complementos para "+ShareableProfile.GameTitle(s.Family.Family)+".",4,0));return;}
        _profileInfo.Children.Add(Caption("Complementos"));
        foreach(var a in applicable)
        {
            var box=new CheckBox{Content=a.Name,IsChecked=s.Addons.Contains(a.Key),Margin=new Thickness(0,2,0,2)};
            box.SetResourceReference(ForegroundProperty,"TextMain");AutomationProperties.SetName(box,"Complemento "+a.Name);
            string key=a.Key;
            box.Click+=(_,_)=>
            {
                var keys=new HashSet<string>(s.Addons,StringComparer.Ordinal);
                if(box.IsChecked==true)keys.Add(key);else keys.Remove(key);
                SetAddons(keys);
            };
            _profileInfo.Children.Add(box);
        }
    }

    private void Toggle(string id,bool on)
    {
        if(_doc is null||Busy())return;
        var (selection,changed)=ProfileEditing.Toggle(_doc,_selection,id,on);
        _selection=selection;
        foreach(var box in _operations.Children.OfType<CheckBox>())box.IsChecked=_selection.Contains((string)box.Tag);
        UpdateSelectionText(changed);Invalidate();
    }
    private void UpdateSelectionText(IReadOnlyList<string>? changed)
    {
        if(_doc is null)return;
        string text=$"{_selection.Count} de {_doc.Operations.Length} operaciones seleccionadas.";
        if(changed is {Count:>0})text+=" También cambiaron por sus dependencias o su flujo: "+string.Join(", ",changed.Take(6))+(changed.Count>6?"…":"")+".";
        if(ProfileV2.SelectionProblem(_doc,_selection) is {} why)text+=" "+why;
        _selectionText.Text=text;
    }

    private void UpdateSeedHelp()
    {
        if(_doc is null){_seedHelp.Text="La semilla del lote (S) da a cada ROM la suya: la ROM 1 usa S y las demás Derive(S, \"rom\", i).";return;}
        var d=_doc;
        string text=d.Seed.Scheme!=pk3DS.Core.Randomizers.DrSeed.Scheme?
            "Receta convertida de un único flujo heredado: cada ROM sortea su flujo a partir de la semilla del lote. «Nuevas semillas, mismas reglas» no se aplica.":
            _seedsNew.IsChecked==true?
            "Nuevas semillas, mismas reglas: en cada ROM, las semillas registradas pasan a derivarse de la semilla de la ROM y los flujos heredados reciben una semilla nueva derivada de ella. Operaciones, configuración y orden no cambian; el perfil guardado tampoco.":
            "Semillas del perfil: las operaciones que derivan su semilla cambian en cada ROM; las semillas registradas y los flujos incorporados se reproducen igual en todas las ROMs.";
        if(d.Seed.Scheme==pk3DS.Core.Randomizers.DrSeed.Scheme&&d.Seed.Policy==ProfileV2.Fixed)text+=" El perfil tiene semilla fija: el lote usa la suya.";
        if(_official is not null)text+=" Perfil oficial: semilla del lote nueva si la dejas vacía, como el gestor; las MT, tutores y tiendas Gen7 conservan su semilla registrada (H-01).";
        _seedHelp.Text=text;
    }

    // ---- plan and build --------------------------------------------------------------------------------------------------

    private ProfileBatchRequest Request()
    {
        if(_doc is null)throw new InvalidOperationException("Elige un perfil.");
        if(!int.TryParse(_count.Text.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out int count))throw new ArgumentException("El número de ROMs debe ser un número entre 1 y "+ProfileBatch.MaxRoms+".");
        int[]? only=null;
        if(_only.Text.Trim().Length>0)
        {
            var parts=_only.Text.Split([',',';',' '],StringSplitOptions.RemoveEmptyEntries);
            only=parts.Select(p=>int.TryParse(p,NumberStyles.None,CultureInfo.InvariantCulture,out int n)?n:throw new ArgumentException("«Solo estas ROMs» admite números separados por comas.")).ToArray();
        }
        var selection=_selection.Count==_doc.Operations.Length?null:_doc.Operations.Where(o=>_selection.Contains(o.Id)).Select(o=>o.Id).ToArray();
        return new(_doc,selection,count,_master.Text.Trim().Length>0?_master.Text.Trim():null,_seedsNew.IsChecked==true?ProfileBatchSeeds.Regenerate:ProfileBatchSeeds.Profile,
            _destination.Text.Trim(),_baseName.Text.Trim(),_trimmed.IsChecked==true,_keep.IsChecked==true)
            {Only=only,Official=_official is {} o&&_catalog.Catalog is {} c?(o,c.Manifest.CatalogVersion):null};
    }

    /// <summary>
    /// Plans the batch in the background, one planning at a time. The result is kept only if the configuration did not change meanwhile:
    /// a plan made for an older configuration is discarded, never shown as current nor generated.
    /// </summary>
    internal async Task PlanAsync()
    {
        if(Busy())return;
        if(_planning){_status.Text="Ya hay una planificación en curso: espera a que termine.";return;}
        ProfileBatchRequest request;
        try{request=Request();}
        catch(Exception e)when(e is ArgumentException or InvalidOperationException){_status.Text=e.Message;_planHeadline.Text=e.Message;return;}
        Invalidate();
        int version=_version;
        _planning=true;if(_planButton is not null)_planButton.IsEnabled=false;
        _planHeadline.Text="Planificando…";
        ProfileBatchPlan plan;
        try{plan=await Task.Run(()=>_engine.Plan(request));}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or InvalidDataException or ProfileRunException or ProfileV2Exception)
        {
            if(version==_version){_planHeadline.Text="No se pudo planificar: "+e.Message;_status.Text=_planHeadline.Text;}
            return;
        }
        finally{_planning=false;if(_planButton is not null)_planButton.IsEnabled=_doc is not null&&_run is null&&Compatible(_doc);}
        if(version!=_version)
        {
            _status.Text="La configuración cambió durante la planificación: ese plan se descartó. Vuelve a planificar.";
            return;
        }
        _plan=plan;_planVersion=version;
        ShowPlan(plan);
        _buildButton!.IsEnabled=plan.Executable;
    }
    private bool Compatible(ProfileV2Document d)=>d.Target.Platform=="3ds"&&d.Target.Family.Equals(_project.GameName,StringComparison.OrdinalIgnoreCase);

    private void ShowPlan(ProfileBatchPlan p)
    {
        _planList.Children.Clear();
        if(!p.Executable)
        {
            _planHeadline.Text="El lote no se puede generar:";
            foreach(var problem in p.Problems.Take(20))_planList.Children.Add(Problem("• "+problem.Message));
            _status.Text="Plan bloqueado. Corrige los problemas y vuelve a planificar. No se ha escrito nada.";
            return;
        }
        var r=p.Request;var first=p.Roms[0];
        int derived=first.Seeds.Count(s=>s.VariesPerRom),same=first.Seeds.Count(s=>!s.VariesPerRom&&s.Kind!="none"),none=first.Seeds.Count(s=>s.Kind=="none");
        _planHeadline.Text=$"Se generarán {p.Building.Length} de {r.Count} ROMs con «{r.Profile.Name}» · {Count(first.Plan.Operations.Count(),"operación","operaciones")}.";
        _planList.Children.Add(Soft($"Semilla del lote: {pk3DS.Core.Randomizers.DrSeed.Format(p.Master)} ({MasterSource(p.MasterSource)}) · {(r.Seeds==ProfileBatchSeeds.Regenerate?"nuevas semillas, mismas reglas":"semillas del perfil")}.",4,2));
        _planList.Children.Add(Soft($"Por ROM: {Count(derived,"operación cambia","operaciones cambian")} · {Count(same,"se repite igual en todas","se repiten igual en todas")} · {Count(none,"sin azar","sin azar")}.",0,4));
        foreach(string w in p.Warnings)_planList.Children.Add(Warning("⚠  "+w));
        foreach(string n in p.Notes.Take(6))_planList.Children.Add(Soft("• "+n,0,2));
        var table=new StackPanel{Margin=new Thickness(0,6,0,0)};_planList.Children.Add(table);
        foreach(var rom in p.Roms.Take(50))
        {
            bool builds=p.Building.Contains(rom);
            string seed=rom.RomSeed is {} s?"semilla de ROM "+s:"flujo "+(rom.Plan.Units.FirstOrDefault(u=>u.LegacySeed is not null)?.LegacySeed?.ToString(CultureInfo.InvariantCulture)??"—");
            table.Children.Add(Soft($"ROM {rom.Number:00} · {seed}{(builds?"":" · no se genera en esta ejecución")} → {Path.GetFileName(rom.File(r))}",0,1));
        }
        _status.Text="Plan correcto. Nada se ha escrito: la generación solo empieza al pulsar «Generar ROMs».";
    }

    internal async Task BuildAsync()
    {
        if(Busy())return;
        if(_planning){_status.Text="Espera a que termine la planificación.";return;}
        if(OtherBusy?.Invoke()==true){_status.Text="La receta clásica está generando ROMs: espera a que termine.";return;}
        // Only the plan of the configuration in view is generated.
        if(_plan is not {Executable:true} plan||_planVersion!=_version){_plan=null;_buildButton!.IsEnabled=false;_status.Text="Planifica el lote con la configuración actual antes de generar.";return;}
        if(!StudioDialog.Confirm(Window.GetWindow(this),"Generar ROMs",$"Se generarán {plan.Building.Length} ROMs con «{plan.Request.Profile.Name}» en {plan.Request.OutputDirectory}.",
            "Cada ROM se crea en una copia aislada; el proyecto de origen no cambia. Puedes cancelar durante la generación."))return;
        _run=new CancellationTokenSource();SetRunning(true);
        UiProgress.Begin("Batch desde un perfil · generando ROMs…");
        ProfileBatchResult? result=null;
        try
        {
            var token=_run.Token;
            result=await Task.Run(()=>_engine.ExecuteAsync(plan,p=>Dispatcher.BeginInvoke(()=>UpdateProgress(p)),token));
            LastResult=result;ShowResult(result);
        }
        catch(Exception e)when(e is ProfileRunException or IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or ProfileV2Exception)
        {
            _status.Text="El lote no pudo empezar: "+e.Message;StudioDialog.Error(Window.GetWindow(this),"Batch desde un perfil",e.Message);
        }
        finally
        {
            UiProgress.End();_run.Dispose();_run=null;SetRunning(false);
            // A plan names its outputs: once they exist it cannot run again. Plan again for another batch.
            _plan=null;_buildButton!.IsEnabled=false;
        }
    }

    private void UpdateProgress(ProfileBatchProgress p)
    {
        _overall.Value=Math.Clamp(p.OverallPercent,0,100);_rom.Value=Math.Clamp(p.RomPercent,0,100);
        _overallLabel.Text=$"Lote · {p.Done}/{p.Total} ROMs completadas · {p.OverallPercent:0.0}%";
        _romLabel.Text=$"ROM {p.Number:00} ({p.Index}/{p.Total}) · {p.RomPercent:0}%";
        _step.Text=p.Stage+": "+p.Detail;
        UiProgress.Report($"Batch por perfil · ROM {p.Index}/{p.Total}: {p.Stage}",p.OverallPercent);
    }

    private void ShowResult(ProfileBatchResult result)
    {
        _results.Children.Clear();
        int failed=result.Roms.Count(r=>r.Status==ProfileBatch.Failed),cancelled=result.Roms.Count(r=>r.Status==ProfileBatch.Cancelled),
            notKept=result.Roms.Count(r=>r.ProjectError is not null);
        string headline=$"{result.Completed} completadas · {failed} fallidas · {cancelled} canceladas"+(notKept>0?$" · {Count(notKept,"proyecto no conservado","proyectos no conservados")}":"")+
            (result.ManifestError is not null?" · lote detenido":result.Cancelled?" · lote cancelado":"");
        _results.Children.Add(Text(headline,14,true));
        int same=0,compared=0;
        foreach(var rom in result.Roms)
        {
            string mark=rom.Status switch{ProfileBatch.Completed=>"✓",ProfileBatch.Failed=>"✗",_=>"⊘"};
            string line=$"{mark}  ROM {rom.Number:00} · {Status(rom.Status)}";
            if(rom.File is not null)line+=" · "+Path.GetFileName(rom.File)+" · SHA-256 "+rom.Sha256![..12]+"…";
            if(rom.Error is not null)line+=" · "+rom.Error;
            if(rom.Project is not null)line+=" · proyecto en "+Path.GetFileName(rom.Project);
            if(rom.ProjectError is not null)line+=" · "+rom.ProjectError;
            if(rom.LevelGuide is not null)line+=" · guía "+Path.GetFileName(rom.LevelGuide);
            if(rom.LevelGuideError is not null)line+=" · "+rom.LevelGuideError;
            if(_repeatOf is not null&&rom.ContentSha256 is {} c&&_repeatOf.TryGetValue(rom.Number,out var before))
            {compared++;if(string.Equals(c,before,StringComparison.OrdinalIgnoreCase)){same++;line+=" · mismo contenido que el lote original";}else line+=" · contenido distinto del lote original";}
            var t=rom.Status==ProfileBatch.Completed&&rom.ProjectError is null?Soft(line,0,2):Problem(line);
            _results.Children.Add(t);
        }
        if(compared>0)_results.Children.Add(Text($"Repetición: {same} de {compared} ROMs tienen el mismo contenido (RomFS, ExeFS y cabeceras) que el lote original.",13,true));
        foreach(string kept in result.Retained)_results.Children.Add(Problem("Se conserva la copia de trabajo "+kept+": no se elimina automáticamente."));
        if(result.ManifestError is not null)_results.Children.Add(Problem(result.ManifestError));
        else _results.Children.Add(Soft("Informe: "+result.Manifest+". Contiene la semilla del lote, la de cada ROM, el perfil exacto y la huella del contenido de cada ROM.",6,0));
        _status.Text=result.ManifestError is not null?"Lote detenido: "+result.ManifestError:
            result.Cancelled?"Lote cancelado. Las ROMs completadas se conservan; ninguna incompleta se presenta como válida.":
            failed>0||notKept>0?"Lote terminado con incidencias: revisa el resultado de cada ROM.":"Lote completado.";
        _overallLabel.Text="Lote · "+headline;
        // The progress panel ends on the outcome, not on the last intermediate step.
        _romLabel.Text=result.Cancelled?"Lote detenido":"Lote terminado";_step.Text=_status.Text;
        if(!result.Cancelled)_overall.Value=100;
    }

    private void SetRunning(bool running)
    {
        if(_settings is not null)_settings.IsEnabled=!running;
        _list.IsEnabled=!running;
        if(_planButton is not null)_planButton.IsEnabled=!running&&_doc is not null;
        if(_buildButton is not null)_buildButton.IsEnabled=false;
        if(_cancelButton is not null)_cancelButton.Visibility=running?Visibility.Visible:Visibility.Collapsed;
        if(running){_overall.Value=_rom.Value=0;_step.Text="Preparando la primera copia aislada…";}
        RunningChanged?.Invoke(running);
    }

    private bool Busy()
    {
        if(_run is null)return false;
        _status.Text="Hay un lote en curso: espera a que termine o cancélalo.";
        return true;
    }
    private void Invalidate()
    {
        _version++;
        if(_syncing)return;
        _plan=null;if(_buildButton is not null)_buildButton.IsEnabled=false;
        if(_planHeadline is not null&&_doc is not null&&_run is null)_planHeadline.Text="Planifica el lote para comprobar el perfil en este proyecto y ver las semillas de cada ROM.";
        _planList.Children.Clear();
    }

    // ---- import, repeat, output ------------------------------------------------------------------------------------------

    private void Import()
    {
        if(Busy())return;
        var dialog=new Microsoft.Win32.OpenFileDialog{Filter="Perfiles, Global Template e historiales (*.json)|*.json|Perfiles de Definitive Randomizer|*"+ProfileV2.Extension+"|Todos los archivos|*.*"};
        if(dialog.ShowDialog(Window.GetWindow(this))!=true)return;
        ImportPath(dialog.FileName);
    }
    internal void ImportPath(string path)
    {
        if(Busy())return;
        var imported=ProfileLibrary.ImportFile(path,_project.GameName,DateTime.UtcNow,Path.GetFileNameWithoutExtension(path) is {Length:>0 and <=120} n?n:null);
        Show(imported.Document,"import");
        _status.Text=$"Importado de {ProfileLibrary.SourceTitle(imported.SourceFormat)}: «{imported.Document.Name}». No se guarda en la biblioteca; el archivo original no cambia.";
    }
    private void RepeatBatch()
    {
        if(Busy())return;
        var dialog=new Microsoft.Win32.OpenFileDialog{Filter="Informes de Batch por perfil|*"+ProfileBatch.ManifestSuffix+"|Todos los archivos|*.*"};
        if(dialog.ShowDialog(Window.GetWindow(this))!=true)return;
        LoadManifest(dialog.FileName);
    }
    /// <summary>Fills the batch from a manifest: same profile, operations, count, master and seed mode; another base name so nothing is replaced.</summary>
    internal void LoadManifest(string path)
    {
        if(Busy())return;
        string name=Path.GetFileName(path);name=name.EndsWith(ProfileBatch.ManifestSuffix,StringComparison.OrdinalIgnoreCase)?name[..^ProfileBatch.ManifestSuffix.Length]:"Lote";
        var recorded=ProfileBatch.ReadManifest(path,_destination.Text.Trim(),name+"_repeticion");
        var r=recorded.Request;
        Show(r.Profile,"manifest");
        _syncing=true;
        try
        {
            _selection=r.Selection?.ToHashSet(StringComparer.Ordinal)??r.Profile.Operations.Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
            foreach(var box in _operations.Children.OfType<CheckBox>())box.IsChecked=_selection.Contains((string)box.Tag);
            _count.Text=r.Count.ToString(CultureInfo.InvariantCulture);_master.Text=r.Master??"";
            (r.Seeds==ProfileBatchSeeds.Regenerate?_seedsNew:_seedsProfile).IsChecked=true;
            _only.Text=r.Only is null?"":string.Join(", ",r.Only);_trimmed.IsChecked=r.Trimmed;_keep.IsChecked=r.KeepProjects;_baseName.Text=r.BaseName;
        }
        finally{_syncing=false;}
        UpdateSelectionText(null);Invalidate();UpdateSeedHelp();
        _repeatOf=recorded.Contents;
        _status.Text=$"Lote cargado del informe: mismo perfil, {r.Count} ROMs y semilla {r.Master}. Al terminar se compara el contenido de cada ROM con el del lote original.";
    }
    private void ChooseFolder()
    {
        var dialog=new Microsoft.Win32.OpenFolderDialog{Title="Carpeta de salida de las ROMs"};
        if(dialog.ShowDialog(Window.GetWindow(this))==true)_destination.Text=dialog.FolderName;
    }

    // ---- presentation ----------------------------------------------------------------------------------------------------

    private static string SafeName(string name)
    {
        var text=new string(name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)||c==' '?'_':c).ToArray()).Trim('_');
        return text.Length==0?"Perfil":text.Length>40?text[..40]:text;
    }
    private static string SeedPolicy(ProfileV2Document d)=>d.Seed.Scheme switch
    {
        pk3DS.Core.Randomizers.DrSeed.Scheme=>d.Seed.Policy==ProfileV2.Fixed?"fija ("+d.Seed.Master+")":"nueva en cada ejecución",
        _=>"flujo heredado ("+d.Seed.Scheme+")",
    };
    private static string SeedKind(ProfileV2Operation op)=>op.Rng.Mode switch
    {
        ProfileOperationRegistry.RngNone=>"Sin azar",
        ProfileOperationRegistry.RngDerived=>"Semilla derivada: cambia en cada ROM",
        ProfileOperationRegistry.RngExplicit=>"Semilla registrada: igual en todas las ROMs salvo con «Nuevas semillas»",
        _ when op.Rng.Stream is not null=>"Flujo heredado incorporado",
        _=>"Flujo heredado de la receta: cambia en cada ROM",
    };
    private static string Count(int n,string one,string many)=>n==1?"1 "+one:n+" "+many;
    private static string MasterSource(string source)=>source switch{"profile"=>"fija del perfil","requested"=>"indicada","drawn"=>"nueva, guardada en el informe",_=>source};
    private static string Status(string status)=>status switch
    {
        ProfileBatch.Completed=>"completada",ProfileBatch.Failed=>"fallida",ProfileBatch.Cancelled=>"cancelada",ProfileBatch.Skipped=>"no iniciada",_=>status,
    };
    private ProgressBar Bar()
    {
        var b=new ProgressBar{Minimum=0,Maximum=100,Height=13};
        b.SetResourceReference(ForegroundProperty,"Accent");b.SetResourceReference(BackgroundProperty,"Surface");return b;
    }
    private TextBlock Text(string text,double size,bool strong)
    {
        var t=new TextBlock{Text=text,FontSize=size,FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,TextWrapping=TextWrapping.Wrap};
        t.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");return t;
    }
    private static TextBlock Soft(string text,double top,double bottom)
    {
        var t=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,top,0,bottom)};
        t.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");return t;
    }
    private static TextBlock Problem(string text)
    {
        var t=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,3)};
        t.SetResourceReference(TextBlock.ForegroundProperty,"ErrorText");return t;
    }
    private static Border Warning(string text)
    {
        var t=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap};t.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");
        var b=new Border{Child=t,CornerRadius=new CornerRadius(6),Padding=new Thickness(10,6,10,6),Margin=new Thickness(0,2,0,4)};
        b.SetResourceReference(Border.BackgroundProperty,"SummarySurface");AutomationProperties.SetName(b,text);return b;
    }
    private static TextBlock Caption(string text)
    {
        var c=new TextBlock{Text=text,Margin=new Thickness(0,4,0,3)};c.SetResourceReference(StyleProperty,"FieldCaption");return c;
    }
    private static StackPanel Group(string caption,TextBox box)
    {
        var s=new StackPanel{Margin=new Thickness(0,2,0,4)};s.Children.Add(Caption(caption));s.Children.Add(box);return s;
    }
    private static Border Panel(UIElement child)
    {
        var b=new Border{Child=child,Padding=new Thickness(14),Margin=new Thickness(0,0,0,4)};b.SetResourceReference(StyleProperty,"EditorPanel");return b;
    }
    private static StackPanel Card(StackPanel parent,string heading)
    {
        var stack=new StackPanel();
        var h=new TextBlock{Text=heading,Margin=new Thickness(0,0,0,6)};h.SetResourceReference(StyleProperty,"SectionHeading");stack.Children.Add(h);
        var b=Panel(stack);b.Margin=new Thickness(0,0,0,12);parent.Children.Add(b);return stack;
    }
    private Button Act(System.Windows.Controls.Panel? panel,string title,Action action,EditorPresentation.ActionRole role=EditorPresentation.ActionRole.Secondary,string? tip=null)
    {
        var b=new Button{Content=title,Margin=new Thickness(0,0,8,6),ToolTip=tip};
        b.Click+=(_,_)=>
        {
            try{action();}
            catch(Exception e)when(e is InvalidOperationException or ProfileV2Exception or IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidDataException)
            {_status.Text=e.Message;StudioDialog.Error(Window.GetWindow(b),"Batch desde un perfil",e.Message);}
        };
        EditorPresentation.StyleAction(b,role);panel?.Children.Add(b);return b;
    }
}
