using System.Windows;
using System.Windows.Controls;
using ThreeDS.Progressive.Services;
using Button=System.Windows.Controls.Button;
using TextBox=System.Windows.Controls.TextBox;
using UserControl=System.Windows.Controls.UserControl;

namespace ThreeDS.Progressive;

/// <summary>Player Level Caps for X/Y: ten caps by badges, synchronized from Trainer Level Caps, with preview and history.</summary>
internal sealed class XYPlayerCapsView : UserControl
{
    private readonly GameXYPlayerCapsService _service;
    private readonly GameProjectSession _project;
    private readonly TextBox[] _caps=new TextBox[10];
    private readonly TextBlock _status=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,12)};
    private readonly TextBlock _report=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,12)};
    private readonly Button _sync=new(){Content="Sincronizar con Trainer Level Caps",Margin=new Thickness(0,0,8,8)};
    private readonly Button _original=new(){Content="Niveles originales de los jefes",Margin=new Thickness(0,0,8,8)};
    private readonly Button _preview=new(){Content="Vista previa",Margin=new Thickness(0,0,8,8)};
    private readonly Button _remove=new(){Content="Vista previa de retirada",Margin=new Thickness(0,0,8,8)};
    private readonly Button _apply=new(){Content="Aplicar propuesta",IsEnabled=false,Margin=new Thickness(0,0,8,8)};
    private GameXYPlayerCapsService.Proposal? _proposal;
    internal XYPlayerCapsView(GameProjectSession project)
    {
        _project=project;_service=new(project);SetResourceReference(BackgroundProperty,"Bg");
        var content=new StackPanel{Margin=new Thickness(20),MaxWidth=1100,HorizontalAlignment=System.Windows.HorizontalAlignment.Left};
        void Text(string s,int size=14){var t=new TextBlock{Text=s,FontSize=size,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)};t.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");content.Children.Add(t);}
        Text(_service.Name,24);
        Text("Limita la experiencia y los Caramelos Raros de tu equipo según las medallas: con cada medalla rige el cap del siguiente jefe. Tras el Alto Mando rige el del Campeón y, al entrar en el Salón de la Fama, el nivel máximo es 100. Un Pokémon que ya supera el cap no baja de nivel; el Caramelo Raro rechazado no se consume.");
        Text(project.GameConfiguration.ORAS?"Admite Pokémon Rubí Omega y Zafiro Alfa originales o randomizados, junto con Persistent Items, Caramelos Raros personalizados y tiendas. Con las ocho medallas rige el cap del Alto Mando; vencidos los cuatro, el de Máximo. Es independiente de Trainer Level Caps: no cambia los equipos rivales.":"Admite Pokémon X y Pokémon Y originales o randomizados, junto con mentas, iconos, Persistent Items, recordador y tiendas ampliadas. Rechaza instrucciones desconocidas, archivos de otro título e instalaciones parciales. Es independiente de Trainer Level Caps: no cambia los equipos rivales.");
        content.Children.Add(_status);_status.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");
        Text("Cap mientras el siguiente jefe es:");
        var grid=new Grid{Margin=new Thickness(0,0,0,8)};
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(150)});grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(80)});grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        for(int i=0;i<10;i++)
        {
            grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var label=new TextBlock{Text=_service.Points[i].Label,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,2,8,2)};label.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");
            var box=new TextBox{Text=_service.Aces[i].ToString(),Width=70,Margin=new Thickness(0,2,8,2)};_caps[i]=box;
            System.Windows.Automation.AutomationProperties.SetName(box,"Cap "+_service.Points[i].Label);
            var ids=new TextBlock{Text="Entrenador "+string.Join(", ",_service.Points[i].Trainers),VerticalAlignment=VerticalAlignment.Center};ids.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");
            box.TextChanged+=(_,_)=>Invalidate();
            Grid.SetRow(label,i);Grid.SetRow(box,i);Grid.SetColumn(box,1);Grid.SetRow(ids,i);Grid.SetColumn(ids,2);
            grid.Children.Add(label);grid.Children.Add(box);grid.Children.Add(ids);
        }
        content.Children.Add(grid);
        Text("Postgame (Salón de la Fama): 100.");
        var helpers=new WrapPanel();helpers.Children.Add(_sync);helpers.Children.Add(_original);content.Children.Add(helpers);
        var actions=new WrapPanel();actions.Children.Add(_preview);actions.Children.Add(_remove);actions.Children.Add(_apply);content.Children.Add(actions);
        content.Children.Add(_report);_report.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");
        Content=new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        _preview.Click+=(_,_)=>Preview(false);_remove.Click+=(_,_)=>Preview(true);_apply.Click+=(_,_)=>Apply();
        _sync.Click+=(_,_)=>Sync();_original.Click+=(_,_)=>Fill(_service.Aces);
        Refresh();
    }
    private void Invalidate(){_proposal=null;_apply.IsEnabled=false;_report.Text="Genera una nueva vista previa.";}
    private void Fill(IReadOnlyList<int> values){for(int i=0;i<10;i++)_caps[i].Text=values[i].ToString();Invalidate();}
    private int[] Values()=>_caps.Select(b=>int.TryParse(b.Text,out int n)?n:0).ToArray();
    private void Sync()
    {
        try
        {
            var rules=new GameTrainerService(_project).GetRuleRows().Select(r=>(r.Id,r.CapUse,r.Cap,r.Ace));
            var caps=GameXYPlayerCapsService.FromTrainerRules(Values(),rules,out int updated,_project.GameConfiguration.ORAS);Fill(caps);
            _report.Text=$"Sincronizados {updated} jefes con Trainer Level Caps (el Alto Mando usa el mayor de sus cuatro combates). Los caps nunca retroceden.";
        }
        catch(Exception e){_report.Text="No se pudo sincronizar: "+e.Message;}
    }
    private void Refresh()
    {
        _proposal=null;_apply.IsEnabled=false;
        try
        {
            var state=_service.Inspect();
            _status.Text=GameXYPlayerCapsService.TitleName(state.Title)+" · "+(state.Caps is null?"Compatible, sin Player Level Caps":"Instalado");
            if(state.Caps is not null)Fill(state.Caps);
            _preview.IsEnabled=_sync.IsEnabled=_original.IsEnabled=true;_remove.IsEnabled=state.Caps is not null;
        }
        catch(Exception e){_status.Text="No compatible: "+e.Message;_preview.IsEnabled=_remove.IsEnabled=false;}
    }
    private void Preview(bool remove)
    {
        _proposal=null;_apply.IsEnabled=false;
        try{_proposal=_service.Preview(remove?null:Values());_report.Text=_proposal.Report+$"\nArchivos con cambios: {_proposal.Files.Count}.";_apply.IsEnabled=_proposal.Files.Count>0;}
        catch(Exception e){_report.Text=e.Message;}
    }
    private void Apply()
    {
        var proposal=_proposal;if(proposal is null||!_apply.IsEnabled)return;
        if(!StudioDialog.Confirm(Window.GetWindow(this),_service.Name,"¿Aplicar la propuesta? Si había hashes CRO desactualizados, también se actualizan. El historial conserva la reversión exacta."))return;
        _apply.IsEnabled=false;
        try{_service.Apply(proposal);Refresh();_report.Text="Operación registrada en el historial. Reconstruye la ROM para probarla.";}
        catch(Exception e){Refresh();_report.Text="No se pudo completar: "+e.Message;}
    }
}
