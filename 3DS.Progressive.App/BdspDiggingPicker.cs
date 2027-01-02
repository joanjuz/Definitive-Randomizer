using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using pk3DS.Core.BDSP;
using CheckBox=System.Windows.Controls.CheckBox;
using ComboBox=System.Windows.Controls.ComboBox;
using HorizontalAlignment=System.Windows.HorizontalAlignment;

namespace ThreeDS.Progressive;

/// <summary>What can be found by digging in the Grand Underground: a preset or item by item, with how much of each kind a wall gives.</summary>
internal sealed class BdspDiggingPicker:StackPanel
{
    private const string Own="Selección propia",AddedHelp="El juego original nunca entierra estas. En la pared, la Oval tiene su imagen; las piedras Día, Noche, Alba y Hielo se ven como la Solar, la Lunar, la Agua y la Roca Helada; los objetos para evolucionar, como la Escama Corazón, la Piedra Dura, la Bola Férrea y la Roca Calor. El nombre y el objeto que recibes son los correctos.";
    private readonly BdspData _data;
    private readonly IReadOnlyList<BdspBuried> _buried;
    private readonly List<(BdspBuried Item,CheckBox Box)> _boxes=[];
    private readonly StackPanel _choices=new(){Margin=new Thickness(24,8,0,0)};
    private readonly TextBlock _share=Soft();
    private bool _filling;
    internal CheckBox Enabled{get;}
    internal ComboBox Presets{get;}
    internal IReadOnlyList<(BdspBuried Item,CheckBox Box)> Boxes=>_boxes;
    internal string Share=>_share.Text;

    internal BdspDiggingPicker(BdspData data)
    {
        _data=data;_buried=data.Buried();
        Enabled=new CheckBox{Content="Elegir qué objetos salen al excavar",Margin=new Thickness(0,10,0,0)};AutomationProperties.SetName(Enabled,"Elegir qué objetos salen al excavar");Children.Add(Enabled);
        var help=Soft();help.Text="Cada pared esconde de dos a cuatro tesoros. Los objetos sin marcar no salen nunca y su probabilidad se reparte entre los demás. No cambia las cajas con estatuas.";help.Margin=new Thickness(24,3,0,2);Children.Add(help);
        Children.Add(_choices);
        Presets=new ComboBox{MinWidth=320,HorizontalAlignment=HorizontalAlignment.Left,ItemsSource=new[]{"Los del juego original","Gemas y todas las piedras evolutivas","Solo piedras evolutivas, todas",Own}};AutomationProperties.SetName(Presets,"Objetos que salen al excavar");_choices.Children.Add(Presets);
        _share.Margin=new Thickness(0,8,0,0);_choices.Children.Add(_share);
        foreach(var group in _buried.GroupBy(b=>b.Group))
        {
            _choices.Children.Add(new TextBlock{Text=group.Key,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,12,0,2)});
            var wrap=new WrapPanel();_choices.Children.Add(wrap);
            foreach(var item in group)
            {
                if(item.Added&&!_boxes.Any(b=>b.Item.Added)){wrap=new WrapPanel();var note=Soft();note.Text=AddedHelp;note.Margin=new Thickness(0,8,0,0);_choices.Children.Add(note);_choices.Children.Add(wrap);}
                var box=new CheckBox{Content=item.Name,Width=184,Margin=new Thickness(0,5,8,0)};AutomationProperties.SetName(box,"Puede salir al excavar: "+item.Name);
                box.Checked+=(_,_)=>Changed();box.Unchecked+=(_,_)=>Changed();wrap.Children.Add(box);_boxes.Add((item,box));
            }
        }
        var (bans,adds)=(data.BuriedBans,data.BuriedAdds);Fill(b=>b.Added?adds.Contains(b.Id):!bans.Contains(b.Id));Enabled.IsChecked=bans.Count+adds.Count>0;
        Presets.SelectionChanged+=(_,_)=>{if(!_filling&&Presets.SelectedIndex is >=0 and <3)Fill(Rule(Presets.SelectedIndex));};
        Enabled.Checked+=(_,_)=>Enable();Enabled.Unchecked+=(_,_)=>Enable();Enable();
    }
    /// <summary>The numbers left out, for the options: 0 for none, null when nothing is asked.</summary>
    internal string? Bans=>Enabled.IsChecked!=true?null:Left() is{Length:>0} left?string.Join(',',left):"0";
    /// <summary>The numbers of the stones besides the ones of the game: 0 for none, null when nothing is asked.</summary>
    internal string? Adds=>Enabled.IsChecked!=true?null:More() is{Length:>0} more?string.Join(',',more):"0";
    private int[] Left()=>[.._boxes.Where(b=>!b.Item.Added&&b.Box.IsChecked!=true).Select(b=>b.Item.Id)];
    private int[] More()=>[.._boxes.Where(b=>b.Item.Added&&b.Box.IsChecked==true).Select(b=>b.Item.Id)];
    private static Func<BdspBuried,bool> Rule(int preset)=>b=>preset switch{0=>!b.Added,1=>b.Item==0||b.Group=="Piedras evolutivas",_=>b.Group=="Piedras evolutivas"};
    private void Enable()=>_choices.IsEnabled=Enabled.IsChecked==true;
    private void Fill(Func<BdspBuried,bool> comes){_filling=true;foreach(var (item,box) in _boxes)box.IsChecked=comes(item);_filling=false;Changed();}
    private void Changed()
    {
        if(_filling)return;
        _filling=true;Presets.SelectedIndex=Enumerable.Range(0,3).Where(p=>_boxes.All(b=>b.Box.IsChecked==true==Rule(p)(b.Item))).DefaultIfEmpty(3).First();_filling=false;
        int[] left=Left(),more=More();
        if(!_data.CanDigWithout(left,more)){_share.Text="Deja al menos una gema, una piedra evolutiva u otro objeto pequeño que salga durante toda la partida: sin ninguno, el juego se quedaría parado al excavar.";return;}
        int first=_data.Project.Game==BdspGame.Diamond?0:3;
        string At(int column)
        {
            var on=_buried.Where(b=>(b.Added?more.Contains(b.Id):!left.Contains(b.Id))&&b.Weights[column]>0).ToArray();double all=on.Sum(b=>b.Weights[column]);
            return string.Join(", ",on.GroupBy(b=>b.Group).Select(g=>$"{g.Key.ToLowerInvariant()} {g.Sum(b=>b.Weights[column])/all:P0}"));
        }
        _share.Text=$"Al principio: {At(first)}.\nCon la Pokédex Nacional: {At(first+2)}.";
    }
    private static TextBlock Soft(){var t=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=12};t.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");return t;}
}
