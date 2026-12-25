namespace StarCitizen.Community.Uex;

/// <summary>
/// One commodity's price at one terminal, as UEX's <c>commodities_prices</c>, <c>commodities_prices_all</c>
/// and <c>commodities_raw_prices</c> report it. Prices are aUEC per SCU; 0 means "not bought/sold here".
/// Location names are null where the endpoint does not carry them (<c>commodities_prices_all</c> has none).
/// </summary>
/// <param name="IdCommodity">UEX commodity id.</param>
/// <param name="CommodityName">Commodity name, e.g. "Laranite".</param>
/// <param name="CommodityCode">UEX commodity code, e.g. "LARA".</param>
/// <param name="IdTerminal">UEX terminal id.</param>
/// <param name="TerminalName">Terminal name, e.g. "Admin - ARC-L1".</param>
/// <param name="TerminalCode">UEX terminal code.</param>
/// <param name="StarSystemName">Star system, e.g. "Stanton", when the endpoint gives it.</param>
/// <param name="LocationName">The most specific place the endpoint names (station, city, outpost, moon or planet).</param>
/// <param name="PriceBuy">What the terminal sells it to you for (aUEC/SCU); 0 when it does not sell it.</param>
/// <param name="PriceSell">What the terminal pays you (aUEC/SCU); 0 when it does not buy it.</param>
/// <param name="ScuBuy">Last reported SCU available to buy, when reported.</param>
/// <param name="ScuSellStock">Last reported SCU already in the terminal's stock (sell side), when reported.</param>
/// <param name="ScuSell">Last reported SCU the terminal will take (sell side demand), when reported.</param>
/// <param name="DateModified">When UEX last updated the row, when given.</param>
public sealed record UexCommodityPrice(
    int IdCommodity,
    string CommodityName,
    string? CommodityCode,
    int IdTerminal,
    string TerminalName,
    string? TerminalCode,
    string? StarSystemName,
    string? LocationName,
    double PriceBuy,
    double PriceSell,
    double? ScuBuy,
    double? ScuSellStock,
    double? ScuSell,
    DateTimeOffset? DateModified);

/// <summary>How much more or less of a raw commodity one refinery gives, from the <c>refineries_yields</c> endpoint.</summary>
/// <param name="CommodityName">Raw commodity name, e.g. "Gold (Ore)".</param>
/// <param name="TerminalName">Refinery terminal name.</param>
/// <param name="StarSystemName">Star system, when given.</param>
/// <param name="LocationName">The most specific place named (station, city, outpost, moon or planet).</param>
/// <param name="BonusPercent">Yield bonus in percent; negative is a penalty.</param>
public sealed record UexRefineryYield(
    string CommodityName,
    string TerminalName,
    string? StarSystemName,
    string? LocationName,
    double BonusPercent);

/// <summary>A UEX terminal (a trade/refinery/shop kiosk at a location), from the <c>terminals</c> endpoint.</summary>
/// <param name="Id">UEX terminal id.</param>
/// <param name="Name">Terminal name.</param>
/// <param name="Nickname">Short display name, when set.</param>
/// <param name="Code">UEX terminal code.</param>
/// <param name="Type">Terminal type: commodity, item, commodity_raw, vehicle_buy, vehicle_rent, fuel, refinery_audit.</param>
/// <param name="StarSystemName">Star system.</param>
/// <param name="PlanetName">Planet, when any.</param>
/// <param name="MoonName">Moon, when any.</param>
/// <param name="SpaceStationName">Space station, when any.</param>
/// <param name="CityName">City, when any.</param>
/// <param name="OutpostName">Outpost, when any.</param>
/// <param name="IsRefinery">Whether it is a refinery.</param>
/// <param name="HasLoadingDock">Whether it has a loading dock.</param>
/// <param name="MaxContainerSize">Largest cargo container (SCU) the terminal handles, when known.</param>
public sealed record UexTerminal(
    int Id,
    string Name,
    string? Nickname,
    string? Code,
    string? Type,
    string? StarSystemName,
    string? PlanetName,
    string? MoonName,
    string? SpaceStationName,
    string? CityName,
    string? OutpostName,
    bool IsRefinery,
    bool HasLoadingDock,
    int? MaxContainerSize)
{
    /// <summary>False when UEX marks the terminal as not available in the live game; true when it says nothing.</summary>
    public bool IsAvailable { get; init; } = true;

    /// <summary>The station, city or outpost it is at, else its own name.</summary>
    public string PlaceName => SpaceStationName ?? CityName ?? OutpostName ?? Name;

    /// <summary>The moon or planet it is at, else the star system; null when none is known.</summary>
    public string? BodyName => MoonName ?? PlanetName ?? StarSystemName;
}

/// <summary>A commodity as UEX's <c>commodities</c> endpoint describes it (used to tell raw ore from refined).</summary>
/// <param name="Id">UEX commodity id.</param>
/// <param name="Name">Name, e.g. "Quantanium".</param>
/// <param name="Code">UEX code.</param>
/// <param name="Kind">UEX kind (free text, e.g. "Metal", "Mineral"), when given.</param>
/// <param name="IsRaw">Raw (unrefined) form.</param>
/// <param name="IsRefined">Refined form.</param>
/// <param name="IsMineral">A mineral.</param>
/// <param name="IsIllegal">Restricted in some jurisdictions.</param>
/// <param name="IsBuyable">Can be bought somewhere.</param>
/// <param name="IsSellable">Can be sold somewhere.</param>
public sealed record UexCommodity(
    int Id,
    string Name,
    string? Code,
    string? Kind,
    bool IsRaw,
    bool IsRefined,
    bool IsMineral,
    bool IsIllegal,
    bool IsBuyable,
    bool IsSellable);

/// <summary>A ranked buy→sell pair from <see cref="UexTradeAdvisor.BestRoutes"/>.</summary>
/// <param name="CommodityName">What to carry.</param>
/// <param name="BuyTerminal">Where to buy it.</param>
/// <param name="BuyPrice">Buy price, aUEC/SCU.</param>
/// <param name="SellTerminal">Where to sell it.</param>
/// <param name="SellPrice">Sell price, aUEC/SCU.</param>
/// <param name="Scu">SCU to carry: limited by the hold, the budget and any reported stock/demand.</param>
/// <param name="Investment">aUEC spent buying <paramref name="Scu"/>.</param>
/// <param name="Profit">aUEC profit for the run.</param>
public sealed record UexTradeRoute(
    string CommodityName,
    UexCommodityPrice BuyTerminal,
    double BuyPrice,
    UexCommodityPrice SellTerminal,
    double SellPrice,
    int Scu,
    double Investment,
    double Profit)
{
    /// <summary>Profit per SCU carried.</summary>
    public double MarginPerScu => SellPrice - BuyPrice;
}

/// <summary>A place to sell ore, from <see cref="UexTradeAdvisor.BestOreSellTerminals"/>.</summary>
/// <param name="Price">The underlying price row (terminal, location, commodity).</param>
/// <param name="PricePerScu">What the terminal pays, aUEC/SCU.</param>
/// <param name="Value">Value of the given SCU at this price, when an amount was given.</param>
public sealed record UexOreSale(UexCommodityPrice Price, double PricePerScu, double? Value);
