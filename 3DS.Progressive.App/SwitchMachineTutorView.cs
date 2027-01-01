using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services.Switch;
using Binding=System.Windows.Data.Binding;
using Button=System.Windows.Controls.Button;
using CheckBox=System.Windows.Controls.CheckBox;
using DataGrid=System.Windows.Controls.DataGrid;
using Grid=System.Windows.Controls.Grid;
using TabControl=System.Windows.Controls.TabControl;
using TabItem=System.Windows.Controls.TabItem;
using TextBox=System.Windows.Controls.TextBox;
using UserControl=System.Windows.Controls.UserControl;

namespace ThreeDS.Progressive;

/// <summary>
/// «MT y tutores» for Sword/Shield with the layout of the other games: a table for the TMs, the TRs and the tutors, with its option
/// card on the right. A draw is recorded with its rules and seed; the table, with its values.
/// </summary>
internal sealed class SwitchMachineTutorView : UserControl
{
    internal sealed class MoveRow
    {
        public string Number {get;init;}="";
        public string Key {get;init;}="";
        public int Move {get;set;}
        public int Original {get;init;}
    }
    /// <summary>The tutors by what they teach in the game: that is how the player knows them.</summary>
    internal static string TutorName(SwordShieldProject project,int tutor)=>tutor<SwordShieldTutors.TypeCount?"Galar · "+project.MoveName(SwordShieldMachines.TypeTutorMoves[tutor]):"Armadura · "+project.MoveName(SwordShieldMachines.ArmorTutorMoves[tutor-SwordShieldTutors.TypeCount]);

    private readonly SwordShieldProject _project;
    private readonly IReadOnlyList<MoveChoice> _moves;
    private readonly TextBlock _status=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,0)};
    private readonly TabControl _tabs=new();
    internal ObservableCollection<MoveRow> Machines {get;}=[];
    internal ObservableCollection<MoveRow> Records {get;}=[];
    internal ObservableCollection<MoveRow> Tutors {get;}=[];
    internal string StatusText=>_status.Text;
    internal event Action? Changed;

    internal SwitchMachineTutorView(SwordShieldProject project)
    {
        _project=project;SetResourceReference(BackgroundProperty,"Bg");string? problem=project.TutorsProblem();
        var taught=project.ReadData(SwordShieldDataSection.MoveLists).Select(c=>c.Value).Concat(project.TutorMoves());
        _moves=[..project.UsableMoves().Where(m=>m!=165).Concat(taught).Distinct().Order().Select(m=>new MoveChoice(m,project.MoveName(m)))];
        var root=new DockPanel{Margin=new Thickness(18)};Content=root;
        var header=new StackPanel{Margin=new Thickness(0,0,0,12)};DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        header.Children.Add(new TextBlock{Text="MT y tutores",FontSize=22,FontWeight=FontWeights.SemiBold});
        var intro=new TextBlock{Text="Movimiento que enseña cada MT, cada DT y cada tutor. Quién puede aprenderlos se cambia en «Compatibilidad MT/DT». Los cambios se acumulan y se escriben al exportar.",Margin=new Thickness(0,4,0,0),TextWrapping=TextWrapping.Wrap};
        intro.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");header.Children.Add(intro);
        DockPanel.SetDock(_status,Dock.Bottom);_status.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");root.Children.Add(_status);root.Children.Add(_tabs);
        foreach(var (list,name,rows) in new[]{(0,"MT",Machines),(1,"DT",Records)})
        {
            var good=Percent();var broken=new CheckBox{Content="Excluir KO directo y daño fijo"};
            Tab(name,rows,OptionCards.Card("Movimientos de las "+name,"Cambia lo que enseña cada una. Su descripción en la bolsa se actualiza en todos los idiomas.",
                Label("Con un buen ataque (%)",good),broken,
                Action("Randomizar "+name,()=>Run(()=>
                {
                    var preview=_project.PreviewData(SwordShieldDataSection.MoveLists,null,new(SwitchSeed.New32()){MoveLists=new(list==0,list==1,Read(good),broken.IsChecked==true)});
                    _project.ApplyData(preview);return preview.Result.Changes.Count;
                })),OptionCards.Primary(Action("Guardar "+name,()=>Save(rows)))));
        }
        {
            var good=Percent();var broken=new CheckBox{Content="Excluir KO directo y daño fijo"};var type=new CheckBox{Content="Los de Galar",IsChecked=true};var armor=new CheckBox{Content="Los de la Isla de la Armadura",IsChecked=true};
            var random=Action("Randomizar tutores",()=>Run(()=>_project.RandomizeTutors(new(){Type=type.IsChecked==true,Armor=armor.IsChecked==true,GoodPercent=Read(good),NoBroken=broken.IsChecked==true,Seed=SwitchSeed.New32()})));
            var save=OptionCards.Primary(Action("Guardar tutores",()=>Save(Tutors)));random.IsEnabled=save.IsEnabled=problem is null;
            Tab("Tutores",Tutors,OptionCards.Card("Movimientos de los tutores",problem is null?"Cambia lo que enseña cada tutor. Los precios y las condiciones no cambian. Los diálogos siguen hablando del movimiento original: puedes cambiarlos en «Textos»."
                :"No se pueden cambiar en esta extracción: "+problem,type,armor,Label("Con un buen ataque (%)",good),broken,random,save),problem is null);
        }
        Fill();_status.Text="Elige un movimiento en la tabla y guarda, o randomiza la lista.";
    }

    private void Fill()
    {
        Machines.Clear();Records.Clear();Tutors.Clear();
        foreach(var c in _project.ReadData(SwordShieldDataSection.MoveLists))(c.Entry==0?Machines:Records).Add(new(){Number=(c.Entry==0?"MT":"DT")+c.Slot.ToString("00"),Key=c.Key,Move=c.Value,Original=c.Value});
        var tutors=_project.TutorMoves();for(int i=0;i<tutors.Count;i++)Tutors.Add(new(){Number=TutorName(_project,i),Key=i.ToString(),Move=tutors[i],Original=tutors[i]});
    }
    internal bool HasPendingChanges=>Machines.Concat(Records).Concat(Tutors).Any(r=>r.Move!=r.Original);
    internal bool ConfirmLeave()=>!HasPendingChanges||StudioDialog.AutomatedChecks||StudioDialog.Confirm(Window.GetWindow(this),"Movimientos sin guardar","Hay movimientos elegidos en la tabla sin guardar.","Si continúas, se descartarán.");

    internal void Save(ObservableCollection<MoveRow> rows)
    {
        var edits=rows.Where(r=>r.Move!=r.Original).ToArray();if(edits.Length==0){_status.Text="No hay cambios que guardar.";return;}
        Run(()=>
        {
            if(rows==Tutors)return _project.ChangeTutors(edits.ToDictionary(r=>int.Parse(r.Key),r=>r.Move));
            _project.ApplyData(_project.PreviewData(SwordShieldDataSection.MoveLists,edits.Select(r=>new SwordShieldDataEdit(r.Key,r.Move)).ToArray()));return edits.Length;
        });
    }
    private void Run(Func<int> action)
    {
        try{int changed=action();Fill();_status.Text=changed==0?"No cambió ningún movimiento.":changed==1?"1 movimiento cambiado; se escribirá al exportar.":changed+" movimientos cambiados; se escribirán al exportar.";if(changed>0)Changed?.Invoke();}
        catch(Exception e) when(e is InvalidDataException or InvalidOperationException or ArgumentException or NotSupportedException or IOException){_status.Text="No se pudo cambiar: "+e.Message;}
    }

    private void Tab(string name,ObservableCollection<MoveRow> rows,FrameworkElement options,bool editable=true)
    {
        var table=new DataGrid{ItemsSource=rows,AutoGenerateColumns=false,CanUserAddRows=false,CanUserDeleteRows=false,HeadersVisibility=DataGridHeadersVisibility.Column,IsReadOnly=!editable,Margin=new Thickness(0,0,14,0)};
        DarkGridTheme.Apply(table);table.RowHeight=34;table.MinRowHeight=34;
        table.Columns.Add(new DataGridTextColumn{Header=name=="Tutores"?"Tutor":name,Binding=new Binding(nameof(MoveRow.Number)),IsReadOnly=true,Width=new DataGridLength(name=="Tutores"?200:70)});
        table.Columns.Add(new DataGridComboBoxColumn{Header="Movimiento",ItemsSource=_moves,SelectedValuePath=nameof(MoveChoice.Id),DisplayMemberPath=nameof(MoveChoice.Display),
            SelectedValueBinding=new Binding(nameof(MoveRow.Move)){Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged},Width=new DataGridLength(1,DataGridLengthUnitType.Star),MinWidth=180});
        System.Windows.Automation.AutomationProperties.SetName(table,"Tabla de "+name);
        var grid=new Grid();grid.ColumnDefinitions.Add(new(){Width=new GridLength(1.4,GridUnitType.Star),MinWidth=260});grid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star),MinWidth=250,MaxWidth=340});
        grid.Children.Add(table);var scroll=new ScrollViewer{Content=options,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Padding=new Thickness(0,0,6,0)};Grid.SetColumn(scroll,1);grid.Children.Add(scroll);
        _tabs.Items.Add(new TabItem{Header=name,Content=grid});
    }
    private static TextBox Percent()=>new(){Text="0",MinWidth=70,HorizontalContentAlignment=System.Windows.HorizontalAlignment.Center};
    private static int Read(TextBox box)=>int.TryParse(box.Text,out int value)&&value is >=0 and <=100?value:throw new InvalidDataException("El porcentaje va de 0 a 100.");
    private static UIElement Label(string text,TextBox box)
    {
        var row=new DockPanel{Margin=new Thickness(0,4,0,6)};DockPanel.SetDock(box,Dock.Right);row.Children.Add(box);var label=new TextBlock{Text=text,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,10,0)};
        label.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");System.Windows.Automation.AutomationProperties.SetName(box,text);row.Children.Add(label);return row;
    }
    private static Button Action(string label,Action action){var b=new Button{Content=label};b.Click+=(_,_)=>action();return b;}
}
