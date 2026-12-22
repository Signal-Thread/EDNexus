using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using EDNexus.Core.Exploration;
using EDNexus.Core.Trade;
using EDNexus.Tests.Reporting;   // shared RecordingHandler test double
using SignalThread.Elite.Spansh;
using Xunit;

namespace EDNexus.Tests.Exploration;

public class SpanshSystemBodySourceTests
{
    private const string Dump = """
    { "system": { "id64": 42, "name": "Nervi", "bodyCount": 5, "bodies": [
        { "bodyId": 0, "name": "Nervi", "type": "Star", "subType": "G (White-Yellow) Star", "spectralClass": "G2", "solarMasses": 0.98 },
        { "bodyId": 1, "name": "Nervi B", "type": "Star", "subType": "White Dwarf (DA) Star", "spectralClass": "DA4", "solarMasses": 0.6 },
        { "bodyId": 2, "name": "Nervi C", "type": "Star", "subType": "Neutron Star", "solarMasses": 1.4 },
        { "bodyId": 3, "name": "Nervi D", "type": "Star", "subType": "Black Hole", "solarMasses": 7 },
        { "bodyId": 12, "name": "Nervi 2 a", "type": "Planet", "subType": "High metal content world",
          "distanceToArrival": 412.7, "earthMasses": 0.21, "gravity": 0.3, "surfaceTemperature": 220.5,
          "atmosphereType": "Thin Carbon dioxide", "terraformingState": "Candidate for terraforming", "isLandable": true,
          "signals": { "signals": { "$SAA_SignalType_Biological;": 2 }, "genuses": ["$Codex_Ent_Stratum_Genus_Name;"] } }
    ] } }
    """;

    private static (SpanshSystemBodySource Source, RecordingHandler Handler) New(HttpStatusCode status = HttpStatusCode.OK, string body = Dump)
    {
        var handler = new RecordingHandler(status, body);
        var client = new SpanshClient(
            new SpanshClientOptions { SoftwareName = "t", SoftwareVersion = "1", TransientRetryDelay = TimeSpan.Zero },
            new HttpClient(handler));
        return (new SpanshSystemBodySource(client, new InMemoryCache()), handler);
    }

    [Fact]
    public async Task Maps_stars_to_journal_star_types_and_keeps_planet_physics()
    {
        var (source, _) = New();

        var system = await source.GetAsync(42, CancellationToken.None);

        Assert.NotNull(system);
        Assert.Equal(5, system!.BodyCount);
        Assert.Equal(new[] { "G", "DA", "N", "H" }, system.Bodies.Where(b => b.IsStar).Select(b => b.StarType));

        var planet = system.Bodies.Single(b => !b.IsStar);
        Assert.Equal(12, planet.BodyId);
        Assert.Equal("High metal content world", planet.PlanetClass);
        Assert.Equal(0.21, planet.MassEm);
        Assert.Equal(0.3, planet.GravityG);
        Assert.Equal("Thin Carbon dioxide", planet.Atmosphere);
        Assert.Equal("Candidate for terraforming", planet.TerraformState);
        Assert.True(planet.Landable);
        Assert.Equal(2, planet.BioSignals);
        Assert.Equal(new[] { "$Codex_Ent_Stratum_Genus_Name;" }, planet.GenusSymbols);
    }

    [Fact]
    public async Task A_second_lookup_of_the_same_system_comes_from_the_cache()
    {
        var (source, handler) = New();

        await source.GetAsync(42, CancellationToken.None);
        var again = await source.GetAsync(42, CancellationToken.None);

        Assert.Equal(1, handler.CallCount);
        Assert.Equal(5, again!.Bodies.Count);
    }

    [Fact]
    public async Task An_unknown_system_is_null_and_not_cached()
    {
        var (source, handler) = New(HttpStatusCode.NotFound, "{}");

        Assert.Null(await source.GetAsync(42, CancellationToken.None));
        Assert.Null(await source.GetAsync(42, CancellationToken.None));
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task A_failed_lookup_throws_so_the_card_can_say_so()
    {
        var (source, _) = New(HttpStatusCode.InternalServerError, "{}");

        await Assert.ThrowsAsync<InvalidOperationException>(() => source.GetAsync(42, CancellationToken.None));
    }

    private sealed class InMemoryCache : IResponseCache
    {
        private readonly Dictionary<string, string> _store = new();
        public string? Get(string key) => _store.TryGetValue(key, out var v) ? v : null;
        public void Put(string key, string body) => _store[key] = body;
    }

    [Fact]
    public async Task Only_stars_and_planets_become_bodies()
    {
        const string withBarycentre = """
        { "system": { "id64": 42, "name": "Nervi", "bodyCount": 2, "bodies": [
            { "bodyId": 0, "name": "Nervi", "type": "Star", "subType": "G (White-Yellow) Star", "solarMasses": 0.98 },
            { "bodyId": 1, "name": "Nervi AB", "type": "Barycentre" },
            { "bodyId": 12, "name": "Nervi 2 a", "type": "Planet", "subType": "Icy body" }
        ] } }
        """;
        var (source, _) = New(body: withBarycentre);

        var system = await source.GetAsync(42, CancellationToken.None);

        Assert.Equal(new[] { "Nervi", "Nervi 2 a" }, system!.Bodies.Select(b => b.Name));
    }
}

