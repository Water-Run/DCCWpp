using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using DccwPlus.Core.Storage;
using DccwPlus.Windows;

namespace DccwPlus.App;

public partial class App : Application
{
    private Window? _window;
    public App()
    {
        TraceWizardStart("constructor");
        UnhandledException += (_, e) => RecordFailure(e.Exception);
        DesktopIdentity.Initialize();
        InitializeComponent();
        TraceWizardStart("xaml-initialized");
    }
    private static void RecordFailure(Exception exception)
    {
        try
        {
            AtomicFile.Write(Path.Combine(DataPaths.DefaultRoot, "last-error.txt"),
                System.Text.Encoding.UTF8.GetBytes($"{DateTimeOffset.UtcNow:O}\n{exception}"));
        }
        catch (Exception) { System.Diagnostics.Debug.WriteLine(exception); }
    }
    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        TraceWizardStart("launched");
        var request = WizardLaunchRequest.Parse(Environment.GetCommandLineArgs()[1..]);
        if (request is null && AppInstance.GetCurrent().GetActivatedEventArgs().Kind == ExtendedActivationKind.StartupTask)
        {
            try
            {
                await new StartupRestoreMonitor().RunAsync();
            }
            catch (Exception ex) { RecordFailure(ex); }
            finally { Exit(); }
            return;
        }
        try
        {
            TraceWizardStart(request is null ? "ordinary-launch" : "explicit-wizard");
            var window = new MainWindow();
            _window = window;
            TraceWizardStart("window-created");
            var outcome = request is null ? WizardLaunchOutcome.Opened : window.PrepareWizardLaunch(request);
            TraceWizardStart($"launch-outcome-{outcome}");
            window.Activate();
            TraceWizardStart("window-activated");
            if (request is not null) await WizardLaunch.RespondAsync(request, outcome);
            TraceWizardStart("reply-finished");
        }
        catch (Exception ex) when (request is not null)
        {
            RecordFailure(ex);
            await WizardLaunch.RespondAsync(request, WizardLaunchOutcome.Failed);
            Exit();
        }
    }

    private static void TraceWizardStart(string stage)
    {
        string? trace = Environment.GetEnvironmentVariable("DCCWPP_WIZARD_TRACE_PATH");
        if (trace is null) return;
        try { File.AppendAllText(trace, $"{DateTimeOffset.UtcNow:O} {stage}{Environment.NewLine}"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { System.Diagnostics.Debug.WriteLine(ex); }
    }
}
