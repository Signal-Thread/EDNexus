namespace StarCitizen.Community.Uex;

/// <summary>
/// Pure, offline helpers over UEX price rows: ranking single-hop trade runs and finding where to sell ore.
/// No I/O; feed them the output of <see cref="UexClient"/> (or a fixture).
/// </summary>
public static class UexTradeAdvisor
{
    /// <summary>
    /// Rank every buy→sell pair of the same commodity at two different terminals by the profit of one run.
    /// A run carries as many whole SCU as the hold (<paramref name="cargoScu"/>), the budget
    /// (<paramref name="budget"/>, aUEC), the buy terminal's reported stock and the sell terminal's reported
    /// demand all allow (stock/demand limit only when UEX reported a positive figure). Pairs that lose money or
    /// cannot carry a single SCU are dropped. Ties are broken by margin per SCU, then by lower investment.
    /// </summary>
    /// <param name="prices">Price rows, typically from <see cref="UexClient.GetAllCommodityPricesAsync"/>.</param>
    /// <param name="cargoScu">Usable hold in SCU.</param>
    /// <param name="budget">aUEC available to buy cargo.</param>
    /// <param name="top">How many routes to return.</param>
    public static IReadOnlyList<UexTradeRoute> BestRoutes(IEnumerable<UexCommodityPrice> prices, int cargoScu, double budget, int top = 5)
    {
        ArgumentNullException.ThrowIfNull(prices);
        if (cargoScu <= 0 || !(budget > 0) || top <= 0) return [];

        var routes = new List<UexTradeRoute>();
        foreach (var group in prices.Where(p => p is not null).GroupBy(p => p.IdCommodity != 0 ? p.IdCommodity.ToString(System.Globalization.CultureInfo.InvariantCulture) : p.CommodityName, StringComparer.OrdinalIgnoreCase))
        {
            var buys = group.Where(p => p.PriceBuy > 0).ToList();
            var sells = group.Where(p => p.PriceSell > 0).ToList();
            foreach (var buy in buys)
            {
                foreach (var sell in sells)
                {
                    if (SameTerminal(buy, sell) || sell.PriceSell <= buy.PriceBuy) continue;
                    double limit = Math.Min(cargoScu, Math.Floor(budget / buy.PriceBuy));
                    if (buy.ScuBuy is > 0 and var stock) limit = Math.Min(limit, Math.Floor(stock));
                    if (sell.ScuSell is > 0 and var demand) limit = Math.Min(limit, Math.Floor(demand));
                    var scu = (int)limit;
                    if (scu <= 0) continue;
                    routes.Add(new UexTradeRoute(buy.CommodityName, buy, buy.PriceBuy, sell, sell.PriceSell,
                        scu, scu * buy.PriceBuy, scu * (sell.PriceSell - buy.PriceBuy)));
                }
            }
        }

        return routes
            .OrderByDescending(r => r.Profit)
            .ThenByDescending(r => r.MarginPerScu)
            .ThenBy(r => r.Investment)
            .Take(top)
            .ToList();
    }

    /// <summary>
    /// The terminals paying the most for an ore, best first. <paramref name="ore"/> matches the commodity name
    /// or code case-insensitively; a trailing "(Ore)" / "(Raw)" on either side is ignored, so "Quantanium"
    /// matches "Quantanium (Raw)" in raw-price rows. Pass refined prices (<see cref="UexClient.GetCommodityPricesAsync"/>)
    /// or raw prices (<see cref="UexClient.GetRawCommodityPricesAsync"/>) as you need. Rows with no sell price are
    /// ignored; when <paramref name="scu"/> is given each result also carries the value of that load.
    /// </summary>
    public static IReadOnlyList<UexOreSale> BestOreSellTerminals(IEnumerable<UexCommodityPrice> prices, string ore, int top = 5, double? scu = null)
    {
        ArgumentNullException.ThrowIfNull(prices);
        if (string.IsNullOrWhiteSpace(ore) || top <= 0) return [];
        var wanted = BaseName(ore);
        return prices
            .Where(p => p is not null && p.PriceSell > 0 &&
                        (BaseName(p.CommodityName).Equals(wanted, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(p.CommodityCode, ore.Trim(), StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(p => p.PriceSell)
            .ThenBy(p => p.TerminalName, StringComparer.OrdinalIgnoreCase)
            .Take(top)
            .Select(p => new UexOreSale(p, p.PriceSell, scu is > 0 ? scu * p.PriceSell : null))
            .ToList();
    }

    private static bool SameTerminal(UexCommodityPrice a, UexCommodityPrice b)
        => a.IdTerminal != 0 && b.IdTerminal != 0
            ? a.IdTerminal == b.IdTerminal
            : string.Equals(a.TerminalName, b.TerminalName, StringComparison.OrdinalIgnoreCase);

    /// <summary>A commodity name without its trailing "(Ore)" / "(Raw)", so raw and refined rows can be matched.</summary>
    public static string BaseName(string name)
    {
        var n = name.Trim();
        foreach (var suffix in new[] { "(Ore)", "(Raw)" })
            if (n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) n = n[..^suffix.Length].TrimEnd();
        return n;
    }
}
