using System.Windows;
using System.Windows.Controls;
using ThreeDS.Progressive.Services;
using Button=System.Windows.Controls.Button;
using UserControl=System.Windows.Controls.UserControl;

namespace ThreeDS.Progressive;

/// <summary>Restores the original X/Y trainer classes with preview and history; teams are not randomized again.</summary>
internal sealed class XYTrainerClassView : UserControl
{
    private readonly GameXYTrainerClassService _service;
    private readonly TextBlock _report=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,12)};
    private readonly Button _preview=new(){Content="Vista previa",Margin=new Thickness(0,0,8,8)};
    private readonly Button _apply=new(){Content="Restaurar clases",IsEnabled=false,Margin=new Thickness(0,0,8,8)};
    private GameXYTrainerClassService.Proposal? _proposal;
    internal XYTrainerClassView(GameProjectSession project)
    {
        _service=new(project);SetResourceReference(BackgroundProperty,"Bg");
        var content=new StackPanel{Margin=new Thickness(20),MaxWidth=1100,HorizontalAlignment=System.Windows.HorizontalAlignment.Left};
        void Text(string s,int size=14){var t=new TextBlock{Text=s,FontSize=size,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)};t.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");content.Children.Add(t);}
        Text("Restaurar clases de entrenador · X/Y",24);
        Text("Devuelve a cada entrenador su clase original (por ID de entrenador) sin volver a randomizar su equipo. Se conservan especies, niveles, movimientos, habilidades, objetos y reglas de combate. Útil si se randomizaron las clases y se quiere conservar el resto.");
        Text("La randomización de clases queda desactivada por defecto en las recetas nuevas de X/Y; las recetas que la activan explícitamente la conservan.");
        var actions=new WrapPanel();actions.Children.Add(_preview);actions.Children.Add(_apply);content.Children.Add(actions);
        content.Children.Add(_report);_report.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");
        Content=new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        _preview.Click+=(_,_)=>Preview();_apply.Click+=(_,_)=>Apply();
    }
    private void Preview()
    {
        _proposal=null;_apply.IsEnabled=false;
        try{_proposal=_service.Preview();_report.Text=_proposal.Report;_apply.IsEnabled=_proposal.Changes.Count>0;}
        catch(Exception e){_report.Text="No compatible: "+e.Message;}
    }
    private void Apply()
    {
        var proposal=_proposal;if(proposal is null||!_apply.IsEnabled)return;
        if(!StudioDialog.Confirm(Window.GetWindow(this),"Clases de entrenador X/Y",$"¿Restaurar {proposal.Changes.Count} clases originales? El historial permite deshacerlo."))return;
        _apply.IsEnabled=false;
        try{_service.Apply(proposal);_report.Text="Clases restauradas y registradas en el historial.";_proposal=null;}
        catch(Exception e){_report.Text="No se pudo completar: "+e.Message;}
    }
}
