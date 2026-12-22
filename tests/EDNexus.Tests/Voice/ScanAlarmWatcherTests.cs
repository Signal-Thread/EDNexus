using System.Collections.Generic;
using System.IO;
using EDNexus.Core.Colonisation;
using EDNexus.Core.Exobio;
using SignalThread.Elite.Journal;
using EDNexus.Core.State;
using EDNexus.Core.Voice;
using Xunit;

namespace EDNexus.Tests.Voice;

/// <summary>
/// The stolen-cargo scan alarm through the real watcher: within one poll the journal's <c>Scanned</c>
/// line is published before the <c>Cargo.json</c> rewrite, and the scan must be judged against the new hold.
/// </summary>
public class ScanAlarmWatcherTests : IDisposable
{
    private const string JournalName = "Journal.2026-12-10T020000.01.log";

    private readonly string _dir = Directory.CreateTempSubdirectory("ednexus-scan-").FullName;
    private readonly JournalEventBus _bus = new();
    private readonly List<VoiceCallout> _raised = new();
    private readonly JournalWatcher _watcher;

    public ScanAlarmWatcherTests()
    {
        var state = new CommanderState();
        _ = new StateTracker(_bus, state);
        var voice = new VoiceCalloutTracker(_bus, state, new ExobiologyTracker(_bus, state), new ColonisationTracker(_bus, state));
        voice.CalloutRaised += _raised.Add;
        _watcher = new JournalWatcher(_dir, _bus);
        voice.AttachWatcher(_watcher);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    // The watcher spots a rewrite by write time and length. Stolen 5 and 0 have the same length and two
    // quick writes can share a timestamp, so each write gets its own time, as the game's rewrites do.
    private DateTime _cargoWrittenAt = new(2026, 12, 10, 2, 0, 0, DateTimeKind.Utc);

    private void WriteCargo(int stolen, string at)
    {
        var path = Path.Combine(_dir, "Cargo.json");
        File.WriteAllText(path, $$"""
            { "timestamp":"{{at}}", "event":"Cargo", "Vessel":"Ship", "Count":5,
              "Inventory":[ { "Name":"gold", "Name_Localised":"Gold", "Count":5, "Stolen":{{stolen}} } ] }
            """);
        _cargoWrittenAt = _cargoWrittenAt.AddSeconds(1);
        File.SetLastWriteTimeUtc(path, _cargoWrittenAt);
    }

    private void AppendJournal(string line) => File.AppendAllText(Path.Combine(_dir, JournalName), line + "\n");

    [Fact]
    public void Stolen_cargo_arriving_in_the_same_poll_as_the_scan_raises_the_alarm()
    {
        AppendJournal("""{ "timestamp":"2026-12-10T02:00:00Z", "event":"Fileheader", "part":1 }""");
        WriteCargo(stolen: 0, "2026-12-10T02:00:00Z");
        _watcher.Replay();

        WriteCargo(stolen: 5, "2026-12-10T02:01:00Z");
        AppendJournal("""{ "timestamp":"2026-12-10T02:01:00Z", "event":"Scanned", "ScanType":"Cargo" }""");
        _watcher.PollOnce();

        var callout = Assert.Single(_raised);
        Assert.Equal(VoiceCalloutKind.ScannedWithStolenCargo, callout.Kind);
    }

    [Fact]
    public void Stolen_cargo_gone_in_the_same_poll_as_the_scan_stays_quiet()
    {
        AppendJournal("""{ "timestamp":"2026-12-10T02:00:00Z", "event":"Fileheader", "part":1 }""");
        WriteCargo(stolen: 5, "2026-12-10T02:00:00Z");
        _watcher.Replay();

        WriteCargo(stolen: 0, "2026-12-10T02:01:00Z");
        AppendJournal("""{ "timestamp":"2026-12-10T02:01:00Z", "event":"Scanned", "ScanType":"Cargo" }""");
        _watcher.PollOnce();

        Assert.Empty(_raised);
    }

    [Fact]
    public void A_scan_in_a_later_poll_uses_the_hold_already_known()
    {
        AppendJournal("""{ "timestamp":"2026-12-10T02:00:00Z", "event":"Fileheader", "part":1 }""");
        WriteCargo(stolen: 2, "2026-12-10T02:00:00Z");
        _watcher.Replay();

        AppendJournal("""{ "timestamp":"2026-12-10T02:01:00Z", "event":"Scanned", "ScanType":"Crime" }""");
        _watcher.PollOnce();

        Assert.Single(_raised);
    }
}
