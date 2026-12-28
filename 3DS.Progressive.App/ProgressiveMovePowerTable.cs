using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using pk3DS.Core.Randomizers;
using Brush=System.Windows.Media.Brush;
using Brushes=System.Windows.Media.Brushes;
using MessageBox=System.Windows.MessageBox;
using Button=System.Windows.Controls.Button;
using Control=System.Windows.Controls.Control;
using DataGrid=System.Windows.Controls.DataGrid;
using DataGridRow=System.Windows.Controls.DataGridRow;
using DataGridCell=System.Windows.Controls.DataGridCell;
using DataGridColumnHeader=System.Windows.Controls.Primitives.DataGridColumnHeader;
using UserControl=System.Windows.Controls.UserControl;
using Binding=System.Windows.Data.Binding;

namespace ThreeDS.Progressive;

/// <summary>
/// Editable Progressive Move Power table (trainers): maximum and minimum power of the damaging moves of a trainer
/// Pokémon by its final level. Same presentation and range editing as <see cref="ProgressiveBstTable"/>, plus CSV
/// import/export and the initial values. Level-up moves use it too, narrower and without the lowest power, which they do not have.
/// </summary>
internal sealed class ProgressiveMovePowerTable : UserControl
{
    internal sealed class RangeRow : INotifyPropertyChanged
    {
        private int _minLevel,_maxLevel,_minPower,_maxPower;
        public int MinLevel{get=>_minLevel;set{_minLevel=value;Changed();}}
        public int MaxLevel{get=>_maxLevel;set{_maxLevel=value;Changed();}}
        public int MinPower{get=>_minPower;set{_minPower=value;Changed();}}
        public int MaxPower{get=>_maxPower;set{_maxPower=value;Changed();}}
        public event PropertyChangedEventHandler? PropertyChanged;
        private void Changed([CallerMemberName] string? name=null)=>PropertyChanged?.Invoke(this,new(name));
    }
    private const string Title="Progressive Move Power";
    private readonly ObservableCollection<RangeRow> _rows=[];
    private readonly DataGrid _grid;
    internal event Action? Changed;
    internal int Count=>_rows.Count;
    internal ProgressiveMovePowerTable(IEnumerable<TrainerMovePowerRange> ranges,bool levelUp=false)
    {
        Background=(Brush)FindResource("Panel");
        var main=new StackPanel {Margin=new Thickness(0,2,0,10)};
        Content=main;
        var heading=new DockPanel {Margin=new Thickness(0,0,0,10)};
        main.Children.Add(heading);
        var buttons=new WrapPanel {HorizontalAlignment=System.Windows.HorizontalAlignment.Left};
        DockPanel.SetDock(buttons,Dock.Bottom);heading.Children.Add(buttons);
        buttons.Children.Add(Action("+ Añadir rango",AddRange));
        buttons.Children.Add(Action("− Quitar seleccionado",RemoveRange));
        buttons.Children.Add(Action("Importar CSV…",Import));
        buttons.Children.Add(Action("Exportar CSV…",Export));
        buttons.Children.Add(Action("Restaurar valores iniciales",Restore,last:true));
        heading.Children.Add(new TextBlock
        {
            Text="Potencia de movimientos por nivel · tabla editable",FontSize=15,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,
            Foreground=(Brush)FindResource("TextMain"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,0,8)
        });
        _grid=new DataGrid
        {
            AutoGenerateColumns=false,CanUserAddRows=false,CanUserDeleteRows=false,CanUserSortColumns=false,HeadersVisibility=DataGridHeadersVisibility.Column,
            ItemsSource=_rows,RowHeight=37,MinHeight=100,MaxHeight=480,SelectionUnit=DataGridSelectionUnit.FullRow,
            Background=(Brush)FindResource("Panel"),Foreground=(Brush)FindResource("TextMain"),
            RowBackground=(Brush)FindResource("Panel"),AlternatingRowBackground=(Brush)FindResource("Surface"),
            BorderBrush=(Brush)FindResource("Stroke"),BorderThickness=new Thickness(1),
            HorizontalGridLinesBrush=(Brush)FindResource("Stroke"),VerticalGridLinesBrush=(Brush)FindResource("Stroke"),
            HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto
        };
        System.Windows.Automation.AutomationProperties.SetName(_grid,"Tabla de Progressive Move Power");
        var headers=new Style(typeof(DataGridColumnHeader));
        headers.Setters.Add(new Setter(Control.BackgroundProperty,(Brush)FindResource("Surface")));
        headers.Setters.Add(new Setter(Control.ForegroundProperty,(Brush)FindResource("TextMain")));
        headers.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(10,8,10,8)));
        _grid.ColumnHeaderStyle=headers;
        var cell=new Style(typeof(DataGridCell),TryFindResource(typeof(DataGridCell)) as Style);
        cell.Setters.Add(new Setter(Control.BackgroundProperty,Brushes.Transparent));
        cell.Setters.Add(new Setter(Control.ForegroundProperty,(Brush)FindResource("TextMain")));
        cell.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(7,2,7,2)));
        _grid.CellStyle=cell;
        var rowStyle=new Style(typeof(DataGridRow));
        rowStyle.Setters.Add(new Setter(Control.ForegroundProperty,(Brush)FindResource("TextMain")));
        _grid.RowStyle=rowStyle;
        double width=levelUp?62:100;
        AddColumn(levelUp?"Desde":"Nivel desde","MinLevel",width);
        AddColumn(levelUp?"Hasta":"Nivel hasta","MaxLevel",width);
        if(!levelUp)AddColumn("Potencia mínima","MinPower",width);
        AddColumn(levelUp?"Pot. máx.":"Potencia máxima","MaxPower",width);
        main.Children.Add(_grid);
        main.Children.Add(new TextBlock
        {
            Text=levelUp?"Cada ataque respeta la potencia máxima del nivel al que se aprende. Los movimientos de estado, daño fijo y potencia variable no tienen límite. "+
                 "Los niveles deben cubrir 1–100 sin huecos ni solapamientos."
                :"Se aplica al nivel final de cada Pokémon del entrenador, con independencia de los límites de gimnasio. "+
                 "Multigolpe: potencia × golpes medios. Daño fijo, reflejo de daño y potencia variable usan una potencia equivalente documentada; "+
                 "los KO directos quedan excluidos. Los movimientos de estado no tienen límite. Metrónomo y los movimientos originales conservados no se filtran. "+
                 "Los niveles deben cubrir 1–100 sin huecos ni solapamientos.",
            FontSize=11,Foreground=(Brush)FindResource("TextSoft"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,0)
        });
        Load(ranges);
    }
    private static Button Action(string text,Action action,bool last=false)
    {var button=new Button {Content=text,Margin=new Thickness(0,0,last?0:8,4)};button.Click+=(_,_)=>action();return button;}
    private void AddColumn(string header,string property,double width)=>_grid.Columns.Add(new DataGridTextColumn
    {
        Header=header,Binding=new Binding(property)
        {Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.LostFocus,ValidatesOnExceptions=true},
        Width=new DataGridLength(1,DataGridLengthUnitType.Star),MinWidth=width
    });
    private void Load(IEnumerable<TrainerMovePowerRange> ranges)
    {
        foreach(var row in _rows)row.PropertyChanged-=RowChanged;
        _rows.Clear();
        foreach(var r in ranges.OrderBy(r=>r.MinLevel))
        {
            var row=new RangeRow {MinLevel=r.MinLevel,MaxLevel=r.MaxLevel,MinPower=r.MinPower,MaxPower=r.MaxPower};
            row.PropertyChanged+=RowChanged;_rows.Add(row);
        }
    }
    private void RowChanged(object? sender,PropertyChangedEventArgs e)=>Changed?.Invoke();
    private void Commit()
    {
        _grid.CommitEdit(DataGridEditingUnit.Cell,true);
        _grid.CommitEdit(DataGridEditingUnit.Row,true);
    }
    private void AddRange()
    {
        Commit();
        if(_rows.Count>=100)return;
        var row=_grid.SelectedItem as RangeRow??_rows.LastOrDefault();
        if(row is null){Load(TrainerMovePowerTable.Default);Changed?.Invoke();return;}
        if(row.MinLevel>=row.MaxLevel)
        {
            MessageBox.Show("Elige un intervalo con dos niveles o más para dividirlo.",Title,MessageBoxButton.OK,MessageBoxImage.Information);return;
        }
        int split=(row.MinLevel+row.MaxLevel)/2;
        var right=new RangeRow {MinLevel=split+1,MaxLevel=row.MaxLevel,MinPower=row.MinPower,MaxPower=row.MaxPower};
        row.MaxLevel=split;
        _rows.Insert(_rows.IndexOf(row)+1,right);
        right.PropertyChanged+=RowChanged;
        _grid.SelectedItem=right;
        Changed?.Invoke();
    }
    private void RemoveRange()
    {
        Commit();
        if(_rows.Count<=1)return;
        var row=_grid.SelectedItem as RangeRow??_rows[^1];
        int index=_rows.IndexOf(row);
        if(index>0)_rows[index-1].MaxLevel=row.MaxLevel;
        else _rows[1].MinLevel=row.MinLevel;
        row.PropertyChanged-=RowChanged;
        _rows.Remove(row);Changed?.Invoke();
    }
    private void Restore()
    {
        Commit();
        if(MessageBox.Show("¿Restaurar los valores iniciales de la tabla?",Title,MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        Load(TrainerMovePowerTable.Default);Changed?.Invoke();
    }
    private void Import()
    {
        var dialog=new Microsoft.Win32.OpenFileDialog {Title="Importar tabla de Progressive Move Power",Filter="Tabla CSV (*.csv)|*.csv|Todos los archivos (*.*)|*.*"};
        if(dialog.ShowDialog(Window.GetWindow(this))!=true)return;
        try
        {
            if(!TrainerMovePowerTable.TryParseCsv(File.ReadAllText(dialog.FileName),out var ranges,out var errors))
            {
                MessageBox.Show("No se importó la tabla:\n"+string.Join("\n",errors.Take(12)),Title,MessageBoxButton.OK,MessageBoxImage.Warning);return;
            }
            Load(ranges);Changed?.Invoke();
        }
        catch(IOException ex){MessageBox.Show(ex.Message,Title,MessageBoxButton.OK,MessageBoxImage.Error);}
    }
    private void Export()
    {
        IReadOnlyList<TrainerMovePowerRange> ranges;
        try{ranges=Capture();}
        catch(ArgumentException ex){MessageBox.Show("Corrige la tabla antes de exportarla:\n"+ex.Message,Title,MessageBoxButton.OK,MessageBoxImage.Warning);return;}
        var dialog=new Microsoft.Win32.SaveFileDialog {Title="Exportar tabla de Progressive Move Power",Filter="Tabla CSV (*.csv)|*.csv",FileName="trainer_move_power.csv",DefaultExt="csv",AddExtension=true};
        if(dialog.ShowDialog(Window.GetWindow(this))!=true)return;
        try{File.WriteAllText(dialog.FileName,TrainerMovePowerTable.ToCsv(ranges));}
        catch(IOException ex){MessageBox.Show(ex.Message,Title,MessageBoxButton.OK,MessageBoxImage.Error);}
    }
    /// <summary>The validated table; every problem found is reported in one message.</summary>
    internal IReadOnlyList<TrainerMovePowerRange> Capture()
    {
        Commit();
        var ranges=_rows.Select(r=>new TrainerMovePowerRange(r.MinLevel,r.MaxLevel,r.MinPower,r.MaxPower)).OrderBy(r=>r.MinLevel).ToArray();
        var errors=TrainerMovePowerTable.Validate(ranges);
        if(errors.Count>0)throw new ArgumentException(string.Join(Environment.NewLine,errors));
        return ranges;
    }
}
