using System.Diagnostics;
using Avalonia;
using Nexus.Core.Telemetry;
using Nexus.UI.Services;
using OrbitOS.App.Settings;
using OrbitOS.App.Telemetry;

namespace OrbitOS.App;

internal static class Program
{
    /// <summary>Process-wide services, created before the UI.</summary>
    public static Bootstrap Services { get; private set; } = null!;

    /// <summary>
    /// Settings importers run on the first launch: the Star Citizen setup from EDNexus's Star Citizen mode (#408).
    /// </summary>
    internal static IReadOnlyList<ISettingsImporter> FirstRunImporters { get; } = [new EdNexusSettingsImporter()];

    /// <summary>Starts OrbitOS. <c>--sample</c> starts in developer mode (random sample data instead of the game).</summary>
    [STAThread]
    public static void Main(string[] args)
    {
        AppLog.Start(OrbitOSApp.Identity);
        // Disposed last: it flushes anything not sent yet.
        using var crash = new CrashReporting();
        using var unhandled = new UnhandledExceptions(crash.CaptureCrash);

        // Before loading (and so before the EDNexus importer): a VerseNexus pre-release player keeps their data.
        VerseNexusDataMigration.Run();

        var store = new OrbitOSSettingsStore();
        var settings = store.LoadOrImport(FirstRunImporters);
        // Does nothing unless the player opted in and this build has a DSN.
        crash.TryStart(settings);

        Services = new Bootstrap(store, settings, crash, sampleData: args.Contains("--sample", StringComparer.OrdinalIgnoreCase));
        AutoUpdateService.Initialize(OrbitOSApp.Identity, typeof(Program).Assembly);
        if (settings.AutoDownloadUpdates) CheckForUpdatesInBackground();

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Avalonia's entry point (also used by the designer).</summary>
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static void CheckForUpdatesInBackground() => Task.Run(async () =>
    {
        try
        {
            var result = await AutoUpdateService.CheckForUpdatesAsync().ConfigureAwait(false);
            Trace.TraceInformation($"Update check finished: Found={result.Found}, Message={result.Message}, Verified={result.Verified}");
        }
        catch (Exception ex)
        {
            Failures.Report("Update: check", ex);
        }
    });
}
