using StarCitizen.Community.Uex;

namespace StarCitizen.Community.Tests;

public class UexRoutePlannerTests
{
    private static UexTerminal At(int id, string station, string system = "Stanton", string planet = "Hurston")
        => new(id, "Admin - " + station, null, null, "commodity", system, planet, null, station, null, null, false, true, 32);

    private static UexCommodityPrice Buy(int commodity, int terminal, double price, double? stock = null)
        => new(commodity, "C" + commodity, null, terminal, "T" + terminal, null, null, null, price, 0, stock, null, null, null);

    private static UexCommodityPrice Sell(int commodity, int terminal, double price, double? demand = null)
        => new(commodity, "C" + commodity, null, terminal, "T" + terminal, null, null, null, 0, price, null, null, demand, null);

    private static readonly UexTerminal[] Stops = [At(1, "Alpha"), At(2, "Beta"), At(3, "Gamma"), At(4, "Delta")];

    // Alpha -> Beta is a poor trade, Beta <-> Gamma a rich loop.
    private static readonly UexCommodityPrice[] Prices =
    [
        Buy(1, 1, 100), Sell(1, 2, 150),
        Buy(2, 2, 100), Sell(2, 3, 300),
        Buy(3, 3, 100), Sell(3, 2, 280),
    ];

    private static UexRouteRequest From(params string[] location) => new(100, 1_000_000) { Location = location };

    private static UexRoutePlan? Plan(IEnumerable<UexCommodityPrice> prices, IEnumerable<UexTerminal> terminals, UexRouteRequest request)
        => UexRoutePlanner.Plan(prices, terminals, request, TestContext.Current.CancellationToken);

    private static string Shape(IEnumerable<UexRouteLeg> legs) => string.Join(" ", legs.Select(l => $"{l.From.Id}>{l.To.Id}:{l.CommodityName ?? "-"}"));

    [Fact]
    public void Starts_at_the_players_market_and_leads_into_the_loop()
    {
        var plan = Plan(Prices, Stops, From("Stanton", "Hurston", "Alpha"))!;
        Assert.Equal(1, plan.Origin!.Id);
        Assert.Null(plan.TravelTo);
        Assert.Equal("1>2:C1", Shape(plan.LeadIn));
        Assert.Equal("2>3:C2 3>2:C3", Shape(plan.Loop));
        Assert.Equal(5_000, plan.LeadInProfit);
        Assert.Equal(38_000, plan.LoopProfit);
    }

    [Fact]
    public void In_space_the_route_starts_with_a_jump_to_the_pick_up()
    {
        var plan = Plan(Prices, Stops, From("Stanton", "Hurston"))!;
        Assert.Null(plan.Origin);
        Assert.Equal(2, plan.TravelTo!.Id);
        Assert.Empty(plan.LeadIn);
        Assert.Equal("2>3:C2 3>2:C3", Shape(plan.Loop));
    }

    [Fact]
    public void A_market_with_nothing_worth_carrying_also_starts_with_a_jump()
    {
        var plan = Plan(Prices, Stops, From("Stanton", "Delta"))!;
        Assert.Equal(4, plan.Origin!.Id);
        Assert.Equal(2, plan.TravelTo!.Id);
    }

    [Fact]
    public void A_loop_without_return_cargo_flies_back_empty()
    {
        var plan = Plan([Buy(1, 1, 100), Sell(1, 2, 150)], Stops, From("Stanton", "Alpha"))!;
        Assert.Equal("1>2:C1 2>1:-", Shape(plan.Loop));
        Assert.Equal(5_000, plan.LoopProfit);
    }

    [Fact]
    public void Three_stop_loops_are_found_and_respect_the_trip_limit()
    {
        UexCommodityPrice[] ring = [Buy(1, 1, 100), Sell(1, 2, 300), Buy(2, 2, 100), Sell(2, 3, 300), Buy(3, 3, 100), Sell(3, 1, 300)];
        Assert.Equal("1>2:C1 2>3:C2 3>1:C3", Shape(Plan(ring, Stops, From("Stanton", "Alpha"))!.Loop));
        Assert.Equal("1>2:C1 2>1:-", Shape(Plan(ring, Stops, From("Stanton", "Alpha") with { MaxLegs = 2 })!.Loop));
    }

    [Fact]
    public void Earnings_pay_for_the_next_load_and_stock_and_demand_limit_it()
    {
        var plan = Plan([Buy(1, 1, 100), Sell(1, 2, 200), Buy(2, 2, 100), Sell(2, 1, 200)], Stops,
            From("Stanton", "Alpha") with { Budget = 1_000 })!;
        Assert.Equal([10, 20], plan.Loop.Select(l => l.Scu));

        plan = Plan([Buy(1, 1, 100, stock: 30), Sell(1, 2, 200), Buy(2, 2, 100), Sell(2, 1, 200, demand: 7)], Stops, From("Stanton", "Alpha"))!;
        Assert.Equal([30, 7], plan.Loop.Select(l => l.Scu));
    }

    [Fact]
    public void Excluded_goods_unavailable_terminals_and_other_systems_are_left_out()
    {
        Assert.Null(Plan([Buy(1, 1, 100), Sell(1, 2, 150)], Stops, From() with { ExcludedCommodities = new HashSet<int> { 1 } }));
        Assert.Null(Plan([Buy(1, 1, 100), Sell(1, 2, 150)], [Stops[0], Stops[1] with { IsAvailable = false }], From()));

        UexTerminal[] two = [Stops[0], At(2, "Beta", "Pyro", "Monox")];
        Assert.Null(Plan([Buy(1, 1, 100), Sell(1, 2, 150)], two, From("Stanton", "Alpha")));
        Assert.NotNull(Plan([Buy(1, 1, 100), Sell(1, 2, 150)], two, From("Stanton", "Alpha") with { StayInSystem = false }));
        // A jump first stays in the player's system too.
        Assert.Null(Plan(Prices, Stops.Select(s => s with { StarSystemName = "Pyro" }).Append(At(9, "Nine")), From("Stanton")));
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(10, 0)]
    [InlineData(10, 50)]   // not even one SCU
    public void Nothing_to_plan_is_null(int scu, double budget) => Assert.Null(Plan(Prices, Stops, new UexRouteRequest(scu, budget)));

    [Fact]
    public void Places_match_by_whole_words_and_by_system()
    {
        UexTerminal[] t =
        [
            At(1, "ARC-L1 Wide Forest Station"), At(2, "ARC-L10 Other Station"), At(3, "Pyro Gateway"),
            At(4, "Stanton Gateway", "Pyro", "Pyro V"), At(5, "Stanton Gateway", "Nyx", "Delamar"),
            At(6, "Area 18"),
        ];
        int[] Ids(params string[] loc) => UexRoutePlanner.FindTerminals(t, loc).Select(x => x.Id).ToArray();
        Assert.Equal([1], Ids("Stanton", "ArcCorp", "ARC-L1"));
        Assert.Equal([1], Ids("Stanton", "ArcCorp", "arc-l1 wide forest station", "Hangar 04"));   // innermost place that is known
        Assert.Equal([6], Ids("Stanton", "ArcCorp", "Area18"));   // the game writes it without the space
        Assert.Equal([4], Ids("Pyro", "Pyro V", "Stanton Gateway"));
        Assert.Empty(Ids("Pyro"));                      // the system, not the gateway named after it
        Assert.Empty(Ids("Stanton", "Hurston"));
        Assert.Empty(Ids());
    }

    [Fact]
    public void A_full_size_market_plans_quickly()
    {
        var rng = new Random(5);
        var stops = Enumerable.Range(1, 200).Select(i => At(i, "Stop " + i)).ToArray();
        var prices = new List<UexCommodityPrice>();
        foreach (var s in stops)
            for (var c = 1; c <= 100; c++)
                if (rng.Next(5) == 0) prices.Add(rng.Next(3) == 0 ? Buy(c, s.Id, c * (90 + rng.Next(20)), rng.Next(20, 500)) : Sell(c, s.Id, c * (100 + rng.Next(40))));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var plan = Plan(prices, stops, new UexRouteRequest(696, 200_000) { MaxLegs = UexRoutePlanner.MaxLegs });
        TestContext.Current.TestOutputHelper?.WriteLine($"{prices.Count} rows: {clock.ElapsedMilliseconds} ms");
        Assert.NotNull(plan);
        Assert.Equal(plan.Loop[0].From, plan.Loop[^1].To);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"took {clock.Elapsed}");
    }
}
