using System.Globalization;
using EDNexus.App.ViewModels;
using EDNexus.Core;
using SignalThread.Elite.Journal;

namespace EDNexus.App.Tests;

public sealed class ExplorationSessionCardViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ednexus-explorationcard-" + Guid.NewGuid().ToString("N"));
    private readonly EngineHost _host;
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly CultureInfo _uiCulture = CultureInfo.CurrentUICulture;

    public ExplorationSessionCardViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        _host = new EngineHost(_dir);   // never started: events are published by hand
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        CultureInfo.CurrentUICulture = _uiCulture;
        _host.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private ExplorationSessionCardViewModel Card() => new(new DashboardContext(
        () => _host, () => false, new Random(3), null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!));

    private void Publish(string json)
    {
        Assert.True(JournalEntry.TryParse(json, historical: false, out var e));
        _host.Bus.Publish(e);
    }

    [Fact]
    public void Before_anything_happens_the_card_explains_itself()
    {
        var card = Card();
        card.Update(_host.State);

        Assert.False(card.HasData);
        Assert.Equal("EXPLORATION SESSION", card.Title);
        Assert.False(string.IsNullOrEmpty(card.EmptyText));
    }

    [Fact]
    public void Jumps_scans_and_a_focused_body_fill_every_section_from_the_resources()
    {
        var card = Card();
        Publish("""{ "timestamp":"2026-12-10T01:00:00Z", "event":"LoadGame", "FID":"F1", "Commander":"Test" }""");
        Publish("""{ "timestamp":"2026-12-10T01:01:00Z", "event":"FSDJump", "StarSystem":"Nervi", "SystemAddress":42, "JumpDist":20.5 }""");
        Publish("""{ "timestamp":"2026-12-10T01:02:00Z", "event":"FSSDiscoveryScan", "Progress":1.0, "BodyCount":3, "SystemName":"Nervi", "SystemAddress":42 }""");
        Publish("""
            { "timestamp":"2026-12-10T01:03:00Z", "event":"Scan", "ScanType":"Detailed", "BodyName":"Nervi 2 a", "BodyID":5,
              "StarSystem":"Nervi", "SystemAddress":42, "DistanceFromArrivalLS":1234.4, "TerraformState":"Terraformable",
              "PlanetClass":"High metal content body", "Atmosphere":"thin carbon dioxide atmosphere", "Volcanism":"",
              "MassEM":0.25, "Radius":2500000.0, "SurfaceGravity":4.903325, "SurfaceTemperature":182.4, "SurfacePressure":2026.5,
              "Landable":true, "WasDiscovered":false, "WasMapped":false, "WasFootfalled":false }
            """);
        Publish("""{ "timestamp":"2026-12-10T01:04:00Z", "event":"SAAScanComplete", "BodyName":"Nervi 2 a", "SystemAddress":42, "BodyID":5, "ProbesUsed":4, "EfficiencyTarget":6 }""");
        Publish("""
            { "timestamp":"2026-12-10T01:05:00Z", "event":"SAASignalsFound", "BodyName":"Nervi 2 a", "SystemAddress":42, "BodyID":5,
              "Signals":[ { "Type":"$SAA_SignalType_Geological;", "Type_Localised":"Geological", "Count":2 } ], "Genuses":[] }
            """);

        card.Update(_host.State);

        Assert.True(card.HasData);
        Assert.Equal("1", card.Jumps);
        Assert.Equal("20.5 ly", card.Distance);
        Assert.Equal("1", card.Systems);
        Assert.EndsWith(" cr", card.SessionValue);
        Assert.StartsWith("Scans ", card.SessionSplit);
        Assert.Contains(card.SessionRows, r => r.Label == "First discoveries" && r.Value == "1");
        Assert.Contains(card.SessionRows, r => r.Label == "Efficient maps" && r.Value == "1");

        Assert.True(card.HasSystem);
        Assert.Equal("Nervi", card.SystemName);
        Assert.Contains(card.SystemRows, r => r.Label == "Bodies scanned" && r.Value == "1 / 3");

        Assert.True(card.HasBody);
        Assert.Equal("2 a", card.BodyName);
        Assert.Equal("High metal content body · Terraformable", card.BodyClass);
        var rows = card.BodyRows.ToDictionary(r => r.Label, r => r.Value);
        Assert.Equal("1,234 ls", rows["From arrival"]);
        Assert.Equal("0.50 g", rows["Gravity"]);
        Assert.Equal("182 K", rows["Temperature"]);
        Assert.Equal("0.02 atm", rows["Pressure"]);
        Assert.Equal("Thin carbon dioxide atmosphere", rows["Atmosphere"]);
        Assert.Equal("None", rows["Volcanism"]);
        Assert.Equal("Yes", rows["Landable"]);
        Assert.Equal("Geological ×2", rows["Signals"]);
        Assert.Equal("First discovery · Mapped by you · No footfall yet", rows["Status"]);
        Assert.StartsWith("Scan ", rows["Value"]);
    }

    [Fact]
    public void A_star_reads_as_its_class_and_skips_planet_only_rows()
    {
        var card = Card();
        Publish("""
            { "timestamp":"2026-12-10T01:03:00Z", "event":"Scan", "ScanType":"AutoScan", "BodyName":"Nervi", "BodyID":0,
              "StarSystem":"Nervi", "SystemAddress":42, "StarType":"K", "Subclass":4, "Luminosity":"Va", "StellarMass":0.7,
              "SurfaceTemperature":4500.0, "WasDiscovered":true, "WasMapped":false }
            """);
        card.Update(_host.State);

        Assert.Equal("K4 Va star", card.BodyClass);
        var labels = card.BodyRows.Select(r => r.Label).ToList();
        Assert.Contains("Mass", labels);
        Assert.DoesNotContain("Atmosphere", labels);
        Assert.DoesNotContain("Landable", labels);
        Assert.DoesNotContain("Status", labels);   // already discovered; stars cannot be mapped
    }
}
