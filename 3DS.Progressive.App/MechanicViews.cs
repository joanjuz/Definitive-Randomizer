using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using pk3DS.Core.NDS;
using Button=System.Windows.Controls.Button;
using CheckBox=System.Windows.Controls.CheckBox;
using ComboBox=System.Windows.Controls.ComboBox;
using HorizontalAlignment=System.Windows.HorizontalAlignment;
using TextBox=System.Windows.Controls.TextBox;
using UserControl=System.Windows.Controls.UserControl;

namespace ThreeDS.Progressive;

/// <summary>One mechanic of a game: its card in «Mecánicas» and the page it opens. Without a page the card opens the section <paramref name="Section"/>.</summary>
internal sealed record Mechanic(string Key,string Name,string Description,Action<MechanicView>? Build,string? Tag=null,string? Section=null,string? Note=null)
{
    internal const string Hub="Mechanics",Code="Parche de código";
    /// <summary>The route of its page: the section of the sidebar stays marked.</summary>
    internal string Route=>Section??Hub+"/"+Key;
}

/// <summary>The cards of the hubs: 3DS «Mecánicas y CRO» and the «Mecánicas» of the other games look the same.</summary>
internal static class HubCard
{
    internal const string DetailsTag="technical-details";
    internal static Border Create(string name,string description,string? detail=null,string? tag=null)
    {
        var panel=new StackPanel();
        var header=new DockPanel{Margin=new Thickness(0,0,0,6)};
        if(tag is not null)
        {
            var label=new TextBlock{Text=tag,FontSize=11,FontWeight=FontWeights.SemiBold};
            label.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");
            var chip=new Border{BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),Padding=new Thickness(8,1,8,2),
                Margin=new Thickness(10,1,0,0),VerticalAlignment=VerticalAlignment.Top,Child=label};
            chip.SetResourceReference(Border.BorderBrushProperty,"Accent");chip.SetResourceReference(Border.BackgroundProperty,"Surface");
            AutomationProperties.SetName(chip,tag);
            DockPanel.SetDock(chip,Dock.Right);header.Children.Add(chip);
        }
        var title=new TextBlock{Text=name,FontSize=16,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap};title.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");header.Children.Add(title);
        panel.Children.Add(header);
        var text=new TextBlock{Text=description,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,12)};text.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");panel.Children.Add(text);
        if(detail is not null)
        {
            var more=new TextBlock{Text=detail,TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(24,2,0,4)};more.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");
            panel.Children.Add(new Expander{Header="Detalles técnicos",IsExpanded=false,Content=more,Tag=DetailsTag,Margin=new Thickness(-6,4,0,0),FontSize=12});
        }
        var card=new Border{BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),Padding=new Thickness(15,14,15,12),Child=panel};
        card.SetResourceReference(Border.BorderBrushProperty,"Stroke");card.SetResourceReference(Border.BackgroundProperty,"Panel");return card;
    }
}

/// <summary>«Mecánicas» of Nintendo DS, Brilliant Diamond and Shining Pearl: a card for each one, as in the 3DS games.</summary>
internal sealed class MechanicsHubView:UserControl
{
    internal MechanicsHubView(IReadOnlyList<Mechanic> all,IReadOnlyList<NdsTweakOptions> applied,Func<Mechanic,Task> open,string? note=null)
    {
        SetResourceReference(BackgroundProperty,"Bg");
        var root=new DockPanel{Margin=new Thickness(22)};Content=root;
        var heading=new TextBlock{Text="Mecánicas",FontSize=25,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,note is null?14:6)};heading.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");
        DockPanel.SetDock(heading,Dock.Top);root.Children.Add(heading);
        if(note is not null){var t=new TextBlock{Text=note,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,14)};t.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");DockPanel.SetDock(t,Dock.Top);root.Children.Add(t);}
        var grid=new TileGrid{MinTileWidth=340,Gap=12,Margin=new Thickness(0,0,6,0)};root.Children.Add(new ScrollViewer{Content=grid,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        foreach(var mechanic in all)
        {
            var card=HubCard.Create(mechanic.Name,mechanic.Description,tag:mechanic.Tag);var body=(StackPanel)card.Child;
            var row=new WrapPanel();body.Children.Add(row);
            var button=new Button{Content=mechanic.Section is null?"Abrir":"Abrir "+(mechanic.Section=="Trainers"?"Entrenadores":mechanic.Section),HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,0,12,0)};
            EditorPresentation.StyleAction(button,EditorPresentation.ActionRole.Secondary);AutomationProperties.SetName(button,"Abrir "+mechanic.Name);button.Click+=async(_,_)=>await open(mechanic);row.Children.Add(button);
            if(applied.Count>0&&mechanic.Build is not null&&new MechanicView(mechanic,applied,null,null).AppliedCount is >0 and var n)
            {
                var state=new TextBlock{Text=n==1?"1 cambio aplicado":n+" cambios aplicados",VerticalAlignment=VerticalAlignment.Center,FontWeight=FontWeights.SemiBold};state.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");row.Children.Add(state);
            }
            grid.Children.Add(card);
        }
    }
}

/// <summary>
/// The page of a mechanic: its options, the button that applies them (one more operation of the history) and the way back. What was already applied is
/// shown marked and cannot be taken off here, because operations are undone in order from the history.
/// </summary>
internal sealed class MechanicView:UserControl
{
    private const string Done=" · aplicado";
    private readonly IReadOnlyList<NdsTweakOptions> _applied;
    private readonly List<Func<NdsTweakOptions,NdsTweakOptions>> _choices=[];
    private readonly StackPanel _panel=new(){Margin=new Thickness(24)};
    private readonly TextBlock _result=new(){TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4,0,0,8)};
    private StackPanel _inside;
    internal int AppliedCount{get;private set;}
    internal string ResultText=>_result.Text;
    /// <summary>What the page would apply now.</summary>
    internal NdsTweakOptions Options=>_choices.Aggregate(new NdsTweakOptions(),(o,set)=>set(o));

    internal MechanicView(Mechanic mechanic,IReadOnlyList<NdsTweakOptions> applied,Func<NdsTweakOptions,string>? apply,Func<Task>? back,string? message=null)
    {
        _applied=applied;_inside=_panel;SetResourceReference(BackgroundProperty,"Bg");
        var page=new DockPanel();Content=page;
        // The options scroll; the button that applies them and its result are always in view.
        var footer=new WrapPanel{Margin=new Thickness(24,12,24,4)};var bar=new Border{Child=footer,BorderThickness=new Thickness(0,1,0,0)};bar.SetResourceReference(Border.BorderBrushProperty,"Stroke");DockPanel.SetDock(bar,Dock.Bottom);page.Children.Add(bar);
        // The same width in every page, up to the one that is comfortable to read.
        var column=new Grid();column.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star),MaxWidth=908});column.Children.Add(_panel);
        page.Children.Add(new ScrollViewer{Content=column,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var top=new Button{Content="← Mecánicas",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(-14,-8,0,8)};EditorPresentation.StyleAction(top,EditorPresentation.ActionRole.Tertiary);AutomationProperties.SetName(top,"Volver a Mecánicas");
        top.Click+=async(_,_)=>{if(back is not null)await back();};_panel.Children.Add(top);
        _panel.Children.Add(new TextBlock{Text=mechanic.Name,FontSize=23,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});
        _panel.Children.Add(Soft(mechanic.Description,6));
        Card();mechanic.Build!(this);
        if(mechanic.Note is not null)_panel.Children.Add(Soft(mechanic.Note,12));
        var button=new Button{Content="Aplicar",Margin=new Thickness(0,0,8,8)};EditorPresentation.StyleAction(button,EditorPresentation.ActionRole.Primary);AutomationProperties.SetName(button,"Aplicar: "+mechanic.Name);footer.Children.Add(button);
        AutomationProperties.SetLiveSetting(_result,AutomationLiveSetting.Polite);footer.Children.Add(_result);_result.Text=message??"";
        button.Click+=(_,_)=>
        {
            try
            {
                var options=Options;
                if(options==new NdsTweakOptions()){_result.Text="Elige al menos un cambio.";return;}
                _result.Text=apply!(options);
            }
            catch(Exception e) when(e is IOException or InvalidDataException or ArgumentException or InvalidOperationException){_result.Text="No se pudo aplicar: "+e.Message;}
        };
    }

    /// <summary>Another group of options below the ones there are.</summary>
    internal void Card(string? title=null)
    {
        if(title is not null&&_inside.Children.Count==0&&_inside!=_panel){Heading(title);return;}
        _inside=new StackPanel();if(title is not null)Heading(title);
        var card=new Border{Child=_inside,Margin=new Thickness(0,14,0,0)};card.SetResourceReference(StyleProperty,"EditorPanel");_panel.Children.Add(card);
    }
    private void Heading(string title){var heading=new TextBlock{Text=title};heading.SetResourceReference(StyleProperty,"SectionHeading");_inside.Children.Add(heading);}
    internal bool Was(Func<NdsTweakOptions,bool> on)=>_applied.Any(on);
    internal T Last<T>(Func<NdsTweakOptions,T> value,Func<T,bool> set,T other)=>_applied.Select(value).Where(set).DefaultIfEmpty(other).Last();
    internal void Applied()=>AppliedCount++;

    /// <summary>A change that is on or off.</summary>
    internal CheckBox Switch(string text,string? help,Func<NdsTweakOptions,bool> on,Func<NdsTweakOptions,NdsTweakOptions> set)
    {
        bool was=Was(on);var box=new CheckBox{Content=was?text+Done:text,IsChecked=was,IsEnabled=!was,Margin=new Thickness(0,_inside.Children.Count==0?0:10,0,0)};AutomationProperties.SetName(box,text);_inside.Children.Add(box);
        if(was)Applied();if(help is not null)Help(help);
        _choices.Add(o=>box.IsEnabled&&box.IsChecked==true?set(o):o);return box;
    }
    internal void Add(FrameworkElement element,Func<NdsTweakOptions,NdsTweakOptions>? set=null){_inside.Children.Add(element);if(set is not null)_choices.Add(set);}
    internal void Help(string text){var t=Soft(text,3);t.FontSize=12;t.Margin=new Thickness(24,3,0,2);_inside.Children.Add(t);}
    internal void Note(string text){var t=Soft(text,8);t.FontSize=12;_inside.Children.Add(t);}
    /// <summary>Why a card is not available; a missing file is named without its path.</summary>
    internal static string Problem(Exception e)=>e is System.IO.FileNotFoundException {FileName:{Length:>0} file}?$"falta {System.IO.Path.GetFileName(file)} en el proyecto.":e is System.IO.DirectoryNotFoundException?"faltan archivos del juego en el proyecto.":e.Message;
    internal static TextBlock Soft(string text,double top){var t=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,top,0,0)};t.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");return t;}
}
