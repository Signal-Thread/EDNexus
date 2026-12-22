using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using EDNexus.Core.Ship;
using EDNexus.Core.State;
using EDNexus.Core.Trade;
using EDNexus.Tests.Reporting;
using SignalThread.Elite.Spansh;
using Xunit;

namespace EDNexus.Tests.Trade;

/// <summary>The engine-side trade route adapter (mapping and caching) and the journal-derived starting point.</summary>
public class SpanshTradeRouterTests
{
    private static readonly SpanshClientOptions Options = new()
    {
        SoftwareName = "EDNexus.Tests",
        SoftwareVersion = "1.0.0",
        RoutePollInterval = TimeSpan.Zero,
        TransientRetryDelay = TimeSpan.Zero,
        RoutePollAttempts = 5,
    };

    private const string Submit = """{ "job": "j", "status": "queued" }""";
    private const string OneLeg = """
    { "status": "ok", "result": [
      { "source": { "system": "Sol", "station": "Abraham Lincoln", "distance_to_arrival": 507 },
        "destination": { "system": "Tau Ceti", "station": "Jesogen Port", "distance_to_arrival": 1606, "market_updated_at": 1796961129 },
        "distance": 11.9, "total_profit": 143104, "cumulative_profit": 143104,
        "commodities": [ { "name": "Biowaste", "amount": 256, "profit": 559, "total_profit": 143104,
                           "source_commodity": { "buy_price": 61 }, "destination_commodity": { "sell_price": 620 } } ] } ] }
    """;

    private static TradeRouteRequest Request => new("Sol", "Abraham Lincoln", 128016896, 256, 10_000_000, 3, 30);

    private static (SpanshTradeRouter Router, RecordingHandler Handler) Rig(Func<int, string> respond, IResponseCache? cache = null)
    {
        var handler = new RecordingHandler(n => (HttpStatusCode.OK, respond(n)));
        return (new SpanshTradeRouter(new SpanshClient(Options, new HttpClient(handler)), cache), handler);
    }

    [Fact]
    public async Task Maps_legs_to_engine_types_with_totals()
    {
        var (router, _) = Rig(n => n == 1 ? Submit : OneLeg);

        var result = await router.PlotAsync(Request, TestContext.Current.CancellationToken);

        Assert.True(result.IsOk);
        var leg = Assert.Single(result.Plan!.Legs);
        Assert.Equal("Abraham Lincoln", leg.From.Station);
        Assert.Equal("Jesogen Port", leg.To.Station);
        var cargo = Assert.Single(leg.Cargo);
        Assert.Equal(("Biowaste", 256, 61, 620, 559, 143104L), (cargo.Commodity, cargo.Tons, cargo.BuyPrice, cargo.SellPrice, cargo.ProfitPerTon, cargo.Profit));
        Assert.Equal(143104, result.Plan.TotalProfit);
        Assert.Equal(11.9, result.Plan.TotalDistanceLy);
    }

    [Fact]
    public async Task A_plotted_route_is_served_from_cache_the_second_time()
    {
        var cache = new InMemoryCache();
        var (router, handler) = Rig(n => n == 1 ? Submit : OneLeg, cache);

        await router.PlotAsync(Request, TestContext.Current.CancellationToken);
        var again = await router.PlotAsync(Request, TestContext.Current.CancellationToken);

        Assert.Equal(2, handler.CallCount);   // one submit + one poll, nothing for the second plot
        Assert.Equal("Jesogen Port", again.Plan!.Legs[0].To.Station);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1796961129), again.Plan.Legs[0].To.MarketUpdated);
    }

    [Fact]
    public async Task Failures_and_empty_routes_are_not_cached()
    {
        var cache = new InMemoryCache();
        var (failing, _) = Rig(_ => """{"error":"Could not find station"}""", cache);
        var (empty, _) = Rig(n => n == 1 ? Submit : """{ "status": "ok", "result": [] }""", cache);

        var failed = await failing.PlotAsync(Request, TestContext.Current.CancellationToken);
        var none = await empty.PlotAsync(Request, TestContext.Current.CancellationToken);

        Assert.False(failed.IsOk);
        Assert.True(none.IsOk);
        Assert.Empty(none.Plan!.Legs);
        Assert.Empty(cache.Keys);
    }

    [Fact]
    public async Task Different_wallets_and_filters_never_share_a_cache_entry()
    {
        var cache = new InMemoryCache();
        var (router, _) = Rig(n => n % 2 == 1 ? Submit : OneLeg, cache);

        await router.PlotAsync(Request, TestContext.Current.CancellationToken);
        await router.PlotAsync(Request with { Capital = 20_000_000 }, TestContext.Current.CancellationToken);
        await router.PlotAsync(Request with { RequiresLargePad = true }, TestContext.Current.CancellationToken);
        await router.PlotAsync(Request with { MarketId = null }, TestContext.Current.CancellationToken);   // by name instead of by id

        Assert.Equal(4, cache.Keys.Count);
    }

    [Fact]
    public void The_start_comes_from_the_docked_station_the_cargo_rack_the_balance_and_the_ship()
    {
        var state = new CommanderState
        {
            StarSystem = "Sol", Docked = true, StationName = "Abraham Lincoln", MarketId = 128016896,
            Balance = 12_345_678, Ship = "anaconda",
            Fsd = new ShipFsdProfile(0, 0, 0, 0, 0, 0, 0, 0, CargoCapacity: 256),
        };

        var start = TradeRouteStart.FromState(state);

        Assert.Equal(("Sol", "Abraham Lincoln", 128016896L, 256, 12_345_678L, true),
            (start.System, start.Station, start.MarketId, start.CargoCapacity, start.Capital, start.NeedsLargePad));
    }

    [Fact]
    public void Undocked_there_is_no_starting_station_and_unknowns_stay_unknown()
    {
        var state = new CommanderState { StarSystem = "Sol", Docked = false, StationName = "Abraham Lincoln", MarketId = 128016896, Ship = "testbuggy" };

        var start = TradeRouteStart.FromState(state);

        Assert.Equal("Sol", start.System);
        Assert.Null(start.Station);
        Assert.Null(start.MarketId);
        Assert.Equal(0, start.CargoCapacity);   // no Loadout seen
        Assert.Null(start.NeedsLargePad);       // an SRV is not a ship
    }

    [Theory]
    [InlineData("anaconda", true)]
    [InlineData("Cutter", true)]
    [InlineData("type9_military", true)]
    [InlineData("python", false)]
    [InlineData("type8", false)]
    [InlineData("sidewinder", false)]
    public void Ships_know_their_landing_pad_size(string symbol, bool large)
        => Assert.Equal(large, ShipCatalog.NeedsLargePad(symbol));

    [Fact]
    public void An_unknown_ship_has_no_pad_size()
    {
        Assert.Null(ShipCatalog.NeedsLargePad("some_future_ship"));
        Assert.Null(ShipCatalog.NeedsLargePad(null));
    }

    private sealed class InMemoryCache : IResponseCache
    {
        private readonly Dictionary<string, string> _store = new();
        public IReadOnlyCollection<string> Keys => _store.Keys;
        public string? Get(string key) => _store.TryGetValue(key, out var v) ? v : null;
        public void Put(string key, string body) => _store[key] = body;
    }
}
