using System;
using System.Collections.Generic;
using System.Linq;
using EDNexus.Core.Dev;
using EDNexus.Core.Exploration;
using SignalThread.Elite.Journal;
using EDNexus.Core.Session;
using Xunit;

namespace EDNexus.Tests.Exploration;

public class ExplorationTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 20, 0, 0, TimeSpan.Zero);
    private const long Addr = 42;

    private sealed class Rig
    {
        public readonly JournalEventBus Bus = new();
        public readonly PlaySession Session;
        public readonly ExplorationTracker Tracker;

        public Rig()
        {
            Session = new PlaySession(Bus);
            Tracker = new ExplorationTracker(Bus, Session);
        }

        public ExplorationSnapshot Snap => Tracker.Snapshot;

        public void Publish(string json, bool historical = false)
        {
            Assert.True(JournalEntry.TryParse(json, historical, out var entry), "sample JSON failed to parse: " + json);
            Bus.Publish(entry);
        }

        public void PublishAll(IEnumerable<string> lines, bool historical = false)
        {
            foreach (var line in lines) Publish(line, historical);
        }
    }

    private static string At(double minutes) => T0.AddMinutes(minutes).ToString("yyyy-MM-ddTHH:mm:ssZ");

    private static string LoadGame(double m, string fid = "F1") =>
        $$"""{ "timestamp":"{{At(m)}}", "event":"LoadGame", "FID":"{{fid}}", "Commander":"Test" }""";

    private static string Shutdown(double m) => $$"""{ "timestamp":"{{At(m)}}", "event":"Shutdown" }""";

    private static string Jump(double m, long address, double? dist, string name = "Sys") => $$"""
        { "timestamp":"{{At(m)}}", "event":"FSDJump", "StarSystem":"{{name}} {{address}}", "SystemAddress":{{address}}
          {{(dist is double d ? $", \"JumpDist\":{d.ToString(System.Globalization.CultureInfo.InvariantCulture)}" : "")}} }
        """;

    private static string Planet(double m, int id, string cls = "High metal content body", double mass = 1.0,
        bool discovered = true, bool mapped = true, string terraform = "", string scanType = "Detailed", long address = Addr) => $$"""
        { "timestamp":"{{At(m)}}", "event":"Scan", "ScanType":"{{scanType}}", "BodyName":"Nervi {{id}}", "BodyID":{{id}},
          "StarSystem":"Nervi", "SystemAddress":{{address}}, "DistanceFromArrivalLS":512.5, "TerraformState":"{{terraform}}",
          "PlanetClass":"{{cls}}", "Atmosphere":"thin sulphur dioxide atmosphere", "AtmosphereType":"SulphurDioxide",
          "Volcanism":"minor silicate vapour geysers volcanism", "MassEM":{{mass.ToString(System.Globalization.CultureInfo.InvariantCulture)}},
          "Radius":2500000.0, "SurfaceGravity":4.903325, "SurfaceTemperature":182.4, "SurfacePressure":2026.5,
          "Landable":true, "WasDiscovered":{{B(discovered)}}, "WasMapped":{{B(mapped)}}, "WasFootfalled":false }
        """;

    private static string Star(double m, int id, string type = "G", double mass = 1.0, bool discovered = true, long address = Addr) => $$"""
        { "timestamp":"{{At(m)}}", "event":"Scan", "ScanType":"AutoScan", "BodyName":"Nervi", "BodyID":{{id}},
          "StarSystem":"Nervi", "SystemAddress":{{address}}, "DistanceFromArrivalLS":0.0, "StarType":"{{type}}", "Subclass":4,
          "StellarMass":{{mass.ToString(System.Globalization.CultureInfo.InvariantCulture)}}, "Radius":700000000.0,
          "SurfaceTemperature":5600.0, "Luminosity":"Va", "WasDiscovered":{{B(discovered)}}, "WasMapped":false }
        """;

    private static string Map(double m, int id, int probes = 4, int target = 6, long address = Addr) => $$"""
        { "timestamp":"{{At(m)}}", "event":"SAAScanComplete", "BodyName":"Nervi {{id}}", "SystemAddress":{{address}}, "BodyID":{{id}},
          "ProbesUsed":{{probes}}, "EfficiencyTarget":{{target}} }
        """;

    private static string B(bool b) => b ? "true" : "false";

    // --- Values. ---

    [Fact]
    public void Scans_add_their_estimated_value_once_per_body()
    {
        var rig = new Rig();
        rig.Publish(LoadGame(0));
        rig.Publish(Star(1, 0, "K", 0.8, discovered: false));
        rig.Publish(Planet(2, 3, "Water world", 0.5, terraform: "Terraformable"));
        rig.Publish(Planet(3, 3, "Water world", 0.5, terraform: "Terraformable"));   // FSS after an auto-scan: no second count
        rig.Publish(Planet(4, 4, "Icy body", 0.02));

        var c = rig.Snap.Session;
        Assert.Equal(3, c.BodiesScanned);
        Assert.Equal(1, c.FirstDiscoveries);
        Assert.Equal(
            CartographyValue.Star("K", 0.8, true)
            + CartographyValue.PlanetScan("Water world", true, 0.5, false)
            + CartographyValue.PlanetScan("Icy body", false, 0.02, false),
            c.ScanValue);
        Assert.Equal(0, c.MappingValue);
        Assert.Equal(c.ScanValue, rig.Snap.System!.Cartography.ScanValue);
    }

    [Fact]
    public void Mapping_adds_what_the_map_pays_over_the_scan_with_the_efficiency_and_first_mapped_bonuses()
    {
        var rig = new Rig();
        rig.Publish(LoadGame(0));
        rig.Publish(Planet(1, 5, "Earthlike body", 1.0, discovered: false, mapped: false));
        rig.Publish(Planet(2, 6, "High metal content body", 0.4, discovered: true, mapped: true));
        rig.Publish(Map(3, 5, probes: 5, target: 6));    // efficient
        rig.Publish(Map(4, 6, probes: 9, target: 6));    // not efficient
        rig.Publish(Map(5, 6, probes: 3, target: 6));    // a second map of the same body adds nothing

        var c = rig.Snap.Session;
        Assert.Equal(2, c.BodiesMapped);
        Assert.Equal(1, c.EfficientMaps);
        Assert.Equal(1, c.FirstMapped);
        var expected =
            CartographyValue.PlanetMapped("Earthlike body", false, 1.0, true, true, true) - CartographyValue.PlanetScan("Earthlike body", false, 1.0, true)
            + CartographyValue.PlanetMapped("High metal content body", false, 0.4, false, false, false) - CartographyValue.PlanetScan("High metal content body", false, 0.4, false);
        Assert.Equal(expected, c.MappingValue);
        Assert.Equal(
            CartographyValue.PlanetMapped("Earthlike body", false, 1.0, true, true, true)
            + CartographyValue.PlanetMapped("High metal content body", false, 0.4, false, false, false),
            c.Total);
    }

    [Fact]
    public void A_map_logged_before_its_scan_is_valued_once_the_scan_arrives()
    {
        var rig = new Rig();
        rig.Publish(LoadGame(0));
        rig.Publish(Map(1, 7));
        Assert.Equal(0, rig.Snap.Session.BodiesMapped);   // nothing to value it from yet

        rig.Publish(Planet(2, 7, "Metal rich body", 0.3));
        var c = rig.Snap.Session;
        Assert.Equal(1, c.BodiesMapped);
        Assert.Equal(CartographyValue.PlanetMapped("Metal rich body", false, 0.3, false, false, true), c.Total);
    }

    [Fact]
    public void Nav_beacon_data_belts_and_rings_are_not_valued()
    {
        var rig = new Rig();
        rig.Publish(LoadGame(0));
        rig.Publish(Planet(1, 8, scanType: "NavBeaconDetail"));
        rig.Publish($$"""{ "timestamp":"{{At(2)}}", "event":"Scan", "ScanType":"Detailed", "BodyName":"Nervi A Belt Cluster 1", "BodyID":9, "StarSystem":"Nervi", "SystemAddress":42, "WasDiscovered":false }""");

        Assert.Equal(0, rig.Snap.Session.BodiesScanned);
        // The nav beacon still fills in the facts, but does not take the focus.
        Assert.Null(rig.Snap.FocusBody);
    }

    // --- Travel. ---

    [Fact]
    public void Jumps_add_distance_count_and_distinct_systems()
    {
        var rig = new Rig();
        rig.Publish(LoadGame(0));
        rig.Publish(Jump(1, 100, 12.5));
        rig.Publish(Jump(2, 200, 30.25));
        rig.Publish(Jump(3, 100, 30.25));   // back to a system already visited
        rig.Publish(Jump(4, 300, null));    // no JumpDist: a jump, but no distance
        rig.Publish($$"""{ "timestamp":"{{At(5)}}", "event":"CarrierJump", "StarSystem":"Carrier stop", "SystemAddress":400, "Docked":true }""");

        var t = rig.Snap.Travel;
        Assert.Equal(4, t.Jumps);
        Assert.Equal(73.0, t.DistanceLy, 6);
        Assert.Equal(30.25, t.LongestJumpLy, 6);
        Assert.Equal(4, t.SystemsVisited);   // 100, 200, 300 and the carrier's stop
        Assert.Equal(400, rig.Snap.System!.SystemAddress);
    }

    [Fact]
    public void Replaying_the_same_journal_twice_does_not_double_count()
    {
        var lines = new[]
        {
            LoadGame(0), Jump(1, 100, 10), Star(2, 0, address: 100), Planet(3, 1, address: 100), Map(4, 1, address: 100),
            Jump(5, 200, 20), Planet(6, 2, address: 200),
        };

        var once = new Rig();
        once.PublishAll(lines, historical: true);
        var twice = new Rig();
        twice.PublishAll(lines, historical: true);
        twice.PublishAll(lines, historical: true);   // e.g. a journal re-read from the start

        Assert.Equal(once.Snap.Session, twice.Snap.Session);
        Assert.Equal(once.Snap.Travel, twice.Snap.Travel);
        Assert.Equal(2, twice.Snap.Travel.Jumps);
        Assert.Equal(30, twice.Snap.Travel.DistanceLy, 6);
        Assert.Equal(3, twice.Snap.Session.BodiesScanned);
    }

    // --- Session boundaries. ---

    [Fact]
    public void A_relog_inside_the_gap_keeps_the_session_totals()
    {
        var rig = new Rig();
        rig.Publish(LoadGame(0));
        rig.Publish(Jump(1, 100, 10));
        rig.Publish(Planet(2, 1, address: 100));
        rig.Publish(LoadGame(10));    // mode switch: same session

        Assert.Equal(1, rig.Snap.Travel.Jumps);
        Assert.Equal(1, rig.Snap.Session.BodiesScanned);
        Assert.Equal(T0, rig.Snap.SessionStartedAt);
    }

    [Theory]
    [InlineData("gap")]
    [InlineData("shutdown")]
    public void A_new_session_clears_the_totals(string how)
    {
        var rig = new Rig();
        rig.Publish(LoadGame(0));
        rig.Publish(Jump(1, 100, 10));
        rig.Publish(Planet(2, 1, address: 100));
        rig.Publish(Map(3, 1, address: 100));

        switch (how)
        {
            case "gap": rig.Publish(LoadGame(120)); break;
            case "shutdown": rig.Publish(Shutdown(4)); rig.Publish(LoadGame(5)); break;
        }

        var snap = rig.Snap;
        Assert.True(snap.Session.IsEmpty);
        Assert.True(snap.Travel.IsEmpty);
        // The commander has not moved: the system and what was scanned in it are still known.
        Assert.Equal(100, snap.System!.SystemAddress);
        Assert.Equal(1, snap.System.Cartography.BodiesScanned);

        // A body already counted is not counted again just because a new session began.
        rig.Publish(Planet(130, 1, address: 100));
        Assert.Equal(0, rig.Snap.Session.BodiesScanned);
        rig.Publish(Jump(131, 200, 15));
        Assert.Equal(1, rig.Snap.Travel.Jumps);
    }

    [Fact]
    public void A_different_commander_starts_with_nothing_scanned_and_nowhere()
    {
        var rig = new Rig();
        rig.Publish(LoadGame(0));
        rig.Publish(Jump(1, 100, 10));
        rig.Publish(Planet(2, 1, address: 100));

        rig.Publish(LoadGame(5, fid: "F2"));

        Assert.True(rig.Snap.Session.IsEmpty);
        Assert.True(rig.Snap.Travel.IsEmpty);
        Assert.Null(rig.Snap.System);

        // The same body is new to them, whoever scanned it before.
        rig.Publish(Jump(6, 100, 10));
        rig.Publish(Planet(7, 1, address: 100));
        Assert.Equal(1, rig.Snap.Session.BodiesScanned);
    }

    // --- Current system and body details. ---

    [Fact]
    public void The_system_tally_follows_the_commander_and_counts_the_honk()
    {
        var rig = new Rig();
        rig.Publish(LoadGame(0));
        rig.Publish(Jump(1, 100, 10));
        rig.Publish($$"""{ "timestamp":"{{At(2)}}", "event":"FSSDiscoveryScan", "Progress":0.4, "BodyCount":7, "NonBodyCount":2, "SystemName":"Sys 100", "SystemAddress":100 }""");
        rig.Publish(Planet(3, 1, address: 100));
        Assert.Equal(7, rig.Snap.System!.BodyCount);
        Assert.False(rig.Snap.System.AllBodiesFound);

        rig.Publish($$"""{ "timestamp":"{{At(4)}}", "event":"FSSAllBodiesFound", "SystemName":"Sys 100", "SystemAddress":100, "Count":7 }""");
        Assert.True(rig.Snap.System!.AllBodiesFound);
        Assert.Equal(1, rig.Snap.SystemsFullyScanned);

        rig.Publish(Jump(5, 200, 10));
        var sys = rig.Snap.System!;
        Assert.Equal(200, sys.SystemAddress);
        Assert.Null(sys.BodyCount);
        Assert.True(sys.Cartography.IsEmpty);
        Assert.Null(rig.Snap.FocusBody);
        Assert.Equal(1, rig.Snap.Session.BodiesScanned);   // the session keeps it
    }

    [Fact]
    public void Body_details_come_from_the_scan_in_friendly_units_with_signals()
    {
        var rig = new Rig();
        rig.Publish(LoadGame(0));
        rig.Publish(Planet(1, 5, "High metal content body", 0.25, discovered: false, mapped: false, terraform: "Terraformable"));
        rig.Publish($$"""
            { "timestamp":"{{At(2)}}", "event":"FSSBodySignals", "BodyName":"Nervi 5", "BodyID":5, "SystemAddress":42,
              "Signals":[ { "Type":"$SAA_SignalType_Biological;", "Type_Localised":"Biological", "Count":3 },
                          { "Type":"$SAA_SignalType_Geological;", "Count":2 }, { "Count":9 }, "junk" ] }
            """);

        var b = rig.Snap.FocusBody!;
        Assert.Equal("Nervi 5", b.Name);
        Assert.False(b.IsStar);
        Assert.Equal("High metal content body", b.Class);
        Assert.True(b.Terraformable);
        Assert.Equal(0.5, b.GravityG!.Value, 4);          // 4.903325 m/s²
        Assert.Equal(0.02, b.PressureAtm!.Value, 4);       // 2026.5 Pa
        Assert.Equal(2500, b.RadiusKm!.Value, 4);
        Assert.Equal(182.4, b.TemperatureK!.Value, 4);
        Assert.Equal("thin sulphur dioxide atmosphere", b.Atmosphere);
        Assert.Equal("minor silicate vapour geysers volcanism", b.Volcanism);
        Assert.True(b.Landable);
        Assert.False(b.WasDiscovered);
        Assert.Equal(new[] { new BodySignal("Biological", 3), new BodySignal("$SAA_SignalType_Geological;", 2) }, b.Signals);
        Assert.Equal(CartographyValue.PlanetScan("High metal content body", true, 0.25, true), b.ScanValue);
        Assert.Equal(CartographyValue.PlanetMapped("High metal content body", true, 0.25, true, true, true), b.MappedValue);
    }

    [Fact]
    public void The_focus_moves_to_the_body_approached_and_stars_report_their_class()
    {
        var rig = new Rig();
        rig.Publish(LoadGame(0));
        rig.Publish(Planet(1, 5));
        rig.Publish(Star(2, 0, "K", 0.7));
        var star = rig.Snap.FocusBody!;
        Assert.True(star.IsStar);
        Assert.Equal("K", star.Class);
        Assert.Equal(4, star.StarSubclass);
        Assert.Equal("Va", star.Luminosity);
        Assert.Null(star.GravityG);
        Assert.Null(star.Atmosphere);
        Assert.Equal(star.ScanValue, star.MappedValue);

        rig.Publish($$"""{ "timestamp":"{{At(3)}}", "event":"ApproachBody", "StarSystem":"Nervi", "SystemAddress":42, "Body":"Nervi 5", "BodyID":5 }""");
        Assert.Equal(5, rig.Snap.FocusBody!.BodyId);

        rig.Publish(Map(4, 5));
        Assert.True(rig.Snap.FocusBody!.MappedByMe);
    }

    // --- Defensive parsing. ---

    [Fact]
    public void Missing_or_malformed_fields_never_throw_and_are_left_out()
    {
        var rig = new Rig();
        var lines = new[]
        {
            LoadGame(0),
            $$"""{ "timestamp":"{{At(1)}}", "event":"FSDJump" }""",
            $$"""{ "timestamp":"{{At(2)}}", "event":"FSDJump", "StarSystem":"X", "SystemAddress":"not a number", "JumpDist":"far" }""",
            $$"""{ "timestamp":"{{At(3)}}", "event":"FSDJump", "StarSystem":"Y", "SystemAddress":7, "JumpDist":-5 }""",
            $$"""{ "timestamp":"{{At(4)}}", "event":"Scan", "BodyName":"Y 1", "SystemAddress":7, "PlanetClass":"Icy body" }""",
            $$"""{ "timestamp":"{{At(5)}}", "event":"Scan", "BodyName":"Y 2", "BodyID":2, "SystemAddress":7, "PlanetClass":"Icy body" }""",
            $$"""{ "timestamp":"{{At(6)}}", "event":"Scan", "BodyName":"Y 3", "BodyID":-1, "SystemAddress":7, "StarType":"M" }""",
            $$"""{ "timestamp":"{{At(7)}}", "event":"SAAScanComplete", "BodyID":2, "SystemAddress":7 }""",
            $$"""{ "timestamp":"{{At(8)}}", "event":"SAASignalsFound", "BodyID":2, "SystemAddress":7, "Signals":"none" }""",
            $$"""{ "timestamp":"{{At(9)}}", "event":"FSSDiscoveryScan", "SystemAddress":7, "BodyCount":-3 }""",
            $$"""{ "timestamp":"{{At(10)}}", "event":"FSSAllBodiesFound" }""",
            $$"""{ "timestamp":"{{At(11)}}", "event":"Touchdown", "BodyID":2, "SystemAddress":7, "OnStation":true }""",
        };
        var ex = Record.Exception(() => rig.PublishAll(lines));
        Assert.Null(ex);

        var snap = rig.Snap;
        Assert.Equal(3, snap.Travel.Jumps);
        Assert.Equal(0, snap.Travel.DistanceLy);
        // The scan with no mass, flags or physics is valued conservatively (already discovered and mapped).
        Assert.Equal(1, snap.Session.BodiesScanned);
        Assert.Equal(0, snap.Session.FirstDiscoveries);
        Assert.Equal(CartographyValue.PlanetMapped("Icy body", false, 0, false, false, false), snap.Session.Total);
        var body = snap.FocusBody!;
        Assert.Null(body.Mass);
        Assert.Null(body.GravityG);
        Assert.Null(body.WasDiscovered);
        Assert.Null(body.Landable);
        Assert.Empty(body.Signals);
        Assert.Null(snap.System!.BodyCount);
    }

    // --- Developer mode. ---

    [Fact]
    public void The_developer_sample_fills_every_section_of_the_card()
    {
        for (var seed = 0; seed < 20; seed++)
        {
            var rig = new Rig();
            new DeveloperMode().Randomize(rig.Bus, new Random(seed), cardKey: "exploration-session");
            var snap = rig.Snap;

            Assert.InRange(snap.Travel.Jumps, 3, 8);
            Assert.True(snap.Travel.DistanceLy > 0);
            Assert.Equal(snap.Travel.Jumps, snap.Travel.SystemsVisited);
            Assert.True(snap.Session.BodiesScanned >= 4);
            Assert.True(snap.Session.BodiesMapped >= 1);
            Assert.True(snap.Session.MappingValue > 0);
            Assert.NotNull(snap.System!.BodyCount);
            var body = snap.FocusBody!;
            Assert.True(body.Landable);
            Assert.False(string.IsNullOrEmpty(body.Atmosphere));
            Assert.False(string.IsNullOrEmpty(body.Volcanism));
            Assert.Contains(body.Signals, s => s.Type == "Biological");
            Assert.True(body.MappedByMe);

            // A second batch is later than the first, so its jumps count too.
            var before = snap.Travel.Jumps;
            new DeveloperMode().Randomize(rig.Bus, new Random(seed + 100), cardKey: "exploration-session");
            Assert.True(rig.Snap.Travel.Jumps > before);
        }
    }

    [Fact]
    public void Exploration_sample_jumps_count_after_another_sample_stamped_a_jump_with_now()
    {
        // In a full reshuffle other samples stamp their FSDJump with the wall clock just before this one
        // runs. The exploration sample's jumps must still be later, or the replay guard drops them.
        for (var seed = 0; seed < 20; seed++)
        {
            var rig = new Rig();
            rig.Publish($$"""{"timestamp":"{{DateTimeOffset.UtcNow:o}}","event":"FSDJump","StarSystem":"Sol","JumpDist":5.0}""");
            new DeveloperMode().Randomize(rig.Bus, new Random(seed), cardKey: "exploration-session");
            Assert.True(rig.Snap.Travel.Jumps >= 4, $"seed {seed}: {rig.Snap.Travel.Jumps} jumps counted");
        }
    }

    [Fact]
    public void Randomize_all_leaves_exploration_figures_on_the_card()
    {
        var rig = new Rig();
        new DeveloperMode().Randomize(rig.Bus, new Random(7));
        var snap = rig.Snap;
        Assert.True(snap.Travel.Jumps >= 3);
        Assert.False(snap.Session.IsEmpty);
        Assert.NotNull(snap.FocusBody);
    }
}
