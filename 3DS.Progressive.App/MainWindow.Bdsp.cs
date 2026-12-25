using System.Windows;
using ThreeDS.Progressive.Services.Bdsp;
using ThreeDS.Progressive.Services.ProjectDetection;
namespace ThreeDS.Progressive;
public partial class MainWindow
{
    // Shares the platform host and header with the other workspaces; their open projects are not touched.
    private bool BdspVisible=>SwitchHost.Visibility==Visibility.Visible&&SwitchHost.Content is BdspWorkspaceView;
    internal BdspWorkspaceView? BdspWorkspace=>SwitchHost.Content as BdspWorkspaceView;
    private void InstallBdsp(PreparedProject prepared)
    {
        var state=CaptureHostState();var session=(BdspSession)prepared.Project;
        try
        {
            var view=new BdspWorkspaceView(this,session);
            HomeHost.Visibility=Visibility.Collapsed;EditorShell.Visibility=Visibility.Collapsed;SwitchHost.Content=view;SwitchHost.Visibility=Visibility.Visible;
            if(_switchHeader is null){_switchRebuildLabel=RebuildButton.Content;_switchProjectLabel=ProjectNameText.Text;_switchGameLabel=GameNameText.Text;_switchHeader=new[]{BackupButton,RebuildButton,ExtractRomButton,RestoreBackupButton,OpenProjectButton}.ToDictionary(b=>b,b=>b.IsEnabled);}
            _switchHeaderVisibility??=new[]{BackupButton,ExtractRomButton,RestoreBackupButton}.ToDictionary(b=>b,b=>b.Visibility);
            foreach(var button in _switchHeaderVisibility.Keys)button.Visibility=Visibility.Collapsed;
            BackupButton.IsEnabled=ExtractRomButton.IsEnabled=RestoreBackupButton.IsEnabled=false;RebuildButton.Content="Exportar mod…";RebuildButton.IsEnabled=OpenProjectButton.IsEnabled=true;
            ProjectNameText.Text=System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(session.Files.Root));GameNameText.Text=session.Game+" · 1.3.0 · mod";
            StatusText.Text=session.Game+" · extracción en lectura";
            InstallFaultForChecks?.Invoke("project");
        }
        catch{RestoreHostState(state);throw;}
        prepared.Release();
    }
}
