using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Nds;
using Button=System.Windows.Controls.Button;
using HorizontalAlignment=System.Windows.HorizontalAlignment;
using ListBox=System.Windows.Controls.ListBox;
using TextBox=System.Windows.Controls.TextBox;
using UserControl=System.Windows.Controls.UserControl;
namespace ThreeDS.Progressive;

/// <summary>
/// «Batch ROM Builder» of the DS games: several ROMs from the open one with a profile («Mi biblioteca» and «Oficiales» in the same space, as in
/// 3DS and Sword/Shield) or, with none chosen, with the Global Template of the page. The open ROM and its session never change.
/// </summary>
internal sealed class NdsBatchPanel:UserControl
{
    private readonly NdsSession _project;private readonly Func<JsonObject?> _template;private readonly Func<string,Func<IProgress<string>,IReadOnlyList<string>>,Task<IReadOnlyList<string>>> _run;
    private readonly ProfileLibrary _library;private readonly OfficialCatalogState _catalog;private readonly string _game;
    private readonly ListBox _list=new(){BorderThickness=new Thickness(0),HorizontalContentAlignment=HorizontalAlignment.Stretch},_officials=new(){BorderThickness=new Thickness(0),HorizontalContentAlignment=HorizontalAlignment.Stretch};
    private readonly System.Windows.Controls.TabControl _tabs;private readonly StackPanel _chosen=new();private readonly Button _clear;
    private readonly TextBox _count=new(){Text="3",Width=70},_name,_master=new(){MinWidth=220};
    private readonly TextBlock _result=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0)};
    private ProfileV2Document? _profile;private OfficialSelection? _official;private bool _syncing,_busy;
    internal System.Windows.Controls.TabControl SourceTabs=>_tabs;
    internal OfficialSelection? CurrentOfficial=>_official;
    internal ProfileV2Document? CurrentProfile=>_profile;
    internal string ResultText=>_result.Text;

    /// <param name="run">Runs the build with the page blocked and its progress shown; it returns the ROMs written.</param>
    internal NdsBatchPanel(NdsSession project,Func<JsonObject?> template,Func<string,Func<IProgress<string>,IReadOnlyList<string>>,Task<IReadOnlyList<string>>> run,ProfileLibrary? library=null,OfficialCatalogState? officialCatalog=null)
    {
        _project=project;_template=template;_run=run;_library=library??new ProfileLibrary(ProfileLibrary.DefaultRoot);_catalog=officialCatalog??OfficialCatalogResources.Current;_game=NdsProfiles.GameOf(project.GameCode);
        SetResourceReference(ForegroundProperty,"TextMain");_name=new(){Text="Definitive-"+project.GameCode,MinWidth=200};
        var grid=new Grid();Content=grid;grid.ColumnDefinitions.Add(new(){Width=new GridLength(270)});grid.ColumnDefinitions.Add(new(){Width=new GridLength(16)});grid.ColumnDefinitions.Add(new());
        AutomationProperties.SetName(_list,"Perfiles de la biblioteca para el lote");AutomationProperties.SetName(_officials,"Perfiles oficiales para el lote");
        _tabs=ProfileSourceTabs.Create(this,_list,"Crea perfiles en la sección Perfiles.",_officials,_catalog.Catalog is null?"El catálogo oficial no está disponible ("+_catalog.Code+").":null);_tabs.Height=360;_tabs.VerticalAlignment=VerticalAlignment.Top;grid.Children.Add(_tabs);
        _list.SelectionChanged+=(_,_)=>{if(!_syncing&&_list.SelectedItem is ListBoxItem {Tag:ProfileV2Document d})Use(d,null);};
        _officials.SelectionChanged+=(_,_)=>{if(!_syncing&&_officials.SelectedItem is ListBoxItem {Tag:OfficialSelection s})Use(s.Document,s);};
        var right=new StackPanel();Grid.SetColumn(right,2);grid.Children.Add(right);right.Children.Add(_chosen);
        _clear=new Button{Content="Usar el Global Template",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,8,0,0),ToolTip="Deja el perfil y genera el lote con el template creado o cargado arriba."};EditorPresentation.StyleAction(_clear,EditorPresentation.ActionRole.Tertiary);_clear.Click+=(_,_)=>Use(null,null);right.Children.Add(_clear);
        var fields=new WrapPanel{Margin=new Thickness(0,10,0,0)};right.Children.Add(fields);
        void Field(string label,string name,FrameworkElement control){AutomationProperties.SetName(control,name);var p=new StackPanel{Margin=new Thickness(0,0,12,8)};p.Children.Add(new TextBlock{Text=label,Margin=new Thickness(0,0,0,4)});p.Children.Add(control);fields.Children.Add(p);}
        Field((project.Output=="ROM"?"ROMs":"Mods")+" (1-20)",project.Output=="ROM"?"Cantidad de ROMs":"Cantidad de mods",_count);Field("Nombre base","Nombre base",_name);Field("Semilla del lote · vacía = nueva","Semilla del lote",_master);
        var build=new Button{Content="Generar lote…",HorizontalAlignment=HorizontalAlignment.Left};AutomationProperties.SetName(build,"Generar lote");EditorPresentation.StyleAction(build,EditorPresentation.ActionRole.Primary);right.Children.Add(build);right.Children.Add(_result);
        build.Click+=async(_,_)=>
        {
            if(_busy||Problem() is {} problem&&Say(problem))return;
            var folder=new Microsoft.Win32.OpenFolderDialog{Title="Carpeta de salida del lote"};if(folder.ShowDialog(Window.GetWindow(this))==true)await BuildAsync(folder.FolderName);
        };
        Loaded+=(_,_)=>RefreshLibrary();
        foreach(var s in NdsProfilesView.OfficialsOf(_catalog,_game))_officials.Items.Add(NdsProfilesView.OfficialItem(s));
        RefreshLibrary();Use(null,null);
    }
    private bool Say(string text){_result.Text=text;return true;}
    internal void RefreshLibrary()
    {
        if(_busy)return;_syncing=true;
        try
        {
            _list.Items.Clear();
            foreach(var e in _library.List().Where(e=>e.Document is {} d&&NdsProfiles.IsFor(d,_game)))
            {
                var detail=new TextBlock{Text=e.Document!.Operations.Length+(e.Document.Operations.Length==1?" operación":" operaciones")};detail.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");
                var item=new ListBoxItem{Tag=e.Document,Content=new StackPanel{Margin=new Thickness(2,4,2,4),Children={new TextBlock{Text=e.Name,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis},detail}}};AutomationProperties.SetName(item,"Perfil "+e.Name);
                _list.Items.Add(item);if(_official is null&&_profile?.Id==e.Document.Id)_list.SelectedItem=item;
            }
        }
        finally{_syncing=false;}
    }
    /// <summary>The profile of the batch: one of the library, an official one with its add-ons, or none (the Global Template).</summary>
    internal void Use(ProfileV2Document? d,OfficialSelection? s)
    {
        if(_busy)return;
        if(_profile?.Id!=d?.Id)_master.Text="";
        _profile=d;_official=s;_syncing=true;
        try{if(s is null)_officials.SelectedItem=null;if(d is null||s is not null)_list.SelectedItem=null;if(d is not null)_tabs.SelectedIndex=s is null?0:1;}finally{_syncing=false;}
        bool fixedSeed=d?.Seed.Policy==ProfileV2.Fixed;if(fixedSeed)_master.Text=d!.Seed.Master!;_master.IsEnabled=d is not null&&!fixedSeed;_clear.Visibility=d is null?Visibility.Collapsed:Visibility.Visible;
        _chosen.Children.Clear();TextBlock Text(string text,bool heading=false){var t=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,4)};if(heading){t.FontSize=17;t.FontWeight=FontWeights.SemiBold;}else t.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");_chosen.Children.Add(t);return t;}
        if(d is null){Text("Sin perfil: se usa el Global Template",true);Text("Elige un perfil de tu biblioteca o uno oficial. Sin perfil, cada "+_project.Output+" repite el template de arriba con semillas nuevas.");return;}
        Text(d.Name,true);if(!string.IsNullOrWhiteSpace(d.Description))Text(d.Description);
        if(s is not null)NdsProfilesView.OfficialCards(_chosen,s,_game,true,SetAddons);
        Text("Cada "+_project.Output+" tiene su propia semilla, derivada de la del lote. El informe del lote guarda lo necesario para repetirlo y el nivel de cada jefe.").Margin=new Thickness(0,12,0,0);
    }
    internal void SetAddons(IReadOnlyCollection<string> addons)
    {
        if(_official is not {} s||_catalog.Catalog is not {} catalog)return;
        try{var next=NdsProfiles.Select(catalog,s.Profile.Key,_game,addons);Use(next.Document,next);}catch(OfficialCatalogException e){Use(s.Document,s);_result.Text="No se puede usar esa combinación: "+e.Message;}
    }
    private string? Problem()=>_profile is null&&_template() is null?"Elige un perfil, o crea o carga un template.":!int.TryParse(_count.Text,out int n)||n is <1 or >20?"Cantidad entre 1 y 20.":
        string.IsNullOrWhiteSpace(_name.Text)?"Escribe un nombre base.":_profile is not null&&!string.IsNullOrWhiteSpace(_master.Text)&&!DrSeed.TryParse(_master.Text.Trim(),out _)?"La semilla del lote no es válida. Escribe una semilla de Definitive Randomizer o deja el campo vacío.":null;
    internal async Task BuildAsync(string folder)
    {
        if(_busy||Problem() is {} problem&&Say(problem))return;
        int count=int.Parse(_count.Text);string name=_name.Text.Trim();var profile=_profile;var official=_official;ulong master=string.IsNullOrWhiteSpace(_master.Text)?DrSeed.NewMaster():DrSeed.TryParse(_master.Text.Trim(),out ulong typed)?typed:0;
        var template=_template()?.DeepClone() as JsonObject;_busy=true;IsEnabled=false;
        try
        {
            var written=await _run("Generando lote…",progress=>profile is null?_project.Batch(_=>template!,true,count,folder,name,progress,CancellationToken.None):NdsProfiles.Batch(_project,profile,master,count,folder,name,official,progress));
            if(profile is not null)_master.Text=profile.Seed.Policy==ProfileV2.Fixed?profile.Seed.Master!:DrSeed.Format(master);
            _result.Text=(_project.Output=="ROM"?$"{written.Count} ROM generadas y verificadas en {folder}.":$"{written.Count} mods generados en {folder}.")+(profile is null?"":" Semilla del lote: "+_master.Text+". El informe es "+name+"-lote.json.");
        }
        catch(Exception ex)when(ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or UnauthorizedAccessException or ProfileV2Exception){_result.Text="No se pudo generar el lote: "+ex.Message;}
        finally{_busy=false;IsEnabled=true;}
    }
}
