using System.Linq;
using EDNexus.Core.Exobio;
using EDNexus.Core.Exploration;
using SignalThread.Elite.Journal;
using EDNexus.Core.State;
using Xunit;

namespace EDNexus.Tests.Exobio;

/// <summary>
/// One body followed end to end: a landable rocky world with a thin CO2 atmosphere at 181 K and
/// 0.2 g that nobody has set foot on, DSS-mapped with seven genera, then partly sampled.
/// </summary>
public class ExobiologyBodyEstimateTests
{
    private const long Address = 4000000000001;
    private const int BodyId = 21;
    private const string BodyName = "Testia 7 e";

    private static (JournalEventBus bus, ExobiologyTracker tracker) NewTracker()
    {
        var bus = new JournalEventBus();
        return (bus, new ExobiologyTracker(bus, new CommanderState()));
    }

    private static void Publish(JournalEventBus bus, string json)
    {
        Assert.True(JournalEntry.TryParse(json, historical: false, out var entry), "sample JSON failed to parse");
        bus.Publish(entry);
    }

    private static string PlanetScan(bool footfalled = false) => $$"""
    { "timestamp":"2026-12-01T01:00:00Z", "event":"Scan", "ScanType":"Detailed", "BodyName":"{{BodyName}}",
      "BodyID":{{BodyId}}, "StarSystem":"Testia", "SystemAddress":{{Address}}, "TerraformState":"",
      "PlanetClass":"Rocky body", "Atmosphere":"thin carbon dioxide atmosphere", "AtmosphereType":"CarbonDioxide",
      "Volcanism":"", "SurfaceGravity":1.922889, "SurfaceTemperature":181.194885, "Landable":true,
      "WasDiscovered":false, "WasMapped":false, "WasFootfalled":{{(footfalled ? "true" : "false")}} }
    """;

    private static readonly string Dss = $$"""
    { "timestamp":"2026-12-01T01:10:00Z", "event":"SAASignalsFound", "BodyName":"{{BodyName}}",
      "SystemAddress":{{Address}}, "BodyID":{{BodyId}},
      "Signals":[{"Type":"$SAA_SignalType_Biological;","Type_Localised":"Biological","Count":7}],
      "Genuses":[{"Genus":"$Codex_Ent_Aleoids_Genus_Name;"},{"Genus":"$Codex_Ent_Bacterial_Genus_Name;"},
                 {"Genus":"$Codex_Ent_Conchas_Genus_Name;"},{"Genus":"$Codex_Ent_Fungoids_Genus_Name;"},
                 {"Genus":"$Codex_Ent_Osseus_Genus_Name;"},{"Genus":"$Codex_Ent_Stratum_Genus_Name;"},
                 {"Genus":"$Codex_Ent_Tussocks_Genus_Name;"}] }
    """;

    private static readonly string Approach = $$"""
    { "timestamp":"2026-12-01T01:20:00Z", "event":"ApproachBody", "StarSystem":"Testia",
      "SystemAddress":{{Address}}, "Body":"{{BodyName}}", "BodyID":{{BodyId}} }
    """;

    private static string Sample(string stage, string genus, string species, string name, string time) => $$"""
    { "timestamp":"2026-12-01T{{time}}Z", "event":"ScanOrganic", "ScanType":"{{stage}}",
      "Genus":"{{genus}}", "Species":"{{species}}", "Species_Localised":"{{name}}",
      "SystemAddress":{{Address}}, "Body":{{BodyId}} }
    """;

    private static string Coronamus(string stage, string time = "01:46:00")
        => Sample(stage, "$Codex_Ent_Aleoids_Genus_Name;", "$Codex_Ent_Aleoids_02_Name;", "Aleoida Coronamus", time);

    private static string Excutitus(string stage, string time = "01:48:30")
        => Sample(stage, "$Codex_Ent_Stratum_Genus_Name;", "$Codex_Ent_Stratum_01_Name;", "Stratum Excutitus", time);

    private static void MapAndSample(JournalEventBus bus, bool footfalled = false)
    {
        Publish(bus, PlanetScan(footfalled));
        Publish(bus, Dss);
        Publish(bus, Approach);
        Publish(bus, Coronamus("Log"));
        Publish(bus, Coronamus("Analyse", "01:48:00"));
        Publish(bus, Excutitus("Log"));
    }

    private static string[] SpeciesOf(BodyBioSignals body, string genus)
        => body.Predictions.Where(p => p.Genus.Name == genus).Select(p => p.Species.Name).OrderBy(n => n).ToArray();

    // --- The first-footfall bonus applies to the commander's own samples too. ---

    [Fact]
    public void Samples_on_a_first_footfall_body_are_worth_five_times_the_base()
    {
        var (bus, tracker) = NewTracker();
        MapAndSample(bus);

        Assert.Equal(12_244_500, tracker.ActiveScan!.Value);   // Stratum Excutitus, 1/3
        Assert.Equal(31_423_000, tracker.Session.PendingValue); // Aleoida Coronamus, analysed
    }

    [Fact]
    public void Samples_on_a_body_somebody_walked_on_are_worth_the_base()
    {
        var (bus, tracker) = NewTracker();
        MapAndSample(bus, footfalled: true);

        Assert.Equal(2_448_900, tracker.ActiveScan!.Value);
        Assert.Equal(6_284_600, tracker.Session.PendingValue);
    }

    [Fact]
    public void A_body_scan_arriving_after_the_sample_still_applies_the_bonus()
    {
        var (bus, tracker) = NewTracker();
        Publish(bus, Excutitus("Log"));
        Publish(bus, PlanetScan());

        Assert.Equal(12_244_500, tracker.ActiveScan!.Value);
    }

    [Fact]
    public void A_later_scan_reporting_footfall_does_not_strip_the_bonus_from_a_sample_already_taken()
    {
        var (bus, tracker) = NewTracker();
        MapAndSample(bus);

        Publish(bus, PlanetScan(footfalled: true));

        Assert.Equal(31_423_000, tracker.Session.PendingValue);
    }

    // --- One species per genus per body. ---

    [Fact]
    public void A_sampled_species_replaces_the_other_candidates_of_its_genus()
    {
        var (bus, tracker) = NewTracker();
        MapAndSample(bus);

        var body = tracker.CurrentBody!;
        Assert.Equal(new[] { "Aleoida Coronamus" }, SpeciesOf(body, "Aleoida"));
        Assert.Equal(new[] { "Stratum Excutitus" }, SpeciesOf(body, "Stratum"));
    }

    [Fact]
    public void The_identified_species_is_remembered_after_the_data_is_sold()
    {
        var (bus, tracker) = NewTracker();
        MapAndSample(bus);

        Publish(bus, """
        { "timestamp":"2026-12-01T05:00:00Z", "event":"SellOrganicData", "MarketID":1,
          "BioData":[{"Species":"$Codex_Ent_Aleoids_02_Name;","Value":6284600,"Bonus":25138400}] }
        """);
        Publish(bus, PlanetScan());

        Assert.Equal(new[] { "Aleoida Coronamus" }, SpeciesOf(tracker.CurrentBody!, "Aleoida"));
    }

    [Fact]
    public void A_species_sampled_before_the_surface_scan_still_narrows_its_genus()
    {
        var (bus, tracker) = NewTracker();
        Publish(bus, PlanetScan());
        Publish(bus, Coronamus("Log"));
        Publish(bus, Dss);
        Publish(bus, Approach);

        Assert.Equal(new[] { "Aleoida Coronamus" }, SpeciesOf(tracker.CurrentBody!, "Aleoida"));
    }

    [Fact]
    public void The_body_estimate_covers_each_genus_once_with_the_bonus()
    {
        var (bus, tracker) = NewTracker();
        MapAndSample(bus);

        // Base: Coronamus 6,284,600 + Excutitus 2,448,900 + Bacterium Aurasus 1,000,000, plus the
        // cheapest / richest of Concha, Fungoida, Osseus and Tussock at 181 K; all times five.
        Assert.Equal((86_246_000L, 125_682_000L), tracker.CurrentBody!.ValueRange);
    }

    [Fact]
    public void An_identified_genus_counts_in_the_estimate_before_the_surface_scan()
    {
        var (bus, tracker) = NewTracker();
        Publish(bus, PlanetScan());
        Publish(bus, $$"""
        { "timestamp":"2026-12-01T01:00:01Z", "event":"FSSBodySignals", "BodyName":"{{BodyName}}",
          "SystemAddress":{{Address}}, "BodyID":{{BodyId}},
          "Signals":[{"Type":"$SAA_SignalType_Biological;","Count":1}] }
        """);
        Publish(bus, Approach);
        Publish(bus, Coronamus("Log"));

        // The one signal is the sampled one: nothing else can be here.
        Assert.Equal((31_423_000L, 31_423_000L), tracker.CurrentBody!.ValueRange);
    }

    [Fact]
    public void The_system_survey_estimate_agrees_with_the_body_estimate()
    {
        var bus = new JournalEventBus();
        var survey = new SystemSurveyTracker(bus);
        Publish(bus, $$"""
        { "timestamp":"2026-12-01T00:59:00Z", "event":"FSDJump", "StarSystem":"Testia", "SystemAddress":{{Address}} }
        """);
        MapAndSample(bus);

        var body = Assert.Single(survey.Current!.Bodies);
        Assert.Equal((86_246_000L, 125_682_000L), body.BioRange);
    }

    // --- Candidates respect the body's temperature, atmosphere and volcanism. ---

    [Fact]
    public void Candidates_at_181_K_in_carbon_dioxide_match_the_species_temperature_bands()
    {
        var (bus, tracker) = NewTracker();
        Publish(bus, PlanetScan());
        Publish(bus, Dss);
        Publish(bus, Approach);

        var body = tracker.CurrentBody!;
        Assert.Equal(new[] { "Aleoida Coronamus" }, SpeciesOf(body, "Aleoida"));   // Arcus < 180 K, Gravis > 190 K
        Assert.Equal(new[] { "Bacterium Aurasus" }, SpeciesOf(body, "Bacterium"));
        Assert.Equal(new[] { "Concha Labiata", "Concha Renibus" }, SpeciesOf(body, "Concha"));
        Assert.Equal(new[] { "Fungoida Gelata", "Fungoida Stabitis" }, SpeciesOf(body, "Fungoida"));
        Assert.Equal(new[] { "Osseus Cornibus", "Osseus Fractus" }, SpeciesOf(body, "Osseus"));
        Assert.Equal(new[] { "Stratum Excutitus", "Stratum Limaxus", "Stratum Paleas" }, SpeciesOf(body, "Stratum"));
        Assert.Equal(new[] { "Tussock Caputus", "Tussock Pennatis", "Tussock Propagito" }, SpeciesOf(body, "Tussock"));
    }

    private static BodyEnvironment World(
        string atmosphereType, double temperatureK, string planetClass = "Rocky body", string? volcanism = null)
        => new(planetClass, $"thin {atmosphereType} atmosphere", atmosphereType, 0.1, temperatureK,
            Landable: true, WasDiscovered: true, volcanism);

    private static string[] Predicted(BodyEnvironment env, string genus)
        => ExobiologyCatalog.Default.Predict(env)
            .Where(p => p.Genus.Name == genus).Select(p => p.Species.Name).OrderBy(n => n).ToArray();

    [Theory]
    [InlineData("Neon", null, new[] { "Bacterium Acies" })]
    [InlineData("Neon", "minor nitrogen magma volcanism", new[] { "Bacterium Acies", "Bacterium Omentum" })]
    [InlineData("Neon", "minor methane magma volcanism", new[] { "Bacterium Acies", "Bacterium Scopulum" })]
    [InlineData("Neon", "major water geysers volcanism", new[] { "Bacterium Acies", "Bacterium Verrata" })]
    [InlineData("CarbonDioxide", "major silicate vapour geysers volcanism", new[] { "Bacterium Aurasus", "Bacterium Tela" })]
    public void Volcanic_bacteria_need_their_kind_of_volcanism(string atmosphere, string? volcanism, string[] expected)
        => Assert.Equal(expected, Predicted(World(atmosphere, 60, "Icy body", volcanism), "Bacterium"));

    [Fact]
    public void Osseus_Discus_is_a_water_species()
    {
        Assert.Contains("Osseus Discus", Predicted(World("Water", 300), "Osseus"));
        Assert.DoesNotContain("Osseus Discus", Predicted(World("CarbonDioxide", 185), "Osseus"));
    }

    [Fact]
    public void A_temperature_band_for_carbon_dioxide_does_not_bind_the_same_species_in_water()
    {
        Assert.Contains("Concha Renibus", Predicted(World("Water", 320), "Concha"));
        Assert.DoesNotContain("Concha Renibus", Predicted(World("CarbonDioxide", 230), "Concha"));
    }

    [Fact]
    public void A_mapped_genus_outside_every_band_keeps_the_species_its_atmosphere_allows()
    {
        var aleoida = ExobiologyCatalog.Default.Genera.First(g => g.Name == "Aleoida");

        var species = ExobiologyCatalog.Default.Predict(World("CarbonDioxide", 230), new[] { aleoida })
            .Select(p => p.Species.Name).OrderBy(n => n).ToArray();

        Assert.Equal(new[] { "Aleoida Arcus", "Aleoida Coronamus", "Aleoida Gravis" }, species);
    }

    // Both seen in a commander's own journals, and both excluded by the rules before.

    [Fact]
    public void Tussock_Capillum_grows_on_rocky_ice_but_the_other_tussocks_do_not()
        => Assert.Equal(new[] { "Tussock Capillum" }, Predicted(World("Argon", 96.8, "Rocky ice body"), "Tussock"));

    [Fact]
    public void A_gravity_that_rounds_to_the_cap_is_within_it()
    {
        var env = new BodyEnvironment("Icy body", "thin nitrogen atmosphere", "Nitrogen",
            SurfaceGravityG: 0.2703, SurfaceTemperatureK: 75.9, Landable: true, WasDiscovered: true);

        Assert.Contains("Fonticulua Lapida", Predicted(env, "Fonticulua"));
        Assert.Empty(Predicted(env with { SurfaceGravityG = 0.28 }, "Fonticulua"));
    }

    // --- Where the commander is. ---

    [Fact]
    public void Resuming_a_session_on_the_surface_knows_which_body_that_is()
    {
        var (bus, tracker) = NewTracker();
        Publish(bus, PlanetScan());
        Publish(bus, Dss);

        Publish(bus, $$"""
        { "timestamp":"2026-12-01T09:00:00Z", "event":"Location", "StarSystem":"Testia", "SystemAddress":{{Address}},
          "Body":"{{BodyName}}", "BodyID":{{BodyId}}, "BodyType":"Planet", "Docked":false }
        """);

        Assert.Equal(BodyName, tracker.CurrentBody!.BodyName);
    }
}
