namespace SignalThread.Elite.Spansh;

/// <summary>
/// A request to Spansh's trade router: starting at a station, find a chain of up to <see cref="MaxHops"/>
/// buy-here-sell-there legs, each no longer than <see cref="MaxHopDistanceLy"/>, that makes the most profit
/// for a ship with <see cref="MaxCargo"/> tons of cargo space and <see cref="StartingCapital"/> credits.
/// </summary>
/// <remarks>
/// The start is either <see cref="StartingMarketId"/> or the <see cref="System"/> + <see cref="Station"/>
/// pair; the market id wins when both are set. Form field names and the result shape were checked against
/// the live API (December 2026).
/// </remarks>
public sealed class SpanshTradeRouteQuery
{
    /// <summary>The starting station's market id (the journal's <c>MarketID</c>). Preferred over the names.</summary>
    public long? StartingMarketId { get; init; }

    /// <summary>The starting system, used with <see cref="Station"/> when there is no market id.</summary>
    public string? System { get; init; }

    /// <summary>The starting station, used with <see cref="System"/> when there is no market id.</summary>
    public string? Station { get; init; }

    /// <summary>Credits available to buy cargo on the first leg.</summary>
    public required long StartingCapital { get; init; }

    /// <summary>Cargo space, in tons.</summary>
    public required int MaxCargo { get; init; }

    /// <summary>The most legs in the route.</summary>
    public int MaxHops { get; init; } = 5;

    /// <summary>The longest straight-line distance (ly) between the systems of one leg.</summary>
    public double MaxHopDistanceLy { get; init; } = 30;

    /// <summary>Ignore stations further than this from their arrival star (ls).</summary>
    public int MaxStationDistanceLs { get; init; } = 5000;

    /// <summary>Ignore markets whose prices are older than this.</summary>
    public TimeSpan MaxPriceAge { get; init; } = TimeSpan.FromDays(2);

    /// <summary>Only stations with a large landing pad.</summary>
    public bool RequiresLargePad { get; init; }

    /// <summary>Allow surface (planetary) stations.</summary>
    public bool AllowPlanetary { get; init; }

    /// <summary>Allow player-owned markets (fleet carriers, colony stations run by players).</summary>
    public bool AllowPlayerOwned { get; init; }

    /// <summary>Allow commodities that are illegal at the destination.</summary>
    public bool AllowProhibited { get; init; }

    /// <summary>Allow stations in permit-locked systems.</summary>
    public bool AllowPermit { get; init; }

    /// <summary>Never visit the same station twice.</summary>
    public bool Unique { get; init; }
}

/// <summary>One end of a trade leg: the station, its system, and how fresh its market data is.</summary>
/// <param name="System">The system's name.</param>
/// <param name="Station">The station's name.</param>
/// <param name="MarketId">The station's market id.</param>
/// <param name="DistanceToArrivalLs">Distance from the arrival star, in light seconds.</param>
/// <param name="MarketUpdated">When its market data was captured, when known.</param>
public sealed record SpanshTradeStop(
    string System,
    string Station,
    long MarketId,
    double DistanceToArrivalLs,
    DateTimeOffset? MarketUpdated);

/// <summary>
/// One commodity carried on a leg: how many tons, the price paid at the source and received at the
/// destination, and the profit per ton and in total. Supply and demand are the source's stock and the
/// destination's demand when the data was captured.
/// </summary>
/// <param name="Name">The commodity's name, as Spansh spells it.</param>
/// <param name="Amount">Tons to carry.</param>
/// <param name="BuyPrice">Price per ton at the source.</param>
/// <param name="SellPrice">Price per ton at the destination.</param>
/// <param name="Supply">The source's stock, in tons.</param>
/// <param name="Demand">The destination's demand, in tons.</param>
/// <param name="ProfitPerTon">Profit per ton, in credits.</param>
/// <param name="TotalProfit">Profit on this commodity, in credits.</param>
public sealed record SpanshTradeCommodity(
    string Name,
    int Amount,
    int BuyPrice,
    int SellPrice,
    int Supply,
    int Demand,
    int ProfitPerTon,
    long TotalProfit);

/// <summary>One buy-here, sell-there leg of a trade route.</summary>
/// <param name="Source">Where to buy.</param>
/// <param name="Destination">Where to sell.</param>
/// <param name="DistanceLy">Distance between the two systems, in light years.</param>
/// <param name="Commodities">What to carry.</param>
/// <param name="TotalProfit">Profit on this leg, in credits.</param>
/// <param name="CumulativeProfit">Profit so far, this leg included, in credits.</param>
public sealed record SpanshTradeLeg(
    SpanshTradeStop Source,
    SpanshTradeStop Destination,
    double DistanceLy,
    IReadOnlyList<SpanshTradeCommodity> Commodities,
    long TotalProfit,
    long CumulativeProfit);

/// <summary>
/// The parsed result of a trade route plot. Never throws: failures surface as <see cref="IsOk"/> false
/// with an <see cref="Error"/>. A successful plot may still have no legs, when no profitable trade exists.
/// </summary>
public sealed class SpanshTradeRouteResult
{
    /// <summary>True when the request reached Spansh and parsed cleanly.</summary>
    public bool IsOk { get; init; }
    /// <summary>Failure detail when <see cref="IsOk"/> is false; null on success.</summary>
    public string? Error { get; init; }

    /// <summary>The ordered legs, first leg first. Empty on failure.</summary>
    public IReadOnlyList<SpanshTradeLeg> Legs { get; init; } = Array.Empty<SpanshTradeLeg>();

    /// <summary>A successful result.</summary>
    public static SpanshTradeRouteResult Ok(IReadOnlyList<SpanshTradeLeg> legs) => new() { IsOk = true, Legs = legs };
    /// <summary>A failed result.</summary>
    public static SpanshTradeRouteResult Failure(string error) => new() { IsOk = false, Error = error };
}
