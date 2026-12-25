using System.Globalization;
using StarCitizen.Community.Uex;

namespace OrbitOS.App.Services;

/// <summary>One UEX download: everything the Mining and Salvage cards rank, before any filtering.</summary>
/// <param name="Refined">Ordinary commodity prices (refined ore, salvage materials, gems).</param>
/// <param name="Raw">Raw (unrefined) prices.</param>
/// <param name="Yields">Refinery yield bonuses.</param>
/// <param name="Terminals">Terminals, for the star system the price rows do not carry.</param>
public sealed record ScMarketData(
    IReadOnlyList<UexCommodityPrice> Refined,
    IReadOnlyList<UexCommodityPrice> Raw,
    IReadOnlyList<UexRefineryYield> Yields,
    IReadOnlyList<UexTerminal> Terminals);

/// <summary>One place on a price list.</summary>
/// <param name="Place">Terminal and star system.</param>
/// <param name="Value">Price per SCU, or yield bonus.</param>
/// <param name="Detail">Load value, reported demand and age of the report; empty when none is known.</param>
public sealed record ScMarketRow(string Place, string Value, string Detail);

/// <summary>A titled price list ("SELL REFINED").</summary>
public sealed record ScMarketSection(string Title, IReadOnlyList<ScMarketRow> Rows);

/// <summary>
/// Ranks where to sell or refine one material. Pure logic over <see cref="ScMarketData"/>. The best places are picked
/// per star system, because the best price is no use on the far side of a jump point.
/// </summary>
public static class ScMaterialMarket
{
    private const int SellPlacesPerSystem = 2, RefineriesPerSystem = 1;

    /// <summary>A price report older than this says how old it is.</summary>
    internal static readonly TimeSpan OldReport = TimeSpan.FromDays(30);

    /// <summary>The lists for <paramref name="material"/>, without the empty ones.</summary>
    /// <param name="data">The downloaded prices.</param>
    /// <param name="material">Material name without "(Ore)" / "(Raw)".</param>
    /// <param name="scu">The load to value, or null.</param>
    /// <param name="now">The clock, for the age of old reports.</param>
    public static IReadOnlyList<ScMarketSection> Sections(ScMarketData data, string material, double? scu, DateTimeOffset now)
    {
        var systems = data.Terminals.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First().StarSystemName);
        string? SystemOf(UexCommodityPrice p) => p.StarSystemName ?? systems.GetValueOrDefault(p.IdTerminal);

        // UEX keeps the prices of places that are no longer in the live game.
        var gone = data.Terminals.Where(t => !t.IsAvailable).Select(t => t.Id).ToHashSet();

        IReadOnlyList<ScMarketRow> Sales(IEnumerable<UexCommodityPrice> prices) =>
            UexTradeAdvisor.BestOreSellTerminals(prices.Where(p => !gone.Contains(p.IdTerminal)), material, int.MaxValue, scu)
                .GroupBy(s => SystemOf(s.Price))
                .SelectMany(g => g.Take(SellPlacesPerSystem))
                .OrderByDescending(s => s.PricePerScu)
                .Select(s => new ScMarketRow(Place(s.Price.TerminalName, SystemOf(s.Price)), $"{N(s.PricePerScu)}/SCU", Detail(s, scu, now)))
                .ToList();

        // The ordinary price list also names some raw rows; those belong under raw.
        var refined = Sales(data.Refined.Where(p => !IsRawName(p.CommodityName)));
        var raw = Sales(data.Raw);
        var refineries = data.Yields
            .Where(y => string.Equals(UexTradeAdvisor.BaseName(y.CommodityName), material, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(y => y.BonusPercent)
            .GroupBy(y => y.StarSystemName)
            .SelectMany(g => g.Take(RefineriesPerSystem))
            .OrderByDescending(y => y.BonusPercent)
            .Select(y => new ScMarketRow(Place(y.LocationName ?? y.TerminalName, y.StarSystemName),
                y.BonusPercent.ToString("+0.#;−0.#;0", CultureInfo.InvariantCulture) + "%", ""))
            .ToList();

        return new ScMarketSection[]
        {
            new(raw.Count > 0 || refineries.Count > 0 ? "SELL REFINED" : "SELL", refined),
            new("SELL RAW", raw),
            new("REFINE AT (YIELD BONUS)", refineries),
        }.Where(s => s.Rows.Count > 0).ToList();
    }

    private static bool IsRawName(string name) => UexTradeAdvisor.BaseName(name).Length != name.Trim().Length;

    private static string Place(string place, string? system) => system is null ? place : $"{place} ({system})";

    private static string Detail(UexOreSale sale, double? scu, DateTimeOffset now)
    {
        var parts = new List<string>();
        if (sale.Value is { } value) parts.Add($"{scu!.Value.ToString("#,0.##", CultureInfo.InvariantCulture)} SCU = {N(value)} aUEC");
        if (sale.Price.ScuSell is > 0 and var demand) parts.Add($"buys {N(demand)} SCU");
        if (sale.Price.DateModified is { } at && now - at > OldReport) parts.Add($"price is {N(Math.Floor((now - at).TotalDays))} days old");
        return string.Join(" · ", parts);
    }

    private static string N(double v) => v.ToString("N0", CultureInfo.InvariantCulture);
}
