using System.Windows;
using ThreeDS.Progressive.Services;
namespace ThreeDS.Progressive;

internal static class SessionGuide
{
    internal const string Route="Guided",Label="Randomizado guiado";
    /// <summary>Opens the guide over a workspace; <paramref name="applied"/> runs when it changed the project.</summary>
    internal static void Open(Window owner,GuidedPlan plan,Action applied)
    {
        var window=new GuidedRandomizationWindow(plan);if(owner.IsVisible)window.Owner=owner;window.Applied+=applied;window.ShowDialog();
    }
}
