using StarCitizen.Community.Uex;

namespace OrbitOS.App.Services;

/// <summary>Developer mode: made-up prices for every material the Mining and Salvage cards offer. No network.</summary>
internal static class ScSampleMarket
{
    /// <summary>A small market over two star systems.</summary>
    public static ScMarketData Create(DateTimeOffset now)
    {
        (int Id, string Name, string System)[] shops =
            [(1, "Admin - ARC-L1", "Stanton"), (2, "TDD - Orison", "Stanton"), (3, "Admin - Checkmate", "Pyro"), (4, "Admin - Ruin Station", "Pyro")];
        (int Id, string Name, string System)[] refineries = [(11, "ARC-L1", "Stanton"), (12, "HUR-L2", "Stanton"), (13, "Checkmate", "Pyro")];
        var ores = ScSignatures.Ores.Select(o => o.Ore).ToList();

        UexCommodityPrice Row(string commodity, (int Id, string Name, string System) at, double price, double? demand, int daysOld = 0)
            => new(0, commodity, null, at.Id, at.Name, null, null, null, 0, price, null, null, demand, now.AddDays(-daysOld));

        // The rarer the ore, the lower its signature: a stand-in for a price.
        var refined = ScSignatures.Ores.SelectMany(o => shops.Select((s, i) => Row(o.Ore, s, (4_500 - o.Signature) * 20 + i * 150, i == 0 ? 850 : null)))
            .Concat(shops.Select((s, i) => Row("Recycled Material Composite", s, 6_000 + i * 550, i == 1 ? 1_200 : null)))
            .Concat(shops.Select((s, i) => Row("Construction Materials", s, 12_000 - i * 400, null, i == 3 ? 45 : 0)));
        var raw = ScSignatures.Ores.SelectMany(o => refineries.Select((r, i) => Row(o.Ore + " (Raw)", r, (4_500 - o.Signature) * 8 + i * 60, null)))
            .Concat(refineries.Select((r, i) => Row("Construction Material Rubble", r, 1_900 + i * 40, null)))
            .Concat(refineries.Select((r, i) => Row("Construction Material Salvage", r, 480 + i * 7, null)));
        var yields = ores.Select(o => o + " (Raw)").Append("Construction Material Rubble").Append("Construction Material Salvage")
            .SelectMany((o, n) => refineries.Select((r, i) => new UexRefineryYield(o, "Refinement Center - " + r.Name, r.System, r.Name, (n + i * 5) % 17 - 6)));
        return new ScMarketData(refined.ToList(), raw.ToList(), yields.ToList(),
            shops.Concat(refineries).Select(t => new UexTerminal(t.Id, t.Name, null, null, null, t.System, null, null, null, null, null, false, false, null)).ToList());
    }
}
