using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EDNexus.Core.Exploration;
using SignalThread.Elite.Journal;
using Xunit;

namespace EDNexus.Tests.Exploration;

public class SystemSurveyTrackerTests
{
    private const long Nervi = 2871051298217;
    private const long Other = 999;

    private static void Publish(JournalEventBus bus, string json, bool historical = false)
    {
        Assert.True(JournalEntry.TryParse(json, historical, out var entry), "sample JSON failed to parse");
        bus.Publish(entry);
    }

    private static string Jump(long address = Nervi, string name = "Nervi", string evt = "FSDJump") => $$"""
    { "timestamp":"2026-12-01T10:00:00Z", "event":"{{evt}}", "StarSystem":"{{name}}", "SystemAddress":{{address}} }
    """;

    private const string Honk = """
    { "timestamp":"2026-12-01T10:00:05Z", "event":"FSSDiscoveryScan", "Progress":0.4, "BodyCount":14,
      "NonBodyCount":3, "SystemName":"Nervi", "SystemAddress":2871051298217 }
    """;

    private const string StarScan = """
    { "timestamp":"2026-12-01T10:00:06Z", "event":"Scan", "ScanType":"AutoScan", "BodyName":"Nervi", "BodyID":0,
      "StarSystem":"Nervi", "SystemAddress":2871051298217, "DistanceFromArrivalLS":0.0,
      "StarType":"G", "StellarMass":1.0, "WasDiscovered":true, "WasMapped":false }
    """;

    /// <summary>An undiscovered, terraformable, landable HMC with a thin CO2 atmosphere.</summary>
    private const string PlanetScan = """
    { "timestamp":"2026-12-01T10:01:00Z", "event":"Scan", "ScanType":"Detailed", "BodyName":"Nervi 2 a", "BodyID":12,
      "StarSystem":"Nervi", "SystemAddress":2871051298217, "DistanceFromArrivalLS":412.7,
      "TerraformState":"Terraformable", "PlanetClass":"High metal content body",
      "Atmosphere":"thin carbon dioxide atmosphere", "AtmosphereType":"CarbonDioxide", "Volcanism":"",
      "MassEM":1.0, "SurfaceGravity":2.94, "SurfaceTemperature":220.0, "Landable":true,
      "WasDiscovered":false, "WasMapped":false, "WasFootfalled":false }
    """;

    private const string BeltScan = """
    { "timestamp":"2026-12-01T10:01:30Z", "event":"Scan", "ScanType":"Detailed", "BodyName":"Nervi A Belt Cluster 1",
      "BodyID":5, "StarSystem":"Nervi", "SystemAddress":2871051298217, "DistanceFromArrivalLS":10.0,
      "WasDiscovered":true, "WasMapped":false }
    """;

    private const string FssSignals = """
    { "timestamp":"2026-12-01T10:00:59Z", "event":"FSSBodySignals", "BodyName":"Nervi 2 a",
      "SystemAddress":2871051298217, "BodyID":12,
      "Signals":[{"Type":"$SAA_SignalType_Biological;","Type_Localised":"Biological","Count":2}] }
    """;

    private const string Dss = """
    { "timestamp":"2026-12-01T10:05:00Z", "event":"SAASignalsFound", "BodyName":"Nervi 2 a",
      "SystemAddress":2871051298217, "BodyID":12,
      "Signals":[{"Type":"$SAA_SignalType_Biological;","Type_Localised":"Biological","Count":2}],
      "Genuses":[{"Genus":"$Codex_Ent_Stratum_Genus_Name;","Genus_Localised":"Stratum"},
                 {"Genus":"$Codex_Ent_Bacterial_Genus_Name;","Genus_Localised":"Bacterium"}] }
    """;

    private static string Mapped(int probes, int target) => $$"""
    { "timestamp":"2026-12-01T10:05:01Z", "event":"SAAScanComplete", "BodyName":"Nervi 2 a",
      "SystemAddress":2871051298217, "BodyID":12, "ProbesUsed":{{probes}}, "EfficiencyTarget":{{target}} }
    """;

    private static (JournalEventBus Bus, SystemSurveyTracker Tracker) New(ISystemBodySource? source = null, bool enabled = true)
    {
        var bus = new JournalEventBus();
        return (bus, new SystemSurveyTracker(bus, source, () => enabled));
    }

    private static SurveyBody Body(SystemSurveyTracker t, string name)
        => t.Current!.Bodies.Single(b => b.Name == name);

    // --- Journal. ---

    [Fact]
    public void Arriving_names_the_system_and_the_honk_gives_the_body_count()
    {
        var (bus, t) = New();
        Publish(bus, Jump());
        Publish(bus, Honk);

        Assert.Equal(Nervi, t.Current!.SystemAddress);
        Assert.Equal("Nervi", t.Current.SystemName);
        Assert.Equal(14, t.Current.BodyCount);
        Assert.Equal(0, t.Current.Found);
    }

    [Fact]
    public void A_honk_in_a_system_the_journal_never_named_starts_a_survey_of_it()
    {
        var (bus, t) = New();
        Publish(bus, Jump(Other, "Elsewhere"));
        Publish(bus, Honk);

        Assert.Equal(Nervi, t.Current!.SystemAddress);
        Assert.Equal("Nervi", t.Current.SystemName);
        Assert.Equal(14, t.Current.BodyCount);
    }

    [Fact]
    public void A_planet_scan_is_a_journal_body_valued_for_scan_and_map_with_its_terraform_bonus()
    {
        var (bus, t) = New();
        Publish(bus, Jump());
        Publish(bus, PlanetScan);

        var p = Body(t, "Nervi 2 a");
        Assert.Equal(BodySource.Journal, p.Source);
        Assert.False(p.IsStar);
        Assert.True(p.Terraformable);
        Assert.True(p.FirstDiscovery);
        Assert.Equal(412.7, p.DistanceLs);
        Assert.Equal(449_200, p.ScanValue);
        Assert.Equal(2_700_541, p.MapValue);   // first discovered + first mapped, efficiency assumed
        Assert.True(p.ScannedByMe);
        Assert.False(p.MappedByMe);
    }

    [Fact]
    public void A_star_is_priced_by_class_and_mass()
    {
        var (bus, t) = New();
        Publish(bus, Jump());
        Publish(bus, StarScan);

        var s = Body(t, "Nervi");
        Assert.True(s.IsStar);
        Assert.Equal(1_218, s.ScanValue);
        Assert.Equal(1_218, s.MapValue);   // stars aren't mapped; the card shows their scan value
    }

    [Fact]
    public void Belts_and_rings_are_not_listed_as_bodies()
    {
        var (bus, t) = New();
        Publish(bus, Jump());
        Publish(bus, BeltScan);

        Assert.Empty(t.Current!.Bodies);
    }

    [Fact]
    public void A_scan_from_another_system_is_ignored()
    {
        var (bus, t) = New();
        Publish(bus, Jump(Other, "Elsewhere"));
        Publish(bus, PlanetScan);

        Assert.Empty(t.Current!.Bodies);
    }

    [Fact]
    public void Jumping_on_clears_the_previous_systems_bodies()
    {
        var (bus, t) = New();
        Publish(bus, Jump());
        Publish(bus, PlanetScan);
        Publish(bus, Jump(Other, "Elsewhere"));

        Assert.Equal("Elsewhere", t.Current!.SystemName);
        Assert.Empty(t.Current.Bodies);
        Assert.Null(t.Current.BodyCount);
    }

    [Fact]
    public void A_Location_in_the_same_system_keeps_what_was_scanned()
    {
        var (bus, t) = New();
        Publish(bus, Jump());
        Publish(bus, PlanetScan);
        Publish(bus, Jump(evt: "Location"));

        Assert.Single(t.Current!.Bodies);
    }

    [Fact]
    public void FSS_signals_give_a_bio_range_from_physics_and_mark_first_footfall()
    {
        var (bus, t) = New();
        Publish(bus, Jump());
        Publish(bus, FssSignals);
        Publish(bus, PlanetScan);

        var p = Body(t, "Nervi 2 a");
        Assert.Equal(2, p.BioSignals);
        Assert.True(p.FirstFootfall);
        Assert.NotNull(p.BioRange);
        Assert.True(p.BioRange!.Value.Max >= p.BioRange.Value.Min);
    }

    [Fact]
    public void The_DSS_names_the_genera_and_narrows_the_bio_range()
    {
        var (bus, t) = New();
        Publish(bus, Jump());
        Publish(bus, FssSignals);
        Publish(bus, PlanetScan);
        var before = Body(t, "Nervi 2 a").BioRange!.Value;
        Publish(bus, Dss);

        var p = Body(t, "Nervi 2 a");
        Assert.Equal(new[] { "Stratum", "Bacterium" }, p.Genera.Select(g => g.Name));
        var after = p.BioRange!.Value;
        Assert.True(after.Max - after.Min <= before.Max - before.Min);
    }

    [Theory]
    [InlineData(5, 7, 2_700_541)]   // within target: efficiency bonus
    [InlineData(9, 7, 2_160_433)]   // over target: none
    public void Mapping_marks_the_body_and_settles_the_efficiency_bonus(int probes, int target, long expected)
    {
        var (bus, t) = New();
        Publish(bus, Jump());
        Publish(bus, PlanetScan);
        Publish(bus, Mapped(probes, target));

        var p = Body(t, "Nervi 2 a");
        Assert.True(p.MappedByMe);
        Assert.Equal(expected, p.MapValue);
    }

    [Fact]
    public void Unclaimed_map_value_drops_once_a_planet_is_mapped_and_a_star_once_scanned()
    {
        var (bus, t) = New();
        Publish(bus, Jump());
        Publish(bus, PlanetScan);
        Publish(bus, StarScan);
        Assert.Equal(2_700_541, t.Current!.UnclaimedMapValue);   // the star was already scanned (honk/autoscan)

        Publish(bus, Mapped(5, 7));
        Assert.Equal(0, t.Current!.UnclaimedMapValue);
    }

    [Fact]
    public void Terraformable_bodies_sort_first()
    {
        var (bus, t) = New();
        Publish(bus, Jump());
        Publish(bus, StarScan);
        Publish(bus, PlanetScan);

        Assert.Equal("Nervi 2 a", t.Current!.Bodies[0].Name);
    }

    // --- Online lookup. ---

    private sealed class FakeSource : ISystemBodySource
    {
        public Func<long, Task<RemoteSystem?>> Respond { get; set; } = _ => Task.FromResult<RemoteSystem?>(null);
        public List<long> Calls { get; } = new();
        public string SourceName => "Spansh";

        public Task<RemoteSystem?> GetAsync(long systemAddress, CancellationToken ct)
        {
            lock (Calls) Calls.Add(systemAddress);
            return Respond(systemAddress);
        }
    }

    private static RemoteBody RemotePlanet(int? id = 12, string name = "Nervi 2 a", int bio = 2, params string[] genera) => new(
        BodyId: id, Name: name, IsStar: false, StarType: null, PlanetClass: "High metal content world",
        DistanceLs: 400, MassEm: 1.0, SolarMasses: null, TerraformState: "Candidate for terraforming",
        Landable: true, GravityG: 0.3, TemperatureK: 220, Atmosphere: "Thin Carbon dioxide", Volcanism: "No volcanism",
        BioSignals: bio, GenusSymbols: genera);

    private static RemoteSystem Remote(params RemoteBody[] bodies) => new(BodyCount: 14, Bodies: bodies);

    [Fact]
    public async Task A_live_jump_looks_the_system_up_and_fills_unscanned_bodies()
    {
        var source = new FakeSource { Respond = _ => Task.FromResult<RemoteSystem?>(Remote(RemotePlanet())) };
        var (bus, t) = New(source);

        Publish(bus, Jump());
        await t.WhenLookupSettledAsync();

        Assert.Equal(new[] { Nervi }, source.Calls);
        Assert.Equal(LookupStatus.Found, t.Current!.Lookup);
        Assert.Equal(14, t.Current.BodyCount);
        var p = Body(t, "Nervi 2 a");
        Assert.Equal(BodySource.Spansh, p.Source);
        Assert.True(p.Terraformable);
        Assert.False(p.FirstDiscovery);
        Assert.False(p.ScannedByMe);
    }

    [Fact]
    public async Task A_Spansh_only_body_spans_base_to_first_footfall_because_footfall_is_unknown()
    {
        var source = new FakeSource { Respond = _ => Task.FromResult<RemoteSystem?>(Remote(RemotePlanet(genera: "$Codex_Ent_Stratum_Genus_Name;"))) };
        var (bus, t) = New(source);
        Publish(bus, Jump());
        await t.WhenLookupSettledAsync();

        var p = Body(t, "Nervi 2 a");
        Assert.False(p.FirstFootfall);
        var range = p.BioRange!.Value;
        // Footfall unknown: the top end is Stratum Tectonicas with the 5x bonus, the bottom a cheaper
        // Stratum species without it.
        Assert.Equal(19_010_800 * 5, range.Max);
        Assert.True(range.Min < 19_010_800);
    }

    [Fact]
    public void Replayed_history_never_looks_anything_up()
    {
        var source = new FakeSource();
        var (bus, t) = New(source);

        Publish(bus, Jump(), historical: true);
        Publish(bus, Jump(Other, "Elsewhere"), historical: true);

        Assert.Empty(source.Calls);
    }

    [Fact]
    public async Task RequestLookup_after_replay_looks_up_the_current_system_once()
    {
        var source = new FakeSource();
        var (bus, t) = New(source);
        Publish(bus, Jump(), historical: true);

        t.RequestLookup();
        t.RequestLookup();
        await t.WhenLookupSettledAsync();

        Assert.Equal(new[] { Nervi }, source.Calls);
        Assert.Equal(LookupStatus.NotFound, t.Current!.Lookup);
    }

    [Fact]
    public void Lookup_switched_off_reports_off_and_calls_nothing()
    {
        var source = new FakeSource();
        var (bus, t) = New(source, enabled: false);

        Publish(bus, Jump());

        Assert.Empty(source.Calls);
        Assert.Equal(LookupStatus.Off, t.Current!.Lookup);
    }

    [Fact]
    public async Task A_journal_scan_beats_Spansh_whichever_arrives_first()
    {
        var source = new FakeSource { Respond = _ => Task.FromResult<RemoteSystem?>(Remote(RemotePlanet())) };
        var (bus, t) = New(source);
        Publish(bus, Jump());
        await t.WhenLookupSettledAsync();
        Publish(bus, PlanetScan);
        Assert.Equal(BodySource.Journal, Body(t, "Nervi 2 a").Source);
        Assert.Single(t.Current!.Bodies);

        // And the other way round: journal first, Spansh second.
        var gate = new TaskCompletionSource<RemoteSystem?>();
        source.Respond = _ => gate.Task;
        Publish(bus, Jump(Other, "Elsewhere"));
        Publish(bus, Jump());
        Publish(bus, PlanetScan);
        gate.SetResult(Remote(RemotePlanet()));
        await t.WhenLookupSettledAsync();

        var p = Assert.Single(t.Current!.Bodies);
        Assert.Equal(BodySource.Journal, p.Source);
        Assert.True(p.FirstDiscovery);
    }

    [Fact]
    public async Task Spansh_genera_fill_in_a_body_the_commander_has_only_FSS_scanned()
    {
        var source = new FakeSource { Respond = _ => Task.FromResult<RemoteSystem?>(Remote(RemotePlanet(genera: "$Codex_Ent_Stratum_Genus_Name;"))) };
        var (bus, t) = New(source);
        Publish(bus, Jump());
        Publish(bus, FssSignals);
        Publish(bus, PlanetScan);
        await t.WhenLookupSettledAsync();

        var p = Body(t, "Nervi 2 a");
        Assert.Equal(BodySource.Journal, p.Source);
        Assert.Equal(new[] { "Stratum" }, p.Genera.Select(g => g.Name));
        Assert.True(p.GeneraFromApi);
    }

    [Fact]
    public async Task A_reply_for_a_system_already_left_is_dropped()
    {
        var gate = new TaskCompletionSource<RemoteSystem?>();
        var source = new FakeSource { Respond = a => a == Nervi ? gate.Task : Task.FromResult<RemoteSystem?>(null) };
        var (bus, t) = New(source);

        Publish(bus, Jump());
        Publish(bus, Jump(Other, "Elsewhere"));
        gate.SetResult(Remote(RemotePlanet()));
        await t.WhenLookupSettledAsync();

        Assert.Equal("Elsewhere", t.Current!.SystemName);
        Assert.Empty(t.Current.Bodies);
    }

    [Fact]
    public async Task A_source_that_throws_reports_failed()
    {
        var source = new FakeSource { Respond = _ => throw new InvalidOperationException("boom") };
        var (bus, t) = New(source);

        Publish(bus, Jump());
        await t.WhenLookupSettledAsync();

        Assert.Equal(LookupStatus.Failed, t.Current!.Lookup);
    }

    [Fact]
    public async Task Spansh_fills_in_a_body_the_journal_only_knows_from_its_signals()
    {
        // After a restart mid-system the old Scan isn't replayed, but FSS signals or a DSS pass
        // may be. The body exists with no class; Spansh's physical data must still fill it in.
        var reply = new TaskCompletionSource<RemoteSystem?>();
        var source = new FakeSource { Respond = _ => reply.Task };
        var (bus, t) = New(source);
        Publish(bus, Jump());
        Publish(bus, FssSignals);
        Publish(bus, Mapped(5, 6));
        reply.SetResult(Remote(RemotePlanet()));
        await t.WhenLookupSettledAsync();

        var p = Body(t, "Nervi 2 a");
        Assert.Equal(BodySource.Spansh, p.Source);
        Assert.True(p.MappedByMe);
        Assert.True(p.Terraformable);
        Assert.Equal(400, p.DistanceLs);
        Assert.True(p.MapValue > 0);
        Assert.Equal(2, p.BioSignals);
    }

    [Fact]
    public async Task A_reply_that_cannot_be_merged_reports_failed_instead_of_hanging()
    {
        var source = new FakeSource { Respond = _ => Task.FromResult<RemoteSystem?>(new RemoteSystem(14, null!)) };
        var (bus, t) = New(source);

        Publish(bus, Jump());
        await t.WhenLookupSettledAsync();

        Assert.Equal(LookupStatus.Failed, t.Current!.Lookup);
    }
}

