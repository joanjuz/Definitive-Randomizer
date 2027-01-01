using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using pk3DS.Core.BDSP;
using CheckBox=System.Windows.Controls.CheckBox;

namespace ThreeDS.Progressive;

/// <summary>What the special shops keep selling without a limit when they only sell one of each object.</summary>
internal sealed class BdspSinglePurchasePicker:StackPanel
{
    private readonly List<(int Item,CheckBox Box)> _boxes=[];
    private readonly TextBlock _count=MechanicView.Soft("",0);
    internal IReadOnlyList<(int Item,CheckBox Box)> Boxes=>_boxes;
    /// <summary>The numbers of the objects, for the options.</summary>
    internal string Items=>_boxes.Where(b=>b.Box.IsChecked==true).Select(b=>b.Item).Order().ToArray() is{Length:>0} free?string.Join(',',free):BdspSinglePurchase.None;

    internal BdspSinglePurchasePicker(BdspData data):this(data.SoldInSpecialShops,BdspSinglePurchase.Parse(data.Extras.Unlimited),data.ItemNames){}
    internal BdspSinglePurchasePicker(IEnumerable<int> sold,IReadOnlyList<int> now,IReadOnlyList<string> names)
    {
        var list=new WrapPanel{Margin=new Thickness(0,6,0,0)};
        _count.FontSize=12;Children.Add(_count);Children.Add(list);
        foreach(int item in sold.Union(now).OrderBy(i=>names[i],StringComparer.CurrentCulture))
        {
            var box=new CheckBox{Content=names[item],Width=208,Margin=new Thickness(0,5,8,0),IsChecked=now.Contains(item)};AutomationProperties.SetName(box,"Sin límite: "+names[item]);
            box.Checked+=(_,_)=>Count();box.Unchecked+=(_,_)=>Count();list.Children.Add(box);_boxes.Add((item,box));
        }
        Count();
    }
    private void Count()
    {
        int free=_boxes.Count(b=>b.Box.IsChecked==true);
        _count.Text=$"{_boxes.Count} objetos distintos a la venta; "+(free==0?"ninguno sin límite.":free==1?"1 sin límite.":free+" sin límite.");
    }
}
