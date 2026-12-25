using System.Diagnostics;
using Nexus.Core;
using Nexus.Core.Telemetry;

namespace Nexus.UI.Shell;

/// <summary>The app's log: one file per launch in the per-user logs folder, the newest few kept.</summary>
public static class AppLog
{
    /// <summary>The folder <paramref name="identity"/>'s logs are in.</summary>
    public static string Folder(AppIdentity identity) => identity.LocalDataPath("logs");

    /// <summary>
    /// Starts logging to a file, and listening for the failures the SignalThread libraries recover from. Call it
    /// first thing in <c>Main</c>. Never throws: an app that cannot write a log still starts.
    /// </summary>
    public static void Start(AppIdentity identity)
    {
        try
        {
            var folder = Folder(identity);
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, LogRetention.LogFileName(identity, DateTime.UtcNow));
            var writer = new StreamWriter(File.Open(file, FileMode.Create, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
            Trace.Listeners.Add(new TextWriterTraceListener(writer));
            Trace.AutoFlush = true;
            Trace.TraceInformation($"{identity.Name} starting, log file: {file}");
            LogRetention.Prune(folder, LogRetention.LogFilePattern(identity));
        }
        catch (Exception ex)
        {
            // There is no log to write this to.
            Console.WriteLine($"Failed to initialise file logging: {ex}");
        }

        LibraryFaultListener.Start();
    }

    /// <summary>Shows <paramref name="identity"/>'s logs in the file manager.</summary>
    public static void OpenFolder(AppIdentity identity)
    {
        try { Directory.CreateDirectory(Folder(identity)); }
        catch (Exception ex) { Failures.Report("Log files: create folder", ex); }
        SystemShell.Open(Folder(identity), "the logs folder");
    }
}
