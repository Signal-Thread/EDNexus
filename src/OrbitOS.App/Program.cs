using System.Diagnostics;
using Avalonia;
using Nexus.UI.Services;
using OrbitOS.App.Settings;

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
        StartFileLog();

        // Before loading (and so before the EDNexus importer): a VerseNexus pre-release player keeps their data.
        VerseNexusDataMigration.Run();

        var store = new OrbitOSSettingsStore();
        var settings = store.LoadOrImport(FirstRunImporters);

        Services = new Bootstrap(store, settings, sampleData: args.Contains("--sample", StringComparer.OrdinalIgnoreCase));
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

    /// <summary>One log file per launch in the per-user logs folder, the newest few kept. Best-effort.</summary>
    private static void StartFileLog()
    {
        try
        {
            var identity = OrbitOSApp.Identity;
            var logDir = identity.LocalDataPath("logs");
            Directory.CreateDirectory(logDir);
            var file = Path.Combine(logDir, LogRetention.LogFileName(identity, DateTime.UtcNow));
            var writer = new StreamWriter(File.Open(file, FileMode.Create, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
            Trace.Listeners.Add(new TextWriterTraceListener(writer));
            Trace.AutoFlush = true;
            Trace.TraceInformation($"{identity.Name} starting, log file: {file}");
            LogRetention.Prune(logDir, LogRetention.LogFilePattern(identity));
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to initialise file logging: {ex}");
        }
    }

    private static void CheckForUpdatesInBackground() => Task.Run(async () =>
    {
        try
        {
            var result = await AutoUpdateService.CheckForUpdatesAsync().ConfigureAwait(false);
            Trace.TraceInformation($"Update check finished: Found={result.Found}, Message={result.Message}, Verified={result.Verified}");
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Update check failed: {ex.Message}");
        }
    });
}
