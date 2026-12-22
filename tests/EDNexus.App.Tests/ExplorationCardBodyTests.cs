using EDNexus.App.ViewModels;
using EDNexus.Core.Exobio;
using EDNexus.Core.Exploration;
using SignalThread.Elite.Journal;
using EDNexus.Core.State;

namespace EDNexus.App.Tests;

/// <summary>The card's body section: the biology underfoot and when it takes the card over.</summary>
public sealed class ExplorationCardBodyTests
{
    private static ExplorationCardViewModel Card() => new(new DashboardContext(
        null!, () => false, new Random(3), null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!));

    private static void Publish(JournalEventBus bus, string json)
    {
        Assert.True(JournalEntry.TryParse(json, historical: false, out var entry), "sample JSON failed to parse");
        bus.Publish(entry);
    }

    private const string PlanetScan = """
    { "timestamp":"2026-12-01T01:00:00Z", "event":"Scan", "BodyName":"Testia 7 e", "BodyID":21, "SystemAddress":4000000000001,
      "PlanetClass":"Rocky body", "Atmosphere":"thin carbon dioxide atmosphere", "AtmosphereType":"CarbonDioxide",
      "Volcanism":"", "SurfaceGravity":1.922889, "SurfaceTemperature":181.194885, "Landable":true,
      "WasDiscovered":false, "WasFootfalled":false }
    """;

    private const string Fss = """
    { "timestamp":"2026-12-01T01:01:00Z", "event":"FSSBodySignals", "BodyName":"Testia 7 e", "BodyID":21,
      "SystemAddress":4000000000001, "Signals":[{"Type":"$SAA_SignalType_Biological;","Count":7}] }
    """;

    private const string Dss = """
    { "timestamp":"2026-12-01T01:10:00Z", "event":"SAASignalsFound", "BodyName":"Testia 7 e", "BodyID":21,
      "SystemAddress":4000000000001, "Signals":[{"Type":"$SAA_SignalType_Biological;","Count":7}],
      "Genuses":[{"Genus":"$Codex_Ent_Aleoids_Genus_Name;"},{"Genus":"$Codex_Ent_Bacterial_Genus_Name;"},
                 {"Genus":"$Codex_Ent_Conchas_Genus_Name;"},{"Genus":"$Codex_Ent_Fungoids_Genus_Name;"},
                 {"Genus":"$Codex_Ent_Osseus_Genus_Name;"},{"Genus":"$Codex_Ent_Stratum_Genus_Name;"},
                 {"Genus":"$Codex_Ent_Tussocks_Genus_Name;"}] }
    """;

    private const string Approach = """
    { "timestamp":"2026-12-01T01:20:00Z", "event":"ApproachBody", "Body":"Testia 7 e", "BodyID":21, "SystemAddress":4000000000001 }
    """;

    private static string Sample(string stage, string genus, string species, string time) => $$"""
    { "timestamp":"2026-12-01T{{time}}Z", "event":"ScanOrganic", "ScanType":"{{stage}}",
      "Genus":"{{genus}}", "Species":"{{species}}", "SystemAddress":4000000000001, "Body":21 }
    """;

    private static ExobiologyTracker Tracker(params string[] events)
    {
        var bus = new JournalEventBus();
        var tracker = new ExobiologyTracker(bus, new CommanderState());
        foreach (var e in events) Publish(bus, e);
        return tracker;
    }

    /// <summary>Aleoida Coronamus analysed, Stratum Excutitus one sample in.</summary>
    private static ExobiologyTracker Sampled() => Tracker(
        PlanetScan, Dss, Approach,
        Sample("Log", "$Codex_Ent_Aleoids_Genus_Name;", "$Codex_Ent_Aleoids_02_Name;", "01:46:00"),
        Sample("Analyse", "$Codex_Ent_Aleoids_Genus_Name;", "$Codex_Ent_Aleoids_02_Name;", "01:48:00"),
        Sample("Log", "$Codex_Ent_Stratum_Genus_Name;", "$Codex_Ent_Stratum_01_Name;", "01:48:30"));

    private static ExplorationCardViewModel Showing(ExobiologyTracker tracker, CommanderState state)
    {
        var card = Card();
        card.UpdateSystem(new SystemSurvey(4000000000001, "Testia", 30, Array.Empty<SurveyBody>(), LookupStatus.Off));
        card.UpdateLocation(state);
        card.UpdateBody(state, tracker.CurrentBody, tracker.Scans);
        card.UpdateScan(tracker.ActiveScan);
        return card;
    }

    [Theory]
    [InlineData(FlightMode.Landed)]
    [InlineData(FlightMode.Srv)]
    [InlineData(FlightMode.OnFoot)]
    public void On_the_surface_the_card_drops_the_system_survey_for_the_body(FlightMode mode)
    {
        var card = Showing(Sampled(), new CommanderState { StarSystem = "Testia", Flight = mode });

        Assert.True(card.SurfaceFocus);
        Assert.False(card.ShowSystem);
        Assert.False(card.ShowHeader);
        Assert.True(card.HasBody);
    }

    [Theory]
    [InlineData(FlightMode.Supercruise, false)]
    [InlineData(FlightMode.NearSurface, false)]
    [InlineData(FlightMode.Unknown, false)]
    [InlineData(FlightMode.OnFoot, true)]   // on foot inside a surface port
    public void Away_from_the_surface_the_system_survey_stays(FlightMode mode, bool docked)
    {
        var card = Showing(Sampled(), new CommanderState { StarSystem = "Testia", Flight = mode, Docked = docked });

        Assert.False(card.SurfaceFocus);
        Assert.True(card.ShowSystem);
        Assert.True(card.ShowHeader);
    }

    [Fact]
    public void Landed_on_a_body_without_biology_keeps_the_system_survey()
    {
        var card = Showing(Tracker(), new CommanderState { StarSystem = "Testia", Flight = FlightMode.Landed });

        Assert.False(card.SurfaceFocus);
        Assert.True(card.ShowSystem);
    }

    [Fact]
    public void A_mapped_body_does_not_repeat_the_genus_list()
    {
        var card = Showing(Sampled(), new CommanderState { Flight = FlightMode.Landed });

        Assert.Equal("", card.BodyGenera);
        Assert.Equal("Biologicals · sample distance", card.PredictionsHeader);
    }

    [Fact]
    public void An_unmapped_body_still_says_to_map_it()
    {
        var card = Showing(Tracker(PlanetScan, Fss, Approach), new CommanderState());

        Assert.Equal("Map the body (DSS) to confirm which of these are here", card.BodyGenera);
        Assert.Equal("Possible species · sample distance", card.PredictionsHeader);
        Assert.Equal(6, card.PredictedSpecies.Count);
    }

    [Fact]
    public void A_mapped_body_lists_every_genus_once_with_what_is_known_about_it()
    {
        var card = Showing(Sampled(), new CommanderState { Flight = FlightMode.Landed });
        var rows = card.PredictedSpecies.ToDictionary(r => r.Name);

        Assert.Equal(7, card.PredictedSpecies.Count);   // nothing cut off, Bacterium included

        Assert.Equal("31.4M cr", rows["Aleoida Coronamus"].Payout);
        Assert.True(rows["Aleoida Coronamus"].IsCollected);
        Assert.Equal("12.2M cr", rows["Stratum Excutitus"].Payout);
        Assert.Equal("sampling 1/3", rows["Stratum Excutitus"].Detail);

        // Only one species fits, so it is named.
        Assert.Equal("5M cr", rows["Bacterium Aurasus"].Payout);
        Assert.Equal("500 m", rows["Bacterium Aurasus"].Distance);

        // Several fit: the genus, which ones, and the spread.
        Assert.Equal("Labiata or Renibus", rows["Concha"].Detail);
        Assert.Equal("11.8M – 22.9M cr", rows["Concha"].Payout);
    }

    [Fact]
    public void The_run_in_progress_and_the_tally_include_the_first_footfall_bonus()
    {
        var tracker = Sampled();
        // Away from the body list, so the run keeps its own block.
        var card = Card();
        card.UpdateScan(tracker.ActiveScan);
        card.UpdateSession(tracker.Session, 0);

        Assert.Equal("12.2M cr when complete", card.ScanValue);
        Assert.Equal("31.4M cr", card.PendingValue);
        Assert.Equal("1 sample to sell", card.PendingSummary);
        Assert.False(card.NoExobio);
    }

    [Fact]
    public void A_collected_species_is_crossed_out_and_the_rest_are_left_to_chase()
    {
        var card = Showing(Sampled(), new CommanderState { Flight = FlightMode.Landed });

        var done = Assert.Single(card.PredictedSpecies, r => r.IsCollected);
        Assert.Equal("Aleoida Coronamus", done.Name);
        Assert.Equal("", done.Detail);   // the line through it says it
        Assert.Contains("6.3M cr base", done.PayoutTip);
    }

    [Fact]
    public void A_species_stays_crossed_out_once_its_data_is_sold()
    {
        var tracker = Tracker(PlanetScan, Dss, Approach,
            Sample("Log", "$Codex_Ent_Aleoids_Genus_Name;", "$Codex_Ent_Aleoids_02_Name;", "01:46:00"),
            Sample("Analyse", "$Codex_Ent_Aleoids_Genus_Name;", "$Codex_Ent_Aleoids_02_Name;", "01:48:00"),
            """
            { "timestamp":"2026-12-01T03:00:00Z", "event":"SellOrganicData",
              "BioData":[{"Species":"$Codex_Ent_Aleoids_02_Name;","Value":6284600,"Bonus":25138400}] }
            """);
        var card = Showing(tracker, new CommanderState());

        Assert.True(card.PredictedSpecies.Single(r => r.Name == "Aleoida Coronamus").IsCollected);
    }

    [Fact]
    public void A_sample_lost_by_dying_is_back_on_the_list_to_chase()
    {
        var tracker = Tracker(PlanetScan, Dss, Approach,
            Sample("Log", "$Codex_Ent_Aleoids_Genus_Name;", "$Codex_Ent_Aleoids_02_Name;", "01:46:00"),
            Sample("Analyse", "$Codex_Ent_Aleoids_Genus_Name;", "$Codex_Ent_Aleoids_02_Name;", "01:48:00"),
            """{ "timestamp":"2026-12-01T03:00:00Z", "event":"Died" }""",
            Approach);
        var card = Showing(tracker, new CommanderState());

        var row = card.PredictedSpecies.Single(r => r.Name == "Aleoida Coronamus");
        Assert.False(row.IsCollected);
        Assert.Equal("identified", row.Detail);
    }

    [Fact]
    public void The_run_in_progress_is_shown_on_its_own_row_instead_of_a_second_time_below()
    {
        var card = Showing(Sampled(), new CommanderState { Flight = FlightMode.Landed });

        Assert.False(card.HasScan);
        var row = card.PredictedSpecies.Single(r => r.Name == "Stratum Excutitus");
        Assert.True(row.IsSampling);
        Assert.False(row.IsCollected);
        Assert.Equal(1.0 / 3, row.SampleFraction, 3);
        Assert.Equal("sampling 1/3", row.Detail);
        Assert.Single(card.PredictedSpecies, r => r.IsSampling);
    }

    [Fact]
    public void An_unmapped_body_crosses_out_what_was_collected_there()
    {
        var tracker = Tracker(PlanetScan, Fss, Approach,
            Sample("Log", "$Codex_Ent_Aleoids_Genus_Name;", "$Codex_Ent_Aleoids_02_Name;", "01:46:00"),
            Sample("Analyse", "$Codex_Ent_Aleoids_Genus_Name;", "$Codex_Ent_Aleoids_02_Name;", "01:48:00"));
        var card = Showing(tracker, new CommanderState());

        Assert.True(card.PredictedSpecies.Single(r => r.Name == "Aleoida Coronamus").IsCollected);
    }

    [Fact]
    public void Leaving_the_body_brings_the_run_back_to_its_own_block()
    {
        var tracker = Sampled();
        var state = new CommanderState { Flight = FlightMode.Landed };
        var card = Showing(tracker, state);

        card.UpdateBody(state, null, tracker.Scans);
        card.UpdateScan(tracker.ActiveScan);

        Assert.True(card.HasScan);
    }

    [Fact]
    public void Landed_on_another_body_hides_a_run_left_unfinished_elsewhere()
    {
        var tracker = Tracker(PlanetScan, Dss,
            Sample("Log", "$Codex_Ent_Stratum_Genus_Name;", "$Codex_Ent_Stratum_01_Name;", "01:15:00"),
            """
            { "timestamp":"2026-12-01T02:00:00Z", "event":"FSSBodySignals", "BodyName":"Testia 8 c", "BodyID":24,
              "SystemAddress":4000000000001, "Signals":[{"Type":"$SAA_SignalType_Biological;","Count":2}] }
            """,
            """
            { "timestamp":"2026-12-01T02:30:00Z", "event":"Touchdown", "Body":"Testia 8 c", "BodyID":24, "SystemAddress":4000000000001 }
            """);

        var card = Showing(tracker, new CommanderState { Flight = FlightMode.Landed });

        Assert.False(card.HasScan);
    }
}
