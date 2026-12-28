using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Services;
using Binding=System.Windows.Data.Binding;
using Brush=System.Windows.Media.Brush;
using Button=System.Windows.Controls.Button;
using CheckBox=System.Windows.Controls.CheckBox;
using DataGrid=System.Windows.Controls.DataGrid;
using HorizontalAlignment=System.Windows.HorizontalAlignment;
using ListBox=System.Windows.Controls.ListBox;
using Orientation=System.Windows.Controls.Orientation;
using RadioButton=System.Windows.Controls.RadioButton;
using TextBox=System.Windows.Controls.TextBox;
using UserControl=System.Windows.Controls.UserControl;
using TabControl=System.Windows.Controls.TabControl;

namespace ThreeDS.Progressive;

/// <summary>
/// Profile manager (P1.5): the library of Profile V2 files, their details, editing, seeds, planning and application with the existing
/// <see cref="ProfileRunner"/>. It replaces Global Template as a separate section; the classic recipe stays available in its own tab
/// (<see cref="Recipes"/>) for the editors' options and the native recipes. Loading, importing and editing never change the project:
/// only «Aplicar al proyecto», after a plan, does, as one transaction recorded in Historial V3.
/// </summary>
internal sealed class ProfileManagerView : UserControl
{
    private readonly GameProjectSession _project;
    private readonly ProfileLibrary _library;
    private readonly ProfileExecutorRegistry? _executors;
    private readonly Func<DateTime> _clock;
    private readonly Func<Task>? _afterApply;
    internal GlobalTemplateView Recipes {get;}
    internal TabControl Tabs {get;}
    internal TabControl? DetailTabs {get;private set;}

    // library
    private readonly ListBox _list=new(){BorderThickness=new Thickness(0),HorizontalContentAlignment=HorizontalAlignment.Stretch};
    private readonly ContentControl _detailHost=new(){Focusable=false};
    private readonly TextBlock _status=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0)};
    private IReadOnlyList<ProfileLibraryEntry> _entries=[];

    // official catalog (P2.2-D): read-only profiles shipped with the application
    private readonly OfficialCatalogState _catalog;
    private readonly ListBox _officialList=new(){BorderThickness=new Thickness(0),HorizontalContentAlignment=HorizontalAlignment.Stretch};
    // «Mi biblioteca» and «Oficiales» are two tabs of the same height (they used to be a short list above the library).
    private readonly TabControl _sourceTabs=new(){Margin=new Thickness(0,0,0,0)};
    internal TabControl SourceTabs=>_sourceTabs;
    private readonly TextBlock _officialNotice=new(){TextWrapping=TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=11.5,Margin=new Thickness(0,0,0,4)};
    private IReadOnlyList<OfficialChoice> _officials=[];
    private OfficialSelection? _official;

    // the profile shown
    private ProfileV2Document? _doc;
    private string? _savedPath;
    private bool _dirty;
    private string _origin="";
    private IReadOnlyList<string> _notes=[];
    private HashSet<string> _selection=new(StringComparer.Ordinal);
    private readonly ObservableCollection<OperationRow> _rows=[];
    private TextBox? _name,_author,_description,_opTitle,_fixedMaster,_runSeed;
    private RadioButton? _policyFixed,_runOwn,_runOther;
    private CheckBox? _runAnother;
    private DockPanel? _renameRow;
    private WrapPanel? _sideActions;
    private StackPanel? _runSeedPanel;
    private DataGrid? _grid;
    private TextBlock? _selectionText,_opDetail,_planHeadline,_runProgress;
    private StackPanel? _planList,_applications;
    private Button? _applyButton,_cancelButton,_planButton;
    private ProfilePlan? _plan;
    private CancellationTokenSource? _run;
    private bool _syncing;

    internal ProfileV2Document? Current=>_doc;
    internal bool Dirty=>_dirty;
    internal ProfilePlan? LastPlan=>_plan;
    internal ProfileRunReport? LastReport {get;private set;}
    /// <summary>P2.2-G: the level guide written after the last application, or why it could not be written (the application stands).</summary>
    internal string? LastGuide {get;private set;}
    internal string? LastGuideError {get;private set;}
    internal IReadOnlySet<string> Selection=>_selection;
    internal IReadOnlyList<ProfileLibraryEntry> Entries=>_entries;
    internal ProfileLibrary Library=>_library;
    internal string StatusText=>_status.Text;
    internal bool Running=>_run is not null;
    internal void CancelRun()=>_run?.Cancel();
    internal Button? CancelButton=>_cancelButton;
    internal Button? PlanButton=>_planButton;
    internal UIElement? SideActions=>_sideActions;
    internal UIElement LibraryList=>_list;
    internal UIElement OfficialList=>_officialList;
    /// <summary>The official profiles for the open project's family, each with its selection for the project's title or why it is not available.</summary>
    internal IReadOnlyList<OfficialChoice> Officials=>_officials;
    /// <summary>The one line the «Oficiales» section shows when the catalog is not available or has nothing for this game; empty otherwise.</summary>
    internal string OfficialNotice=>_officialNotice.Text;
    /// <summary>The official profile shown, read-only; null for a user profile.</summary>
    internal OfficialSelection? CurrentOfficial=>_official;

    /// <summary>An official profile of the catalog for the open project: its selection, or the reason it cannot be opened here.</summary>
    internal sealed record OfficialChoice(string Key,string Name,OfficialSelection? Selection,string? Problem);
    private const string ReadOnly="Un perfil oficial es de solo lectura. Usa «Duplicar para editar» para tener una copia tuya que puedas cambiar.";

    /// <summary>
    /// True while an application runs: every action that could replace, edit, save, remove or plan the shown profile, or start another
    /// application or an undo, is refused (the controls are also disabled by <see cref="SetRunning"/>). Only «Cancelar» stays available.
    /// </summary>
    private bool Busy()
    {
        if(_run is null)return false;
        _status.Text="Hay una aplicación en curso: espera a que termine o cancélala.";
        return true;
    }

    internal ProfileManagerView(GameProjectSession project,GlobalTemplateView recipes,Func<Task>? afterApply=null,ProfileLibrary? library=null,
        ProfileExecutorRegistry? executors=null,Func<DateTime>? clock=null,OfficialCatalogState? officialCatalog=null)
    {
        _project=project;Recipes=recipes;_afterApply=afterApply;_executors=executors;_clock=clock??(()=>DateTime.UtcNow);
        _library=library??new ProfileLibrary(ProfileLibrary.DefaultRoot);
        _catalog=officialCatalog??OfficialCatalogResources.Current;
        SetResourceReference(BackgroundProperty,"Bg");
        var root=new DockPanel{Margin=new Thickness(20,18,20,14)};Content=root;
        var header=new StackPanel{Margin=new Thickness(0,0,0,8)};DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        header.Children.Add(new TextBlock{Text="Perfiles",Style=(Style)FindResource("PageHeading")});
        header.Children.Add(Soft("Un perfil reúne las operaciones de una randomización para repetirla, compartirla o aplicarla a otra copia del juego. Crear, importar o editar un perfil no modifica el proyecto: solo «Aplicar al proyecto», después de planificar.",0,4));
        Tabs=new TabControl{Style=(Style)FindResource("UnderlineTabControl")};root.Children.Add(Tabs);
        Tabs.Items.Add(new TabItem{Header="Mis perfiles",Style=(Style)FindResource("UnderlineTabItem"),Content=BuildLibrary()});
        var classic=new DockPanel();
        var classicNote=Soft("Receta clásica: recupera y guarda las opciones de los editores en el formato Global Template de versiones anteriores. Para compartir y repetir una randomización usa «Mis perfiles»; los Global Template se importan allí como perfiles.",0,0);
        classicNote.Margin=new Thickness(20,12,20,0);DockPanel.SetDock(classicNote,Dock.Top);classic.Children.Add(classicNote);classic.Children.Add(recipes);
        // The classic view keeps its own layout; under the manager's header it may need more height than the tab offers, so it scrolls.
        Tabs.Items.Add(new TabItem{Header="Receta clásica (Global Template)",Style=(Style)FindResource("UnderlineTabItem"),
            Content=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=classic}});
        FillOfficials();Refresh();ShowDetail();
        Unloaded+=(_,_)=>{if(_run is null)_plan=null;};
    }

    internal bool ConfirmLeave()
    {
        if(_run is not null){_status.Text="Espera a que termine la aplicación o cancélala antes de salir.";return false;}
        if(Analysis is {Working:true}&&ReferenceEquals(_detailHost.Content,Analysis)){_status.Text="Espera a que termine el análisis o cancélalo antes de salir.";return false;}
        if(!Recipes.ConfirmLeave())return false;
        if(_dirty&&_doc is not null)return StudioDialog.Confirm(Window.GetWindow(this),"Perfil sin guardar","«"+_doc.Name+"» tiene cambios sin guardar en la biblioteca.","Si sales ahora se perderán. El proyecto no cambió.");
        return true;
    }

    /// <summary>What the manager shows, kept across the project reload that follows an application.</summary>
    internal sealed record State(ProfileV2Document? Document,string? SavedPath,bool Dirty,string Origin,IReadOnlyList<string> Notes,HashSet<string> Selection,string Status,ProfileRunReport? Report,
        OfficialSelection? Official=null);
    internal State Snapshot()=>new(_doc,_savedPath,_dirty,_origin,_notes,new(_selection,StringComparer.Ordinal),_status.Text,LastReport,_official);
    internal void Restore(State s)
    {
        _official=s.Official;_sourceTabs.SelectedIndex=s.Official is null?0:1;
        _doc=s.Document;_savedPath=s.SavedPath is not null&&File.Exists(s.SavedPath)?s.SavedPath:null;_dirty=s.Dirty||s.Document is not null&&_savedPath is null&&_official is null;
        _origin=s.Origin;_notes=s.Notes;_selection=new(s.Selection,StringComparer.Ordinal);LastReport=s.Report;
        Refresh();ShowDetail();_status.Text=s.Status;
        if(s.Report is not null&&_planHeadline is not null&&_planList is not null)
        {
            _planHeadline.Text="Perfil aplicado.";_planList.Children.Clear();_planList.Children.Add(Soft(Summary(s.Report),0,2));
            if(DetailTabs is not null)DetailTabs.SelectedIndex=3;
        }
    }

    // ---- layout ---------------------------------------------------------------------------------------------------------

    private FrameworkElement BuildLibrary()
    {
        var grid=new Grid{Margin=new Thickness(0,12,0,0)};
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(310),MinWidth=240});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(16)});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        grid.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});

        var side=new DockPanel();
        var create=_sideActions=new WrapPanel{Margin=new Thickness(0,0,0,8)};DockPanel.SetDock(create,Dock.Top);side.Children.Add(create);
        Act(create,"Crear desde el historial",CreateFromHistory,EditorPresentation.ActionRole.Primary,"Crea un perfil con las operaciones registradas en el historial de este proyecto.");
        if(Services.RomAnalysis.CleanReference.FamilyOf(_project) is not null)Act(create,"Crear desde una ROM…",OpenRomAnalysis,tip:"Analiza una ROM ya hecha de este juego, la compara con el juego limpio y crea un perfil para repetirla. Solo lee la ROM.");
        Act(create,"Importar…",Import,tip:"Importa un perfil (versión 1 o 2), un Global Template o un historial exportado. El archivo original no cambia.");
        // The library folder row is docked before the sections above, so the DockPanel reserves its height first and short windows
        // (1093×614) never clip «Abrir carpeta»; the official list gives way instead (its maximum follows the side panel's height).
        var folder=new DockPanel{Margin=new Thickness(0,8,0,0)};DockPanel.SetDock(folder,Dock.Bottom);side.Children.Add(folder);
        var open=Act(null,"Abrir carpeta",OpenFolder,EditorPresentation.ActionRole.Tertiary,"Abre la carpeta de la biblioteca de perfiles.");
        DockPanel.SetDock(open,Dock.Right);folder.Children.Add(open);
        var where=Soft("Biblioteca: "+_library.Root,0,0);where.FontSize=11;where.TextTrimming=TextTrimming.CharacterEllipsis;where.TextWrapping=TextWrapping.NoWrap;where.ToolTip=_library.Root;where.VerticalAlignment=VerticalAlignment.Center;folder.Children.Add(where);
        side.Children.Add(_sourceTabs);
        var officials=new DockPanel{Margin=new Thickness(0,8,0,0)};
        _officialNotice.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");DockPanel.SetDock(_officialNotice,Dock.Top);officials.Children.Add(_officialNotice);
        ScrollViewer.SetHorizontalScrollBarVisibility(_officialList,ScrollBarVisibility.Disabled);
        _officialList.SetResourceReference(BackgroundProperty,"ListSurface");_officialList.SetResourceReference(ForegroundProperty,"TextMain");
        AutomationProperties.SetName(_officialList,"Perfiles oficiales");
        _officialList.SelectionChanged+=(_,_)=>{if(!_syncing&&_officialList.SelectedItem is ListBoxItem {Tag:OfficialChoice choice})OpenOfficial(choice.Key);};
        var officialPanel=Panel(_officialList);officialPanel.Padding=new Thickness(4);officials.Children.Add(officialPanel);
        ScrollViewer.SetHorizontalScrollBarVisibility(_list,ScrollBarVisibility.Disabled);
        _list.SetResourceReference(BackgroundProperty,"ListSurface");_list.SetResourceReference(ForegroundProperty,"TextMain");
        AutomationProperties.SetName(_list,"Perfiles de la biblioteca");
        _list.SelectionChanged+=(_,_)=>{if(!_syncing&&_list.SelectedItem is ListBoxItem {Tag:ProfileLibraryEntry entry})Open(entry);};
        var listPanel=Panel(EditorPresentation.EmptyState(_list,"Aún no tienes perfiles","Crea uno desde el historial del proyecto o importa un perfil, un Global Template o un historial exportado."));
        listPanel.Padding=new Thickness(4);listPanel.Margin=new Thickness(0,8,0,0);
        _sourceTabs.Items.Add(new TabItem{Header="Mi biblioteca",Style=(Style)FindResource("UnderlineTabItem"),Content=listPanel});
        _sourceTabs.Items.Add(new TabItem{Header="Oficiales",Style=(Style)FindResource("UnderlineTabItem"),Content=officials});
        AutomationProperties.SetName(_sourceTabs,"Origen de los perfiles");
        grid.Children.Add(side);
        Grid.SetColumn(_detailHost,2);grid.Children.Add(_detailHost);
        _status.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");Grid.SetRow(_status,1);Grid.SetColumnSpan(_status,3);grid.Children.Add(_status);
        return grid;
    }

    private void ShowDetail()
    {
        Analysis?.Stop();// Another profile takes the panel's place: its work has nowhere to go.
        _plan=null;
        if(_doc is null)
        {
            DetailTabs=null;
            var empty=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,MaxWidth=460};
            empty.Children.Add(Text("Elige un perfil",17,true));
            empty.Children.Add(Soft("Selecciona un perfil de la biblioteca para ver sus operaciones, su compatibilidad con este proyecto y aplicarlo. También puedes crearlo desde el historial o importarlo.",0,8));
            _detailHost.Content=Panel(empty);return;
        }
        var d=_doc;var official=_official;
        // The builders of a user profile set these again; an official profile has no editable field and no choice of seed.
        _name=_author=_description=_opTitle=_fixedMaster=_runSeed=null;_policyFixed=_runOwn=_runOther=null;_runAnother=null;_renameRow=null;
        var root=new DockPanel();
        var top=new StackPanel{Margin=new Thickness(0,0,0,6)};DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
        var title=new DockPanel();top.Children.Add(title);
        var badge=official is not null?Badge("Oficial · solo lectura",false):Badge(_dirty?"Sin guardar":"En la biblioteca",_dirty);DockPanel.SetDock(badge,Dock.Right);title.Children.Add(badge);
        var name=Text(d.Name,19,true);name.TextTrimming=TextTrimming.CharacterEllipsis;name.TextWrapping=TextWrapping.NoWrap;title.Children.Add(name);
        top.Children.Add(Soft(string.Join(" · ",new[]{ShareableProfile.GameTitle(d.Target.Family)+(GamesLimited(d)?" ("+string.Join(", ",d.Target.Games)+")":""),
            d.Operations.Length+(d.Operations.Length==1?" operación":" operaciones"),d.Author.Length>0?"Autor: "+d.Author:"",
            official is not null?"Origen: catálogo oficial "+_catalog.Catalog?.Manifest.CatalogVersion:"Origen: "+ProfileLibrary.SourceTitle(_origin.Length>0?_origin:d.Provenance.SourceFormat),
            "Modificado "+d.ModifiedUtc.Replace('T',' ').TrimEnd('Z')+" UTC"}.Where(t=>t.Length>0)),0,2));
        // An official profile: the reduced state with its missing pieces first, then the warnings of the chosen add-ons.
        if(official is not null)foreach(string w in official.Warnings)
        {var warning=Text("⚠  "+w,12.5,false);warning.Margin=new Thickness(0,4,0,0);AutomationProperties.SetName(warning,w);top.Children.Add(warning);}
        var (compatible,verdict)=Compatibility(d);
        var banner=new Border{CornerRadius=new CornerRadius(6),Padding=new Thickness(10,7,10,7),Margin=new Thickness(0,8,0,6),Child=Text((compatible?"✓  ":"⚠  ")+verdict,13,true)};
        banner.SetResourceReference(Border.BackgroundProperty,compatible?"SuccessFill":"SummarySurface");
        if(compatible)((TextBlock)banner.Child).SetResourceReference(TextBlock.ForegroundProperty,"SuccessText");
        AutomationProperties.SetName(banner,verdict);top.Children.Add(banner);
        var actions=new WrapPanel{Margin=new Thickness(0,2,0,0)};top.Children.Add(actions);
        if(official is not null)
            Act(actions,"Duplicar para editar",()=>{_=DuplicateOfficial();},EditorPresentation.ActionRole.Primary,"Guarda en tu biblioteca una copia con otra identidad. La copia es un perfil de usuario: puedes editarla. El perfil oficial no cambia.");
        else
        {
            Act(actions,_savedPath is null?"Guardar en la biblioteca":"Guardar cambios",SaveDraft,_dirty?EditorPresentation.ActionRole.Primary:EditorPresentation.ActionRole.Secondary);
            Act(actions,"Duplicar",Duplicate,tip:"Crea una copia con otra identidad de perfil. Conserva operaciones, semillas y orden.");
            Act(actions,"Exportar…",Export,tip:"Guarda el perfil como archivo .drprofile.json para compartirlo. No incluye la ROM ni rutas de este equipo.");
            Act(actions,"Exportar como Global Template…",ExportTemplate,tip:"Formato de versiones anteriores. Solo si el perfil se puede representar sin perder nada.");
            if(_savedPath is not null)Act(actions,"Retirar de la biblioteca…",RemoveFromLibrary,EditorPresentation.ActionRole.Tertiary);
        }
        var inner=DetailTabs=new TabControl{Style=(Style)FindResource("UnderlineTabControl"),Margin=new Thickness(0,6,0,0)};root.Children.Add(inner);
        inner.Items.Add(Tab("Resumen",official is not null?BuildOfficialSummary(d,official):BuildSummary(d)));
        inner.Items.Add(Tab("Operaciones",BuildOperations(d)));
        inner.Items.Add(Tab("Semillas",official is not null?BuildOfficialSeeds():BuildSeeds(d)));
        inner.Items.Add(Tab("Aplicar",BuildApply(d,compatible)));
        _detailHost.Content=root;
    }

    private FrameworkElement BuildSummary(ProfileV2Document d)
    {
        var stack=new StackPanel{Margin=new Thickness(0,10,6,10)};
        var data=Card(stack,"Datos del perfil");
        _name=Field(data,"Nombre",d.Name,120,false);_author=Field(data,"Autor (opcional)",d.Author,80,false);_description=Field(data,"Descripción (opcional)",d.Description,2000,true);
        foreach(var box in new[]{_name,_author,_description})box.TextChanged+=(_,_)=>{if(!_syncing)MarkDirty();};
        Coverage(stack,d);
        if(_notes.Count>0)
        {
            var notes=Card(stack,"Notas de la creación o conversión");
            foreach(string n in _notes.Take(20))notes.Children.Add(Soft("• "+n,0,2));
            if(_notes.Count>20)notes.Children.Add(Soft("• … y "+(_notes.Count-20)+" notas más.",0,2));
        }
        Technical(stack,d);
        return Scroll(stack);
    }

    private void Coverage(StackPanel stack,ProfileV2Document d)
    {
        var state=Card(stack,"Cobertura y reproducción");
        state.Children.Add(Text(d.Coverage.Level=="complete"?"Cobertura completa: el perfil describe todas las operaciones de su origen.":"Cobertura parcial: el perfil no describe todo lo que contenía su origen.",13,true));
        foreach(var o in d.Coverage.Omitted.Take(12))state.Children.Add(Soft("• "+o.What+" — "+o.Reason,0,2));
        if(d.Coverage.Omitted.Length>12)state.Children.Add(Soft("• … y "+(d.Coverage.Omitted.Length-12)+" omisiones más.",0,2));
        foreach(var op in d.Operations.Where(o=>o.Coverage.Level=="partial").Take(6))state.Children.Add(Soft("• «"+op.Title+"» es parcial: "+string.Join("; ",op.Coverage.Omitted.Select(x=>x.Reason).Distinct()),0,2));
        var reproduction=Text("Reproducción posible: "+Potential(d.Reproduction.Potential),13,true);reproduction.Margin=new Thickness(0,10,0,0);state.Children.Add(reproduction);
        state.Children.Add(Soft(PotentialHelp(d.Reproduction.Potential)+" Es una capacidad potencial: aplicar el perfil no verifica que el resultado sea idéntico.",0,2));
        int runnable=d.Operations.Count(o=>Executable(o));
        if(runnable<d.Operations.Length)state.Children.Add(Soft($"{d.Operations.Length-runnable} de {d.Operations.Length} {(d.Operations.Length==1?"operación":"operaciones")} {(d.Operations.Length-runnable==1?"no se puede aplicar":"no se pueden aplicar")} en esta versión (sin ejecutor o con una configuración no admitida). Puedes excluirlas en «Operaciones».",0,6));
    }

    private void Technical(StackPanel stack,ProfileV2Document d)
    {
        var tech=new Expander{Header="Detalles técnicos",Margin=new Thickness(0,4,0,0),IsExpanded=false};tech.SetResourceReference(ForegroundProperty,"TextMain");
        var techStack=new StackPanel{Margin=new Thickness(4,6,0,0)};tech.Content=techStack;
        foreach(string line in new[]{"Identidad del perfil: "+d.Id,"Formato: "+d.Format+" v"+d.Version+" · "+d.Integrity.Canonical,"Esquema de semillas: "+d.Seed.Scheme+" · "+d.Seed.Policy+(d.Seed.Master is null?"":" · "+d.Seed.Master),
            "Huella de las operaciones: "+d.Integrity.OperationsSha256,"Huella del documento: "+d.Integrity.DocumentSha256,"Generado con: "+d.Generator.Name+" "+d.Generator.Version,
            "Procedencia: "+d.Provenance.SourceFormat+(d.Provenance.DuplicatedFrom is {} dup?" · duplicado de "+dup:"")+(d.Provenance.SourceSha256 is {} src?" · origen "+src[..12]+"…":""),
            "Algoritmos: "+(d.Compatibility.Algorithms.Count==0?"—":string.Join(", ",d.Compatibility.Algorithms.Select(p=>p.Key+"@"+p.Value))),
            "Flujos heredados incrustados: "+(d.Streams?.Length??0),"Contenidos incorporados: "+d.Embedded.Count,"Verificaciones declaradas (no acreditan): "+d.Verifications.Length})
        {var t=Soft(line,0,2);t.FontFamily=new System.Windows.Media.FontFamily("Consolas");t.FontSize=11.5;techStack.Children.Add(t);}
        stack.Children.Add(tech);
    }

    /// <summary>An official profile (D-11): what the catalog says of it for this project, its add-ons with their conflicts and variants, read-only.</summary>
    private FrameworkElement BuildOfficialSummary(ProfileV2Document d,OfficialSelection s)
    {
        var stack=new StackPanel{Margin=new Thickness(0,10,6,10)};
        string family=ShareableProfile.GameTitle(s.Family.Family);
        var data=Card(stack,"Perfil oficial");
        data.Children.Add(Text(s.Profile.Name+" ("+s.Profile.Key+")",14,true));
        if(d.Description.Length>0)data.Children.Add(Soft(d.Description,4,2));
        if(_catalog.Catalog is {} catalog)
            data.Children.Add(Soft("Catálogo "+catalog.Manifest.CatalogVersion+" de la versión "+catalog.Manifest.AppVersion+" · documento "+s.Entry.File+" ("+string.Join(", ",s.Entry.Titles)+")"+(s.Title is null?"":" · título del proyecto: "+s.Title),4,2));
        data.Children.Add(Soft("Solo lectura: no se puede editar, guardar, reemplazar ni retirar. «Duplicar para editar» guarda una copia en tu biblioteca, que pasa a ser un perfil de usuario.",4,0));
        var state=Card(stack,"Estado en "+family);
        state.Children.Add(Text(s.Reduced?"Reducido: a esta familia le faltan piezas del perfil.":"Completo: incluye todas las piezas del perfil en esta familia.",13,true));
        foreach(string m in s.Family.Missing)state.Children.Add(Soft("• Falta: "+m,0,2));
        state.Children.Add(Soft($"Se ejecutarán {s.Selection.Count} de {d.Operations.Length} operaciones del documento, en su orden.",4,0));
        var addons=Card(stack,"Complementos");
        var applicable=s.Profile.Addons.Where(a=>a.Families.Contains(s.Family.Family)).ToArray();
        if(applicable.Length==0)addons.Children.Add(Soft("Este perfil no tiene complementos para "+family+".",0,0));
        string Op(string id)=>"«"+(d.Operations.FirstOrDefault(o=>o.Id==id)?.Title??id)+"»";
        string Addon(string key)=>"«"+(s.Profile.Addons.FirstOrDefault(a=>a.Key==key)?.Name??key)+"»";
        foreach(var a in applicable)
        {
            var box=new CheckBox{Content=a.Name,IsChecked=s.Addons.Contains(a.Key),Margin=new Thickness(0,6,0,2)};
            AutomationProperties.SetName(box,"Complemento "+a.Name);
            string key=a.Key;
            box.Click+=(_,_)=>
            {
                var keys=new HashSet<string>(s.Addons,StringComparer.Ordinal);
                if(box.IsChecked==true)keys.Add(key);else keys.Remove(key);
                SetAddons(keys);
            };
            addons.Children.Add(box);
            var lines=new List<string>();
            if(s.Entry.Addons.FirstOrDefault(x=>x.Addon==key) is {} ops)lines.Add("Añade: "+string.Join(", ",ops.Operations.Select(Op)));
            foreach(var slot in s.Entry.Variants)
                foreach(var option in slot.Options.Where(o=>o.Addons.Contains(key)))
                    lines.Add("Variante"+(option.Addons.Length>1?" (con "+string.Join(" y ",option.Addons.Where(k=>k!=key).Select(Addon))+")":"")+": sustituye "+Op(slot.Base)+" por "+Op(option.Operation));
            if(a.Conflicts.Length>0)lines.Add("Incompatible con: "+string.Join(", ",a.Conflicts.Select(Addon)));
            lines.AddRange(a.Warnings.Select(w=>"⚠ "+w));
            foreach(string line in lines){var t=Soft(line,0,1);t.Margin=new Thickness(22,0,0,1);addons.Children.Add(t);}
        }
        Coverage(stack,d);
        Technical(stack,d);
        return Scroll(stack);
    }

    private FrameworkElement BuildOfficialSeeds()
    {
        var stack=new StackPanel{Margin=new Thickness(0,10,6,10)};
        var card=Card(stack,"Semilla del perfil");
        card.Children.Add(Soft("Perfil oficial: cada ejecución sortea una semilla maestra nueva (D-02). Se muestra en el plan y en el resumen de la aplicación, y queda registrada en el historial; cada operación deriva la suya de ella y de su propia identidad.",0,4));
        card.Children.Add(Soft("Para fijar la semilla o regenerar las de las operaciones, usa «Duplicar para editar»: la copia es tuya.",0,0));
        return Scroll(stack);
    }

    private FrameworkElement BuildOperations(ProfileV2Document d)
    {
        var root=new DockPanel{Margin=new Thickness(0,10,0,6)};
        var bar=new DockPanel{Margin=new Thickness(0,0,0,6)};DockPanel.SetDock(bar,Dock.Top);root.Children.Add(bar);
        bool official=_official is not null;
        if(!official)
        {
            var buttons=new WrapPanel();DockPanel.SetDock(buttons,Dock.Right);bar.Children.Add(buttons);
            Act(buttons,"Marcar todas",()=>SetSelection(d.Operations.Select(o=>o.Id)),EditorPresentation.ActionRole.Tertiary);
            Act(buttons,"Desmarcar todas",()=>SetSelection([]),EditorPresentation.ActionRole.Tertiary);
            Act(buttons,"Quitar del perfil…",RemoveSelectedOperation,EditorPresentation.ActionRole.Tertiary,"Quita la operación seleccionada en la lista. Se registra como omisión del perfil.");
        }
        _selectionText=Soft("",0,0);_selectionText.VerticalAlignment=VerticalAlignment.Center;bar.Children.Add(_selectionText);
        var detail=new Border{Padding=new Thickness(10,8,10,8),Margin=new Thickness(0,8,0,0),CornerRadius=new CornerRadius(6),MaxHeight=170};detail.SetResourceReference(Border.BackgroundProperty,"Surface");
        DockPanel.SetDock(detail,Dock.Bottom);root.Children.Add(detail);
        var detailStack=new StackPanel();detail.Child=new ScrollViewer{Content=detailStack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        _opDetail=Soft("Selecciona una operación para ver sus requisitos, dependencias y configuración.",0,0);detailStack.Children.Add(_opDetail);
        var rename=new DockPanel{Margin=new Thickness(0,6,0,0),Visibility=Visibility.Collapsed};
        if(!official){_renameRow=rename;detailStack.Children.Add(rename);}
        var renameButton=Act(null,"Renombrar",RenameSelectedOperation,EditorPresentation.ActionRole.Tertiary);DockPanel.SetDock(renameButton,Dock.Right);rename.Children.Add(renameButton);
        _opTitle=new TextBox{MaxLength=200,IsEnabled=false,Margin=new Thickness(0,0,8,0)};AutomationProperties.SetName(_opTitle,"Título de la operación");rename.Children.Add(_opTitle);
        _rows.Clear();
        int index=0;foreach(var op in d.Operations)_rows.Add(new OperationRow(this,op,++index,Executable(op),_selection.Contains(op.Id)));
        _grid=new DataGrid{AutoGenerateColumns=false,CanUserAddRows=false,CanUserDeleteRows=false,CanUserReorderColumns=false,SelectionMode=DataGridSelectionMode.Single,
            HeadersVisibility=DataGridHeadersVisibility.Column,RowHeaderWidth=0,RowHeight=32,ItemsSource=_rows,GridLinesVisibility=DataGridGridLinesVisibility.Horizontal,BorderThickness=new Thickness(1)};
        AutomationProperties.SetName(_grid,"Operaciones del perfil");
        _grid.Columns.Add(new DataGridCheckBoxColumn{Header="Aplicar",Width=70,IsReadOnly=official,Binding=new Binding(nameof(OperationRow.Selected)){Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged}});
        _grid.Columns.Add(new DataGridTextColumn{Header="#",Width=38,IsReadOnly=true,Binding=new Binding(nameof(OperationRow.Order))});
        _grid.Columns.Add(new DataGridTextColumn{Header="Operación",Width=new DataGridLength(2.2,DataGridLengthUnitType.Star),IsReadOnly=true,Binding=new Binding(nameof(OperationRow.Title))});
        _grid.Columns.Add(new DataGridTextColumn{Header="Semilla",Width=new DataGridLength(1,DataGridLengthUnitType.Star),IsReadOnly=true,Binding=new Binding(nameof(OperationRow.Seed))});
        _grid.Columns.Add(new DataGridTextColumn{Header="Reproducción",Width=new DataGridLength(1.1,DataGridLengthUnitType.Star),IsReadOnly=true,Binding=new Binding(nameof(OperationRow.Reproduction))});
        _grid.Columns.Add(new DataGridTextColumn{Header="Estado",Width=new DataGridLength(1,DataGridLengthUnitType.Star),IsReadOnly=true,Binding=new Binding(nameof(OperationRow.State))});
        DarkGridTheme.Apply(_grid);
        _grid.SelectionChanged+=(_,_)=>DescribeOperation();
        root.Children.Add(_grid);
        UpdateSelectionText();
        return root;
    }

    private FrameworkElement BuildSeeds(ProfileV2Document d)
    {
        var stack=new StackPanel{Margin=new Thickness(0,10,6,10)};
        var policy=Card(stack,"Semilla del perfil");
        policy.Children.Add(Soft(d.Seed.Scheme switch
        {
            DrSeed.Scheme=>"Cada operación aleatoria nueva deriva su semilla de la semilla maestra y de su propia identidad: añadir o quitar operaciones no cambia la de las demás.",
            ProfileV2.XySeed=>"Receta convertida de X/Y: todas sus operaciones comparten un único flujo de semillas, como en el Global Template.",
            _=>"Receta convertida: todas sus operaciones comparten un único flujo heredado, que sortea su semilla en cada aplicación.",
        },0,6));
        var perRun=new RadioButton{Content="Nueva semilla en cada aplicación",GroupName="policy"+d.Id,IsChecked=d.Seed.Policy==ProfileV2.PerRun,Margin=new Thickness(0,2,0,2)};
        _policyFixed=new RadioButton{Content="Semilla fija: cada aplicación da el mismo resultado sobre la misma base",GroupName="policy"+d.Id,IsChecked=d.Seed.Policy==ProfileV2.Fixed,IsEnabled=ProfileEditing.CanFix(d),Margin=new Thickness(0,2,0,2)};
        policy.Children.Add(perRun);policy.Children.Add(_policyFixed);
        var masterRow=new DockPanel{Margin=new Thickness(22,4,0,4)};policy.Children.Add(masterRow);
        var draw=Act(null,"Sortear",()=>{_fixedMaster!.Text=ProfileEditing.NewMaster(_doc!);_policyFixed.IsChecked=true;},EditorPresentation.ActionRole.Tertiary);DockPanel.SetDock(draw,Dock.Right);masterRow.Children.Add(draw);
        _fixedMaster=new TextBox{Text=d.Seed.Master??"",MaxLength=20,Margin=new Thickness(0,0,8,0)};AutomationProperties.SetName(_fixedMaster,"Semilla maestra fija");masterRow.Children.Add(_fixedMaster);
        masterRow.IsEnabled=ProfileEditing.CanFix(d);
        var savePolicy=new WrapPanel();policy.Children.Add(savePolicy);
        Act(savePolicy,"Usar esta política",()=>Edit(x=>ProfileEditing.Seed(x,_policyFixed.IsChecked==true,_fixedMaster.Text,_clock()),"Política de semilla actualizada. Guarda el perfil para conservarla."));
        if(!ProfileEditing.CanFix(d))policy.Children.Add(Soft("Este tipo de receta no admite una semilla fija: cada aplicación sortea la suya.",0,4));
        var recorded=Card(stack,"Semillas registradas");
        int registered=d.Operations.Count(o=>o.Rng.Mode==ProfileOperationRegistry.RngExplicit),derived=d.Operations.Count(o=>o.Rng.Mode==ProfileOperationRegistry.RngDerived),
            shared=d.Operations.Count(o=>o.Rng.Mode==ProfileOperationRegistry.RngShared),none=d.Operations.Count(o=>o.Rng.Mode==ProfileOperationRegistry.RngNone);
        recorded.Children.Add(Soft($"{registered} operaciones conservan la semilla con la que se aplicaron · {derived} derivan de la semilla maestra · {shared} usan un flujo heredado · {none} no usan azar.",0,4));
        recorded.Children.Add(Soft("Las semillas registradas permiten repetir el resultado original. Para obtener otra randomización con las mismas reglas, genera semillas nuevas: el perfil seguirá teniendo las mismas operaciones, configuración y orden.",0,6));
        var (ops,streams,kept)=ProfileEditing.RegenerationScope(d,executors:_executors);
        var regenerate=new WrapPanel();recorded.Children.Add(regenerate);
        var button=Act(regenerate,"Nuevas semillas, mismas reglas…",RegenerateSeeds);
        button.IsEnabled=ops+streams>0;
        if(ops+streams==0&&derived>0&&d.Seed.Policy==ProfileV2.PerRun)recorded.Children.Add(Soft("No hace falta: este perfil ya sortea semillas nuevas cada vez que lo aplicas.",0,4));
        if(d.Seed.Scheme!=DrSeed.Scheme)recorded.Children.Add(Soft("Una receta convertida ya sortea una semilla nueva en cada aplicación.",0,4));
        else if(kept>0)recorded.Children.Add(Soft($"{kept} operaciones conservarán su semilla registrada (su tipo no deriva semillas o su ejecutor necesita la registrada): repetirán su resultado.",0,4));
        return Scroll(stack);
    }

    private FrameworkElement BuildApply(ProfileV2Document d,bool compatible)
    {
        var stack=new StackPanel{Margin=new Thickness(0,10,6,10)};
        var seed=_runSeedPanel=Card(stack,"Semilla de esta aplicación");
        if(_official is not null)
            seed.Children.Add(Soft("Se sortea una semilla nueva en cada ejecución (D-02): aparece al planificar y queda registrada en el historial con la aplicación.",0,2));
        else
        {
        if(d.Seed.Policy==ProfileV2.Fixed)
        {
            seed.Children.Add(Soft("El perfil tiene semilla fija ("+d.Seed.Master+"): se usará esa salvo que elijas otra.",0,4));
            _runAnother=new CheckBox{Content="Usar otra semilla con las mismas reglas (no cambia el perfil guardado)",Margin=new Thickness(0,2,0,2)};seed.Children.Add(_runAnother);
            _runAnother.Checked+=(_,_)=>InvalidatePlan();_runAnother.Unchecked+=(_,_)=>InvalidatePlan();
        }
        else
        {
            _runOwn=new RadioButton{Content="Sortear una semilla nueva",GroupName="run"+d.Id,IsChecked=true,Margin=new Thickness(0,2,0,2)};
            _runOther=new RadioButton{Content="Usar esta semilla:",GroupName="run"+d.Id,Margin=new Thickness(0,2,0,2)};
            seed.Children.Add(_runOwn);seed.Children.Add(_runOther);
            _runOwn.Checked+=(_,_)=>InvalidatePlan();_runOther.Checked+=(_,_)=>InvalidatePlan();
        }
        _runSeed=new TextBox{MaxLength=20,Margin=new Thickness(22,2,0,4),MaxWidth=260,HorizontalAlignment=HorizontalAlignment.Left,MinWidth=200};AutomationProperties.SetName(_runSeed,"Semilla de la aplicación");seed.Children.Add(_runSeed);
        _runSeed.TextChanged+=(_,_)=>{if(_runOther is not null&&_runSeed.Text.Length>0)_runOther.IsChecked=true;if(_runAnother is not null&&_runSeed.Text.Length>0)_runAnother.IsChecked=true;InvalidatePlan();};
        if(d.Operations.Any(o=>o.Rng.Mode==ProfileOperationRegistry.RngExplicit)||d.Streams is {Length:>0})
            seed.Children.Add(Soft("Las operaciones con semilla registrada y los flujos heredados del historial usan siempre su propia semilla: repiten el mismo resultado.",0,2));
        if(ProfileEditing.RegenerationScope(d,executors:_executors) is var (fresh,flows,_)&&fresh+flows>0)
            Act(seed,"Nuevas semillas en «Semillas»…",()=>DetailTabs!.SelectedIndex=2,EditorPresentation.ActionRole.Tertiary,tip:"Abre la pestaña «Semillas»: allí «Nuevas semillas, mismas reglas…» cambia el resultado de esas operaciones.");
        }

        var plan=Card(stack,"Plan");
        plan.Children.Add(Soft("Planificar comprueba el perfil contra el proyecto abierto sin escribir nada: compatibilidad, dependencias, requisitos, contenidos y precondiciones.",0,6));
        var planBar=new WrapPanel();plan.Children.Add(planBar);
        _planButton=Act(planBar,"Planificar",MakePlan);_planButton.IsEnabled=compatible;
        _applyButton=Act(planBar,"Aplicar al proyecto",()=>_=ApplyAsync(),EditorPresentation.ActionRole.Primary);_applyButton.IsEnabled=false;
        _cancelButton=Act(planBar,"Cancelar",CancelRun,EditorPresentation.ActionRole.Tertiary);_cancelButton.Visibility=Visibility.Collapsed;
        _planHeadline=Text(compatible?"Sin planificar.":"Este perfil no se puede aplicar a este proyecto.",13,true);_planHeadline.Margin=new Thickness(0,8,0,4);plan.Children.Add(_planHeadline);
        _runProgress=Soft("",0,2);_runProgress.Visibility=Visibility.Collapsed;plan.Children.Add(_runProgress);
        _planList=new StackPanel();plan.Children.Add(_planList);

        var history=Card(stack,"Aplicaciones de perfiles en este proyecto");
        history.Children.Add(Soft("Cada aplicación queda en el historial como una sola transacción. Deshacer la aplicación restaura los archivos sin volver a randomizar.",0,6));
        _applications=new StackPanel();history.Children.Add(_applications);
        FillApplications();
        return Scroll(stack);
    }

    // ---- library actions --------------------------------------------------------------------------------------------------

    internal void Refresh(string? select=null)
    {
        _entries=_library.List();
        _syncing=true;
        try
        {
            _list.Items.Clear();
            if(_doc is not null&&_savedPath is null&&_official is null)_list.Items.Add(Item(null,_doc));
            foreach(var e in _entries)_list.Items.Add(Item(e,e.Document));
            var chosen=_list.Items.OfType<ListBoxItem>().FirstOrDefault(i=>select is not null?i.Tag is ProfileLibraryEntry pe&&string.Equals(pe.Path,select,StringComparison.OrdinalIgnoreCase):
                _savedPath is null?i.Tag is null:i.Tag is ProfileLibraryEntry pe2&&string.Equals(pe2.Path,_savedPath,StringComparison.OrdinalIgnoreCase));
            _list.SelectedItem=_official is null?chosen:null;
            _officialList.SelectedItem=_official is null?null:_officialList.Items.OfType<ListBoxItem>().FirstOrDefault(i=>i.Tag is OfficialChoice c&&c.Key==_official.Profile.Key);
        }
        finally{_syncing=false;}
    }

    // ---- official catalog (P2.2-D) -----------------------------------------------------------------------------------------

    /// <summary>The official profiles of the open project's family, chosen for its title (D-03 c) with their default selection.</summary>
    private void FillOfficials()
    {
        var list=new List<OfficialChoice>();string family="";
        try{family=ProfileTarget.Of(_project).Family;}catch(Exception e)when(e is InvalidOperationException or IOException){}
        if(_catalog.Catalog is {} catalog&&family.Length>0)
        {
            foreach(var p in catalog.Manifest.Profiles.Where(p=>p.Families.Any(f=>f.Family==family)))
            {
                try{list.Add(new(p.Key,p.Name,catalog.SelectFor(p.Key,family,_project,[]),null));}
                catch(OfficialCatalogException e){list.Add(new(p.Key,p.Name,null,e.Message));}
            }
        }
        _officials=list;
        // One short line; the reason in full in its tooltip and accessible name.
        string notice=_catalog.Catalog is null?(_catalog.OtherVersion?"El catálogo no corresponde a esta versión.":"No se pudo cargar el catálogo ("+_catalog.Code+")."):
            list.Count==0?"No hay perfiles oficiales para "+ShareableProfile.GameTitle(family)+".":"";
        string detail=_catalog.Catalog is null?notice+" No se puede ejecutar ningún perfil oficial. "+_catalog.Error:notice;
        _officialNotice.Text=notice;_officialNotice.ToolTip=detail.Length>0?detail:null;_officialNotice.Visibility=notice.Length>0?Visibility.Visible:Visibility.Collapsed;
        AutomationProperties.SetName(_officialNotice,detail);
        _syncing=true;
        try
        {
            _officialList.Items.Clear();
            foreach(var c in list)_officialList.Items.Add(OfficialItem(c));
        }
        finally{_syncing=false;}
        _officialList.Visibility=list.Count>0?Visibility.Visible:Visibility.Collapsed;
        if(_officialList.Parent is FrameworkElement host)host.Visibility=_officialList.Visibility;
    }

    private ListBoxItem OfficialItem(OfficialChoice c)
    {
        var stack=new StackPanel{Margin=new Thickness(6,6,6,6)};
        var title=Text(c.Name+" ("+c.Key+")",13.5,true);title.TextTrimming=TextTrimming.CharacterEllipsis;title.TextWrapping=TextWrapping.NoWrap;stack.Children.Add(title);
        string line=c.Selection is {} s?ShareableProfile.GameTitle(s.Family.Family)+(s.Title is null?"":" ("+s.Title+")")+" · "+s.Selection.Count+" operaciones · "+(s.Reduced?"reducido":"completo"):"No disponible para este proyecto";
        string state=c.Problem??"Oficial · solo lectura";
        stack.Children.Add(Soft(line,0,1));
        var stateText=Soft(state,0,0);stateText.FontSize=11.5;stateText.TextTrimming=TextTrimming.CharacterEllipsis;stateText.TextWrapping=TextWrapping.NoWrap;stack.Children.Add(stateText);
        var item=new ListBoxItem{Content=stack,Tag=c,ToolTip=c.Problem};
        AutomationProperties.SetName(item,c.Name+". "+line+". "+state);
        return item;
    }

    /// <summary>Opens an official profile read-only, with its default selection or the one of <paramref name="addons"/>. Nothing is written.</summary>
    internal void OpenOfficial(string key,IReadOnlyCollection<string>? addons=null)
    {
        if(Busy())return;
        var choice=_officials.FirstOrDefault(c=>c.Key==key);
        if(choice?.Selection is not {} chosen||_catalog.Catalog is not {} catalog)
        {_status.Text=choice?.Problem is {} why?"No se puede abrir «"+choice.Name+"»: "+why:"El catálogo oficial no está disponible.";Refresh();return;}
        if(_official?.Profile.Key==key&&addons is null)return;
        if(_dirty&&_doc is not null&&!StudioDialog.Confirm(Window.GetWindow(this),"Perfil sin guardar","«"+_doc.Name+"» tiene cambios sin guardar.","Si abres otro perfil se perderán."))
        {Refresh();return;}
        OfficialSelection selection;
        try{selection=addons is null?chosen:catalog.SelectFor(key,chosen.Family.Family,_project,addons);}
        catch(OfficialCatalogException e){_status.Text="No se puede usar esa combinación ("+e.Code+"): "+e.Message;Refresh();return;}
        ShowOfficial(selection);
        _status.Text="Perfil oficial «"+choice.Name+"» abierto, de solo lectura. El proyecto no cambió.";
    }

    /// <summary>Chooses the add-ons of the official profile shown; conflicting or unknown ones are refused and the selection stays as it was.</summary>
    internal void SetAddons(IReadOnlyCollection<string> addons)
    {
        if(Busy()||_official is not {} s||_catalog.Catalog is not {} catalog)return;
        try
        {
            var selection=catalog.SelectFor(s.Profile.Key,s.Family.Family,_project,addons);
            ShowOfficial(selection);
            _status.Text=selection.Addons.Count==0?"Sin complementos: se aplicará la selección por defecto.":"Complementos elegidos: "+string.Join(", ",selection.Addons)+".";
        }
        catch(OfficialCatalogException e)
        {
            ShowOfficial(s);
            _status.Text="No se puede usar esa combinación ("+e.Code+"): "+e.Message;
        }
    }

    private void ShowOfficial(OfficialSelection s)
    {
        _doc=s.Document;_savedPath=null;_dirty=false;_origin="official";_notes=[];LastReport=null;_official=s;
        _selection=s.Selection.ToHashSet(StringComparer.Ordinal);
        Refresh();ShowDetail();
    }

    /// <summary>«Duplicar para editar» (D-11): a copy with a new identity, saved in the user's library, where it is a user profile.</summary>
    internal ProfileV2Document? DuplicateOfficial()
    {
        if(Busy()||_official is not {} s)return null;
        var copy=ProfileV2.Duplicate(s.Document,Guid.NewGuid(),Shorten(s.Document.Name+" (copia)",120),_clock());
        var saved=_library.Save(copy);
        Show(saved,_library.PathOf(saved),dirty:false,origin:saved.Provenance.SourceFormat,[],s.Selection);
        _status.Text="Copia «"+saved.Name+"» guardada en tu biblioteca con otra identidad. Es un perfil de usuario: puedes editarla. El perfil oficial no cambió.";
        return saved;
    }

    private ListBoxItem Item(ProfileLibraryEntry? entry,ProfileV2Document? d)
    {
        var stack=new StackPanel{Margin=new Thickness(6,6,6,6)};
        string name=d?.Name??entry!.Name;
        var title=Text(name,13.5,true);title.TextTrimming=TextTrimming.CharacterEllipsis;title.TextWrapping=TextWrapping.NoWrap;stack.Children.Add(title);
        string line,state;
        if(d is null){line="No se puede leer";state=entry!.Error??"";}
        else
        {
            line=ShareableProfile.GameTitle(d.Target.Family)+" · "+d.Operations.Length+(d.Operations.Length==1?" operación":" operaciones")+" · "+(d.Coverage.Level=="complete"?"completa":"parcial");
            state=entry is null?"Sin guardar · "+ProfileLibrary.SourceTitle(_origin):Compatibility(d).Compatible?"Compatible con este proyecto":"De otro juego";
        }
        stack.Children.Add(Soft(line,0,1));
        var stateText=Soft(state,0,0);stateText.FontSize=11.5;stateText.TextTrimming=TextTrimming.CharacterEllipsis;stateText.TextWrapping=TextWrapping.NoWrap;stack.Children.Add(stateText);
        var item=new ListBoxItem{Content=stack,Tag=entry,ToolTip=entry?.Error};
        AutomationProperties.SetName(item,name+". "+line+". "+state);
        return item;
    }

    private void Open(ProfileLibraryEntry entry)
    {
        if(Busy())return;
        if(entry.Document is null){_status.Text="No se puede abrir «"+System.IO.Path.GetFileName(entry.Path)+"»: "+entry.Error+" El archivo no se modificó.";return;}
        if(_savedPath is not null&&string.Equals(_savedPath,entry.Path,StringComparison.OrdinalIgnoreCase))return;
        if(_dirty&&_doc is not null&&!StudioDialog.Confirm(Window.GetWindow(this),"Perfil sin guardar","«"+_doc.Name+"» tiene cambios sin guardar.","Si abres otro perfil se perderán."))
        {Refresh();return;}
        Show(entry.Document,entry.Path,dirty:false,origin:entry.Document.Provenance.SourceFormat,notes:[]);
        _status.Text="Perfil «"+entry.Document.Name+"» abierto. El proyecto no cambió.";
    }

    private void Show(ProfileV2Document d,string? path,bool dirty,string origin,IReadOnlyList<string> notes,IEnumerable<string>? selection=null)
    {
        _doc=d;_savedPath=path;_dirty=dirty;_origin=origin;_notes=notes;LastReport=null;_official=null;
        var chosen=(selection??d.Operations.Select(o=>o.Id)).ToHashSet(StringComparer.Ordinal);
        _selection=d.Operations.Where(o=>chosen.Contains(o.Id)&&Executable(o)).Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
        // Executable-only defaults must still respect dependencies and streams: anything left inconsistent starts unselected.
        foreach(var op in d.Operations.Where(o=>!_selection.Contains(o.Id)).ToArray())_selection=ProfileEditing.Toggle(d,_selection,op.Id,false).Selection;
        Refresh();ShowDetail();
    }

    internal void CreateFromHistory()
    {
        if(Busy())return;
        if(_dirty&&_doc is not null&&!StudioDialog.Confirm(Window.GetWindow(this),"Perfil sin guardar","«"+_doc.Name+"» tiene cambios sin guardar.","Si creas otro perfil se perderán."))return;
        var result=ProfileV2FromHistory.FromProject(_project.History,new(_clock(),Name:"Perfil de "+ShareableProfile.GameTitle(_project.GameName)));
        var notes=result.Notes.Concat(result.Diagnostics.Where(x=>!x.Informational).Select(x=>x.Message)).ToArray();
        Show(result.Document,null,dirty:true,origin:"history-v3",notes);
        _status.Text=$"Perfil creado desde el historial con {result.Document.Operations.Length} operaciones"+(result.Document.Coverage.Level=="partial"?" (cobertura parcial: revisa el resumen)":"")+". Aún no está guardado; el proyecto no cambió.";
    }

    /// <summary>The ROM analysis shown in place of a profile; null when it is not open.</summary>
    internal RomAnalysisPanel? Analysis {get;private set;}
    internal void OpenRomAnalysis()
    {
        if(Busy())return;
        if(_dirty&&_doc is not null&&!StudioDialog.Confirm(Window.GetWindow(this),"Perfil sin guardar","«"+_doc.Name+"» tiene cambios sin guardar.","Si creas otro perfil se perderán."))return;
        _doc=null;_savedPath=null;_dirty=false;_official=null;_notes=[];Refresh();
        Analysis=new RomAnalysisPanel(_project,_clock,(d,notes)=>
        {
            Show(d,null,dirty:true,origin:d.Provenance.SourceFormat,notes);
            _status.Text="Perfil creado desde la ROM con "+d.Operations.Length+" operaciones. Guárdalo en la biblioteca para usarlo cuando quieras; el proyecto no cambió.";
        });
        _detailHost.Content=Analysis;_status.Text="La ROM y el juego limpio solo se leen.";
    }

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
        if(_dirty&&_doc is not null&&!StudioDialog.Confirm(Window.GetWindow(this),"Perfil sin guardar","«"+_doc.Name+"» tiene cambios sin guardar.","Si importas otro perfil se perderán."))return;
        string name=System.IO.Path.GetFileName(path);
        foreach(string suffix in new[]{ProfileV2.Extension,".json"})if(name.EndsWith(suffix,StringComparison.OrdinalIgnoreCase)){name=name[..^suffix.Length];break;}
        var imported=ProfileLibrary.ImportFile(path,_project.GameName,_clock(),name.Length is >0 and <=120?name:null);
        bool known=_library.Contains(imported.Document);
        Show(imported.Document,null,dirty:true,origin:imported.SourceFormat,imported.Notes);
        _status.Text=$"Importado de {ProfileLibrary.SourceTitle(imported.SourceFormat)}: «{imported.Document.Name}», {imported.Document.Operations.Length} {(imported.Document.Operations.Length==1?"operación":"operaciones")}."+
            (known?" Ya hay un perfil con esta identidad en la biblioteca: guardarlo lo reemplazará.":" Aún no está guardado.")+" El archivo original y el proyecto no cambiaron.";
    }

    internal void SaveDraft()
    {
        if(Busy())return;
        if(_doc is null)return;
        if(_official is not null){_status.Text=ReadOnly;return;}
        var d=WithMetadata(_doc);
        string path=_library.PathOf(d);
        if(_savedPath is null&&File.Exists(path)&&!StudioDialog.Confirm(Window.GetWindow(this),"Reemplazar perfil","Ya hay un perfil con la misma identidad en la biblioteca.","Se reemplazará por este. Si quieres conservar los dos, usa «Duplicar» antes."))return;
        var saved=_library.Save(d);
        _doc=saved;_savedPath=path;_dirty=false;_origin=saved.Provenance.SourceFormat;
        Refresh(path);ShowDetail();
        _status.Text="Perfil «"+saved.Name+"» guardado en la biblioteca. El proyecto no cambió.";
    }

    private void Duplicate()
    {
        if(Busy())return;
        if(_doc is null)return;
        if(_official is not null){_=DuplicateOfficial();return;}
        var source=WithMetadata(_doc);
        var copy=ProfileV2.Duplicate(source,Guid.NewGuid(),Shorten(source.Name+" (copia)",120),_clock());
        Show(copy,null,dirty:true,origin:"profile-v2",[]);
        _status.Text="Copia creada con otra identidad. Conserva operaciones, semillas y orden. Aún no está guardada.";
    }

    private void Export()
    {
        if(Busy())return;
        if(_doc is null)return;
        var d=WithMetadata(_doc);
        var dialog=new Microsoft.Win32.SaveFileDialog{Filter="Perfil de Definitive Randomizer|*"+ProfileV2.Extension,FileName=SafeFile(d.Name)+ProfileV2.Extension,OverwritePrompt=true};
        if(dialog.ShowDialog(Window.GetWindow(this))!=true)return;
        ExportTo(d,dialog.FileName);
    }

    internal void ExportTo(ProfileV2Document d,string path)
    {
        if(Busy())return;
        if(!path.EndsWith(ProfileV2.Extension,StringComparison.OrdinalIgnoreCase))path+=ProfileV2.Extension;
        ProfileV2.Save(d,path);
        _status.Text="Perfil exportado a «"+System.IO.Path.GetFileName(path)+"». No incluye la ROM, archivos del juego ni rutas de este equipo.";
    }

    private void ExportTemplate()
    {
        if(Busy())return;
        if(_doc is null)return;
        var d=WithMetadata(_doc);
        string json=ProfileV2Converter.ToGlobalTemplate(d);
        var dialog=new Microsoft.Win32.SaveFileDialog{Filter="Global ROM Template JSON|*.json",FileName="rom_template_"+d.Target.Family.ToLowerInvariant()+".json",OverwritePrompt=true};
        if(dialog.ShowDialog(Window.GetWindow(this))!=true)return;
        File.WriteAllText(dialog.FileName,json,new UTF8Encoding(false));
        _status.Text="Exportado como Global Template a «"+System.IO.Path.GetFileName(dialog.FileName)+"».";
    }

    private void RemoveFromLibrary()
    {
        if(Busy())return;
        if(_doc is null||_savedPath is null||_official is not null)return;
        if(!StudioDialog.Confirm(Window.GetWindow(this),"Retirar perfil","«"+_doc.Name+"» saldrá de la biblioteca.","El archivo se mueve a la carpeta «"+ProfileLibrary.RemovedFolder+"» de la biblioteca; no se borra. El proyecto no cambia."))return;
        string moved=_library.Remove(_savedPath);
        _doc=null;_savedPath=null;_dirty=false;Refresh();ShowDetail();
        _status.Text="Perfil retirado. Se conserva en «"+moved+"».";
    }

    private void OpenFolder()
    {
        if(Busy())return;
        Directory.CreateDirectory(_library.Root);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo{FileName=_library.Root,UseShellExecute=true});
    }

    // ---- editing ----------------------------------------------------------------------------------------------------------

    private void MarkDirty()
    {
        if(Busy())return;
        if(_dirty)return;
        _dirty=true;InvalidatePlan();
        _status.Text="Cambios sin guardar.";
        Refresh();
    }

    private ProfileV2Document WithMetadata(ProfileV2Document d)
    {
        if(_name is null||_author is null||_description is null)return d;
        if(_name.Text.Trim()==d.Name&&_author.Text.Trim()==d.Author&&_description.Text.Replace("\r\n","\n").Trim()==d.Description)return d;
        if(string.IsNullOrWhiteSpace(_name.Text))throw new InvalidOperationException("Escribe un nombre para el perfil.");
        return _doc=ProfileEditing.Metadata(d,_name.Text,_author.Text,_description.Text,_clock());
    }

    /// <summary>Applies an explicit edit to the shown profile (metadata typed so far included) and keeps the selection of the operations that remain.</summary>
    internal void Edit(Func<ProfileV2Document,ProfileV2Document> edit,string message)
    {
        if(Busy()||_doc is null)return;
        if(_official is not null){_status.Text=ReadOnly;return;}
        var before=_selection;
        var edited=edit(WithMetadata(_doc));
        _doc=edited;_dirty=true;
        _selection=before.Where(id=>edited.Operations.Any(o=>o.Id==id)).ToHashSet(StringComparer.Ordinal);
        Refresh();ShowDetail();
        _status.Text=message;
    }

    private void RegenerateSeeds()
    {
        if(Busy())return;
        if(_doc is null)return;
        var (ops,streams,_)=ProfileEditing.RegenerationScope(_doc,executors:_executors);
        if(!StudioDialog.Confirm(Window.GetWindow(this),"Nuevas semillas, mismas reglas",$"{ops} operaciones pasarán a derivar su semilla del perfil y {streams} flujos heredados tendrán una semilla nueva.",
            "El perfil dejará de reproducir el resultado original y dará otra randomización con la misma configuración. Guárdalo como copia si quieres conservar el original."))return;
        Edit(d=>ProfileEditing.Regenerate(d,_clock(),executors:_executors),"Semillas regeneradas: mismas operaciones y configuración, otra randomización. Guarda el perfil para conservarlo.");
    }

    private void RemoveSelectedOperation()
    {
        if(Busy())return;
        if(_doc is null||_grid?.SelectedItem is not OperationRow row){_status.Text="Selecciona en la lista la operación que quieres quitar.";return;}
        if(ProfileEditing.RemovalProblem(_doc,[row.Id]) is {} why){StudioDialog.Notice(Window.GetWindow(this),"No se puede quitar",why);_status.Text="No se quitó: "+why;return;}
        if(!StudioDialog.Confirm(Window.GetWindow(this),"Quitar operación","Se quitará «"+row.Title+"» del perfil.","El perfil la declarará como omitida y su cobertura pasará a ser parcial. Para no aplicarla solo esta vez, desmárcala en lugar de quitarla."))return;
        Edit(d=>ProfileEditing.Remove(d,[row.Id],_clock()),"«"+row.Title+"» se quitó del perfil y quedó declarada como omisión. Guarda el perfil para conservarlo.");
    }

    private void RenameSelectedOperation()
    {
        if(Busy())return;
        if(_doc is null||_grid?.SelectedItem is not OperationRow row||_opTitle is null)return;
        if(string.IsNullOrWhiteSpace(_opTitle.Text)){_status.Text="Escribe un título para la operación.";return;}
        string id=row.Id,title=_opTitle.Text;
        Edit(d=>ProfileEditing.RenameOperation(d,id,title,_clock()),"Operación renombrada. Solo cambia su presentación; su identidad y su semilla se conservan.");
    }

    // ---- selection ----------------------------------------------------------------------------------------------------------

    internal IReadOnlyList<string> Toggle(string id,bool on)
    {
        if(_doc is null)return [];
        if(_run is not null){SyncRows();return [];}
        if(_official is not null){SyncRows();_status.Text="La selección de un perfil oficial la fijan sus complementos. "+ReadOnly;return [];}
        var (selection,also)=ProfileEditing.Toggle(_doc,_selection,id,on);
        _selection=selection;SyncRows();InvalidatePlan();
        if(also.Count>0)_status.Text=(on?"También se marcaron, porque la operación depende de ellas o comparte su flujo: ":"También se desmarcaron, porque dependen de ella o comparten su flujo: ")+string.Join(", ",also.Take(6).Select(t=>"«"+t+"»"))+(also.Count>6?"…":"")+".";
        return also;
    }

    internal void SetSelection(IEnumerable<string> ids)
    {
        if(_doc is null||_run is not null)return;
        if(_official is not null){_status.Text="La selección de un perfil oficial la fijan sus complementos. "+ReadOnly;return;}
        _selection=ids.ToHashSet(StringComparer.Ordinal);
        foreach(var op in _doc.Operations.Where(o=>!_selection.Contains(o.Id)).ToArray())_selection=ProfileEditing.Toggle(_doc,_selection,op.Id,false).Selection;
        SyncRows();InvalidatePlan();
    }

    private void SyncRows()
    {
        _syncing=true;
        try{foreach(var row in _rows)row.Set(_selection.Contains(row.Id));}
        finally{_syncing=false;}
        UpdateSelectionText();
    }

    private void UpdateSelectionText()
    {
        if(_selectionText is null||_doc is null)return;
        string? problem=ProfileV2.SelectionProblem(_doc,_selection);
        _selectionText.Text=$"Se aplicarán {_selection.Count} de {_doc.Operations.Length} operaciones."+(problem is null?"":" "+problem);
    }

    private void DescribeOperation()
    {
        if(_opDetail is null||_opTitle is null||_doc is null)return;
        if(_grid?.SelectedItem is not OperationRow row){_opTitle.IsEnabled=false;_opTitle.Text="";if(_renameRow is not null)_renameRow.Visibility=Visibility.Collapsed;return;}
        var op=_doc.Operations.First(o=>o.Id==row.Id);
        string Title(string id)=>_doc.Operations.FirstOrDefault(o=>o.Id==id)?.Title??id;
        var lines=new List<string>{op.Title+" · "+op.Type+" ("+op.Algo+")"+(op.Section is null?"":" · sección "+op.Section)};
        var status=ProfileV2.Status(op);
        lines.Add(!status.Known?"Tipo desconocido para esta versión.":!status.ConfigValid?"Configuración no admitida.":!Executable(op)?"Sin ejecutor en esta versión: no se puede aplicar.":"Se puede aplicar con el ejecutor del editor.");
        if(op.Requires.Length>0)lines.Add("Requisitos: "+string.Join(", ",op.Requires.Select(Requirement)));
        if(op.DependsOn is {Length:>0})lines.Add("Depende de: "+string.Join(", ",op.DependsOn.Select(Title)));
        if(op.After.Length>0)lines.Add("Se aplica después de: "+string.Join(", ",op.After.Select(Title)));
        if(op.Conflicts.Length>0)lines.Add("Incompatible con: "+string.Join(", ",op.Conflicts.Select(Title)));
        if(op.Preconditions.Length>0)lines.Add($"Precondiciones: {op.Preconditions.Length} (se comprueban al planificar).");
        if(op.Rng.Mode==ProfileOperationRegistry.RngExplicit&&op.Rng.Seed is {} s)lines.Add("Semilla registrada: "+s.Seed32.ToString(CultureInfo.InvariantCulture)+" ("+s.Scheme+")");
        if(op.Rng.Stream is {} stream)lines.Add("Flujo heredado: "+stream);
        if(op.Coverage.Omitted.Length>0)lines.Add("Omite: "+string.Join("; ",op.Coverage.Omitted.Select(o=>o.What+" — "+o.Reason)));
        string config=op.Config.ToJsonString(new JsonSerializerOptions{WriteIndented=false});
        lines.Add("Configuración: "+(config.Length>600?config[..600]+"…":config));
        _opDetail.Text=string.Join("\n",lines);
        _opTitle.IsEnabled=true;_opTitle.Text=op.Title;if(_renameRow is not null)_renameRow.Visibility=Visibility.Visible;
    }

    // ---- plan and run -------------------------------------------------------------------------------------------------------

    private void InvalidatePlan()
    {
        if(_run is not null)return;
        _plan=null;
        if(_applyButton is not null)_applyButton.IsEnabled=false;
        if(_planHeadline is not null&&_doc is not null)_planHeadline.Text=Compatibility(_doc).Compatible?"Sin planificar (cambió el perfil, la selección o la semilla).":"Este perfil no se puede aplicar a este proyecto.";
        _planList?.Children.Clear();
    }

    /// <summary>The document and options the run uses: the shown profile (metadata typed so far included), the selection and the seed chosen for this run.</summary>
    internal (ProfileV2Document Document,ProfileRunOptions Options) RunRequest()
    {
        var d=WithMetadata(_doc??throw new InvalidOperationException("Elige un perfil."));
        string asked=_runSeed?.Text.Trim()??"";
        bool other=d.Seed.Policy==ProfileV2.Fixed?_runAnother?.IsChecked==true:_runOther?.IsChecked==true;
        ulong? master=null;int? draw=null;
        if(other)
        {
            if(d.Seed.Scheme==DrSeed.Scheme)
            {
                if(!ulong.TryParse(asked,NumberStyles.None,CultureInfo.InvariantCulture,out ulong m))throw new InvalidOperationException("La semilla debe ser un número entero entre 0 y 18446744073709551615.");
                master=m;
            }
            else
            {
                if(!int.TryParse(asked,NumberStyles.None,CultureInfo.InvariantCulture,out int v))throw new InvalidOperationException("La semilla de una receta convertida es un número entero entre 0 y 2147483647.");
                draw=v;
            }
            // Another seed with the same rules: the same operations, run per-run with the master asked for. The saved profile is unchanged.
            if(d.Seed.Policy==ProfileV2.Fixed)d=ProfileEditing.Check(d with {Seed=new(d.Seed.Scheme,ProfileV2.PerRun)});
        }
        var options=new ProfileRunOptions{Selection=_selection.ToArray(),Master=master,LegacyDraw=draw,Report=message=>Dispatcher.BeginInvoke(()=>{if(_runProgress is not null)_runProgress.Text=message;})};
        return (d,options);
    }

    internal void MakePlan()
    {
        if(Busy()||_doc is null)return;
        InvalidatePlan();
        try
        {
            var (d,options)=RunRequest();
            _plan=ProfileRunner.Plan(d,_project,options,_executors);
        }
        catch(Exception e)when(e is InvalidOperationException or ProfileV2Exception)
        {
            if(_planHeadline is not null)_planHeadline.Text="No se pudo planificar: "+e.Message;
            _status.Text="No se pudo planificar: "+e.Message;return;
        }
        ShowPlan(_plan);
    }

    private void ShowPlan(ProfilePlan plan)
    {
        if(_planList is null||_planHeadline is null)return;
        _planList.Children.Clear();
        string Title(string? id)=>id is null?"":plan.Document.Operations.FirstOrDefault(o=>o.Id==id)?.Title is {} t?"«"+t+"»: ":"";
        if(plan.Executable)
        {
            int random=plan.Units.Count(u=>u.Rng is not null||u.LegacySeed is not null);
            _planHeadline.Text=$"Listo para aplicar: {plan.Operations.Count()} operaciones en {plan.Units.Count} pasos.";
            _planList.Children.Add(Soft("Semilla de la aplicación: "+(plan.Master is {} m?DrSeed.Format(m):plan.Options.LegacyDraw is {} l?l.ToString(CultureInfo.InvariantCulture)+" (flujo heredado)":"no se usa")+$" · {random} pasos usan azar.",0,2));
            var potential=ProfileOperationRegistry.Min(plan.Operations.Select(o=>o.Reproduction.Potential));
            _planList.Children.Add(Soft("Reproducción posible de lo seleccionado: "+Potential(potential)+(plan.Operations.Count()<plan.Document.Operations.Length?" · Selección parcial: la aplicación tendrá cobertura parcial.":""),0,2));
            int mismatched=plan.InputsMatch.Count(p=>p.Value==false);
            if(mismatched>0)_planList.Children.Add(Soft($"Aviso: {mismatched} operaciones leen datos distintos de los registrados; se aplican con las mismas reglas y semilla, pero el resultado puede no ser idéntico al original.",0,2));
        }
        else
        {
            _planHeadline.Text=plan.Units.Count==0&&plan.Problems.Count==0?"No hay nada que aplicar.":$"Bloqueado: {plan.Problems.Count} motivos impiden aplicar esta selección.";
            foreach(var p in plan.Problems.Take(30))_planList.Children.Add(Problem("• "+Title(p.Operation)+p.Message+" ("+p.Code+")"));
            if(plan.Problems.Count>30)_planList.Children.Add(Soft($"• … y {plan.Problems.Count-30} más.",0,2));
            if(MintIconDownloadButton.Needed(plan.Problems.Select(p=>plan.Document.Operations.FirstOrDefault(o=>o.Id==p.Operation)?.Type)))
                _planList.Children.Add(MintIconDownloadButton.Create(text=>_status.Text=text,MakePlan));
            if(plan.Problems.Any(p=>p.Operation is not null))_planList.Children.Add(Soft("Puedes desmarcar en «Operaciones» lo que no se puede aplicar y planificar de nuevo.",0,6));
        }
        foreach(string n in plan.Notes.Distinct().Take(12))_planList.Children.Add(Soft("• "+n,0,2));
        if(_applyButton is not null)_applyButton.IsEnabled=plan.Executable;
        _status.Text=plan.Executable?"Plan listo. Nada se ha escrito todavía.":"El plan está bloqueado. Nada se ha escrito.";
    }

    internal async Task<ProfileRunReport?> ApplyAsync()
    {
        if(Busy()||_plan is not {Executable:true} plan)return null;
        if(!StudioDialog.Confirm(Window.GetWindow(this),"Aplicar perfil",$"«{plan.Document.Name}» · {plan.Operations.Count()} operaciones",
            "Se aplicará al proyecto abierto como una sola transacción y quedará en el historial. Si algo falla o cancelas, el proyecto no cambia. La ROM se reconstruye después con Reconstruir ROM."))return null;
        _run=new CancellationTokenSource();LastGuide=LastGuideError=null;
        ProfileRunReport? report=null;string? failure=null;
        // The window stays usable so «Cancelar» works; leaving the section is refused while running (ConfirmLeave) and the runner
        // refuses to commit over any concurrent change of the project or its history (source-changed).
        SetRunning(true);
        UiProgress.Begin("Perfil · aplicando operaciones…");
        try{report=await Task.Run(()=>ProfileRunner.ExecuteAsync(plan,_project,_run.Token));}
        catch(OperationCanceledException){failure="Aplicación cancelada. El proyecto no cambió.";}
        catch(ProfileRunException e){failure="No se aplicó ("+e.Code+"): "+e.Message+" El proyecto no cambió.";}
        catch(Exception e)when(e is InvalidOperationException or IOException or UnauthorizedAccessException){failure="No se aplicó: "+e.Message+" El proyecto no cambió.";}
        finally{UiProgress.End();_run.Dispose();_run=null;SetRunning(false);}
        _plan=null;if(_applyButton is not null)_applyButton.IsEnabled=false;
        if(report is null)
        {
            if(_planHeadline is not null)_planHeadline.Text=failure??"No se aplicó.";
            _status.Text=failure??"No se aplicó.";return null;
        }
        LastReport=report;
        string summary=Summary(report);
        // P2.2-G: the level guide of the project as the application left it. Read-only; a failure here is reported and nothing else.
        var guideHeader=_official is {} official?LevelGuideHeader.ForOfficial("Gestor de perfiles",official,_catalog.Catalog?.Manifest.CatalogVersion??"(versión no disponible)",report.Master):
            new LevelGuideHeader("Gestor de perfiles",plan.Document.Name,null,report.Master);
        string guidePath=LevelGuide.ProjectPath(_project.ProjectRoot);
        UiProgress.Begin("Perfil · guía de niveles…");
        try{LastGuideError=await Task.Run(()=>LevelGuide.TryWrite(_project,guideHeader,guidePath));}
        finally{UiProgress.End();}
        LastGuide=LastGuideError is null?guidePath:null;
        summary+=LastGuide is not null?"\nGuía de niveles: "+LastGuide:"\nNo se pudo generar la guía de niveles ("+LastGuideError+"). El perfil sí se aplicó.";
        if(_planHeadline is not null)_planHeadline.Text="Perfil aplicado.";
        _planList?.Children.Clear();_planList?.Children.Add(Soft(summary,0,2));
        _status.Text="Perfil aplicado y registrado en el historial. Usa Reconstruir ROM para generarla.";
        FillApplications();
        LevelGuideUi.Notice(Window.GetWindow(this),"Perfil aplicado",$"«{plan.Document.Name}» · {report.Units.Count} pasos",summary,LastGuide);
        if(_afterApply is not null)
        {
            try{await _afterApply();}
            catch(Exception e){StudioDialog.Notice(Window.GetWindow(this),"Cambios aplicados","Los archivos y el historial se guardaron, pero no se pudo recargar la interfaz. Vuelve a abrir el proyecto antes de seguir editando.",e.Message);}
        }
        return report;
    }

    internal static string Summary(ProfileRunReport r)
    {
        var lines=new List<string>
        {
            $"{r.Units.Count} pasos aplicados · {r.Units.Sum(u=>u.Files.Length)} archivos modificados.",
            "Semilla de la aplicación: "+(r.Master??"no se usa (semillas registradas o flujo heredado)")+".",
            "Cobertura: "+(r.Coverage=="complete"?"completa":"parcial")+(r.CoverageReasons.Count>0?" ("+string.Join("; ",r.CoverageReasons.Take(3))+(r.CoverageReasons.Count>3?"…":"")+")":"")+".",
            "Reproducción posible: "+Potential(r.Potential)+". No verificada: aplicar no compara el resultado con otra ejecución.",
            r.Reversible?"Se puede deshacer entera desde «Aplicaciones de perfiles» o desde el historial.":"No se puede deshacer entera: "+r.Irreversible,
        };
        foreach(string w in r.Units.SelectMany(u=>u.Warnings).Concat(r.Notes).Concat(r.Limitations).Distinct().Take(8))lines.Add("• "+w);
        return string.Join("\n",lines);
    }

    private void SetRunning(bool running)
    {
        if(_planButton is not null)_planButton.IsEnabled=!running&&_doc is not null&&Compatibility(_doc).Compatible;
        if(_applyButton is not null)_applyButton.IsEnabled=false;
        if(_cancelButton is not null)_cancelButton.Visibility=running?Visibility.Visible:Visibility.Collapsed;
        if(_runProgress is not null){_runProgress.Visibility=running?Visibility.Visible:Visibility.Collapsed;_runProgress.Text=running?"Preparando una copia privada del proyecto…":"";}
        if(_planHeadline is not null&&running)_planHeadline.Text="Aplicando… puedes cancelar: el proyecto solo cambia al final.";
        // Only the progress and «Cancelar» stay usable: the library, the side actions, the profile header, the other detail tabs, the seed
        // of the run and the undo/redo of applications are disabled, and their actions are refused by Busy() as well.
        _list.IsEnabled=!running;_officialList.IsEnabled=!running;
        if(_sideActions is not null)_sideActions.IsEnabled=!running;
        foreach(var tab in Tabs.Items.OfType<TabItem>().Skip(1))tab.IsEnabled=!running;
        if(_detailHost.Content is DockPanel detail)foreach(var child in detail.Children.OfType<StackPanel>())child.IsEnabled=!running;
        if(DetailTabs is not null)
        {
            if(running)DetailTabs.SelectedIndex=3;
            foreach(var tab in DetailTabs.Items.OfType<TabItem>().Take(3))tab.IsEnabled=!running;
        }
        if(_runSeedPanel is not null)_runSeedPanel.IsEnabled=!running;
        if(_applications is not null)_applications.IsEnabled=!running;
    }

    private void FillApplications()
    {
        if(_applications is null)return;
        _applications.Children.Clear();
        IReadOnlyList<ProfileApplicationSummary> list;
        try{list=ProfileApplications.List(_project);}
        catch(Exception e)when(e is IOException or InvalidDataException or JsonException){_applications.Children.Add(Soft("No se pudo leer el historial: "+e.Message,0,2));return;}
        if(list.Count==0){_applications.Children.Add(Soft("Todavía no se ha aplicado ningún perfil en este proyecto.",0,2));return;}
        var names=_entries.Where(e=>e.Document is not null).GroupBy(e=>e.Document!.Id).ToDictionary(g=>g.Key,g=>g.First().Document!.Name);
        foreach(var c in _officials)if(c.Selection is {} s)names[s.Document.Id]=s.Document.Name;
        if(_doc is not null)names[_doc.Id]=_doc.Name;
        foreach(var a in list)
        {
            var row=new DockPanel{Margin=new Thickness(0,2,0,4)};
            var button=Act(null,a.Applied?"Deshacer":"Rehacer",()=>UndoOrRedo(a),EditorPresentation.ActionRole.Tertiary);
            button.IsEnabled=_run is null&&(!a.Applied||a.Irreversible is null);
            if(a.Applied&&a.Irreversible is not null)button.ToolTip=a.Irreversible;
            DockPanel.SetDock(button,Dock.Right);row.Children.Add(button);
            string name=names.TryGetValue(a.ProfileId,out var n)?"«"+n+"»":"Perfil "+(a.ProfileId.Length>8?a.ProfileId[..8]:a.ProfileId);
            var text=Text(name+" · "+a.Time.ToLocalTime().ToString("g",CultureInfo.CurrentCulture)+" · "+a.Entries+" registros · "+(a.Applied?"vigente":"deshecha"),12.5,false);
            text.VerticalAlignment=VerticalAlignment.Center;text.TextTrimming=TextTrimming.CharacterEllipsis;row.Children.Add(text);
            _applications.Children.Add(row);
        }
    }

    internal async Task UndoOrRedo(ProfileApplicationSummary a)
    {
        if(Busy())return;
        string verb=a.Applied?"Deshacer":"Rehacer";
        if(!StudioDialog.Confirm(Window.GetWindow(this),verb+" aplicación del perfil",a.Applied?"Se restaurarán los archivos anteriores a la aplicación entera.":"Se recuperarán los archivos que dejó la aplicación.","No se vuelve a randomizar nada. Queda registrado en el historial."))return;
        try
        {
            using(UiProgress.BlockInteraction())
            {
                UiProgress.Begin("Perfil · "+verb.ToLowerInvariant()+"…");
                try{await Task.Run(()=>a.Applied?ProfileRunner.Undo(_project,a.ApplicationId):ProfileRunner.Redo(_project,a.ApplicationId));}
                finally{UiProgress.End();}
            }
            _status.Text=a.Applied?"Aplicación deshecha: los archivos volvieron a su estado anterior.":"Aplicación rehecha sin volver a randomizar.";
            // P2.2-J: the level guide follows the history (regenerated, or removed when no profile is in force).
            var guide=await Task.Run(()=>LevelGuide.Follow(_project,_catalog.Catalog,id=>_library.List().FirstOrDefault(e=>e.Document?.Id==id)?.Document?.Name));
            LastGuide=guide.Path;LastGuideError=guide.Error;
            _status.Text+=" "+guide.Message;
            FillApplications();InvalidatePlan();
            if(_afterApply is not null)await _afterApply();
        }
        catch(Exception e)when(e is InvalidOperationException or IOException or UnauthorizedAccessException)
        {_status.Text="No se pudo "+verb.ToLowerInvariant()+": "+e.Message;StudioDialog.Notice(Window.GetWindow(this),verb,e.Message);}
    }

    // ---- presentation helpers ---------------------------------------------------------------------------------------------

    internal (bool Compatible,string Verdict) Compatibility(ProfileV2Document d)
    {
        var target=ProfileTarget.Of(_project);
        if(d.Target.Platform!=target.Platform||!d.Target.Family.Equals(target.Family,StringComparison.OrdinalIgnoreCase))
            return (false,"Es de "+ShareableProfile.GameTitle(d.Target.Family)+" y el proyecto abierto es "+ShareableProfile.GameTitle(target.Family)+": puedes revisarlo, editarlo y exportarlo, pero no aplicarlo aquí.");
        if(GamesLimited(d))
            return (false,"Está limitado a "+string.Join(", ",d.Target.Games)+" y el proyecto solo se identifica como "+ShareableProfile.GameTitle(target.Family)+": no se puede comprobar el juego concreto.");
        int runnable=d.Operations.Count(Executable);
        return (true,"Compatible con este proyecto ("+ShareableProfile.GameTitle(target.Family)+")"+(runnable<d.Operations.Length?$" · {Unusable(d.Operations.Length-runnable)} en esta versión":"")+".");
    }

    private static bool GamesLimited(ProfileV2Document d)=>ProfileV2.Platforms.TryGetValue(d.Target.Platform,out var families)&&families.TryGetValue(d.Target.Family,out var family)&&
        !family.Games.All(g=>d.Target.Games.Contains(g,StringComparer.OrdinalIgnoreCase));

    private bool Executable(ProfileV2Operation op)
    {
        var status=ProfileV2.Status(op);
        return status.Known&&status.ConfigValid&&status.Executable&&(_executors??ProfileExecutorRegistry.Default).Find(op.Type) is not null;
    }

    internal static string Potential(string p)=>p switch{"exact"=>"exacta","seeded"=>"con la misma semilla","rules"=>"solo las reglas","none"=>"no reproducible",_=>p};
    private static string PotentialHelp(string p)=>p switch
    {
        "exact"=>"Con la misma base y la misma semilla puede dar exactamente el mismo resultado.",
        "seeded"=>"Con la misma semilla repite los sorteos, pero el resultado puede variar si cambian los datos de partida.",
        "rules"=>"Repite la configuración y las reglas, no los resultados concretos.",
        _=>"Algunas operaciones no se pueden repetir.",
    };
    internal static string RngText(ProfileV2Operation op)=>op.Rng.Mode switch
    {
        ProfileOperationRegistry.RngNone=>"Sin azar",ProfileOperationRegistry.RngDerived=>"Del perfil",
        ProfileOperationRegistry.RngExplicit=>"Registrada",ProfileOperationRegistry.RngShared=>"Flujo heredado",_=>op.Rng.Mode,
    };
    /// <summary>«1 operación no se puede aplicar», «2 operaciones no se pueden aplicar».</summary>
    internal static string Unusable(int n)=>n==1?"1 operación no se puede aplicar":n+" operaciones no se pueden aplicar";
    private static string Requirement(string r)=>r.StartsWith("game:",StringComparison.Ordinal)?"juego "+ShareableProfile.GameTitle(r[5..].ToUpperInvariant()):
        r.StartsWith("patch:",StringComparison.Ordinal)?"parche "+r[6..]:r.StartsWith("capability:",StringComparison.Ordinal)?"capacidad "+r[11..]:r;

    private static string SafeFile(string name)
    {
        var chars=name.Select(c=>System.IO.Path.GetInvalidFileNameChars().Contains(c)?'_':c).ToArray();
        string text=new string(chars).Trim();
        return text.Length==0?"perfil":text.Length>60?text[..60]:text;
    }
    private static string Shorten(string text,int max)=>text.Length<=max?text:text[..max];

    private TextBlock Text(string text,double size,bool strong)
    {
        var t=new TextBlock{Text=text,FontSize=size,FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,TextWrapping=TextWrapping.Wrap};
        t.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");return t;
    }
    private TextBlock Soft(string text,double top,double bottom)
    {
        var t=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,top,0,bottom)};
        t.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");return t;
    }
    private TextBlock Problem(string text)
    {
        var t=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,3)};
        t.SetResourceReference(TextBlock.ForegroundProperty,"ErrorText");return t;
    }
    private Border Badge(string text,bool attention)
    {
        var t=new TextBlock{Text=text,FontSize=11.5,FontWeight=FontWeights.SemiBold};t.SetResourceReference(TextBlock.ForegroundProperty,attention?"BadgeText":"TextSoft");
        var b=new Border{Child=t,CornerRadius=new CornerRadius(9),Padding=new Thickness(9,3,9,3),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0)};
        b.SetResourceReference(Border.BackgroundProperty,attention?"BadgeFill":"Surface");return b;
    }
    private static Border Panel(UIElement child)
    {
        var b=new Border{Child=child,Padding=new Thickness(14)};b.SetResourceReference(StyleProperty,"EditorPanel");return b;
    }
    private StackPanel Card(StackPanel parent,string heading)
    {
        var stack=new StackPanel();
        var h=new TextBlock{Text=heading,Margin=new Thickness(0,0,0,6)};h.SetResourceReference(StyleProperty,"SectionHeading");stack.Children.Add(h);
        var b=Panel(stack);b.Margin=new Thickness(0,0,0,12);parent.Children.Add(b);return stack;
    }
    private TextBox Field(StackPanel parent,string label,string value,int max,bool multiline)
    {
        var caption=new TextBlock{Text=label,Margin=new Thickness(0,4,0,3)};caption.SetResourceReference(StyleProperty,"FieldCaption");parent.Children.Add(caption);
        var box=new TextBox{Text=value,MaxLength=max,AcceptsReturn=multiline,TextWrapping=TextWrapping.Wrap,MinHeight=multiline?60:0,MaxHeight=multiline?140:double.PositiveInfinity,
            VerticalScrollBarVisibility=multiline?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled,Margin=new Thickness(0,0,0,6),VerticalContentAlignment=multiline?VerticalAlignment.Top:VerticalAlignment.Center};
        AutomationProperties.SetName(box,label);parent.Children.Add(box);return box;
    }
    private static ScrollViewer Scroll(UIElement content)=>new(){Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
    private TabItem Tab(string header,FrameworkElement content)=>new(){Header=header,Content=content,Style=(Style)FindResource("UnderlineTabItem")};
    private Button Act(System.Windows.Controls.Panel? panel,string title,Action action,EditorPresentation.ActionRole role=EditorPresentation.ActionRole.Secondary,string? tip=null)
    {
        var b=new Button{Content=title,Margin=new Thickness(0,0,8,6),ToolTip=tip};
        b.Click+=(_,_)=>
        {
            try{action();}
            catch(Exception e)when(e is InvalidOperationException or ProfileV2Exception or IOException or UnauthorizedAccessException or JsonException or ArgumentException)
            {_status.Text=e.Message;StudioDialog.Error(Window.GetWindow(b),"Perfiles",e.Message);}
        };
        EditorPresentation.StyleAction(b,role);panel?.Children.Add(b);return b;
    }
    private Button Act(System.Windows.Controls.Panel? panel,string title,Func<Task> action,EditorPresentation.ActionRole role=EditorPresentation.ActionRole.Tertiary)=>
        Act(panel,title,()=>{_=action();},role);

    /// <summary>One row of the operations grid. Ticking goes through <see cref="Toggle"/>, which keeps dependencies and streams consistent.</summary>
    internal sealed class OperationRow(ProfileManagerView owner,ProfileV2Operation op,int order,bool executable,bool selected):INotifyPropertyChanged
    {
        private bool _selected=selected;
        public event PropertyChangedEventHandler? PropertyChanged;
        public string Id=>op.Id;
        public int Order=>order;
        public string Title=>op.Title;
        public string Seed=>RngText(op);
        public string Reproduction=>Potential(op.Reproduction.Potential)+(op.Coverage.Level=="partial"?" · parcial":"");
        public string State=>executable?"Se puede aplicar":"No disponible";
        public bool Selected
        {
            get=>_selected;
            set{if(value==_selected||owner._syncing)return;_selected=value;PropertyChanged?.Invoke(this,new(nameof(Selected)));owner.Toggle(op.Id,value);}
        }
        internal void Set(bool value){if(value==_selected)return;_selected=value;PropertyChanged?.Invoke(this,new(nameof(Selected)));}
    }
}
