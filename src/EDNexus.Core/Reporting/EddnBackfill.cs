using System.Text.Json;
using EDNexus.Core.Journal;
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
        foreach (var path in JournalHistory.Files(journalDir, after))
        {
            if (done) break;
            foreach (var line in JournalHistory.Lines(path))
            {
                ct.ThrowIfCancellationRequested();
                if (!JournalEntry.TryParse(line, historical: true, out var e)) continue;
                if (e.Timestamp > upTo) { done = true; break; }   // live from here on

                // Any other event ends a run of signals, as live: before Observe for a login, which may be
                // another commander's; else after it, since a jump written after the signals supplies
                // their location.
                var isSignal = e.Event == "FSSSignalDiscovered";
                var isLogin = EddnState.IsLogin(e.Event);
                if (!isLogin) state.Observe(e.Raw);
                if (!isSignal && signals.Count > 0)
                {
                    if (transformer.TransformFssSignals(signals.ToArray(), state) is { } run)
                        yield return new Item(run, signalsAt);
                    signals.Clear();
                }
                if (isLogin) state.Observe(e.Raw);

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

}
