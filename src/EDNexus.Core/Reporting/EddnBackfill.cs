using System.Text;
using System.Text.Json;
using SignalThread.Elite.Journal;
using SignalThread.Elite.Eddn;

namespace EDNexus.Core.Reporting;

/// <summary>
/// Reads the journal files the game wrote while EDNexus was closed and turns the events after a mark into
/// EDDN messages, in journal order. It keeps its own <see cref="EddnState"/>, warmed from the start of the
/// session the mark falls in, so augmentation (system, coordinates, game version) is what it was at the
/// time and never borrowed from today's location.
/// </summary>
/// <remarks>
/// Events that only carry their data in a sidecar file (Market, Outfitting, Shipyard, NavRoute,
/// FCMaterials) are skipped: the sidecar now holds whatever the game wrote last, not what it held then.
/// Runs of <c>FSSSignalDiscovered</c> are coalesced, as live.
/// </remarks>
internal static class EddnBackfill
{
    private static readonly HashSet<string> SidecarEvents = new(StringComparer.Ordinal)
    {
        "Market", "Outfitting", "Shipyard", "NavRoute", "FCMaterials",
    };

    /// <summary>One message to send, and the journal time of the last event it carries.</summary>
    public readonly record struct Item(EddnMessage Message, DateTimeOffset Timestamp);

    /// <summary>
    /// The messages for events with <paramref name="after"/> &lt; timestamp ≤ <paramref name="upTo"/>, oldest
    /// first. Lazy: files are read as the sequence is enumerated.
    /// </summary>
    public static IEnumerable<Item> Read(string journalDir, DateTimeOffset after, DateTimeOffset upTo,
        EddnJournalTransformer transformer, CancellationToken ct = default)
    {
        var state = new EddnState();
        var signals = new List<JsonElement>();
        var signalsAt = default(DateTimeOffset);

        var done = false;
        foreach (var path in FilesFrom(journalDir, after))
        {
            if (done) break;
            foreach (var line in Lines(path))
            {
                ct.ThrowIfCancellationRequested();
                if (!JournalEntry.TryParse(line, historical: true, out var e)) continue;
                if (e.Timestamp > upTo) { done = true; break; }   // live from here on

                state.Observe(e.Raw);
                var isSignal = e.Event == "FSSSignalDiscovered";

                // Any other event ends a run of signals (after Observe, as live: a jump written after the
                // signals supplies their location).
                if (!isSignal && signals.Count > 0)
                {
                    if (transformer.TransformFssSignals(signals.ToArray(), state) is { } run)
                        yield return new Item(run, signalsAt);
                    signals.Clear();
                }

                if (e.Timestamp <= after || SidecarEvents.Contains(e.Event)) continue;

                if (isSignal)
                {
                    signals.Add(e.Raw);
                    signalsAt = e.Timestamp;
                    continue;
                }

                if (transformer.Transform(e.Raw, state) is { } message)
                    yield return new Item(message, e.Timestamp);
            }
        }

        if (signals.Count > 0 && transformer.TransformFssSignals(signals.ToArray(), state) is { } last)
            yield return new Item(last, signalsAt);
    }

    /// <summary>
    /// The journal files to read, oldest first: the session the mark falls in (for context) and every one
    /// after it. Files that ended before the mark are skipped, however many there are.
    /// </summary>
    internal static IReadOnlyList<string> FilesFrom(string journalDir, DateTimeOffset after)
    {
        FileInfo[] files;
        try { files = new DirectoryInfo(journalDir).GetFiles("Journal.*.log"); }
        catch { return Array.Empty<string>(); }

        var ordered = files
            .Select(f => (File: f, Key: JournalWatcher.SortKey(f)))
            .OrderBy(x => x.Key.WhenUtc)
            .ThenBy(x => x.Key.Part)
            .ThenBy(x => x.File.Name, StringComparer.Ordinal)
            .ToList();

        var first = ordered.FindLastIndex(x => x.Key.WhenUtc <= after.UtcDateTime);
        return ordered.Skip(Math.Max(0, first)).Select(x => x.File.FullName).ToList();
    }

    private static IEnumerable<string> Lines(string path)
    {
        StreamReader reader;
        try
        {
            reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete),
                Encoding.UTF8);
        }
        catch
        {
            yield break;   // gone or locked: skip it
        }

        using (reader)
        {
            while (true)
            {
                string? line;
                try { line = reader.ReadLine(); }
                catch { yield break; }
                if (line is null) yield break;
                yield return line;
            }
        }
    }
}
