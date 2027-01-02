using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using pk3DS.Core.NDS;
using ThreeDS.Progressive.Services.Nds;
using ThreeDS.Progressive.Services.Switch;
using DataGrid=System.Windows.Controls.DataGrid;
using Button=System.Windows.Controls.Button;
using TextBox=System.Windows.Controls.TextBox;
using ComboBox=System.Windows.Controls.ComboBox;
using ListBox=System.Windows.Controls.ListBox;
using Binding=System.Windows.Data.Binding;
using HorizontalAlignment=System.Windows.HorizontalAlignment;
using Orientation=System.Windows.Controls.Orientation;
using UserControl=System.Windows.Controls.UserControl;
namespace ThreeDS.Progressive;

/// <summary>Where the text editor reads and saves: a DS or Diamond/Pearl session, or a Sword/Shield project.</summary>
internal sealed record TextBankSource(IReadOnlyList<(string Key,string Label)> Groups,Func<string,IReadOnlyList<GameTextBankFile>> Files,Func<string,IReadOnlyDictionary<int,string>,int> Save,string GroupLabel,string Codes)
{
    private const string Common="Los saltos se escriben \\n (línea), \\r (sigue al pulsar) y \\c (limpia el cuadro). ";
    internal static TextBankSource Of(NdsSession session)=>new(session.TextGroups,session.TextFiles,(file,lines)=>{var preview=session.PreviewText(file,lines);if(preview.Result.Changes.Count>0)session.Apply(preview);return preview.Result.Changes.Count;},
        session.Generation==8?"Idioma":"Grupo",session.Generation switch
        {
            8=>Common+"[TAG 0] es un dato que rellena el juego (un nombre, un número); [WAIT 0.5] espera.",
            4=>"Los saltos se escriben \\n (línea), \\l (sigue al pulsar) y \\p (cuadro nuevo). \\v… con sus \\z… es un dato que rellena el juego y \\x…, un carácter especial.",
            _=>Common+"[VAR …] es un dato que rellena el juego y [HEX …], un carácter especial."
        });
    internal static TextBankSource Of(SwordShieldProject project)=>new(project.TextGroups,project.TextFiles,project.ChangeText,"Idioma",Common+"[VAR …] es un dato que rellena el juego y [HEX …], un carácter especial.");
}

/// <summary>Names, descriptions and dialogues by file, with a search over all of them: the 3DS text editor for the other games.</summary>
internal sealed class TextBankView:UserControl
{
    private sealed record Hit(string File,int Line,string Display);
    private sealed record FileRow(GameTextBankFile File)
    {
        public string Title=>File.Title.Length>0?File.Title:Name;
        public string Name=>File.Key[(File.Key.LastIndexOfAny(['/',':'])+1)..];
        public string Detail=>(File.Title.Length>0?Name+" · ":"")+File.Lines.Count+(File.Lines.Count==1?" línea":" líneas")+(File.Lines.FirstOrDefault(l=>l.Length>0) is {} sample?" · "+(sample.Length>60?sample[..60]+"…":sample):"");
    }
    private readonly TextBankSource _source;
    private readonly ComboBox _group=new();
    private readonly TextBox _filter=new(),_query=new();
    private readonly ListBox _files=new(),_results=new(){MaxHeight=150,DisplayMemberPath="Display",Visibility=Visibility.Collapsed,Margin=new Thickness(0,6,0,0)};
    private readonly DataGrid _grid=new(){AutoGenerateColumns=false,CanUserAddRows=false,CanUserDeleteRows=false,CanUserSortColumns=false,MinRowHeight=40};
    private readonly TextBlock _status=new(){TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
    private readonly Button _save=new(){Content="Guardar texto",IsEnabled=false,Margin=new Thickness(10,0,0,0)};
    private IReadOnlyList<FileRow> _all=[];
    private IReadOnlyList<GameTextRow> _rows=[];
    private FileRow? _file;
    private bool _loading,_busy;
    internal event Action? Changed;
    internal Task Ready{get;private set;}=Task.CompletedTask;
    internal IReadOnlyList<GameTextRow> Rows=>_rows;
    internal string StatusText=>_status.Text;
    internal int FileCount=>_files.Items.Count;
    private Dictionary<int,string> Edits()=>_file is null?[]:_rows.Where(r=>r.Value!=_file.File.Lines[r.Index]).ToDictionary(r=>r.Index,r=>r.Value);
    internal bool HasPendingChanges=>Edits().Count>0;
    internal bool ConfirmLeave(){Commit();return !_busy&&(!HasPendingChanges||StudioDialog.AutomatedChecks||StudioDialog.Confirm(Window.GetWindow(this),"Cambios de texto pendientes","Hay líneas editadas sin guardar.","Si continúas, se descartarán."));}

    internal TextBankView(TextBankSource source)
    {
        _source=source;SetResourceReference(BackgroundProperty,"Bg");
        var root=new DockPanel{Margin=new Thickness(24),Height=500};
        // The lists take the height of the window; below this the page scrolls instead of crushing them.
        var scroll=new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};scroll.SizeChanged+=(_,e)=>root.Height=Math.Max(500,e.NewSize.Height-48);Content=scroll;
        var head=new StackPanel{Margin=new Thickness(0,0,0,12)};DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);
        var title=new TextBlock{Text="Textos del juego",FontSize=23,FontWeight=FontWeights.SemiBold};title.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");head.Children.Add(title);
        head.Children.Add(Soft("Nombres, descripciones, mensajes y diálogos. Se conservan el número y el orden de las líneas. Las listas de los otros editores siguen mostrando los nombres originales."));
        head.Children.Add(Soft(_source.Codes));
        var bar=new Grid{Margin=new Thickness(0,10,0,0)};bar.ColumnDefinitions.Add(new(){Width=new GridLength(230)});bar.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});bar.ColumnDefinitions.Add(new(){Width=GridLength.Auto});head.Children.Add(bar);
        _group.ItemsSource=source.Groups.Select(g=>g.Label).ToArray();_group.SelectedIndex=0;_group.Margin=new Thickness(0,0,12,0);AutomationProperties.SetName(_group,source.GroupLabel);var group=Field(source.GroupLabel,_group);bar.Children.Add(group);
        AutomationProperties.SetName(_query,"Buscar una frase");_query.ToolTip="Parte de un nombre, una descripción o un diálogo. No distingue mayúsculas.";var query=Field("Buscar una frase en todos los archivos",_query);Grid.SetColumn(query,1);bar.Children.Add(query);
        var find=new Button{Content="Buscar",Margin=new Thickness(8,0,0,0),VerticalAlignment=VerticalAlignment.Bottom};EditorPresentation.StyleAction(find,EditorPresentation.ActionRole.Secondary);Grid.SetColumn(find,2);bar.Children.Add(find);
        find.Click+=(_,_)=>Find(_query.Text);_query.KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;Find(_query.Text);}};
        AutomationProperties.SetName(_results,"Resultados de la búsqueda");head.Children.Add(_results);_results.SelectionChanged+=(_,_)=>{if(_results.SelectedItem is Hit hit&&!OpenLine(hit.File,hit.Line))_results.SelectedItem=null;};
        var foot=new DockPanel{Margin=new Thickness(0,12,0,0)};DockPanel.SetDock(foot,Dock.Bottom);root.Children.Add(foot);
        EditorPresentation.StyleAction(_save,EditorPresentation.ActionRole.Primary);DockPanel.SetDock(_save,Dock.Right);foot.Children.Add(_save);_save.Click+=(_,_)=>Save();
        var discard=new Button{Content="Descartar",Margin=new Thickness(10,0,0,0)};EditorPresentation.StyleAction(discard,EditorPresentation.ActionRole.Tertiary);DockPanel.SetDock(discard,Dock.Right);foot.Children.Add(discard);discard.Click+=(_,_)=>{_grid.CancelEdit(DataGridEditingUnit.Row);if(_file is not null)Show(_file);};
        _status.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");AutomationProperties.SetName(_status,"Estado de los textos");AutomationProperties.SetLiveSetting(_status,AutomationLiveSetting.Polite);foot.Children.Add(_status);
        var body=new Grid();body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star),MinWidth=200,MaxWidth=310});body.ColumnDefinitions.Add(new(){Width=new GridLength(2.5,GridUnitType.Star),MinWidth=240});root.Children.Add(body);
        var left=new DockPanel{Margin=new Thickness(0,0,12,0)};body.Children.Add(left);
        AutomationProperties.SetName(_filter,"Filtrar archivos");var filter=Field("Filtrar archivos",_filter);filter.Margin=new Thickness(0,0,0,8);DockPanel.SetDock(filter,Dock.Top);left.Children.Add(filter);_filter.TextChanged+=(_,_)=>Filter();
        AutomationProperties.SetName(_files,"Archivos de texto");ScrollViewer.SetHorizontalScrollBarVisibility(_files,ScrollBarVisibility.Disabled);
        var item=new FrameworkElementFactory(typeof(StackPanel));
        foreach(string path in new[]{nameof(FileRow.Title),nameof(FileRow.Detail)})
        {
            var text=new FrameworkElementFactory(typeof(TextBlock));text.SetBinding(TextBlock.TextProperty,new Binding(path));text.SetValue(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis);
            if(path==nameof(FileRow.Title))text.SetValue(TextBlock.FontWeightProperty,FontWeights.SemiBold);else{text.SetValue(TextBlock.FontSizeProperty,12d);text.SetValue(OpacityProperty,0.78);text.SetValue(MarginProperty,new Thickness(0,4,0,0));}
            item.AppendChild(text);
        }
        _files.ItemTemplate=new DataTemplate{VisualTree=item};_files.SelectionChanged+=(_,_)=>SelectFile();left.Children.Add(_files);
        DarkGridTheme.Apply(_grid);AutomationProperties.SetName(_grid,"Líneas del archivo");
        _grid.Columns.Add(new DataGridTextColumn{ElementStyle=(Style)FindResource("NumericCell"),Header="#",Binding=new Binding("Index"),IsReadOnly=true,Width=64});
        var wrap=new Style(typeof(TextBlock));wrap.Setters.Add(new Setter(TextBlock.TextWrappingProperty,TextWrapping.Wrap));wrap.Setters.Add(new Setter(MarginProperty,new Thickness(6,8,6,8)));wrap.Setters.Add(new Setter(VerticalAlignmentProperty,VerticalAlignment.Center));
        _grid.Columns.Add(new DataGridTextColumn{Header="Texto del juego",MinWidth=200,Width=new DataGridLength(1,DataGridLengthUnitType.Star),ElementStyle=wrap,Binding=new Binding("Value"){Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.LostFocus}});
        _grid.CellEditEnding+=(_,_)=>Dispatcher.BeginInvoke(Refresh);
        var host=EditorPresentation.EmptyState(_grid,"Elige un archivo de texto","Sus mensajes aparecerán aquí para editarlos.");Grid.SetColumn(host,1);body.Children.Add(host);
        _group.SelectionChanged+=(_,_)=>{if(_loading)return;if(!ConfirmLeave()){_loading=true;_group.SelectedIndex=_groupIndex;_loading=false;return;}Ready=LoadGroupAsync(null);};
        Ready=LoadGroupAsync(null);
    }
    private int _groupIndex;
    private static TextBlock Soft(string text){var t=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,0)};t.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");return t;}
    private static StackPanel Field(string label,UIElement control){var p=new StackPanel();var t=new TextBlock{Text=label};t.SetResourceReference(StyleProperty,"FieldCaption");p.Children.Add(t);p.Children.Add(control);return p;}

    internal Task SelectGroupAsync(int index){_group.SelectedIndex=index;return Ready;}
    private async Task LoadGroupAsync(string? select)
    {
        _busy=true;_groupIndex=_group.SelectedIndex;string key=_source.Groups[_groupIndex].Key;_group.IsEnabled=_files.IsEnabled=_grid.IsEnabled=false;_status.Text="Leyendo los textos…";_results.Visibility=Visibility.Collapsed;
        try
        {
            var files=await Task.Run(()=>_source.Files(key));_all=[..files.Where(f=>f.Lines.Any(l=>l.Length>0)).Select(f=>new FileRow(f)).OrderBy(f=>f.File.Title.Length==0||f.File.Title.StartsWith("Historia",StringComparison.Ordinal)?1:0)];
            Filter();var first=_all.FirstOrDefault(f=>f.File.Key==select)??_all.FirstOrDefault();
            _loading=true;_files.SelectedItem=first;_loading=false;if(first is null){_file=null;_rows=[];_grid.ItemsSource=null;_status.Text="Este juego no tiene textos aquí.";}else Show(first);
        }
        catch(Exception e)when(e is IOException or InvalidDataException or ArgumentException or InvalidOperationException){_status.Text="No se pudieron leer los textos: "+e.Message;}
        finally{_busy=false;_group.IsEnabled=_files.IsEnabled=_grid.IsEnabled=true;}
    }
    private void Filter()
    {
        string wanted=_filter.Text.Trim();var shown=wanted.Length==0?_all:[.._all.Where(f=>f.Title.Contains(wanted,StringComparison.CurrentCultureIgnoreCase)||f.Name.Contains(wanted,StringComparison.OrdinalIgnoreCase))];
        _loading=true;_files.ItemsSource=shown;_files.SelectedItem=_file is not null&&shown.Contains(_file)?_file:null;_loading=false;
    }
    private void SelectFile()
    {
        if(_loading||_files.SelectedItem is not FileRow row||row==_file)return;
        if(!ConfirmLeave()){_loading=true;_files.SelectedItem=_file;_loading=false;return;}
        Show(row);
    }
    private void Show(FileRow row)
    {
        _file=row;_rows=[..row.File.Lines.Select((text,i)=>new GameTextRow{Index=i,Value=text})];foreach(var r in _rows)r.PropertyChanged+=(_,_)=>Refresh();
        _grid.ItemsSource=_rows;Refresh();_status.Text=row.Title+" · "+row.File.Lines.Count+" líneas";
    }
    private void Refresh(){int n=Edits().Count;_save.IsEnabled=n>0&&!_busy;if(n>0)_status.Text=n==1?"1 línea cambiada sin guardar.":n+" líneas cambiadas sin guardar.";}
    private void Commit(){_grid.CommitEdit(DataGridEditingUnit.Cell,true);_grid.CommitEdit(DataGridEditingUnit.Row,true);}

    internal int Find(string text)
    {
        text=text.Trim();if(text.Length==0||_busy)return 0;const int most=300;
        var hits=_all.SelectMany(f=>f.File.Lines.Select((l,i)=>(f,l,i)).Where(x=>x.l.Contains(text,StringComparison.CurrentCultureIgnoreCase))).Take(most).Select(x=>new Hit(x.f.File.Key,x.i,$"{x.f.Title}{(x.f.File.Title.Length>0?" ("+x.f.Name+")":"")} · línea {x.i}: {x.l}")).ToArray();
        _results.ItemsSource=hits;_results.Visibility=hits.Length>0?Visibility.Visible:Visibility.Collapsed;_status.Text=hits.Length==0?"No hay ninguna línea con ese texto.":hits.Length==most?"Se muestran las primeras "+most+" coincidencias.":hits.Length==1?"1 coincidencia: elígela para abrirla.":hits.Length+" coincidencias: elige una para abrirla.";
        return hits.Length;
    }
    internal bool OpenLine(string file,int line)
    {
        if(_all.FirstOrDefault(f=>f.File.Key==file) is not {} row)return false;
        if(row!=_file){if(!ConfirmLeave())return false;_loading=true;_filter.Clear();_files.ItemsSource=_all;_files.SelectedItem=row;_loading=false;Show(row);_files.ScrollIntoView(row);}
        _grid.SelectedItem=_rows[line];_grid.ScrollIntoView(_rows[line]);return true;
    }
    internal bool Save()
    {
        if(_busy||_file is not {} row)return false;
        Commit();var edits=Edits();if(edits.Count==0)return false;
        try
        {
            int saved=_source.Save(row.File.Key,edits);
            // The file as it is now, without reading the whole group again.
            var fresh=new FileRow(row.File with{Lines=[..row.File.Lines.Select((l,i)=>edits.GetValueOrDefault(i,l))]});_all=[.._all.Select(f=>f==row?fresh:f)];_file=fresh;Filter();Show(fresh);
            _status.Text=saved==1?"1 línea guardada; se escribirá al exportar.":saved+" líneas guardadas; se escribirán al exportar.";Changed?.Invoke();return true;
        }
        catch(Exception e)when(e is IOException or InvalidDataException or ArgumentException or InvalidOperationException){_status.Text="No se pudo guardar: "+e.Message;if(!StudioDialog.AutomatedChecks)StudioDialog.Error(Window.GetWindow(this),"No se pudo guardar el texto",e.Message);return false;}
    }
}
