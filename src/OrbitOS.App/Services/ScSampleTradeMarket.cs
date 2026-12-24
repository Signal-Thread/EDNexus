using StarCitizen.Community.Uex;

namespace OrbitOS.App.Services;

/// <summary>Developer mode's stand-in for UEX: a handful of made-up markets, so trade routes can be planned without the network.</summary>
internal static class ScSampleTradeMarket
{
    /// <summary>Hold size used while the sample ship has no specs.</summary>
    public const int CargoScu = 96;

    /// <summary>The sample markets. Area18 and Lorville are also places <see cref="ScSampleFeed"/> puts the player.</summary>
    public static IReadOnlyList<UexTerminal> Terminals { get; } =
    [
        Terminal(1, "TDD - Area18", "Stanton", "ArcCorp", city: "Area18"),
        Terminal(2, "CBD - Lorville", "Stanton", "Hurston", city: "Lorville"),
        Terminal(3, "Admin - Everus Harbor", "Stanton", "Hurston", station: "Everus Harbor"),
        Terminal(4, "Admin - Port Tressler", "Stanton", "microTech", station: "Port Tressler"),
        Terminal(5, "Admin - Checkmate", "Pyro", "Monox", station: "Checkmate"),
    ];

    /// <summary>The sample prices.</summary>
    public static IReadOnlyList<UexCommodityPrice> Prices { get; } =
    [
        Price(1, "Laranite", 3, buy: 2_500), Price(1, "Laranite", 1, sell: 3_100), Price(1, "Laranite", 4, sell: 2_900),
        Price(2, "Agricium", 1, buy: 2_100), Price(2, "Agricium", 4, sell: 2_550), Price(2, "Agricium", 2, sell: 2_350),
        Price(3, "Medical Supplies", 4, buy: 1_700), Price(3, "Medical Supplies", 3, sell: 2_050), Price(3, "Medical Supplies", 5, sell: 3_900),
        Price(4, "Titanium", 2, buy: 400), Price(4, "Titanium", 3, sell: 520), Price(4, "Titanium", 1, sell: 480),
    ];

    private static UexTerminal Terminal(int id, string name, string system, string planet, string? station = null, string? city = null)
        => new(id, name, null, null, "commodity", system, planet, null, station, city, null, false, true, 32);

    private static UexCommodityPrice Price(int commodity, string name, int terminal, double buy = 0, double sell = 0)
        => new(commodity, name, null, terminal, Terminals.First(t => t.Id == terminal).Name, null, null, null, buy, sell, null, null, null, null);
}
