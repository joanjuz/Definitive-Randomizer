using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using pk3DS.Core.NDS;
using Brush=System.Windows.Media.Brush;
using Button=System.Windows.Controls.Button;
using ComboBox=System.Windows.Controls.ComboBox;
using HorizontalAlignment=System.Windows.HorizontalAlignment;

namespace ThreeDS.Progressive;

/// <summary>The type chart, a button for each match-up: attackers in rows and defenders in columns. Pressing one goes to the next effectiveness.</summary>
internal sealed class TypeChartGrid:ScrollViewer
{
    private readonly byte[] _draft;
    private readonly Button[] _buttons;
    /// <summary>The match-up that was pressed.</summary>
    internal event Action<int>? Changed;
    /// <param name="draft">0, 2, 4 and 8 for ×0, ×½, ×1 and ×2; it is changed in place.</param>
    internal TypeChartGrid(IReadOnlyList<string> types,byte[] draft)
    {
        _draft=draft;int n=types.Count;_buttons=new Button[n*n];
        VerticalScrollBarVisibility=ScrollBarVisibility.Auto;HorizontalScrollBarVisibility=ScrollBarVisibility.Auto;
        // The names of the columns are upright, so that all of them fit without moving the table.
        var grid=new Grid{Margin=new Thickness(0,0,12,5),HorizontalAlignment=HorizontalAlignment.Left};Content=grid;
        for(int i=0;i<=n;i++){grid.RowDefinitions.Add(new(){Height=GridLength.Auto});grid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});}
        void Put(FrameworkElement e,int row,int column){Grid.SetRow(e,row);Grid.SetColumn(e,column);grid.Children.Add(e);}
        Put(Header("Ataca ↓ · Recibe →",false),0,0);for(int i=0;i<n;i++)Put(Header(types[i],true),0,i+1);
        for(int r=0;r<n;r++)
        {
            Put(Header(types[r],false),r+1,0);
            for(int c=0;c<n;c++)
            {
                int index=r*n+c;string name=$"{types[r]} ataca a {types[c]}";
                var button=new Button{Width=39,MinWidth=0,Height=29,MinHeight=0,Margin=new Thickness(2,2,2,2),Padding=new Thickness(0),FontSize=12,ToolTip=name};
                button.Click+=(_,_)=>{_draft[index]=_draft[index] switch{0=>2,2=>4,4=>8,_=>0};Show(index);Changed?.Invoke(index);};
                _buttons[index]=button;Put(button,r+1,c+1);
            }
        }
        Refresh();
    }
    internal static string Label(byte v)=>v switch{0=>"×0",2=>"×½",4=>"×1",8=>"×2",_=>"?"};
    internal void Press(int index)=>_buttons[index].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    internal void Refresh(){for(int i=0;i<_buttons.Length;i++)Show(i);}
    private void Show(int i)
    {
        byte v=_draft[i];_buttons[i].Content=Label(v);_buttons[i].SetResourceReference(BackgroundProperty,v switch{0=>"Bg",2=>"Panel",4=>"Surface",_=>"Selected"});
        AutomationProperties.SetName(_buttons[i],_buttons[i].ToolTip+": "+Label(v));
    }
    // Inside a page that scrolls, the wheel is for the page.
    protected override void OnMouseWheel(System.Windows.Input.MouseWheelEventArgs e){if(VerticalScrollBarVisibility!=ScrollBarVisibility.Disabled)base.OnMouseWheel(e);}
    private static TextBlock Header(string label,bool upright)
    {
        var t=new TextBlock{Text=label,FontSize=12,Margin=new Thickness(0,0,8,0),VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left};
        if(upright){t.LayoutTransform=new System.Windows.Media.RotateTransform(-90);t.Margin=new Thickness(0,0,0,5);t.VerticalAlignment=VerticalAlignment.Bottom;t.HorizontalAlignment=HorizontalAlignment.Center;}
        t.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");return t;
    }
}

/// <summary>
/// The choices of a new type chart: a whole one (inverse or random) or the present one changed match-up by match-up, never both at once, so what the
/// table shows is always what is applied.
/// </summary>
internal sealed class TypeChartChoices:StackPanel
{
    internal static readonly string[] Modes=["La de ahora","Inversa","Aleatoria (mismas cantidades)","Aleatoria equilibrada","Aleatoria con el carácter de cada tipo"];
    private readonly NdsTypeChart _now;
    private readonly byte[] _draft;
    internal ComboBox Kind{get;}
    internal System.Windows.Controls.CheckBox Immunities{get;}=new(){Content="Inversa: conservar el número de inmunidades",Margin=new Thickness(0,8,0,0)};
    internal TypeChartGrid Table{get;}
    internal event Action? Changed;
    internal TypeChartChoices(NdsTypeChart now,IReadOnlyList<string> names)
    {
        _now=now;_draft=now.ToValues();
        Kind=new(){MinWidth=320,HorizontalAlignment=HorizontalAlignment.Left,ItemsSource=Modes,SelectedIndex=0};AutomationProperties.SetName(Kind,"Tabla de tipos");Children.Add(Kind);Children.Add(Immunities);
        var help=MechanicView.Soft("Para cambiar casillas sueltas, deja «La de ahora» y pulsa cada una: filas, el tipo que ataca; columnas, el que recibe. Si quieres retocar una tabla nueva, aplícala antes.",10);help.FontSize=12;Children.Add(help);
        Table=new(now.Types.Select(t=>names[t]).ToArray(),_draft){VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,Margin=new Thickness(0,8,0,0)};Children.Add(Table);
        void Enable(){Table.IsEnabled=Mode==NdsTypeChartMode.Keep;Immunities.IsEnabled=Mode==NdsTypeChartMode.Inverse;Changed?.Invoke();}
        Kind.SelectionChanged+=(_,_)=>Enable();Immunities.Checked+=(_,_)=>Changed?.Invoke();Immunities.Unchecked+=(_,_)=>Changed?.Invoke();Table.Changed+=_=>Changed?.Invoke();Enable();
    }
    internal NdsTypeChartMode Mode=>(NdsTypeChartMode)Math.Max(0,Kind.SelectedIndex);
    internal bool KeepImmunities=>Mode==NdsTypeChartMode.Inverse&&Immunities.IsChecked==true;
    internal string? Cells
    {
        get
        {
            if(Mode!=NdsTypeChartMode.Keep)return null;
            int n=_now.Types.Count;var cells=Enumerable.Range(0,_draft.Length).Where(i=>_now.Effect[_now.Types[i/n],_now.Types[i%n]]!=_draft[i]*25).Select(i=>$"{_now.Types[i/n]}:{_now.Types[i%n]}:{_draft[i]*25}").ToArray();
            return cells.Length>0?string.Join(',',cells):null;
        }
    }
}
