using System.Text;
using Nexus.Core.Telemetry;
using SignalThread.Elite.Journal;

namespace EDNexus.Core.Journal;

/// <summary>
/// Reads the journal files already on disk, for the services that rebuild their state from more than the
/// newest one. Never throws for a file or folder that cannot be read: it is reported and skipped.
/// </summary>
internal static class JournalHistory
{
    private const string Area = "Journal history: read";

    /// <summary>
    /// The journal files in <paramref name="journalDir"/>, oldest first. With <paramref name="from"/>, only the
    /// session it falls in and the ones after it.
    /// </summary>
    public static IReadOnlyList<string> Files(string journalDir, DateTimeOffset? from = null)
    {
        FileInfo[] files;
        try { files = new DirectoryInfo(journalDir).GetFiles("Journal.*.log"); }
        catch (Exception ex)
        {
            Failures.Report(Area, ex);
            return [];
        }

        var ordered = files
            .Select(f => (File: f, Key: JournalWatcher.SortKey(f)))
            .OrderBy(x => x.Key.WhenUtc)
            .ThenBy(x => x.Key.Part)
            .ThenBy(x => x.File.Name, StringComparer.Ordinal)
            .ToList();
        var first = from is { } start ? ordered.FindLastIndex(x => x.Key.WhenUtc <= start.UtcDateTime) : 0;
        return ordered.Skip(Math.Max(0, first)).Select(x => x.File.FullName).ToList();
    }

    /// <summary>The lines of one file, read lazily and without locking the game out of it.</summary>
    public static IEnumerable<string> Lines(string path)
    {
        StreamReader reader;
        try
        {
            reader = new StreamReader(
                new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), Encoding.UTF8);
        }
        catch (Exception ex)
        {
            Failures.Report(Area, ex);
            yield break;
        }

        using (reader)
        {
            while (true)
            {
                string? line;
                try { line = reader.ReadLine(); }
                catch (Exception ex)
                {
                    Failures.Report(Area, ex);
                    yield break;
                }
                if (line is null) yield break;
                yield return line;
            }
        }
    }
}
