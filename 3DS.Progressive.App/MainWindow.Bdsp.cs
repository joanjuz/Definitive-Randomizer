using System.Windows;
using pk3DS.Core.BDSP;
using ThreeDS.Progressive.Services.ProjectDetection;
namespace ThreeDS.Progressive;
public partial class MainWindow
{
    /// <summary>A validated extraction and the names of its species, ready for the workspace.</summary>
    internal sealed record BdspOpening(BdspProject Project,IReadOnlyList<string> Species);
    // Shares the platform host and header with the other workspaces; their open projects are not touched.
    private bool BdspVisible=>SwitchHost.Visibility==Visibility.Visible&&SwitchHost.Content is BdspWorkspaceView;
    internal BdspWorkspaceView? BdspWorkspace=>SwitchHost.Content as BdspWorkspaceView;
    private void InstallBdsp(PreparedProject prepared)
    {
        var state=CaptureHostState();var opening=(BdspOpening)prepared.Project;
        try
        {
            var view=new BdspWorkspaceView(this,opening.Project,opening.Species);
            HomeHost.Visibility=Visibility.Collapsed;EditorShell.Visibility=Visibility.Collapsed;SwitchHost.Content=view;SwitchHost.Visibility=Visibility.Visible;
            if(_switchHeader is null){_switchRebuildLabel=RebuildButton.Content;_switchProjectLabel=ProjectNameText.Text;_switchGameLabel=GameNameText.Text;_switchHeader=new[]{BackupButton,RebuildButton,ExtractRomButton,RestoreBackupButton,OpenProjectButton}.ToDictionary(b=>b,b=>b.IsEnabled);}
            _switchHeaderVisibility??=new[]{BackupButton,ExtractRomButton,RestoreBackupButton}.ToDictionary(b=>b,b=>b.Visibility);
            foreach(var button in _switchHeaderVisibility.Keys)button.Visibility=Visibility.Collapsed;
            BackupButton.IsEnabled=ExtractRomButton.IsEnabled=RestoreBackupButton.IsEnabled=false;RebuildButton.Content="Generar mod…";RebuildButton.IsEnabled=OpenProjectButton.IsEnabled=true;
            ProjectNameText.Text=System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(opening.Project.Root));GameNameText.Text=opening.Project.Game.Name+" · 1.3.0 · mod";
            StatusText.Text=opening.Project.Game.Name+" · extracción en lectura";
            InstallFaultForChecks?.Invoke("project");
        }
        catch{RestoreHostState(state);throw;}
        prepared.Release();
    }
}
