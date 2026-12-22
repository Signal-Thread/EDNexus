using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EDNexus.Core.Exobio;
using EDNexus.Core.Exploration;
using SignalThread.Elite.Journal;
using Xunit;

namespace EDNexus.Tests.Exploration;

public class ExplorationSessionTallyTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 20, 0, 0, TimeSpan.Zero);

    private static void Publish(JournalEventBus bus, string json)
    {
        Assert.True(JournalEntry.TryParse(json, false, out var entry), "sample JSON failed to parse");
        bus.Publish(entry);
    }

    private static string At(int minutes) => T0.AddMinutes(minutes).ToString("yyyy-MM-ddTHH:mm:ssZ");

    private static string LoadGame(int minutes) => $$"""{ "timestamp":"{{At(minutes)}}", "event":"LoadGame", "Commander":"Test" }""";
    private static string Shutdown(int minutes) => $$"""{ "timestamp":"{{At(minutes)}}", "event":"Shutdown" }""";
    private static string Music(int minutes) => $$"""{ "timestamp":"{{At(minutes)}}", "event":"Music", "MusicTrack":"Exploration" }""";

    private static string PlanetScan(int minutes, int id, bool discovered = false, bool mapped = false, bool? footfalled = false) => $$"""
    { "timestamp":"{{At(minutes)}}", "event":"Scan", "ScanType":"Detailed", "BodyName":"Nervi {{id}}", "BodyID":{{id}},
      "StarSystem":"Nervi", "SystemAddress":42, "PlanetClass":"High metal content body", "TerraformState":"",
      "MassEM":1.0, "Landable":true, "WasDiscovered":{{(discovered ? "true" : "false")}}, "WasMapped":{{(mapped ? "true" : "false")}}
      {{(footfalled is bool f ? $", \"WasFootfalled\":{(f ? "true" : "false")}" : "")}} }
    """;

    private static string StarScan(int minutes, bool discovered) => $$"""
    { "timestamp":"{{At(minutes)}}", "event":"Scan", "ScanType":"AutoScan", "BodyName":"Nervi", "BodyID":0,
      "StarSystem":"Nervi", "SystemAddress":42, "StarType":"G", "StellarMass":1.0,
      "WasDiscovered":{{(discovered ? "true" : "false")}}, "WasMapped":false }
    """;

    private static string Mapped(int minutes, int id) => $$"""
    { "timestamp":"{{At(minutes)}}", "event":"SAAScanComplete", "BodyName":"Nervi {{id}}", "SystemAddress":42, "BodyID":{{id}},
      "ProbesUsed":3, "EfficiencyTarget":5 }
    """;

    private static string Disembark(int minutes, int id, bool onPlanet = true) => $$"""
    { "timestamp":"{{At(minutes)}}", "event":"Disembark", "SRV":false, "StarSystem":"Nervi", "SystemAddress":42,
      "Body":"Nervi {{id}}", "BodyID":{{id}}, "OnStation":false, "OnPlanet":{{(onPlanet ? "true" : "false")}} }
    """;

    private static string Touchdown(int minutes, int id) => $$"""
    { "timestamp":"{{At(minutes)}}", "event":"Touchdown", "PlayerControlled":true, "StarSystem":"Nervi", "SystemAddress":42,
      "Body":"Nervi {{id}}", "BodyID":{{id}}, "OnStation":false, "OnPlanet":true }
    """;

    private static ExplorationSessionTally New(JournalEventBus bus, int nowMinutes = 10)
        => new(bus, now: () => T0.AddMinutes(nowMinutes));

    [Fact]
    public void Counts_first_discoveries_once_per_body_with_their_bonus()
    {
        var bus = new JournalEventBus();
        var tally = New(bus);

        Publish(bus, LoadGame(0));
        Publish(bus, StarScan(1, discovered: false));
        Publish(bus, PlanetScan(2, 5));
        Publish(bus, PlanetScan(3, 5));                    // a rescan does not count twice
        Publish(bus, PlanetScan(4, 6, discovered: true));  // already discovered

        var t = tally.Current;
        Assert.Equal(2, t.FirstDiscoveries);
        var expected =
            CartographyValue.Star("G", 1.0, true) - CartographyValue.Star("G", 1.0, false)
            + CartographyValue.PlanetScan("High metal content body", false, 1.0, true)
            - CartographyValue.PlanetScan("High metal content body", false, 1.0, false);
        Assert.Equal(expected, t.FirstDiscoveryBonus);
        Assert.True(t.FirstDiscoveryBonus > 0);
        Assert.False(t.Ended);
        Assert.Equal(T0, t.StartedAt);
    }

    [Fact]
    public void Counts_first_mapped_only_for_bodies_nobody_had_mapped()
    {
        var bus = new JournalEventBus();
        var tally = New(bus);

        Publish(bus, LoadGame(0));
        Publish(bus, PlanetScan(1, 5));
        Publish(bus, PlanetScan(1, 6, discovered: true, mapped: true));
        Publish(bus, Mapped(2, 5));
        Publish(bus, Mapped(3, 6));
        Publish(bus, Mapped(4, 7));   // never scanned: unknown, not counted

        var t = tally.Current;
        Assert.Equal(1, t.FirstMapped);
        Assert.Equal(
            CartographyValue.PlanetMapped("High metal content body", false, 1.0, true, true, true)
            - CartographyValue.PlanetMapped("High metal content body", false, 1.0, true, false, true),
            t.FirstMappedBonus);
    }

    [Fact]
    public void Counts_a_first_footfall_on_disembark_not_touchdown_and_never_on_an_unknown_footfall()
    {
        var bus = new JournalEventBus();
        var tally = New(bus);

        Publish(bus, LoadGame(0));
        Publish(bus, PlanetScan(1, 5, footfalled: false));
        Publish(bus, PlanetScan(1, 6, footfalled: true));
        Publish(bus, PlanetScan(1, 7, footfalled: null));   // older scan: footfall unknown
        Publish(bus, Touchdown(2, 5));
        Assert.Equal(0, tally.Current.FirstFootfalls);

        Publish(bus, Disembark(3, 5));
        Publish(bus, Disembark(4, 5));   // once per body
        Publish(bus, Disembark(5, 6));
        Publish(bus, Disembark(6, 7));
        Assert.Equal(1, tally.Current.FirstFootfalls);
    }

    [Fact]
    public void A_first_footfall_body_earns_the_first_logged_bonus_on_analysed_samples()
    {
        var bus = new JournalEventBus();
        var tally = New(bus);
        var species = ExobiologyCatalog.Default.Species.First();

        Publish(bus, LoadGame(0));
        Publish(bus, PlanetScan(1, 5));
        Publish(bus, Disembark(2, 5));
        var analyse = $$"""
        { "timestamp":"{{At(3)}}", "event":"ScanOrganic", "ScanType":"Analyse", "Genus":"{{species.GenusSymbol}}",
          "Species":"{{species.Symbol}}", "SystemAddress":42, "Body":5 }
        """;
        Publish(bus, analyse);
        Publish(bus, analyse);

        Assert.Equal(species.Value * 4, tally.Current.FirstFootfallBonus);
    }

    [Fact]
    public void A_relog_inside_the_gap_continues_the_session_and_a_shutdown_starts_a_new_one()
    {
        var bus = new JournalEventBus();
        var tally = New(bus, nowMinutes: 200);

        Publish(bus, LoadGame(0));
        Publish(bus, PlanetScan(1, 5));
        Publish(bus, LoadGame(10));   // mode switch / crash-and-relog, inside 30 minutes
        Assert.Equal(1, tally.Current.FirstDiscoveries);

        Publish(bus, Shutdown(20));
        Assert.True(tally.Current.Ended);
        Assert.Equal(1, tally.Current.FirstDiscoveries);   // the ended session still shows until the next one

        Publish(bus, LoadGame(25));
        Assert.Equal(0, tally.Current.FirstDiscoveries);
        Assert.Equal(T0.AddMinutes(25), tally.Current.StartedAt);
    }

    [Fact]
    public void A_long_gap_starts_a_new_session_at_the_next_load()
    {
        var bus = new JournalEventBus();
        var tally = New(bus, nowMinutes: 200);

        Publish(bus, LoadGame(0));
        Publish(bus, PlanetScan(1, 5));
        Publish(bus, Music(100));     // nothing written for 99 minutes: the old session is over
        Assert.Equal(1, tally.Current.FirstDiscoveries);
        Publish(bus, LoadGame(101));  // so this load starts a new one
        Assert.Equal(0, tally.Current.FirstDiscoveries);
        Assert.Equal(T0.AddMinutes(101), tally.Current.StartedAt);
    }

    [Fact]
    public void A_journal_that_went_quiet_reads_as_ended()
    {
        var bus = new JournalEventBus();
        var tally = New(bus, nowMinutes: 120);

        Publish(bus, LoadGame(0));
        Publish(bus, PlanetScan(1, 5));

        Assert.True(tally.Current.Ended);
    }
}
