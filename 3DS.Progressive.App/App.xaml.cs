using System.Windows;

namespace ThreeDS.Progressive;

public partial class App : System.Windows.Application
{
    public App()
    {
        InitializeComponent();
        AccessiblePalette.Install(this);
        PresentationAccessibility.Install();
        GridEditing.Install();
        ComboSearch.Install();
        ReportUnexpectedErrors();
    }

    private bool _reporting;
    private void ReportUnexpectedErrors()
    {
        var errors = new Services.UnexpectedErrors(Services.UnexpectedErrors.DefaultPath);
        DispatcherUnhandledException += (_, e) =>
        {
            // The checks must see the failure as it is.
            if (StudioDialog.AutomatedChecks) return;
            bool logged = errors.Log("ventana", e.Exception);
            if (!errors.CanContinue(e.Exception)) return;
            e.Handled = true;
            if (_reporting) return;
            _reporting = true;
            try { StudioDialog.Error(MainWindow is { IsVisible: true } window ? window : null, "Error inesperado", errors.Describe(e.Exception, logged)); }
            finally { _reporting = false; }
        };
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) => { if (!StudioDialog.AutomatedChecks) errors.Log("tarea", e.Exception); };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (!StudioDialog.AutomatedChecks && e.ExceptionObject is Exception error) errors.Log("cierre", error); };
    }
}
