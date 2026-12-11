namespace EDNexus.Core.Trade;

/// <summary>
/// A request for a multi-leg trade route: start at a station, then chain buy-here-sell-there legs for the
/// most profit with the given cargo space and credits.
/// </summary>
/// <param name="System">Starting system.</param>
/// <param name="Station">Starting station.</param>
/// <param name="MarketId">
/// The starting station's market id when known (docked: the journal's <c>MarketID</c>). Preferred over the
/// names, which a router may fail to resolve.
/// </param>
/// <param name="CargoCapacity">Cargo space, in tons.</param>
/// <param name="Capital">Credits available to buy the first load.</param>
/// <param name="MaxHops">The most legs in the route.</param>
/// <param name="MaxHopDistanceLy">The longest distance between the systems of one leg.</param>
public sealed record TradeRouteRequest(
    string System,
    string Station,
    long? MarketId,
    int CargoCapacity,
    long Capital,
    int MaxHops = 4,
    double MaxHopDistanceLy = 30)
{
    /// <summary>Ignore stations further than this from their arrival star (ls).</summary>
    public int MaxStationDistanceLs { get; init; } = 5000;

    /// <summary>Ignore markets whose prices are older than this.</summary>
    public TimeSpan MaxPriceAge { get; init; } = TimeSpan.FromDays(2);

    /// <summary>Only stations with a large landing pad.</summary>
    public bool RequiresLargePad { get; init; }

    /// <summary>Allow surface stations.</summary>
    public bool AllowPlanetary { get; init; }

    /// <summary>Allow player-owned markets such as fleet carriers.</summary>
    public bool AllowPlayerOwned { get; init; }

    /// <summary>Never visit the same station twice.</summary>
    public bool Unique { get; init; }
}

/// <summary>A station at one end of a trade leg, with when its market prices were last seen.</summary>
public sealed record TradeRouteStop(string System, string Station, double DistanceToArrivalLs, DateTimeOffset? MarketUpdated)
{
    /// <summary>Age of the price data, if known.</summary>
    public TimeSpan? Age(DateTimeOffset now) => MarketUpdated is { } t ? now - t : null;
}

/// <summary>One commodity to carry on a leg: tons, buy and sell price, and profit per ton and in total.</summary>
public sealed record TradeRouteCargo(
    string Commodity,
    int Tons,
    int BuyPrice,
    int SellPrice,
    int ProfitPerTon,
    long Profit);

/// <summary>One buy-here, sell-there leg.</summary>
public sealed record TradeRouteLeg(
    TradeRouteStop From,
    TradeRouteStop To,
    double DistanceLy,
    IReadOnlyList<TradeRouteCargo> Cargo,
    long Profit,
    long CumulativeProfit);

/// <summary>A plotted trade route. <see cref="Legs"/> may be empty when no profitable trade was found.</summary>
public sealed record TradeRoutePlan(IReadOnlyList<TradeRouteLeg> Legs)
{
    /// <summary>The profit of the whole route: the last leg's running total, or the sum when that is missing.</summary>
    public long TotalProfit => Legs.Count == 0 ? 0
        : Legs[^1].CumulativeProfit > 0 ? Legs[^1].CumulativeProfit
        : Legs.Sum(l => l.Profit);

    /// <summary>Straight-line distance across all legs.</summary>
    public double TotalDistanceLy => Legs.Sum(l => l.DistanceLy);
}

/// <summary>
/// The answer to a trade route request: a plan, or the reason there is none. Never thrown — a network
/// failure or a refused request (e.g. an unknown station) comes back as <see cref="Error"/>.
/// </summary>
public sealed record TradeRouteResult(TradeRoutePlan? Plan, string? Error)
{
    public bool IsOk => Plan is not null;
    public static TradeRouteResult Ok(TradeRoutePlan plan) => new(plan, null);
    public static TradeRouteResult Failure(string error) => new(null, error);
}

/// <summary>
/// Plans multi-leg trade routes. Backed by an external router (Spansh); implementations are network-bound
/// and cancellable, and report failures in the result rather than throwing (cancellation excepted).
/// </summary>
public interface ITradeRouter
{
    /// <summary>Human-readable name of the backing data source, e.g. "Spansh".</summary>
    string SourceName { get; }

    /// <summary>Plot the most profitable route for <paramref name="request"/>.</summary>
    Task<TradeRouteResult> PlotAsync(TradeRouteRequest request, CancellationToken ct = default);
}
