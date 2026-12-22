using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using EDNexus.Tests.Reporting;   // shared RecordingHandler test double
using SignalThread.Elite.Spansh;
using Xunit;

namespace EDNexus.Tests.Trade;

/// <summary>
/// Canned-response tests for the Spansh per-system dump. The fixture follows Spansh's published
/// galaxy schema; the live endpoint could not be reached when this was written, so it is unverified.
/// </summary>
public class SpanshSystemDumpTests
{
    private static SpanshClientOptions Options => new()
    {
        SoftwareName = "EDNexus.Tests",
        SoftwareVersion = "1.0.0",
        TransientRetryDelay = TimeSpan.Zero,
    };

    private const string Dump = """
    { "system": { "id64": 2871051298217, "name": "Nervi", "bodyCount": 14, "bodies": [
        { "bodyId": 0, "name": "Nervi", "type": "Star", "subType": "G (White-Yellow) Star",
          "spectralClass": "G2", "solarMasses": 0.98, "distanceToArrival": 0 },
        { "bodyId": 12, "name": "Nervi 2 a", "type": "Planet", "subType": "High metal content world",
          "distanceToArrival": 412.7, "earthMasses": 0.21, "gravity": 0.3, "surfaceTemperature": 220.5,
          "atmosphereType": "Thin Carbon dioxide", "volcanismType": "No volcanism",
          "terraformingState": "Candidate for terraforming", "isLandable": true,
          "signals": { "signals": { "$SAA_SignalType_Biological;": 2, "$SAA_SignalType_Geological;": 1 },
                       "genuses": ["$Codex_Ent_Stratum_Genus_Name;", "$Codex_Ent_Bacterial_Genus_Name;"] } },
        "garbage"
    ] } }
    """;

    [Fact]
    public async Task Parses_stars_planets_signals_and_genera()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, Dump);
        using var client = new SpanshClient(Options, new HttpClient(handler));

        var result = await client.GetSystemDumpAsync(2871051298217, TestContext.Current.CancellationToken);

        Assert.True(result.IsOk);
        var system = Assert.IsType<SpanshSystemDump>(result.Value);
        Assert.Equal("Nervi", system.Name);
        Assert.Equal(14, system.BodyCount);
        Assert.Equal(2, system.Bodies.Count);   // the non-object entry is skipped

        var star = system.Bodies[0];
        Assert.Equal("Star", star.Type);
        Assert.Equal(0.98, star.SolarMasses);

        var planet = system.Bodies[1];
        Assert.Equal(12, planet.BodyId);
        Assert.Equal("High metal content world", planet.SubType);
        Assert.Equal(412.7, planet.DistanceToArrivalLs);
        Assert.Equal(0.21, planet.EarthMasses);
        Assert.Equal(0.3, planet.GravityG);
        Assert.Equal(220.5, planet.SurfaceTemperatureK);
        Assert.Equal("Thin Carbon dioxide", planet.AtmosphereType);
        Assert.Equal("Candidate for terraforming", planet.TerraformingState);
        Assert.True(planet.IsLandable);
        Assert.Equal(2, planet.BiologicalSignals);
        Assert.Equal(new[] { "$Codex_Ent_Stratum_Genus_Name;", "$Codex_Ent_Bacterial_Genus_Name;" }, planet.Genuses);
    }

    [Fact]
    public async Task Requests_the_dump_by_system_address()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, Dump);
        using var client = new SpanshClient(Options, new HttpClient(handler));

        await client.GetSystemDumpAsync(2871051298217, TestContext.Current.CancellationToken);

        Assert.Equal("https://spansh.co.uk/api/dump/2871051298217", handler.Uris[0]!.ToString());
    }

    [Fact]
    public async Task An_unknown_system_is_ok_with_no_value()
    {
        using var client = new SpanshClient(Options, new HttpClient(new RecordingHandler(HttpStatusCode.NotFound, "{}")));

        var result = await client.GetSystemDumpAsync(1, TestContext.Current.CancellationToken);

        Assert.True(result.IsOk);
        Assert.Null(result.Value);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "{}")]
    [InlineData(HttpStatusCode.OK, "[]")]
    [InlineData(HttpStatusCode.OK, "{ \"nope\": 1 }")]
    [InlineData(HttpStatusCode.OK, "not json")]
    public async Task Server_errors_and_unrecognised_shapes_fail_without_throwing(HttpStatusCode status, string body)
    {
        using var client = new SpanshClient(Options, new HttpClient(new RecordingHandler(status, body)));

        var result = await client.GetSystemDumpAsync(1, TestContext.Current.CancellationToken);

        Assert.False(result.IsOk);
        Assert.NotNull(result.Error);
    }
}
