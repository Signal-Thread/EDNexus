using EDNexus.Core.Exobio;
using SignalThread.Elite.Journal;
using EDNexus.Core.State;
using EDNexus.Core.Surface;
using Xunit;

namespace EDNexus.Tests.Exobio;

public class SampleSiteTrackerTests : IDisposable
{
    private const long Address = 4000000000001;
    private const int BodyId = 21;
    private const string BodyName = "Testia 7 e";
    private const double Radius = 1_000_000;
    private const string Bacterium = "$Codex_Ent_Bacterial_01_Name;";
    private const string Stratum = "$Codex_Ent_Stratum_02_Name;";

    private static readonly DateTimeOffset Start = new(2026, 12, 1, 1, 0, 0, TimeSpan.Zero);

    private readonly string _dir = Directory.CreateTempSubdirectory("ednexus-samples-").FullName;
    private readonly JournalEventBus _bus = new();
    private readonly CommanderState _state = new() { Body = BodyName };

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private SampleSiteTracker NewTracker(SampleSiteStore? store = null, Func<bool>? suppressed = null)
        => new(_bus, _state, store, suppressed, new ManualTimeProvider(Start));

    private void StandAt(double lat, double lon, string? body = BodyName)
        => _state.Position = new SurfacePosition(lat, lon, 0, 0, Radius, body);

    /// <summary>A point <paramref name="meters"/> from (0, 0) on the test body, along <paramref name="bearing"/>.</summary>
    private void StandAway(double meters, double bearing = 90)
    {
        var (lat, lon) = GreatCircle.Destination(0, 0, bearing, meters, Radius);
        StandAt(lat, lon);
    }

    private void Sample(string stage, string species = Bacterium, int minute = 0, bool historical = false, long body = BodyId)
    {
        var json = $$"""
        { "timestamp":"{{Start.AddMinutes(minute):yyyy-MM-ddTHH:mm:ssZ}}", "event":"ScanOrganic", "ScanType":"{{stage}}",
          "Genus":"$Codex_Ent_Bacterial_Genus_Name;", "Species":"{{species}}", "Species_Localised":"Bacterium",
          "SystemAddress":{{Address}}, "Body":{{body}} }
        """;
        Assert.True(JournalEntry.TryParse(json, historical, out var entry));
        _bus.Publish(entry);
    }

    private void Die(int minute)
    {
        Assert.True(JournalEntry.TryParse($$"""{ "timestamp":"{{Start.AddMinutes(minute):yyyy-MM-ddTHH:mm:ssZ}}", "event":"Died" }""", false, out var e));
        _bus.Publish(e);
    }

    private static OrganicScan Run(int samples, int required = 150, string species = Bacterium) => new(
        new BodyKey(Address, BodyId), BodyName, null, "Bacterium Aurasus", "Bacterium", samples, Start,
        required, SpeciesKey: species);

    // --- Recording. ---

    [Fact]
    public void Log_and_sample_record_where_the_commander_stood()
    {
        var tracker = NewTracker();
        StandAt(0, 0);
        Sample("Log");
        StandAway(200);
        Sample("Sample", minute: 2);

        var sites = tracker.SitesFor(new BodyKey(Address, BodyId), Bacterium);
        Assert.Equal([1, 2], sites.Select(s => s.Stage));
        Assert.Equal((0.0, 0.0), (sites[0].Latitude, sites[0].Longitude));
        Assert.All(sites, s => Assert.Equal(BodyName, s.BodyName));
    }

    [Fact]
    public void Nothing_is_recorded_without_a_surface_position()
    {
        var tracker = NewTracker();
        _state.Position = null;
        Sample("Log");

        Assert.Empty(tracker.Sites);
    }

    [Fact]
    public void A_position_on_another_body_is_not_used()
    {
        var tracker = NewTracker();
        StandAt(0, 0, body: "Testia 7 f");
        Sample("Log");

        Assert.Empty(tracker.Sites);
    }

    [Fact]
    public void Replayed_history_records_nothing()
    {
        var tracker = NewTracker();
        StandAt(0, 0);
        Sample("Log", historical: true);

        Assert.Empty(tracker.Sites);
    }

    // --- Discarding. ---

    [Fact]
    public void Analyse_discards_that_species_only()
    {
        var tracker = NewTracker();
        StandAt(0, 0);
        Sample("Log");
        Sample("Log", species: Stratum, minute: 1);
        StandAway(300);
        Sample("Sample", minute: 2);
        Sample("Analyse", minute: 4);

        Assert.Equal([Stratum], tracker.Sites.Select(s => s.SpeciesKey));
    }

    [Fact]
    public void A_new_log_of_the_same_species_restarts_its_positions()
    {
        var tracker = NewTracker();
        StandAt(0, 0);
        Sample("Log");
        StandAway(300);
        Sample("Sample", minute: 1);
        StandAway(900);
        Sample("Log", minute: 5);

        var site = Assert.Single(tracker.Sites);
        Assert.Equal(1, site.Stage);
        Assert.NotEqual(0, site.Longitude);
    }

    [Fact]
    public void Death_discards_every_position_taken_before_it()
    {
        var tracker = NewTracker();
        StandAt(0, 0);
        Sample("Log");
        Sample("Log", species: Stratum, minute: 1);
        Die(minute: 3);

        Assert.Empty(tracker.Sites);
    }

    [Fact]
    public void Replayed_analyse_of_an_earlier_run_keeps_a_later_run_from_the_file()
    {
        var store = new SampleSiteStore(_dir);
        store.TrySave(new SampleSiteData
        {
            Sites = [new SampleSite(Address, BodyId, BodyName, Bacterium, 1, 0, 0, Start.AddMinutes(30))],
        });
        var tracker = NewTracker(store);

        Sample("Log", minute: 1, historical: true);
        Sample("Analyse", minute: 10, historical: true);

        Assert.Single(tracker.Sites);
    }

    // --- Persistence. ---

    [Fact]
    public void Positions_survive_a_restart()
    {
        var store = new SampleSiteStore(_dir);
        var first = NewTracker(store);
        StandAt(0, 0);
        Sample("Log");

        // The app restarts and replays the journal: the replayed Log must not wipe the saved position.
        var bus = new JournalEventBus();
        var second = new SampleSiteTracker(bus, _state, new SampleSiteStore(_dir), time: new ManualTimeProvider(Start));
        Assert.True(JournalEntry.TryParse($$"""
            { "timestamp":"{{Start:yyyy-MM-ddTHH:mm:ssZ}}", "event":"ScanOrganic", "ScanType":"Log", "Species":"{{Bacterium}}",
              "SystemAddress":{{Address}}, "Body":{{BodyId}} }
            """, historical: true, out var replayed));
        bus.Publish(replayed);

        Assert.Single(first.Sites);
        Assert.Single(second.Sites);
    }

    [Fact]
    public void Old_positions_are_dropped_on_load()
    {
        var store = new SampleSiteStore(_dir);
        store.TrySave(new SampleSiteData
        {
            Sites = [new SampleSite(Address, BodyId, BodyName, Bacterium, 1, 0, 0, Start - SampleSiteTracker.MaxAge - TimeSpan.FromHours(1))],
        });

        Assert.Empty(NewTracker(store).Sites);
    }

    [Fact]
    public void Nothing_is_saved_while_suppressed()
    {
        var store = new SampleSiteStore(_dir);
        NewTracker(store, suppressed: () => true);
        StandAt(0, 0);
        Sample("Log");

        Assert.False(File.Exists(store.Path));
    }

    [Fact]
    public void A_corrupt_file_is_set_aside()
    {
        var store = new SampleSiteStore(_dir);
        File.WriteAllText(store.Path, "{ not json");

        Assert.Empty(store.Load().Sites);
        Assert.Single(Directory.GetFiles(_dir, "exobio-samples.json.corrupt-*"));
    }

    // --- The guide. ---

    [Fact]
    public void Guide_says_too_close_then_clear_as_the_commander_walks()
    {
        var tracker = NewTracker();
        StandAt(0, 0);
        Sample("Log");

        StandAway(100);
        var near = tracker.Guide(Run(1), _state.Position)!;
        Assert.False(near.Clear);
        Assert.Equal(100, near.NearestMeters!.Value, 0);
        Assert.Equal(50, near.RemainingMeters!.Value, 0);
        Assert.StartsWith("Move 50 m", near.Summary);

        StandAway(160);
        var far = tracker.Guide(Run(1), _state.Position)!;
        Assert.True(far.Clear);
        Assert.Equal(0, far.RemainingMeters);
        Assert.StartsWith("Clear to sample", far.Summary);
    }

    [Fact]
    public void Guide_needs_every_earlier_sample_cleared()
    {
        var tracker = NewTracker();
        StandAt(0, 0);
        Sample("Log");
        StandAway(400, bearing: 0);
        Sample("Sample", minute: 2);

        // 400 m north of the second sample's spot is 800 m from the first, but next to the second.
        StandAway(420, bearing: 0);
        var guide = tracker.Guide(Run(2), _state.Position)!;

        Assert.False(guide.Clear);
        Assert.Equal(2, guide.Samples.Count);
        Assert.Equal(true, guide.Samples[0].Clear);
        Assert.Equal(false, guide.Samples[1].Clear);
    }

    [Fact]
    public void Guide_bearing_points_at_the_sample()
    {
        var tracker = NewTracker();
        StandAt(0, 0);
        Sample("Log");
        StandAway(100, bearing: 90);   // 100 m east of the sample: it lies due west.

        var sample = Assert.Single(tracker.Guide(Run(1), _state.Position)!.Samples);
        Assert.Equal(270, sample.Bearing, 1);
    }

    [Fact]
    public void No_guide_without_a_run_in_progress()
    {
        var tracker = NewTracker();
        StandAt(0, 0);

        Assert.Null(tracker.Guide(null, _state.Position));
        Assert.Null(tracker.Guide(Run(3), _state.Position));
    }

    [Fact]
    public void Off_the_body_the_guide_has_no_distances()
    {
        var tracker = NewTracker();
        StandAt(0, 0);
        Sample("Log");

        var guide = tracker.Guide(Run(1), new SurfacePosition(0, 0, 0, 0, Radius, "Somewhere else"))!;

        Assert.False(guide.OnBody);
        Assert.Empty(guide.Samples);
        Assert.Null(guide.Clear);
        Assert.Contains("return to " + BodyName, guide.Summary);
    }

    [Fact]
    public void Unknown_genus_distance_means_unknown_clearance()
    {
        var tracker = NewTracker();
        StandAt(0, 0);
        Sample("Log");
        StandAway(500);

        Assert.Null(tracker.Guide(Run(1, required: 0), _state.Position)!.Clear);
    }

    [Fact]
    public void Unknown_planet_radius_means_unknown_clearance()
    {
        var tracker = NewTracker();
        StandAt(0, 0);
        Sample("Log");

        var guide = tracker.Guide(Run(1), new SurfacePosition(0.01, 0, 0, 0, null, BodyName))!;

        Assert.Null(guide.Clear);
        Assert.Contains("distance unknown", guide.Summary);
    }

    // --- Wiring into the exobiology tracker. ---

    [Fact]
    public void The_exobiology_tracker_carries_the_species_key()
    {
        var exo = new ExobiologyTracker(_bus, _state);
        Sample("Log");

        Assert.Equal(Bacterium, exo.ActiveScan!.SpeciesKey);
    }
}
