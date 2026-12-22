using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ListBox=System.Windows.Controls.ListBox;
using Control=System.Windows.Controls.Control;
using TabControl=System.Windows.Controls.TabControl;
namespace ThreeDS.Progressive;

/// <summary>«Mi biblioteca» and «Oficiales» in the same space, as in the Perfiles page; shared by the Batch pages of every platform.</summary>
internal static class ProfileSourceTabs
{
    internal static TabControl Create(FrameworkElement owner,System.Windows.Controls.ListBox library,string emptyLibrary,System.Windows.Controls.ListBox official,string? officialNotice)
    {
        var tabs=new TabControl();AutomationProperties.SetName(tabs,"Origen de los perfiles");
        void Add(string header,UIElement content)=>tabs.Items.Add(new TabItem{Header=header,Style=(Style)owner.FindResource("UnderlineTabItem"),Content=content});
        foreach(var list in new[]{library,official})
        {
            ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
            list.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty,"ListSurface");list.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty,"TextMain");
        }
        Border Host(UIElement child){var b=new Border{Style=(Style)owner.FindResource("EditorPanel"),Padding=new Thickness(4),Margin=new Thickness(0,8,0,0),Child=child};return b;}
        Add("Mi biblioteca",Host(EditorPresentation.EmptyState(library,"No hay perfiles para este juego",emptyLibrary)));
        Add("Oficiales",Host(EditorPresentation.EmptyState(official,"No hay perfiles oficiales",officialNotice??"El catálogo no tiene perfiles para este juego.")));
        return tabs;
    }
}
