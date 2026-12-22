using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Switch;
using Button=System.Windows.Controls.Button;
using TextBox=System.Windows.Controls.TextBox;
using ComboBox=System.Windows.Controls.ComboBox;
using UserControl=System.Windows.Controls.UserControl;
namespace ThreeDS.Progressive;
internal sealed class SwitchAutomationView:UserControl
{
    private readonly SwordShieldProject _project;private readonly Action _changed;private readonly bool _batch;
    private readonly TextBox _summary=new(){IsReadOnly=true,AcceptsReturn=true,VerticalContentAlignment=VerticalAlignment.Top,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    private readonly TextBlock _status=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,0)};
    private readonly TextBox _count=new(){Text="1",Width=90},_name=new(){Text="Definitive-SWSH",MinWidth=200};
    private readonly ComboBox _layout=new(){ItemsSource=new[]{"Atmosphère · ROMFS","Ryujinx · ROMFS y runtime"},SelectedIndex=1,MinWidth=210};
    private readonly StackPanel _actions=new();private readonly Button _apply=new(){Content="Aplicar cambios",IsEnabled=false};
    private string? _loadedPath;private JsonObject? _document;private ProfileV2Document? _profile;private OfficialSelection? _official;private readonly OfficialCatalogState _catalog;private readonly StackPanel _addons=new();private readonly ComboBox _officials=new(){MinWidth=260};private bool _syncing;private ulong? _lastMaster;private readonly TextBox _master=new(){MinWidth=220};private SwitchGlobalPreview? _preview;private CancellationTokenSource? _cancel;
    internal bool Busy{get;private set;}
    internal SwitchAutomationView(SwordShieldProject project,bool batch,Action changed,OfficialCatalogState? officialCatalog=null)
    {
        _project=project;_catalog=officialCatalog??OfficialCatalogResources.Current;_batch=batch;_changed=changed;SetResourceReference(BackgroundProperty,"Bg");SetResourceReference(ForegroundProperty,"TextMain");var root=new DockPanel{Margin=new Thickness(20)};Content=root;
        var top=new StackPanel();DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);top.Children.Add(new TextBlock{Text=batch?"Batch ROM Builder":"Global Template",FontSize=23,FontWeight=FontWeights.SemiBold});top.Children.Add(new TextBlock{Text=batch?"Genera mods independientes desde la extracción original y la receta. Cada ejecución usa semillas nuevas. Los cambios de sesión solo se incluyen si forman parte de la receta.":"Carga una receta de Switch o créala desde el historial. Previsualizar no cambia el proyecto; aplicar añade cada operación al historial. Los cambios manuales prevalecen y el runtime se prepara al final.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,14)});
        top.Children.Add(_actions);var buttons=new WrapPanel();_actions.Children.Add(buttons);
        void Add(string label,Action action,EditorPresentation.ActionRole role=EditorPresentation.ActionRole.Secondary){var b=new Button{Content=label,Margin=new Thickness(0,0,8,8)};EditorPresentation.StyleAction(b,role);b.Click+=(_,_)=>{try{action();}catch(Exception ex){Error(ex);}};buttons.Children.Add(b);}
        Add("Cargar Global Template…",Load);Add("Crear desde historial",()=>{var captured=project.CaptureGlobal();SetProfile(null);if(_document is null)_document=captured;else{var updated=(JsonObject)_document.DeepClone();foreach(string key in new[]{"Format","Version","TitleId","BuildId","RuntimeProvider","Actions"})updated[key]=captured[key]?.DeepClone();_document=updated;}Invalidate();ShowDocument();});Add("Exportar template…",Save);
        // SWSH-009: the same recipe as a Profile V2 document (switch/SWSH, dr-seed-1), and the runs of a profile with a master seed.
        if(!batch)Add("Exportar como perfil…",SaveProfile);{Add("Cargar perfil…",LoadProfile);var seed=new StackPanel{Margin=new Thickness(0,0,0,10)};seed.Children.Add(new TextBlock{Text="Semilla maestra del perfil (dr-seed-1) · vacía = nueva",Margin=new Thickness(0,0,0,5)});System.Windows.Automation.AutomationProperties.SetName(_master,"Semilla maestra del perfil");seed.Children.Add(_master);_actions.Children.Add(seed);_master.TextChanged+=(_,_)=>Invalidate();}
        if(batch)
        {
            // The official profiles of this edition, with their add-ons, for a whole batch.
            var pick=new StackPanel{Margin=new Thickness(0,0,0,6)};_actions.Children.Add(pick);pick.Children.Add(new TextBlock{Text="Perfil oficial",Margin=new Thickness(0,0,0,5)});
            _officials.HorizontalAlignment=System.Windows.HorizontalAlignment.Left;System.Windows.Automation.AutomationProperties.SetName(_officials,"Perfil oficial para el lote");_officials.Items.Add(new ComboBoxItem{Content="Ninguno · usar la receta o el perfil cargado"});
            foreach(var p in _catalog.Catalog?.Manifest.Profiles.Where(p=>p.Families.Any(f=>f.Family==SwitchProfiles.Family))??[])_officials.Items.Add(new ComboBoxItem{Content=p.Name+" ("+p.Key+")",Tag=p.Key});
            _officials.SelectedIndex=0;pick.Children.Add(_officials);pick.Children.Add(_addons);
            _officials.SelectionChanged+=(_,_)=>{if(_syncing)return;try{if(_officials.SelectedItem is ComboBoxItem {Tag:string key})ChooseOfficial(key,[]);else{SetProfile(null);_document=null;Invalidate();ShowDocument();}}catch(OfficialCatalogException ex){Error(ex);}};
        }
        if(batch){var fields=new WrapPanel{Margin=new Thickness(0,6,0,12)};_actions.Children.Add(fields);void Field(string name,FrameworkElement control){var panel=new StackPanel{Margin=new Thickness(0,0,12,0)};panel.Children.Add(new TextBlock{Text=name,Margin=new Thickness(0,0,0,5)});System.Windows.Automation.AutomationProperties.SetName(control,name);panel.Children.Add(control);fields.Children.Add(panel);}Field("Cantidad · 1–50",_count);Field("Nombre base",_name);Field("Formato de exportación",_layout);Add("Generar mods…",()=>_ = BuildAsync(),EditorPresentation.ActionRole.Primary);}
        else{Add("Previsualizar cambios",()=>_ = PreviewAsync(),EditorPresentation.ActionRole.Primary);EditorPresentation.StyleAction(_apply,EditorPresentation.ActionRole.Primary);buttons.Children.Add(_apply);_apply.Click+=(_,_)=>{try{if(_preview is null)return;project.ApplyGlobal(_preview);Invalidate();_changed();_status.Text="Receta aplicada al proyecto. Cada operación está en su historial; usa Exportar mod… cuando quieras.";}catch(Exception ex){Error(ex);}};}
        var bottom=new StackPanel();DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);bottom.Children.Add(_status);var cancel=new Button{Content="Cancelar trabajo",HorizontalAlignment=System.Windows.HorizontalAlignment.Left,Margin=new Thickness(0,8,0,0)};EditorPresentation.StyleAction(cancel,EditorPresentation.ActionRole.Tertiary);cancel.Click+=(_,_)=>_cancel?.Cancel();bottom.Children.Add(cancel);root.Children.Add(_summary);System.Windows.Automation.AutomationProperties.SetName(_summary,"Resumen de Global Template de Switch");ShowDocument();
    }
    private void Error(Exception ex){_status.Text=ex.Message;StudioDialog.Error(Window.GetWindow(this),_batch?"Batch ROM Builder":"Global Template",ex.Message);}
    private void Invalidate(){_preview=null;_apply.IsEnabled=false;}
    private void ShowDocument(){if(_profile is {} profile){_summary.Text=profile.Name+" · Profile V2 ("+string.Join(", ",profile.Target.Games)+", "+(profile.Seed.Policy==ProfileV2.Fixed?"semilla fija "+profile.Seed.Master:"semilla por ejecución")+")\n\n"+string.Join("\n",profile.Operations.Where(o=>_official is null||_official.Selection.Contains(o.Id)).Select((o,i)=>(i+1)+". "+o.Title))+(_official is {} s?string.Concat(s.Warnings.Select(w=>"\n\n⚠ "+w)):"");return;}if(_document is null){_summary.Text="Carga una receta o créala desde el historial.";return;}string Label(string? kind)=>kind switch{"personal.random"=>"Randomizar Pokémon","personal.manual"=>"Cambios manuales de Pokémon","data.random"=>"Randomizar datos","data.manual"=>"Ediciones manuales de tablas","world.manual"=>"Ediciones manuales de encuentros u objetos","gameplay.random"=>"Randomizar entrenadores, encuentros u objetos de campo","runtime.options"=>"Level caps, EXP y herramientas","runtime.remove"=>"Retirar configuración del runtime",_=>"Acción no reconocida"};_summary.Text=(_document["Name"]?.GetValue<string>()??"Global Template")+"\n\n"+string.Join("\n",(_document["Actions"] as JsonArray??new JsonArray()).Select((a,i)=>(i+1)+". "+Label(a?["Kind"]?.GetValue<string>()))); }
    private void Load(){var picker=new Microsoft.Win32.OpenFileDialog{Filter="Global Template de Switch (*.json)|*.json"};if(picker.ShowDialog(Window.GetWindow(this))!=true)return;var loaded=SwordShieldProject.ReadGlobal(picker.FileName);if(loaded["Format"]?.GetValue<string>()!="DefinitiveRandomizer.SwitchGlobal"||loaded["Version"]?.GetValue<int>()!=1)throw new InvalidDataException("Selecciona una receta Global de Switch; no se convierten templates de 3DS.");_loadedPath=Path.GetFullPath(picker.FileName);SetProfile(null);_document=(JsonObject)loaded.DeepClone();Invalidate();ShowDocument();_status.Text="Template cargado. No se han aplicado cambios.";}
    private void Save(){if(_document is null)throw new InvalidOperationException("Carga o crea un template.");var picker=new Microsoft.Win32.SaveFileDialog{Filter="Global Template de Switch (*.json)|*.json",FileName="global-switch.json"};if(picker.ShowDialog(Window.GetWindow(this))==true){if(string.Equals(_loadedPath,Path.GetFullPath(picker.FileName),StringComparison.OrdinalIgnoreCase))throw new IOException("Exporta una copia con otro nombre; el template importado se conserva.");File.WriteAllText(picker.FileName,_document.ToJsonString(new JsonSerializerOptions{WriteIndented=true}));}}
    private void SaveProfile()
    {
        if(_profile is null&&_document is null)throw new InvalidOperationException("Carga o crea un template.");
        var profile=_profile??SwitchProfiles.FromRecipe(_document!,_document!["Name"]?.GetValue<string>() is {Length:>0 and <=120} name?name:"Perfil de Espada/Escudo",DateTime.UtcNow);
        var picker=new Microsoft.Win32.SaveFileDialog{Filter="Perfil de Definitive Randomizer (*"+ProfileV2.Extension+")|*"+ProfileV2.Extension,FileName="perfil-swsh"+ProfileV2.Extension};
        if(picker.ShowDialog(Window.GetWindow(this))!=true)return;ProfileV2.Save(profile,picker.FileName);_status.Text="Perfil exportado. Cada ejecución usa su semilla maestra (dr-seed-1).";
    }
    private void LoadProfile()
    {
        var picker=new Microsoft.Win32.OpenFileDialog{Filter="Perfil de Definitive Randomizer (*"+ProfileV2.Extension+")|*"+ProfileV2.Extension};if(picker.ShowDialog(Window.GetWindow(this))!=true)return;
        var profile=ProfileV2.Load(picker.FileName);var recipe=SwitchProfiles.ToRecipe(profile,_project.Identity,0);
        SetProfile(profile);_document=recipe;_loadedPath=null;_master.Text=profile.Seed.Policy==ProfileV2.Fixed?profile.Seed.Master:"";Invalidate();ShowDocument();_status.Text="Perfil cargado. No se han aplicado cambios.";
    }
    /// <summary>A profile from a file, or none: no official selection is left behind.</summary>
    private void SetProfile(ProfileV2Document? profile){_profile=profile;_official=null;_addons.Children.Clear();_syncing=true;try{if(_officials.Items.Count>0)_officials.SelectedIndex=0;}finally{_syncing=false;}}
    internal OfficialSelection? CurrentOfficial=>_official;
    /// <summary>Uses an official profile for the batch, with its add-ons as check boxes.</summary>
    internal void ChooseOfficial(string key,IReadOnlyCollection<string> addons)
    {
        var s=SwitchProfiles.Select(_catalog.Catalog!,key,_project.Identity,addons);if(_official?.Profile.Key!=key)_master.Text="";
        _official=s;_profile=s.Document;_document=SwitchProfiles.ToRecipe(s.Document,_project.Identity,0,selection:s.Selection);_loadedPath=null;_addons.Children.Clear();
        _syncing=true;try{_officials.SelectedItem=_officials.Items.OfType<ComboBoxItem>().Single(i=>(string?)i.Tag==key);}finally{_syncing=false;}
        foreach(var a in s.Profile.Addons.Where(a=>a.Families.Contains(SwitchProfiles.Family)))
        {
            string addon=a.Key;var box=new System.Windows.Controls.CheckBox{Content=a.Name,IsChecked=s.Addons.Contains(addon),Margin=new Thickness(0,6,0,0),ToolTip=a.Warnings.Length>0?string.Join("\n",a.Warnings):null};System.Windows.Automation.AutomationProperties.SetName(box,"Complemento "+a.Name);
            box.Click+=(_,_)=>{try{ChooseOfficial(key,box.IsChecked==true?[..s.Addons,addon]:[..s.Addons.Where(k=>k!=addon)]);}catch(OfficialCatalogException ex){box.IsChecked=!box.IsChecked;Error(ex);}};_addons.Children.Add(box);
        }
        Invalidate();ShowDocument();_status.Text="Perfil oficial «"+s.Profile.Name+"» elegido. Cada mod usa semillas propias, derivadas de la semilla maestra.";
    }
    /// <summary>Why the chosen format cannot take this profile, checked before asking for a folder.</summary>
    internal static string? LayoutProblem(ProfileV2Document? profile,IReadOnlyCollection<string>? selection,SwitchModLayout layout)=>
        profile is not null&&layout==SwitchModLayout.Atmosphere&&SwitchProfiles.NeedsRuntime(profile,selection)?"Este perfil usa el módulo de ejecución, que solo se exporta para Ryujinx. Elige el formato de Ryujinx o, en un perfil oficial, el complemento «Sin módulo de ejecución (Atmosphère)».":null;
    private void SetBusy(bool value){Busy=value;_actions.IsEnabled=!value;}
    private async Task PreviewAsync()
    {
        if(Busy||_document is null)return;Invalidate();_cancel=new();SetBusy(true);try{var document=(JsonObject)_document.DeepClone();var profile=_profile;ulong master=0;if(profile is not null){master=profile.Seed.Policy==ProfileV2.Fixed?DrSeed.Parse(profile.Seed.Master!):string.IsNullOrWhiteSpace(_master.Text)?DrSeed.NewMaster():DrSeed.TryParse(_master.Text.Trim(),out ulong typed)?typed:throw new ArgumentException("La semilla maestra es un entero decimal sin signo ni ceros a la izquierda.");_lastMaster=master;}_status.Text="Preparando operaciones en una sesión aislada…";_preview=await Task.Run(()=>profile is null?_project.PreviewGlobal(document,_cancel.Token):SwitchProfiles.Preview(_project,profile,master,_cancel.Token));_apply.IsEnabled=_preview.Changes>0;_summary.Text=$"{_preview.Actions} operaciones · {_preview.Changes} cambios. No se han aplicado.\n\n"+_preview.Staged.GlobalHistorySummary(_project);int warnings=_preview.Staged.GameplayHistory.Skip(_project.GameplayHistory.Count).Sum(h=>h.Warnings?.Count??0);_status.Text="Vista previa preparada · "+warnings+" avisos."+(profile is null?"":" Semilla maestra "+DrSeed.Format(_lastMaster!.Value)+": con ella y este perfil se obtiene el mismo resultado.")+" Revisa el detalle antes de aplicar.";}catch(Exception ex){Invalidate();Error(ex);}finally{SetBusy(false);_cancel.Dispose();_cancel=null;}
    }
    private async Task BuildAsync()
    {
        if(Busy||_document is null)return;if(!int.TryParse(_count.Text,out int count)||count is <1 or >50){Error(new ArgumentException("Cantidad entre 1 y 50."));return;}if(LayoutProblem(_profile,_official?.Selection,_layout.SelectedIndex==0?SwitchModLayout.Atmosphere:SwitchModLayout.Ryujinx) is {} problem){Error(new InvalidOperationException(problem));return;}var selection=_official?.Selection;var folder=new Microsoft.Win32.OpenFolderDialog{Title="Carpeta de salida para los mods"};if(folder.ShowDialog(Window.GetWindow(this))!=true)return;var document=(JsonObject)_document.DeepClone();string name=_name.Text;var layout=_layout.SelectedIndex==0?SwitchModLayout.Atmosphere:SwitchModLayout.Ryujinx;var profile=_profile;ulong master=0;if(profile is not null){if(!string.IsNullOrWhiteSpace(_master.Text)&&!DrSeed.TryParse(_master.Text.Trim(),out master)){Error(new ArgumentException("La semilla maestra es un entero decimal sin signo ni ceros a la izquierda."));return;}if(string.IsNullOrWhiteSpace(_master.Text))master=DrSeed.NewMaster();}_cancel=new();SetBusy(true);try{var progress=new Progress<string>(text=>_status.Text=text);var outputs=await Task.Run(()=>profile is null?_project.BatchGlobal(document,count,folder.FolderName,name,layout,progress,_cancel.Token):SwitchProfiles.Batch(_project,profile,master,count,folder.FolderName,name,layout,progress,_cancel.Token,selection));if(profile is not null)_master.Text=profile.Seed.Policy==ProfileV2.Fixed?profile.Seed.Master:DrSeed.Format(master);_summary.Text=string.Join("\n",outputs.Select(o=>o.Folder+" · SHA256 manifiesto "+o.ManifestSha256));_status.Text="Mods terminados. La extracción y los cambios de sesión se conservan.";}catch(Exception ex){Error(ex);}finally{SetBusy(false);_cancel.Dispose();_cancel=null;}
    }
}
