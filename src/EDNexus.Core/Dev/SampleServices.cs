using EDNexus.Core.News;
using EDNexus.Core.Routes;
using EDNexus.Core.Stations;
using EDNexus.Core.Trade;

namespace EDNexus.Core.Dev;

/// <summary>
/// An offline <see cref="IRoutePlotter"/> for developer mode: it fabricates a plausible route between
/// the requested systems for whichever <see cref="RouteMode"/> is asked — a neutron highway with a
/// scatter of boosts, a plain no-boost hop list, or a 500 ly tritium-fuelled fleet-carrier run — so the
/// route card is fully exercisable without the game running or the Spansh API.
/// </summary>
public sealed class SampleRoutePlotter : IRoutePlotter
{
    private readonly Random _rng;

    public string SourceName => "Spansh (dev)";

    public SampleRoutePlotter(Random rng) => _rng = rng;

    public Task<RoutePlan?> PlotAsync(RoutePlotRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.From) || string.IsNullOrWhiteSpace(request.To))
            return Task.FromResult<RoutePlan?>(null);

        var plan = request.Mode switch
        {
            RouteMode.FleetCarrier => CarrierPlan(request),
            RouteMode.NoBoost => PlainPlan(request),
            _ => NeutronPlan(request),
        };
        return Task.FromResult(plan);
    }

    private RoutePlan? NeutronPlan(RoutePlotRequest request)
    {
        if (request.JumpRangeLy <= 0) return null;

        var waypointCount = _rng.Next(4, 10);
        var totalDistance = Math.Round(request.JumpRangeLy * 4 * waypointCount * (0.8 + _rng.NextDouble() * 0.6), 1);
        var remaining = totalDistance;

        var hops = new List<RouteHop> { new(request.From.Trim(), 0, false, 0, totalDistance) };
        for (var i = 1; i <= waypointCount; i++)
        {
            var last = i == waypointCount;
            var isNeutron = !last && _rng.Next(100) < 70;                 // most highway hops end on a neutron
            var leg = last ? remaining : Math.Round(remaining / (waypointCount - i + 1) * (0.7 + _rng.NextDouble() * 0.6), 1);
            leg = Math.Min(leg, remaining);
            remaining = Math.Round(Math.Max(0, remaining - leg), 1);

            // A neutron boost covers ~4× range, so it condenses several plain jumps into one waypoint.
            var jumps = isNeutron ? 1 : Math.Max(1, (int)Math.Ceiling(leg / request.JumpRangeLy));
            var system = last ? request.To.Trim() : SampleSystem();
            hops.Add(new RouteHop(system, jumps, isNeutron, leg, remaining));
        }

        return new RoutePlan(request.From.Trim(), request.To.Trim(), hops, RouteMode.NeutronHighway);
    }

    /// <summary>A plain no-boost run: one jump per hop at roughly the ship's range, with ship fuel burnt each jump.</summary>
    private RoutePlan? PlainPlan(RoutePlotRequest request)
    {
        var range = request.Ship?.JumpRangeAt((request.Ship.BaseMass) + request.Ship.TankSize) ?? request.JumpRangeLy;
        if (range <= 0) range = request.JumpRangeLy > 0 ? request.JumpRangeLy : 30;
        var maxFuel = request.Ship?.MaxFuelPerJump ?? 5;
        var tank = request.Ship?.TankSize ?? 32;

        var jumpCount = _rng.Next(6, 16);
        var remaining = Math.Round(range * jumpCount * (0.85 + _rng.NextDouble() * 0.2), 1);
        var fuel = tank;

        var hops = new List<RouteHop> { new(request.From.Trim(), 0, false, 0, remaining, FuelUsed: 0, FuelInTank: fuel, IsScoopable: true) };
        for (var i = 1; i <= jumpCount; i++)
        {
            var last = i == jumpCount;
            var leg = last ? remaining : Math.Round(Math.Min(remaining, range * (0.75 + _rng.NextDouble() * 0.25)), 1);
            remaining = Math.Round(Math.Max(0, remaining - leg), 1);

            var burn = Math.Round(Math.Min(maxFuel, leg / range * maxFuel), 2);
            var scoopable = _rng.Next(100) < 60;
            fuel = Math.Round(fuel - burn, 2);
            var refuel = fuel < maxFuel;
            if (refuel && scoopable) fuel = tank;                          // topped up at a scoopable star

            var system = last ? request.To.Trim() : SampleSystem();
            hops.Add(new RouteHop(system, 1, false, leg, remaining,
                FuelUsed: burn, FuelInTank: fuel, IsScoopable: scoopable, MustRestock: refuel && !scoopable));
        }

        return new RoutePlan(request.From.Trim(), request.To.Trim(), hops, RouteMode.NoBoost);
    }

    /// <summary>A fleet-carrier run: fixed 500 ly hops burning tritium, with the odd icy-ring restock point.</summary>
    private RoutePlan CarrierPlan(RoutePlotRequest request)
    {
        const double hopLy = 500;
        var jumpCount = _rng.Next(3, 9);
        var remaining = Math.Round(hopLy * jumpCount * (0.6 + _rng.NextDouble() * 0.4), 1);
        var fuel = 1000.0;                                                 // full tritium reserve

        var hops = new List<RouteHop> { new(request.From.Trim(), 0, false, 0, remaining, FuelUsed: 0, FuelInTank: fuel, HasIcyRing: true) };
        for (var i = 1; i <= jumpCount; i++)
        {
            var last = i == jumpCount;
            var leg = last ? remaining : Math.Round(Math.Min(remaining, hopLy), 1);
            remaining = Math.Round(Math.Max(0, remaining - leg), 1);

            var burn = Math.Round(80 + leg / hopLy * 40, 0);              // ~80–120 t tritium per 500 ly hop
            fuel = Math.Round(Math.Max(0, fuel - burn), 0);
            var icy = _rng.Next(100) < 50;
            var restock = fuel < 200;
            if (restock && icy) fuel = 1000;

            var system = last ? request.To.Trim() : SampleSystem();
            hops.Add(new RouteHop(system, 1, false, leg, remaining,
                FuelUsed: burn, FuelInTank: fuel, MustRestock: restock, RestockAmount: restock ? 1000 - fuel : null, HasIcyRing: icy));
        }

        return new RoutePlan(request.From.Trim(), request.To.Trim(), hops, RouteMode.FleetCarrier);
    }

    private string SampleSystem() => SamplePools.Pick(_rng, SamplePools.Systems) + $" {(char)('A' + _rng.Next(26))}{_rng.Next(1, 99)}";
}

/// <summary>
/// An offline <see cref="ITradeSearch"/> for developer mode: it fabricates plausible station quotes
/// near the reference system for whatever commodity is asked about, so the trade-search card is fully
/// exercisable without the game running or the Spansh API.
/// </summary>
public sealed class SampleTradeSearch : ITradeSearch
{
    private readonly Random _rng;

    public string SourceName => "Spansh (dev)";

    public SampleTradeSearch(Random rng) => _rng = rng;

    public Task<IReadOnlyList<TradeStationQuote>> SearchAsync(TradeQuery query, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query.Commodity) || string.IsNullOrWhiteSpace(query.ReferenceSystem))
            return Task.FromResult<IReadOnlyList<TradeStationQuote>>(Array.Empty<TradeStationQuote>());

        var basePrice = _rng.Next(2_000, 400_000);
        var quotes = new List<TradeStationQuote>();
        var count = Math.Min(query.MaxResults, _rng.Next(4, 9));
        var distance = 0.0;

        for (var i = 0; i < count; i++)
        {
            distance = i == 0 ? Math.Round(_rng.NextDouble() * 8, 2) : Math.Round(distance + _rng.NextDouble() * 40, 2);
            // Nearer stations quote a touch worse; the best price tends to be a hop or two out — so the
            // "vs nearest" trade-off the card exists to surface actually shows up.
            var price = (int)Math.Round(basePrice * (0.85 + _rng.NextDouble() * 0.4));
            var quantity = _rng.Next(200, 30_000);
            quotes.Add(new TradeStationQuote(
                SamplePools.Pick(_rng, SamplePools.Systems),
                SamplePools.Pick(_rng, SamplePools.Stations),
                distance, price, quantity,
                DateTimeOffset.UtcNow.AddHours(-_rng.Next(1, 72))));
        }

        return Task.FromResult<IReadOnlyList<TradeStationQuote>>(quotes);
    }
}

/// <summary>
/// An offline <see cref="ITradeRouter"/> for developer mode: it fabricates a plausible chain of legs from the
/// requested start, honouring the cargo, capital and hop limits, so the trade route view is exercisable
/// without the game running or the Spansh API.
/// </summary>
public sealed class SampleTradeRouter : ITradeRouter
{
    private static readonly (string Name, int Price)[] Commodities =
    {
        ("Gold", 46_000), ("Palladium", 49_000), ("Silver", 4_800), ("Beryllium", 8_200), ("Tantalum", 4_000),
        ("Consumer Technology", 6_500), ("Superconductors", 7_000), ("Agri-Medicines", 1_100),
        ("Performance Enhancers", 6_800), ("Progenitor Cells", 6_900), ("Bertrandite", 2_500), ("Biowaste", 60),
    };

    private readonly Random _rng;

    public string SourceName => "Spansh (dev)";

    public SampleTradeRouter(Random rng) => _rng = rng;

    public Task<TradeRouteResult> PlotAsync(TradeRouteRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.System) || string.IsNullOrWhiteSpace(request.Station))
            return Task.FromResult(TradeRouteResult.Failure("system and station are required"));
        if (request.CargoCapacity <= 0 || request.Capital <= 0)
            return Task.FromResult(TradeRouteResult.Failure("cargo capacity and capital must be > 0"));

        var legs = new List<TradeRouteLeg>();
        var from = new TradeRouteStop(request.System.Trim(), request.Station.Trim(), _rng.Next(50, 3000), DateTimeOffset.UtcNow.AddMinutes(-_rng.Next(5, 600)));
        long capital = request.Capital, running = 0;
        var count = Math.Clamp(_rng.Next(2, request.MaxHops + 1), 1, Math.Max(1, request.MaxHops));

        for (var i = 0; i < count; i++)
        {
            var (name, basePrice) = Commodities[_rng.Next(Commodities.Length)];
            var buy = (int)Math.Round(basePrice * (0.6 + _rng.NextDouble() * 0.2));
            var sell = (int)Math.Round(basePrice * (1.0 + _rng.NextDouble() * 0.3));
            var tons = (int)Math.Min(request.CargoCapacity, Math.Max(1, capital / Math.Max(1, buy)));
            var perTon = sell - buy;
            long profit = (long)perTon * tons;
            running += profit;
            capital += profit;

            var to = new TradeRouteStop(
                SamplePools.Pick(_rng, SamplePools.Systems), SamplePools.Pick(_rng, SamplePools.Stations),
                _rng.Next(50, request.MaxStationDistanceLs), DateTimeOffset.UtcNow.AddMinutes(-_rng.Next(5, 2000)));
            legs.Add(new TradeRouteLeg(
                from, to, Math.Round(2 + _rng.NextDouble() * Math.Max(1, request.MaxHopDistanceLy - 2), 2),
                new[] { new TradeRouteCargo(name, tons, buy, sell, perTon, profit) }, profit, running));
            from = to;
        }

        return Task.FromResult(TradeRouteResult.Ok(new TradeRoutePlan(legs)));
    }
}

/// <summary>
/// An offline <see cref="INewsFeed"/> for developer mode: it fabricates plausible Galnet copy from
/// the shared name pools, so the news card is fully exercisable without the game running or
/// Frontier's feed reachable.
/// </summary>
public sealed class SampleNewsFeed : INewsFeed
{
    private readonly Random _rng;

    public string SourceName => "Galnet (dev)";

    public SampleNewsFeed(Random rng) => _rng = rng;

    private static readonly string[] Headlines =
    {
        "{power} Consolidates Control of {system}",
        "Thargoid Activity Reported in {system}",
        "Community Goal Concludes in {system}",
        "{power} Announces Expansion into {system}",
        "Starport Damage Confirmed at {station}",
        "Pilots' Federation Issues Advisory for {system}",
        "Deep Space Expedition Reaches {system}",
        "Trade Boom Declared in {system}",
    };

    private static readonly string[] Powers =
    {
        "The Empire", "The Federation", "The Alliance", "Aisling Duval", "Zachary Hudson",
        "Li Yong-Rui", "Edmund Mahon", "Denton Patreus",
    };

    private static readonly string[] Paragraphs =
    {
        "Independent sources confirm that traffic through the system has risen sharply over the past week, with several corporations moving to secure long-term contracts.",
        "A spokesperson declined to comment on reports of military movements in the region, stating only that all activity remains within established treaties.",
        "Commanders operating in the area are advised to review current permits before approaching the system's inhabited bodies.",
        "Analysts note that the development follows several weeks of steady economic pressure, and expect the situation to stabilise within the month.",
        "The Pilots' Federation has reminded independent commanders that participation remains voluntary, and that rewards will be distributed on conclusion.",
    };

    public Task<IReadOnlyList<NewsArticle>> GetLatestAsync(CancellationToken ct = default)
    {
        var count = _rng.Next(6, 13);
        var published = DateTimeOffset.UtcNow;
        var articles = new List<NewsArticle>(count);

        for (var i = 0; i < count; i++)
        {
            var title = SamplePools.Pick(_rng, Headlines)
                .Replace("{power}", SamplePools.Pick(_rng, Powers))
                .Replace("{system}", SamplePools.Pick(_rng, SamplePools.Systems))
                .Replace("{station}", SamplePools.Pick(_rng, SamplePools.Stations));

            var body = string.Join(
                "\n\n",
                Enumerable.Range(0, _rng.Next(2, 4)).Select(_ => SamplePools.Pick(_rng, Paragraphs)));

            // Galnet drops articles in batches; stagger the batches by days as the real feed does.
            articles.Add(new NewsArticle($"dev-{i}", title, body, published.AddDays(-(i / 3))));
        }

        return Task.FromResult<IReadOnlyList<NewsArticle>>(articles);
    }
}

/// <summary>
/// Offline stand-in for <see cref="IStationServiceFinder"/>. Fabricates plausible nearby stations for
/// whichever service was asked for, so the Nearest Services card can be exercised (including its
/// empty and far-from-entry states) without the game running or a network round trip.
/// </summary>
public sealed class SampleStationServiceFinder : IStationServiceFinder
{
    private static readonly string[] Types = { "Coriolis Starport", "Orbis Starport", "Ocellus Starport", "Outpost", "Planetary Port" };

    private readonly Random _rng;

    /// <inheritdoc />
    public string SourceName => "Spansh (dev)";

    /// <summary>Create the generator over a shared <paramref name="rng"/>.</summary>
    public SampleStationServiceFinder(Random rng) => _rng = rng;

    /// <inheritdoc />
    public Task<StationServiceSearch> FindAsync(StationServiceQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        // Now and then nothing is nearby, so the card's empty state gets seen too.
        if (_rng.Next(100) < 10) return Task.FromResult(StationServiceSearch.Ok(Array.Empty<StationServiceResult>()));

        var count = Math.Min(_rng.Next(4, 9), Math.Max(1, query.MaxResults));
        var results = new List<StationServiceResult>(count);
        var distance = 0.0;

        for (var i = 0; i < count; i++)
        {
            // Monotonic distances, because the real source returns nearest-first and the card says so.
            distance += _rng.NextDouble() * 12;
            var type = Types[_rng.Next(Types.Length)];
            var planetary = type == "Planetary Port";

            results.Add(new StationServiceResult(
                System: SamplePools.Systems[_rng.Next(SamplePools.Systems.Length)],
                Station: SamplePools.Stations[_rng.Next(SamplePools.Stations.Length)],
                DistanceLy: Math.Round(distance, 2),
                // Occasionally deep in the system, so the "far from entry" warning gets exercised.
                DistanceToArrivalLs: _rng.Next(100) < 25 ? _rng.Next(5_000, 250_000) : _rng.Next(10, 3_000),
                StationType: type,
                IsPlanetary: planetary,
                HasLargePad: planetary || query.RequireLargePad || _rng.Next(100) < 70,
                Flavour: query.Service.HasFlavours
                    ? query.Flavour ?? query.Service.Flavours[_rng.Next(query.Service.Flavours.Count)]
                    : null,
                Updated: DateTimeOffset.UtcNow.AddDays(-_rng.Next(0, 30))));
        }

        return Task.FromResult(StationServiceSearch.Ok(results));
    }
}
