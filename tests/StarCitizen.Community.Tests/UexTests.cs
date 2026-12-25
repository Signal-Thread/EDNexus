using System.Net;
using StarCitizen.Community.Uex;

namespace StarCitizen.Community.Tests;

// The UEX fixtures are hand-written from the field lists on uexcorp.space/api/documentation (commodities_prices,
// commodities_prices_all, commodities_raw_prices, terminals; read December 2026) inside UEX's standard
// {"status","http_code","data"} envelope. Prices are illustrative, not fetched data.
public class UexClientTests
{
    private static (UexClient Client, FakeHandler Handler, ManualClock Clock) Make(Func<HttpRequestMessage, HttpResponseMessage> respond, string? token = null)
    {
        var handler = new FakeHandler(respond);
        var clock = new ManualClock();
        return (new UexClient(token, new HttpClient(handler), new UexClientOptions { TimeProvider = clock }), handler, clock);
    }

    [Fact]
    public void ParsesPricesWithLocations()
    {
        var rows = UexClient.ParsePrices(FakeHandler.Fixture("uex-commodities-prices-quantanium.json"));
        Assert.NotNull(rows);
        Assert.Equal(4, rows.Count);
        var arc = rows[0];
        Assert.Equal(30, arc.IdCommodity);
        Assert.Equal("Quantanium", arc.CommodityName);
        Assert.Equal("QUAN", arc.CommodityCode);
        Assert.Equal(1, arc.IdTerminal);
        Assert.Equal("Admin - ARC-L1", arc.TerminalName);
        Assert.Equal("Stanton", arc.StarSystemName);
        Assert.Equal("ARC-L1 Wide Forest Station", arc.LocationName);
        Assert.Equal(21500, arc.PriceSell);
        Assert.Equal(0, arc.PriceBuy);
        Assert.Equal(2000, arc.ScuSell);
        Assert.Equal(300, arc.ScuSellStock);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1765000000), arc.DateModified);
    }

    [Fact]
    public void PricesAllSkipsRowsWithoutNamesAndAcceptsNumericStrings()
    {
        var rows = UexClient.ParsePrices(FakeHandler.Fixture("uex-commodities-prices-all.json"))!;
        Assert.Equal(11, rows.Count);
        Assert.Equal(2900, rows.Single(r => r.IdTerminal == 3 && r.IdCommodity == 10).PriceSell);
        Assert.All(rows, r => Assert.Null(r.StarSystemName));
    }

    [Fact]
    public async Task RawPricesAndYieldsAreOnePlainDownloadEach()
    {
        var (client, _, _) = Make(r => FakeHandler.Json(r.RequestUri!.AbsolutePath.EndsWith("refineries_yields")
            ? """{"status":"ok","data":[{"commodity_name":"Gold (Ore)","terminal_name":"Refinement Center - ARC-L1","star_system_name":"Stanton","space_station_name":"ARC-L1","value":-3},{"commodity_name":"Iron (Ore)","value":2}]}"""
            : """{"status":"ok","data":[{"id_terminal":241,"price_sell":6599,"commodity_name":"Beryl (Raw)","terminal_name":"MIC-L5"}]}"""));

        Assert.Equal(6599, Assert.Single(await client.GetAllRawCommodityPricesAsync(TestContext.Current.CancellationToken)).PriceSell);
        var y = Assert.Single(await client.GetRefineryYieldsAsync(TestContext.Current.CancellationToken)); // the row without a terminal is dropped
        Assert.Equal(new UexRefineryYield("Gold (Ore)", "Refinement Center - ARC-L1", "Stanton", "ARC-L1", -3), y);
    }

    [Fact]
    public void ParsesTerminals()
    {
        var t = UexClient.ParseTerminals(FakeHandler.Fixture("uex-terminals.json"))!;
        Assert.Equal(2, t.Count);   // the row with a non-numeric id is dropped
        Assert.Equal("ARC-L1", t[0].Nickname);
        Assert.True(t[0].IsRefinery);
        Assert.True(t[0].HasLoadingDock);
        Assert.Equal(32, t[0].MaxContainerSize);
        Assert.Equal("ARC-L1 Wide Forest Station", t[0].SpaceStationName);
        Assert.False(t[1].IsRefinery);
        Assert.True(t[1].HasLoadingDock);
        Assert.Equal(24, t[1].MaxContainerSize);
        Assert.Equal("Area18", t[1].CityName);
    }

    [Fact]
    public void ParsesCommodities()
    {
        const string json = """{"status":"ok","http_code":200,"data":[{"id":30,"name":"Quantanium","code":"QUAN","kind":"Metal","is_raw":0,"is_refined":1,"is_mineral":1,"is_illegal":0,"is_buyable":0,"is_sellable":1},{"id":31,"name":"Quantanium (Raw)","code":"QUAR","is_raw":1}]}""";
        var c = UexClient.ParseCommodities(json)!;
        Assert.Equal(2, c.Count);
        Assert.True(c[0].IsRefined);
        Assert.True(c[0].IsSellable);
        Assert.False(c[0].IsRaw);
        Assert.True(c[1].IsRaw);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>")]
    [InlineData("""{"status":"missing_required_input","http_code":400,"data":null}""")]
    [InlineData("""{"status":"ok","data":"nope"}""")]
    public void BadEnvelopesAreNull(string json) => Assert.Null(UexClient.ParsePrices(json));

    [Fact]
    public async Task CommodityQueryUsesTheRightParameterAndCachesTenMinutes()
    {
        var (client, handler, clock) = Make(_ => FakeHandler.Json(FakeHandler.Fixture("uex-commodities-prices-quantanium.json")));
        var ct = TestContext.Current.CancellationToken;

        var rows = await client.GetCommodityPricesAsync(commodity: "Quantanium", ct: ct);
        Assert.Equal(4, rows.Count);
        var req = Assert.Single(handler.Requests);
        Assert.Equal("https://api.uexcorp.uk/2.0/commodities_prices?commodity_name=Quantanium", req.RequestUri!.AbsoluteUri);
        Assert.Equal("EDNexus", req.Headers.UserAgent.ToString());
        Assert.Null(req.Headers.Authorization);

        clock.Now += TimeSpan.FromMinutes(9);
        Assert.Same(rows, await client.GetCommodityPricesAsync(commodity: "Quantanium", ct: ct));
        Assert.Single(handler.Requests);
        clock.Now += TimeSpan.FromMinutes(2);
        await client.GetCommodityPricesAsync(commodity: "Quantanium", ct: ct);
        Assert.Equal(2, handler.Requests.Count);

        await client.GetCommodityPricesAsync(terminalId: 7, commodity: "LARA", ct: ct);
        Assert.Equal("?id_terminal=7&commodity_code=LARA", handler.Requests[^1].RequestUri!.Query);
        await client.GetCommodityPricesAsync(commodity: "30", ct: ct);
        Assert.Equal("?id_commodity=30", handler.Requests[^1].RequestUri!.Query);
    }

    [Fact]
    public async Task NoFilterMeansNoRequest()
    {
        var (client, handler, _) = Make(_ => throw new InvalidOperationException());
        Assert.Empty(await client.GetCommodityPricesAsync(ct: TestContext.Current.CancellationToken));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task TokenIsSentAsBearerWhenGiven()
    {
        var (client, handler, _) = Make(_ => FakeHandler.Json(FakeHandler.Fixture("uex-terminals.json")), token: "abc123");
        var terminals = await client.GetTerminalsAsync(ct: TestContext.Current.CancellationToken);
        Assert.Equal(2, terminals.Count);
        var req = Assert.Single(handler.Requests);
        Assert.Equal("Bearer abc123", req.Headers.Authorization?.ToString());
        Assert.Equal("https://api.uexcorp.uk/2.0/terminals?type=commodity", req.RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task FailuresAreEmptyAndNotCached()
    {
        var calls = 0;
        var (client, handler, _) = Make(_ => ++calls switch
        {
            1 => throw new HttpRequestException("offline"),
            2 => FakeHandler.Status(HttpStatusCode.InternalServerError),
            3 => FakeHandler.Json("""{"status":"requests_limit_reached","http_code":429}"""),
            _ => FakeHandler.Json(FakeHandler.Fixture("uex-commodities-prices-all.json")),
        });
        var ct = TestContext.Current.CancellationToken;
        Assert.Empty(await client.GetAllCommodityPricesAsync(ct));
        Assert.Empty(await client.GetAllCommodityPricesAsync(ct));
        Assert.Empty(await client.GetAllCommodityPricesAsync(ct));
        Assert.Equal(11, (await client.GetAllCommodityPricesAsync(ct)).Count);
        Assert.Equal(4, handler.Requests.Count);
    }

    [Fact]
    public async Task CallerCancellationPropagates()
    {
        var (client, _, _) = Make(_ => FakeHandler.Json("{}"));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetAllCommodityPricesAsync(cts.Token));
    }

    [Fact]
    public async Task SlowServerTimesOutToEmpty()
    {
        var handler = new SlowHandler();
        var client = new UexClient(null, new HttpClient(handler), new UexClientOptions { Timeout = TimeSpan.FromMilliseconds(50) });
        Assert.Empty(await client.GetAllCommodityPricesAsync(TestContext.Current.CancellationToken));
    }

    private sealed class SlowHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
            return FakeHandler.Json("{}");
        }
    }
}

public class UexTradeAdvisorTests
{
    private static IReadOnlyList<UexCommodityPrice> All => UexClient.ParsePrices(FakeHandler.Fixture("uex-commodities-prices-all.json"))!;

    [Fact]
    public void RanksRoutesByProfitWithinHoldBudgetAndStock()
    {
        var routes = UexTradeAdvisor.BestRoutes(All, cargoScu: 100, budget: 100_000, top: 10);
        Assert.Collection(routes,
            r => { Assert.Equal("Laranite", r.CommodityName); Assert.Equal("TDD - Area18", r.SellTerminal.TerminalName); Assert.Equal(40, r.Scu); Assert.Equal(24_000, r.Profit); Assert.Equal(100_000, r.Investment); },
            r => { Assert.Equal("Agricium", r.CommodityName); Assert.Equal(43, r.Scu); Assert.Equal(19_350, r.Profit); },
            r => { Assert.Equal("Laranite", r.CommodityName); Assert.Equal("Admin - Everus Harbor", r.SellTerminal.TerminalName); Assert.Equal(16_000, r.Profit); },
            r => { Assert.Equal("Medical Supplies", r.CommodityName); Assert.Equal(20, r.Scu); Assert.Equal(10_000, r.Profit); Assert.Equal(500, r.MarginPerScu); });
        // Not listed: Hydrogen (loses money), Gold (buy and sell at the same terminal), Waste (nowhere to buy).
    }

    [Fact]
    public void HoldIsTheLimitWhenMoneyIsNot()
    {
        var best = UexTradeAdvisor.BestRoutes(All, cargoScu: 10, budget: 10_000_000, top: 1).Single();
        Assert.Equal("Laranite", best.CommodityName);
        Assert.Equal(10, best.Scu);
        Assert.Equal(6_000, best.Profit);
    }

    [Theory]
    [InlineData(0, 1000.0, 5)]
    [InlineData(10, 0.0, 5)]
    [InlineData(10, 1000.0, 0)]
    [InlineData(10, 1.0, 5)]   // cannot afford a single SCU of anything
    public void DegenerateInputsGiveNothing(int scu, double budget, int top)
        => Assert.Empty(UexTradeAdvisor.BestRoutes(All, scu, budget, top));

    [Fact]
    public void BestRefinedOreTerminals()
    {
        var rows = UexClient.ParsePrices(FakeHandler.Fixture("uex-commodities-prices-quantanium.json"))!;
        var best = UexTradeAdvisor.BestOreSellTerminals(rows, "quantanium", top: 5, scu: 32);
        Assert.Equal(["Admin - CRU-L1", "Admin - Checkmate", "Admin - ARC-L1"], best.Select(b => b.Price.TerminalName));
        Assert.Equal(22_800 * 32, best[0].Value);
    }

    [Fact]
    public void BestRawOreTerminalsMatchWithoutTheRawSuffix()
    {
        var rows = UexClient.ParsePrices(FakeHandler.Fixture("uex-commodities-raw-prices.json"))!;
        var best = UexTradeAdvisor.BestOreSellTerminals(rows, "Quantanium");
        Assert.Equal(2, best.Count);
        Assert.Equal("Refinery - HUR-L2", best[0].Price.TerminalName);
        Assert.Null(best[0].Value);
        Assert.Single(UexTradeAdvisor.BestOreSellTerminals(rows, "LARR"));
        Assert.Empty(UexTradeAdvisor.BestOreSellTerminals(rows, "Gold"));
    }
}
