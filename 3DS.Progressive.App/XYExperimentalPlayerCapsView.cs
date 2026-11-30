using System.Windows;
using System.Windows.Controls;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Models;
using Button=System.Windows.Controls.Button;
using TextBox=System.Windows.Controls.TextBox;
using UserControl=System.Windows.Controls.UserControl;

namespace ThreeDS.Progressive;

internal sealed class XYExperimentalPlayerCapsView : UserControl
{
    private readonly GameXYExperimentalPlayerCapsService _service;
    private readonly TextBox[] _caps=new TextBox[10];
    private readonly TextBlock _status=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,12)};
    private readonly TextBlock _report=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,12)};
    private readonly Button _preview=new(){Content="Vista previa",Margin=new Thickness(0,0,8,8)};
    private readonly Button _remove=new(){Content="Vista previa de retirada",Margin=new Thickness(0,0,8,8)};
    private readonly Button _apply=new(){Content="Aplicar propuesta",IsEnabled=false,Margin=new Thickness(0,0,8,8)};
    private GameXYExperimentalPlayerCapsService.Proposal? _proposal;
    internal XYExperimentalPlayerCapsView(GameProjectSession project)
    {
        _service=new(project);SetResourceReference(BackgroundProperty,"Bg");
        var content=new StackPanel{Margin=new Thickness(20),MaxWidth=1100,HorizontalAlignment=System.Windows.HorizontalAlignment.Left};
        void Text(string s,int size=14){var t=new TextBlock{Text=s,FontSize=size,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)};t.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");content.Children.Add(t);}
        Text("Player Level Caps · X/Y (experimental)",24);
        Text("Prototipo nativo recuperado de Codex. Pruebas jugables del propietario aprobadas para la base. Admite precios y deltas CRO conocidos y una composición Y con mentas acreditada por auditoría local de bytes. La convivencia jugable sigue pendiente. No se acredita cualquier ROM modificada ni consola real. SOLO copias de prueba. No se modifica la progresión de entrenadores. Postgame: cap 100.");
        content.Children.Add(_status);_status.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");
        Text("Diez límites personalizados (valores iniciales de prueba, no defaults de producción):");
        for(int i=0;i<10;i++)
        {
            var row=new StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal,Margin=new Thickness(0,2,0,2)};
            var label=new TextBlock{Text=GameXYExperimentalPlayerCapsService.Bosses[i],Width=130,VerticalAlignment=VerticalAlignment.Center};label.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");
            var box=new TextBox{Text=GameXYExperimentalPlayerCapsService.Example[i].ToString(),Width=70};_caps[i]=box;
            box.TextChanged+=(_,_)=>{_proposal=null;_apply.IsEnabled=false;_report.Text="Revisa una nueva propuesta.";};row.Children.Add(label);row.Children.Add(box);content.Children.Add(row);
        }
        var actions=new WrapPanel();actions.Children.Add(_preview);actions.Children.Add(_remove);actions.Children.Add(_apply);content.Children.Add(actions);content.Children.Add(_report);_report.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");
        Content=new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        _preview.Click+=(_,_)=>Preview(false);_remove.Click+=(_,_)=>Preview(true);_apply.Click+=(_,_)=>Apply();Refresh();
    }
    private void Refresh()
    {
        _proposal=null;_apply.IsEnabled=false;
        try{var state=_service.Inspect();_status.Text=state.Title+" · "+(state.Installed is null?"Base compatible (original o modificaciones conocidas)":"Prototipo instalado");
            if(state.Installed is not null)for(int i=0;i<10;i++)_caps[i].Text=state.Installed[i].ToString();
            _preview.IsEnabled=true;_remove.IsEnabled=state.Installed is not null;}
        catch(Exception e){_status.Text="Incompatible: "+e.Message;_preview.IsEnabled=_remove.IsEnabled=false;}
    }
    private void Preview(bool remove)
    {
        _proposal=null;_apply.IsEnabled=false;
        try{int[]? values=remove?null:_caps.Select(b=>int.TryParse(b.Text,out int n)?n:0).ToArray();_proposal=_service.Preview(values);_report.Text=_proposal.Report+($"\nArchivos con cambios: {_proposal.Files.Count}.");_apply.IsEnabled=_proposal.Files.Count>0;}
        catch(Exception e){_report.Text=e.Message;}
    }
    private void Apply()
    {
        var proposal=_proposal;if(proposal is null||!_apply.IsEnabled)return;
        if(!StudioDialog.Confirm(Window.GetWindow(this),"Player Level Caps XY experimental","Confirma que estás trabajando sobre una copia de prueba. ¿Aplicar los recursos de la propuesta? Si existía un registro CRO desactualizado, se actualizará; Historial conserva la reversión exacta."))return;
        _apply.IsEnabled=false;
        try{_service.Apply(proposal);Refresh();_report.Text="Operación registrada en Historial. Reconstruye la copia y prueba en emulador; no equivale a validación jugable.";}
        catch(Exception e){Refresh();_report.Text="No se pudo completar: "+e.Message;}
    }
}
