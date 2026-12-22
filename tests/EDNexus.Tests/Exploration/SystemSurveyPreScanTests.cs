using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EDNexus.Core.Exploration;
using SignalThread.Elite.Journal;
using Xunit;

namespace EDNexus.Tests.Exploration;

/// <summary>The survey's picture before any scan: undiscovered badge, unreported bodies, footfall unknown.</summary>
public class SystemSurveyPreScanTests
{
    private const long Nervi = 2871051298217;

    private sealed class Source(Func<long, RemoteSystem?> answer) : ISystemBodySource
    {
        public string SourceName => "Spansh";
        public Task<RemoteSystem?> GetAsync(long systemAddress, CancellationToken ct) => Task.FromResult(answer(systemAddress));
    }

    private static void Publish(JournalEventBus bus, string json)
    {
        Assert.True(JournalEntry.TryParse(json, false, out var entry), "sample JSON failed to parse");
        bus.Publish(entry);
    }

    private const string Jump = """{ "timestamp":"2026-12-01T10:00:00Z", "event":"FSDJump", "StarSystem":"Nervi", "SystemAddress":2871051298217 }""";

    private static string Honk(int count) => $$"""
    { "timestamp":"2026-12-01T10:00:05Z", "event":"FSSDiscoveryScan", "Progress":0.4, "BodyCount":{{count}},
      "NonBodyCount":3, "SystemName":"Nervi", "SystemAddress":2871051298217 }
    """;

    private const string LandableScan = """
    { "timestamp":"2026-12-01T10:01:00Z", "event":"Scan", "ScanType":"Detailed", "BodyName":"Nervi 2 a", "BodyID":12,
      "StarSystem":"Nervi", "SystemAddress":2871051298217, "PlanetClass":"High metal content body",
      "Atmosphere":"", "MassEM":1.0, "SurfaceGravity":2.94, "SurfaceTemperature":220.0, "Landable":true,
      "WasDiscovered":true, "WasMapped":false, "WasFootfalled":false }
    """;

    private static RemoteBody Star() => new(0, "Nervi", true, "G", null, 0, null, 1.0, null, false, null, null, null, null, 0, Array.Empty<string>());

    private static RemoteBody Landable() => new(12, "Nervi 2 a", false, null, "High metal content world", 400, 1.0, null, null,
        true, 0.3, 220, null, null, 0, Array.Empty<string>());

    private static async Task<SystemSurveyTracker> Arrive(Func<long, RemoteSystem?> answer, params string[] events)
    {
        var bus = new JournalEventBus();
        var tracker = new SystemSurveyTracker(bus, new Source(answer));
        Publish(bus, Jump);
        await tracker.WhenLookupSettledAsync();
        foreach (var e in events) Publish(bus, e);
        return tracker;
    }

    [Fact]
    public async Task A_system_the_source_does_not_know_is_undiscovered_on_arrival()
    {
        var tracker = await Arrive(_ => null);
        Assert.Equal(SystemDiscovery.Undiscovered, tracker.Current!.Discovery);
        Assert.Null(tracker.Current.UnreportedBodies);   // no honk yet
    }

    [Fact]
    public async Task After_the_honk_every_body_of_an_unknown_system_is_unreported()
    {
        var tracker = await Arrive(_ => null, Honk(9));
        Assert.Equal(9, tracker.Current!.UnreportedBodies);
    }

    [Fact]
    public async Task A_partly_known_system_counts_the_bodies_nobody_reported()
    {
        var tracker = await Arrive(_ => new RemoteSystem(null, new[] { Star(), Landable() }), Honk(14));

        Assert.Equal(SystemDiscovery.PartlyKnown, tracker.Current!.Discovery);
        Assert.Equal(12, tracker.Current.UnreportedBodies);
    }

    [Fact]
    public async Task A_fully_reported_system_is_known_with_nothing_unreported()
    {
        var tracker = await Arrive(_ => new RemoteSystem(2, new[] { Star(), Landable() }), Honk(2));

        Assert.Equal(SystemDiscovery.Known, tracker.Current!.Discovery);
        Assert.Equal(0, tracker.Current.UnreportedBodies);
    }

    [Fact]
    public async Task A_source_that_is_down_leaves_the_system_not_checked()
    {
        var bus = new JournalEventBus();
        var tracker = new SystemSurveyTracker(bus, new Source(_ => throw new InvalidOperationException("down")));
        Publish(bus, Jump);
        await tracker.WhenLookupSettledAsync();
        Publish(bus, Honk(5));

        Assert.Equal(SystemDiscovery.NotChecked, tracker.Current!.Discovery);
        Assert.Null(tracker.Current.UnreportedBodies);
    }

    [Fact]
    public async Task Unscanned_landables_from_the_source_say_footfall_unknown_until_a_scan_settles_it()
    {
        var tracker = await Arrive(_ => new RemoteSystem(2, new[] { Star(), Landable() }));
        var body = tracker.Current!.Bodies.Single(b => b.Name == "Nervi 2 a");
        Assert.True(body.FootfallUnknown);
        Assert.False(body.FirstFootfall);   // never a guess
        Assert.False(tracker.Current.Bodies.Single(b => b.IsStar).FootfallUnknown);

        // The commander's own scan wins: WasFootfalled false makes it a first-footfall candidate.
        var bus = new JournalEventBus();
        var scanned = new SystemSurveyTracker(bus, new Source(_ => new RemoteSystem(2, new[] { Star(), Landable() })));
        Publish(bus, Jump);
        await scanned.WhenLookupSettledAsync();
        Publish(bus, LandableScan);
        var after = scanned.Current!.Bodies.Single(b => b.Name == "Nervi 2 a");
        Assert.False(after.FootfallUnknown);
        Assert.True(after.FirstFootfall);
    }
}
