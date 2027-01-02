using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using pk3DS.Core.NDS;
using ThreeDS.Progressive.Services;
using Brush=System.Windows.Media.Brush;
using Button=System.Windows.Controls.Button;
using UserControl=System.Windows.Controls.UserControl;

namespace ThreeDS.Progressive;

/// <summary>18x18 in-app type effectiveness matrix, Gen6 and Gen7 vanilla layouts.</summary>
internal sealed class TypeChartView : UserControl
{
    private readonly GameTypeChartService _service;
    private readonly TextBlock _state;
    private readonly TypeChartGrid _grid;
    private readonly Button _apply;
    private readonly byte[] _original,_draft;
    private byte[]? _normalTable;
    private readonly System.Windows.Controls.CheckBox _inverse=new(){Content="Combate inverso (incluye inmunidades)",Margin=new Thickness(0,4,10,8)};
    private readonly System.Windows.Controls.ComboBox _random=new(){MinWidth=320,HorizontalAlignment=System.Windows.HorizontalAlignment.Left,Margin=new Thickness(0,0,0,8),SelectedIndex=0,
        ItemsSource=new[]{"Cambiar casillas a mano","Inversa con el mismo número de inmunidades","Aleatoria (mismas cantidades)","Aleatoria equilibrada","Aleatoria con el carácter de cada tipo"}};
    internal void SetRandom(NdsTypeChartMode mode)=>_random.SelectedIndex=(int)mode;
    internal byte[] DraftTable=>(byte[])_draft.Clone();
    internal void SetInverse(bool enabled)=>_inverse.IsChecked=enabled;
    private (FileChange File,IReadOnlyList<ThreeDS.Progressive.Models.BatchChange> Changes)? _proposal;
    internal TypeChartView(GameProjectSession project)
    {
        _service=new GameTypeChartService(project);
        _original=_service.Read();_draft=(byte[])_original.Clone();
        Background=(Brush)FindResource("Bg");
        var root=new DockPanel{Margin=new Thickness(18)};Content=root;
        var top=new StackPanel{Margin=new Thickness(0,0,0,10)};
        DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
        top.Children.Add(new TextBlock{Text="Tabla de tipos · Efectividad entre tipos",
            FontSize=23,FontWeight=FontWeights.SemiBold,Foreground=(Brush)FindResource("TextMain")});
        top.Children.Add(new TextBlock{Text="Filas: tipo atacante · Columnas: tipo defensor. " +
            "Pulsa una casilla para alternar inmunidad ×0, resistencia ×½, daño ×1 y supereficaz ×2. " +
            "Los cambios se guardan después de confirmar la vista previa.",
            TextWrapping=TextWrapping.Wrap,Foreground=(Brush)FindResource("TextSoft"),
            Margin=new Thickness(0,5,0,7)});
        _state=new TextBlock{Foreground=(Brush)FindResource("TextSoft"),Margin=new Thickness(0,0,0,8),
            Text="Tabla original cargada, sin modificaciones."};
        top.Children.Add(_state);
        _inverse.Checked+=(_,_)=>{_normalTable=(byte[])_draft.Clone();GameTypeChartService.Inverse(_draft).CopyTo(_draft,0);InvalidateInverse();};
        _inverse.Unchecked+=(_,_)=>{if(_normalTable is not null)_normalTable.CopyTo(_draft,0);_normalTable=null;InvalidateInverse();};
        System.Windows.Automation.AutomationProperties.SetName(_random,"Tabla de tipos nueva");top.Children.Add(_random);
        top.Children.Add(_inverse);
        var buttons=new WrapPanel();top.Children.Add(buttons);
        var preview=new Button{Content="Generar vista previa",Margin=new Thickness(0,0,8,5)};
        preview.Click+=(_,_)=>Preview();buttons.Children.Add(preview);
        _apply=new Button{Content="Aplicar cambios",Margin=new Thickness(0,0,8,5),IsEnabled=false};
        _apply.Click+=(_,_)=>Apply();buttons.Children.Add(_apply);
        var reset=new Button{Content="Restaurar valores al abrir",Margin=new Thickness(0,0,8,5)};
        reset.Click+=(_,_)=>{_random.SelectedIndex=0;_inverse.IsChecked=false;Array.Copy(_original,_draft,_draft.Length);_proposal=null;_apply.IsEnabled=false;
            Refresh();_state.Text="Valores originales restaurados en memoria, sin escribir.";};
        buttons.Children.Add(reset);
        _grid=new(_service.Types,_draft);root.Children.Add(_grid);
        _grid.Changed+=index=>
        {
            _proposal=null;_apply.IsEnabled=false;
            _state.Text=$"{_service.Types[index/18]} → {_service.Types[index%18]}: {TypeChartGrid.Label(_draft[index])} · genera vista previa antes de aplicar.";
        };
        // A random table is drawn over the one in the project; its cells are changed by hand after applying it.
        _random.SelectionChanged+=(_,_)=>Draw();
    }
    internal int ChangedCount=>_draft.Where((v,i)=>v!=_original[i]).Count();
    internal bool ConfirmLeave()=>ChangedCount==0||StudioDialog.Confirm(Window.GetWindow(this),
        "Tabla de tipos con cambios sin guardar","Los cambios de efectividad se descartarán al salir. ¿Continuar?");
    private void InvalidateInverse(){_proposal=null;_apply.IsEnabled=false;Refresh();_state.Text="Modo de efectividad actualizado en memoria. Genera vista previa antes de aplicar.";}
    private void Refresh()=>_grid.Refresh();
    /// <summary>Draws the table that was chosen, always from the one in the project.</summary>
    private void Draw()
    {
        var mode=(NdsTypeChartMode)_random.SelectedIndex;bool random=_random.SelectedIndex>0;
        _grid.IsEnabled=_inverse.IsEnabled=!random;_proposal=null;_apply.IsEnabled=false;
        _inverse.IsChecked=false;_normalTable=null;_original.CopyTo(_draft,0);
        if(random)
        {
            bool inverse=mode==NdsTypeChartMode.Inverse;
            _service.Randomize(mode,inverse,OperationSeeds.ForLocalEditor()).CopyTo(_draft,0);
        }
        Refresh();_state.Text=random?"Tabla nueva en memoria. Genera vista previa antes de aplicar.":"Tabla original cargada, sin modificaciones.";
    }
    private void Preview()
    {
        try
        {
            var proposal=_service.Preview(_draft,repairCro:true);
            _proposal=proposal;
            _apply.IsEnabled=proposal.Changes.Count>0;
            _state.Text=$"{proposal.Changes.Count} relaciones modificadas · vista previa congelada, "+
                "sin guardar en code.bin.";
        }
        catch(Exception ex){StudioDialog.Error(Window.GetWindow(this),"Type Chart",ex.Message);}
    }
    private void Apply()
    {
        if(_proposal is not { } candidate)return;
        if(!StudioDialog.Confirm(Window.GetWindow(this),"Guardar Type Chart",
            $"Se aplicarán {candidate.Changes.Count} cambios de efectividad en la tabla de tipos. ¿Continuar?"))return;
        try
        {
            _service.Apply(candidate.File,candidate.Changes);
            Array.Copy(_draft,_original,_draft.Length);
            _random.SelectedIndex=0;_proposal=null;_apply.IsEnabled=false;
            _state.Text=$"Guardados {candidate.Changes.Count} cambios y registrados en el historial.";
        }
        catch(Exception ex){StudioDialog.Error(Window.GetWindow(this),"Type Chart",ex.Message);}
    }
}
