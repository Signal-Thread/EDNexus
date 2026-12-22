using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using EDNexus.Tests.Reporting;   // shared RecordingHandler test double
using SignalThread.Elite.Spansh;
using Xunit;

namespace EDNexus.Tests.Trade;

/// <summary>Canned-response tests for Spansh's trade router (trade/route), shaped on a live reply from December 2026.</summary>
public class SpanshTradeRouteClientTests
{
    private static SpanshClientOptions Options(int attempts = 10) => new()
    {
        SoftwareName = "EDNexus.Tests",
        SoftwareVersion = "1.0.0",
        RoutePollInterval = TimeSpan.Zero,
        TransientRetryDelay = TimeSpan.Zero,
        RoutePollAttempts = attempts,
    };

    private const string Submit = """{ "job": "job-7", "status": "queued" }""";
    private const string Queued = """{ "status": "queued" }""";

    // Trimmed from a real trade/route result: two legs, the second carrying two commodities.
    private const string Ready = """
    { "job": "job-7", "state": "completed", "status": "ok", "result": [
      { "commodities": [
          { "amount": 256, "name": "Biowaste", "profit": 559, "total_profit": 143104,
            "source_commodity": { "buy_price": 61, "demand": 1, "sell_price": 36, "supply": 78658 },
            "destination_commodity": { "buy_price": 0, "demand": 64424, "sell_price": 620, "supply": 0 } } ],
        "cumulative_profit": 143104,
        "destination": { "distance_to_arrival": 1606, "market_id": 128982795, "market_updated_at": 1796961129,
                         "station": "Jesogen Port", "system": "Tau Ceti", "system_id64": 3107509506770 },
        "distance": 11.9370500569655,
        "source": { "distance_to_arrival": 507, "market_id": 128016896, "market_updated_at": 1796961612,
                    "station": "Abraham Lincoln", "system": "Sol", "system_id64": 10477373803 },
        "total_profit": 143104 },
      { "commodities": [
          { "amount": 100, "name": "Gold", "profit": 4000, "total_profit": 400000,
            "source_commodity": { "buy_price": 45000, "supply": 900 },
            "destination_commodity": { "sell_price": 49000, "demand": 3000 } },
          { "amount": 156, "name": "Silver", "profit": 1000, "total_profit": 156000,
            "source_commodity": { "buy_price": 4000, "supply": 5000 },
            "destination_commodity": { "sell_price": 5000, "demand": 8000 } } ],
        "cumulative_profit": 699104,
        "destination": { "distance_to_arrival": 90, "market_id": 3, "station": "Hub", "system": "Ross 154" },
        "distance": 9.5,
        "source": { "distance_to_arrival": 1606, "market_id": 128982795, "station": "Jesogen Port", "system": "Tau Ceti" },
        "total_profit": 556000 }
    ] }
    """;

    private static SpanshTradeRouteQuery ByMarket => new() { StartingMarketId = 128016896, StartingCapital = 10_000_000, MaxCargo = 256, MaxHops = 3 };

    [Fact]
    public async Task Submits_then_polls_and_parses_legs_and_commodities()
    {
        var handler = new RecordingHandler(n => (HttpStatusCode.OK, n switch { 1 => Submit, 2 => Queued, _ => Ready }));
        using var client = new SpanshClient(Options(), new HttpClient(handler));

        var result = await client.PlotTradeRouteAsync(ByMarket, TestContext.Current.CancellationToken);

        Assert.True(result.IsOk, result.Error);
        Assert.Equal(2, result.Legs.Count);
        var first = result.Legs[0];
        Assert.Equal("Sol", first.Source.System);
        Assert.Equal("Abraham Lincoln", first.Source.Station);
        Assert.Equal(128016896, first.Source.MarketId);
        Assert.Equal("Tau Ceti", first.Destination.System);
        Assert.Equal(1606, first.Destination.DistanceToArrivalLs);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1796961129), first.Destination.MarketUpdated);
        Assert.Equal(11.937, first.DistanceLy, 3);
        Assert.Equal(143104, first.TotalProfit);

        var bio = Assert.Single(first.Commodities);
        Assert.Equal("Biowaste", bio.Name);
        Assert.Equal(256, bio.Amount);
        Assert.Equal(61, bio.BuyPrice);     // the source's buy price, not its sell price
        Assert.Equal(620, bio.SellPrice);   // the destination's sell price
        Assert.Equal(78658, bio.Supply);
        Assert.Equal(64424, bio.Demand);
        Assert.Equal(559, bio.ProfitPerTon);

        Assert.Equal(2, result.Legs[1].Commodities.Count);
        Assert.Equal(699104, result.Legs[1].CumulativeProfit);
        Assert.Null(result.Legs[1].Destination.MarketUpdated);   // missing timestamp degrades to unknown
        Assert.Contains("/trade/route", handler.Uris[0]!.ToString());
        Assert.Contains("/results/job-7", handler.Uris[1]!.ToString());
    }

    [Fact]
    public async Task A_market_id_start_sends_the_id_and_not_the_names()
    {
        var handler = new RecordingHandler(n => (HttpStatusCode.OK, n == 1 ? Submit : Ready));
        using var client = new SpanshClient(Options(), new HttpClient(handler));

        await client.PlotTradeRouteAsync(new SpanshTradeRouteQuery
        {
            StartingMarketId = 128016896, System = "Sol", Station = "Abraham Lincoln",
            StartingCapital = 2_500_000, MaxCargo = 64, MaxHops = 4, MaxHopDistanceLy = 22.5,
            MaxStationDistanceLs = 3000, MaxPriceAge = TimeSpan.FromHours(12),
            RequiresLargePad = true, AllowPlanetary = true, Unique = true,
        }, TestContext.Current.CancellationToken);

        var form = handler.Bodies[0];
        Assert.Contains("starting_market_id=128016896", form);
        Assert.DoesNotContain("system=", form);
        Assert.DoesNotContain("station=", form);
        Assert.Contains("starting_capital=2500000", form);
        Assert.Contains("max_cargo=64", form);
        Assert.Contains("max_hops=4", form);
        Assert.Contains("max_hop_distance=22.5", form);
        Assert.Contains("max_system_distance=3000", form);
        Assert.Contains("max_price_age=43200", form);
        Assert.Contains("requires_large_pad=1", form);
        Assert.Contains("allow_planetary=1", form);
        Assert.Contains("allow_player_owned=0", form);
        Assert.Contains("allow_prohibited=0", form);
        Assert.Contains("permit=0", form);
        Assert.Contains("unique=1", form);
    }

    [Fact]
    public async Task Without_a_market_id_the_system_and_station_names_are_sent()
    {
        var handler = new RecordingHandler(n => (HttpStatusCode.OK, n == 1 ? Submit : Ready));
        using var client = new SpanshClient(Options(), new HttpClient(handler));

        await client.PlotTradeRouteAsync(new SpanshTradeRouteQuery { System = " Sol ", Station = "Abraham Lincoln", StartingCapital = 1, MaxCargo = 1 }, TestContext.Current.CancellationToken);

        Assert.Contains("system=Sol&", handler.Bodies[0]);
        Assert.Contains("station=Abraham+Lincoln", handler.Bodies[0]);
        Assert.DoesNotContain("starting_market_id", handler.Bodies[0]);
    }

    [Theory]
    [InlineData(null, null, null, 256, 1000L, 3, 30.0)]          // no start at all
    [InlineData(null, "Sol", null, 256, 1000L, 3, 30.0)]         // a system without a station
    [InlineData(128L, null, null, 0, 1000L, 3, 30.0)]            // no cargo space
    [InlineData(128L, null, null, 256, 0L, 3, 30.0)]             // no credits
    [InlineData(128L, null, null, 256, 1000L, 0, 30.0)]          // no hops
    [InlineData(128L, null, null, 256, 1000L, 3, double.NaN)]    // nonsense hop distance
    public async Task Invalid_input_fails_without_a_network_call(long? market, string? system, string? station, int cargo, long capital, int hops, double hopLy)
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, Submit);
        using var client = new SpanshClient(Options(), new HttpClient(handler));

        var result = await client.PlotTradeRouteAsync(new SpanshTradeRouteQuery
        {
            StartingMarketId = market, System = system, Station = station,
            MaxCargo = cargo, StartingCapital = capital, MaxHops = hops, MaxHopDistanceLy = hopLy,
        }, TestContext.Current.CancellationToken);

        Assert.False(result.IsOk);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task Spansh_refusing_the_request_reports_its_own_reason()
    {
        // What Spansh really answers for a station it can't resolve.
        var handler = new RecordingHandler(HttpStatusCode.BadRequest, """{"error":"Could not find station"}""");
        using var client = new SpanshClient(Options(), new HttpClient(handler));

        var result = await client.PlotTradeRouteAsync(new SpanshTradeRouteQuery { System = "Sol", Station = "Nowhere", StartingCapital = 1, MaxCargo = 1 }, TestContext.Current.CancellationToken);

        Assert.False(result.IsOk);
        Assert.Equal("HTTP 400: Could not find station", result.Error);
        Assert.Equal(1, handler.CallCount);   // a 400 is final: no retry, no poll
    }

    [Fact]
    public async Task A_refusal_without_a_json_body_reports_just_the_status()
    {
        var handler = new RecordingHandler(HttpStatusCode.BadRequest, "<html>bad</html>");
        using var client = new SpanshClient(Options(), new HttpClient(handler));

        var result = await client.PlotTradeRouteAsync(ByMarket, TestContext.Current.CancellationToken);

        Assert.Equal("HTTP 400", result.Error);
    }

    [Fact]
    public async Task A_huge_error_message_is_truncated()
    {
        var handler = new RecordingHandler(HttpStatusCode.BadRequest, $$"""{"error":"{{new string('x', 5000)}}"}""");
        using var client = new SpanshClient(Options(), new HttpClient(handler));

        var result = await client.PlotTradeRouteAsync(ByMarket, TestContext.Current.CancellationToken);

        Assert.True(result.Error!.Length < 300);
    }

    [Fact]
    public async Task An_empty_result_is_a_successful_route_with_no_legs()
    {
        var handler = new RecordingHandler(n => (HttpStatusCode.OK, n == 1 ? Submit : """{ "status": "ok", "result": [] }"""));
        using var client = new SpanshClient(Options(), new HttpClient(handler));

        var result = await client.PlotTradeRouteAsync(ByMarket, TestContext.Current.CancellationToken);

        Assert.True(result.IsOk);
        Assert.Empty(result.Legs);
    }

    [Fact]
    public async Task An_unrecognised_result_shape_is_a_failure_not_an_empty_route()
    {
        var handler = new RecordingHandler(n => (HttpStatusCode.OK, n == 1 ? Submit : """{ "status": "ok", "result": { "legs": [] } }"""));
        using var client = new SpanshClient(Options(), new HttpClient(handler));

        var result = await client.PlotTradeRouteAsync(ByMarket, TestContext.Current.CancellationToken);

        Assert.False(result.IsOk);
        Assert.Equal("unrecognised result shape", result.Error);
    }

    [Fact]
    public async Task A_leg_missing_an_end_or_with_junk_fields_is_skipped_or_degraded_not_thrown()
    {
        const string body = """
        { "status": "ok", "result": [
          { "source": { "system": "Sol" }, "destination": { "system": "Tau Ceti", "station": "Jesogen Port" } },
          "not a leg",
          { "source": { "system": "Sol", "station": "Abraham Lincoln", "market_updated_at": 99999999999999 },
            "destination": { "system": "Tau Ceti", "station": "Jesogen Port", "market_updated_at": "yesterday" },
            "commodities": [ 7, { "name": "Gold", "amount": "lots" } ], "distance": "far" }
        ] }
        """;
        var handler = new RecordingHandler(n => (HttpStatusCode.OK, n == 1 ? Submit : body));
        using var client = new SpanshClient(Options(), new HttpClient(handler));

        var result = await client.PlotTradeRouteAsync(ByMarket, TestContext.Current.CancellationToken);

        Assert.True(result.IsOk);
        var leg = Assert.Single(result.Legs);              // the station-less leg and the string are dropped
        Assert.Null(leg.Source.MarketUpdated);              // out-of-range timestamp
        Assert.Null(leg.Destination.MarketUpdated);         // non-numeric timestamp
        Assert.Equal(0, leg.DistanceLy);
        var gold = Assert.Single(leg.Commodities);
        Assert.Equal(0, gold.Amount);
    }

    [Fact]
    public async Task A_job_error_status_is_reported()
    {
        var handler = new RecordingHandler(n => (HttpStatusCode.OK, n == 1 ? Submit : """{ "status": "error", "error": "No route found" }"""));
        using var client = new SpanshClient(Options(), new HttpClient(handler));

        var result = await client.PlotTradeRouteAsync(ByMarket, TestContext.Current.CancellationToken);

        Assert.False(result.IsOk);
        Assert.Equal("No route found", result.Error);
    }
}
