using System.IO;
using Nexus.Core.Telemetry;
using Nexus.Core;

namespace Nexus.UI.Shell;

/// <summary>
/// Keeps the per-launch trace logs from piling up: an app starts a fresh
/// <c>&lt;name&gt;-&lt;timestamp&gt;.log</c> (<see cref="LogFileName"/>) every launch, so without pruning the folder grows forever.
/// </summary>
public static class LogRetention
{
    /// <summary>How many launch logs (the current one included) are kept.</summary>
    public const int DefaultKeep = 10;

    /// <summary>The app's launch log for <paramref name="utcNow"/>: <c>ednexus-20260114_120000.log</c> for EDNexus.</summary>
    public static string LogFileName(AppIdentity identity, DateTime utcNow)
        => $"{identity.Name.ToLowerInvariant()}-{utcNow:yyyyMMdd_HHmmss}.log";

    /// <summary>Matches the app's launch logs (<see cref="LogFileName"/>) and nothing else: <c>ednexus-*.log</c>.</summary>
    public static string LogFilePattern(AppIdentity identity) => $"{identity.Name.ToLowerInvariant()}-*.log";

    /// <summary>
    /// Delete all but the newest <paramref name="keep"/> files matching <paramref name="pattern"/> in
    /// <paramref name="directory"/>. Best-effort: a log another running instance still holds open, or
    /// one the user has made read-only, is simply left behind. Returns how many files were removed.
    /// </summary>
    public static int Prune(string directory, string pattern, int keep = DefaultKeep)
    {
        if (keep < 1) keep = 1;
        var removed = 0;
        try
        {
            // The timestamp in the name sorts chronologically, and unlike LastWriteTime it survives
            // being copied or restored from a backup.
            var stale = new DirectoryInfo(directory)
                .EnumerateFiles(pattern)
                .OrderByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .Skip(keep);

            foreach (var file in stale)
            {
                try
                {
                    file.Delete();
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // In use by another instance, or not ours to delete — leave it.
                    Failures.Report("Log files: prune", ex);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The folder vanished or is unreadable: logging is best-effort, so is its housekeeping.
            Failures.Report("Log files: prune", ex);
        }

        return removed;
    }
}
