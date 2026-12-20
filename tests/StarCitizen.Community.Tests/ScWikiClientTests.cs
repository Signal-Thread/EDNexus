using System.Net;
using StarCitizen.Community.Wiki;

namespace StarCitizen.Community.Tests;

// The wiki fixtures are hand-written from the OpenAPI annotations in StarCitizenWiki/API
// (VehicleController.php / VehicleResource.php); the numbers are illustrative, not fetched data.
public class ScWikiClientTests
{
    private static (ScWikiClient Client, FakeHandler Handler, ManualClock Clock) Make(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new FakeHandler(respond);
        var clock = new ManualClock();
        var client = new ScWikiClient(new HttpClient(handler), new ScWikiClientOptions { TimeProvider = clock });
        return (client, handler, clock);
    }

    [Fact]
    public void ParsesTheShowResponse()
    {
        var s = ScWikiClient.ParseVehicleResponse(FakeHandler.Fixture("wiki-vehicle-cutlass-black.json"));
        Assert.NotNull(s);
        Assert.Equal("Cutlass Black", s.Name);
        Assert.Equal("DRAK_Cutlass_Black", s.ClassName);
        Assert.Equal("Drake Interplanetary", s.Manufacturer);
        Assert.Equal("DRAK", s.ManufacturerCode);
        Assert.Equal("Combat", s.Career);
        Assert.Equal("Medium Fighter", s.Role);
        Assert.Equal("Medium Freight", s.Focus);
        Assert.Equal(3, s.SizeClass);
        Assert.Equal("medium", s.Size);
        Assert.Equal(1, s.CrewMin);
        Assert.Equal(3, s.CrewMax);
        Assert.Equal(46, s.CargoScu);
        Assert.Equal(215, s.ScmSpeed);
        Assert.Equal(1150, s.MaxSpeed);
        Assert.Equal(2.5, s.QuantumFuelCapacity);
        Assert.Equal(12.6, s.HydrogenFuelCapacity);
        Assert.Equal(7800, s.ShieldHp);
        Assert.Equal(18800, s.HullHp);
        Assert.Equal(1385000, s.PriceAuec);   // the cheaper of the two listed purchase prices
        Assert.Equal(110, s.MsrpUsd);
        Assert.Equal("https://robertsspaceindustries.com/pledge/ships/drake-cutlass/Cutlass-Black", s.PledgeUrl);
        Assert.Equal("4.4.0-LIVE.11111111", s.GameVersion);
        Assert.Equal(9200, s.IrEmission);
        Assert.Equal(25000, s.EmIdle);
        Assert.Equal(47000, s.EmMax);
        Assert.Equal(9800, s.CrossSection);   // no cross_section_max: the largest of length / width / height
        Assert.Equal(5200, s.ArmorHp);
        Assert.Equal(4, s.GunCount);
        Assert.Equal(8, s.MissileCount);
    }

    [Fact]
    public void ParsesSearchResultsWithTranslationObjectsAndRelativePledgeUrl()
    {
        var list = ScWikiClient.ParseVehicleList(FakeHandler.Fixture("wiki-vehicle-search.json"));
        Assert.Equal(2, list.Count);
        var black = list[1];
        Assert.Equal(46, black.CargoScu);   // numeric string accepted
        Assert.Equal(7800, black.ShieldHp); // deprecated shield_hp fallback
        Assert.Equal("Medium Freight", black.Focus);
        Assert.Equal("medium", black.Size);
        Assert.Equal("https://robertsspaceindustries.com/pledge/ships/drake-cutlass/Cutlass-Black", black.PledgeUrl);
        Assert.Null(black.PriceAuec);
        Assert.Null(list[0].PledgeUrl);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"data\": {\"health\": 5}}")]
    [InlineData("{\"data\": 42}")]
    [InlineData("[]")]
    public void JunkIsNull(string json) => Assert.Null(ScWikiClient.ParseVehicleResponse(json));

    [Fact]
    public async Task ShowRouteHitIsCachedFor24Hours()
    {
        var (client, handler, clock) = Make(_ => FakeHandler.Json(FakeHandler.Fixture("wiki-vehicle-cutlass-black.json")));
        var ct = TestContext.Current.CancellationToken;

        var first = await client.GetVehicleAsync("DRAK_Cutlass_Black", ct);
        Assert.Equal("Cutlass Black", first?.Name);
        var req = Assert.Single(handler.Requests);
        Assert.Equal("/api/vehicles/DRAK_Cutlass_Black", req.RequestUri!.AbsolutePath);
        Assert.Contains("locale=en_EN", req.RequestUri.Query);
        Assert.Equal("EDNexus", req.Headers.UserAgent.ToString());

        clock.Now += TimeSpan.FromHours(23);
        Assert.Same(first, await client.GetVehicleAsync("drak_cutlass_black", ct));
        Assert.Single(handler.Requests);

        clock.Now += TimeSpan.FromHours(2);
        await client.GetVehicleAsync("DRAK_Cutlass_Black", ct);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task ClassNameFallsBackToNameSearch()
    {
        var (client, handler, _) = Make(req =>
        {
            var url = req.RequestUri!;
            if (url.AbsolutePath.StartsWith("/api/vehicles/", StringComparison.Ordinal)) return FakeHandler.Status(HttpStatusCode.NotFound);
            var query = Uri.UnescapeDataString(url.Query);
            // Pretend the class name itself finds nothing; the display-name guess finds the list.
            return query.Contains("filter[query]=Cutlass Black", StringComparison.Ordinal)
                ? FakeHandler.Json(FakeHandler.Fixture("wiki-vehicle-search.json"))
                : FakeHandler.Json("{\"data\": [], \"meta\": {\"total\": 0}}");
        });

        var s = await client.GetVehicleAsync("DRAK_Cutlass_Black", TestContext.Current.CancellationToken);
        Assert.NotNull(s);
        Assert.Equal("DRAK_Cutlass_Black", s.ClassName);   // the exact class match, not the BIS edition listed first
        Assert.Equal(3, handler.Requests.Count);           // show, search(class), search(guess)
    }

    [Fact]
    public async Task NameSearchPrefersTheClosestName()
    {
        var (client, _, _) = Make(req => req.RequestUri!.AbsolutePath == "/api/vehicles"
            ? FakeHandler.Json(FakeHandler.Fixture("wiki-vehicle-search.json"))
            : FakeHandler.Status(HttpStatusCode.NotFound));
        var s = await client.GetVehicleAsync("cutlass", TestContext.Current.CancellationToken);
        Assert.Equal("Cutlass Black", s?.Name);
    }

    [Fact]
    public async Task FailuresReturnNullAndAreNotCached()
    {
        var calls = 0;
        var (client, handler, _) = Make(_ =>
        {
            calls++;
            return calls == 1 ? throw new HttpRequestException("offline") : FakeHandler.Json(FakeHandler.Fixture("wiki-vehicle-cutlass-black.json"));
        });
        var ct = TestContext.Current.CancellationToken;
        Assert.Null(await client.GetVehicleAsync("Cutlass Black", ct));
        Assert.Single(handler.Requests);   // unreachable: no follow-up searches
        Assert.NotNull(await client.GetVehicleAsync("Cutlass Black", ct));
    }

    [Fact]
    public async Task ServerErrorDoesNotTriggerSearches()
    {
        var (client, handler, _) = Make(_ => FakeHandler.Status(HttpStatusCode.TooManyRequests));
        Assert.Null(await client.GetVehicleAsync("Cutlass Black", TestContext.Current.CancellationToken));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task BlankInputMakesNoRequest()
    {
        var (client, handler, _) = Make(_ => throw new InvalidOperationException());
        Assert.Null(await client.GetVehicleAsync("  ", TestContext.Current.CancellationToken));
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("DRAK_Cutlass_Black", "Cutlass Black")]
    [InlineData("ANVL_Hornet_F7C_Mk2", "Hornet F7C Mk2")]
    [InlineData("Cutlass Black", null)]
    public void GuessesDisplayNames(string input, string? expected) => Assert.Equal(expected, ScWikiClient.GuessDisplayName(input));
}
