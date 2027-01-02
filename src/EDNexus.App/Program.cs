using System;
using System.Diagnostics;
using System.IO;
using Avalonia;
using EDNexus.App.Telemetry;
using EDNexus.Core;
using EDNexus.Core.Journal;
using EDNexus.Core.Settings;
using Nexus.Core.Telemetry;

namespace EDNexus.App;

internal static class Program
{
    /// <summary>Process-wide services, created before the UI so startup crashes can be reported.</summary>
    public static Bootstrap Services { get; private set; } = null!;

    [STAThread]
    public static void Main(string[] args)
    {
        LegacyJournalFolder.Apply(); // before CrashReporting, which looks for the journal folder
        AppLog.Start(EDNexusApp.Identity);

        var store = new SettingsStore();
        var settings = store.Load();

        // Dispose flushes any pending Sentry events on exit. TryStart is a no-op unless the user
        // has previously opted in AND a DSN is present in this build.
        using var crash = new CrashReporting();
        // Whether or not the user has opted in: a crash always belongs in the local log.
        using var unhandled = new UnhandledExceptions(crash.CaptureCrash);
        crash.TryStart(settings);

        Services = new Bootstrap(store, settings, crash);
        Nexus.UI.Services.AutoUpdateService.Initialize(EDNexusApp.Identity, typeof(Program).Assembly);

        // Start a non-blocking background auto-update check only if the user opted in.
        if (settings.AutoDownloadUpdates)
        {
            System.Diagnostics.Trace.TraceInformation("Program: starting background auto-update check");
            _ = System.Threading.Tasks.Task.Run(async () =>
            {
                try
                {
                    var res = await Nexus.UI.Services.AutoUpdateService.CheckForUpdatesAsync().ConfigureAwait(false);
                    System.Diagnostics.Trace.TraceInformation($"Program: background auto-update finished Found={res.Found}, Message={res.Message}, Verified={res.Verified}");
                }
                catch (Exception ex)
                {
                    // Fire-and-forget: observe the failure here rather than leave it unobserved.
                    Failures.Report("Update: check", ex);
                }
            });
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
