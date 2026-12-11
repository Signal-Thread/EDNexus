using System.Diagnostics.CodeAnalysis;

namespace EDNexus.Core.Ship;

/// <summary>
/// The in-game English name of every ship, keyed by the journal's internal ship symbol. The journal
/// names the ship by symbol: <c>Loadout</c> and the shipyard events carry no <c>Ship_Localised</c>, so
/// without this table a commander sees "explorer_nx" where the game says "Caspian Explorer". Symbols
/// and names come from the community EDCD FDevIDs <c>shipyard.csv</c> (Dec 2026), with "MkII" written
/// "Mk II" to match the game's own localised names. The Copperhead (update 4.5) is not in FDevIDs yet;
/// its symbol is the one SrvSurvey and EDDI read from 4.5 journals.
/// </summary>
public static class ShipCatalog
{
    // Symbols are matched case-insensitively: LoadGame keeps the original casing, Loadout lower-cases it.
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["sidewinder"] = "Sidewinder",
        ["eagle"] = "Eagle",
        ["hauler"] = "Hauler",
        ["adder"] = "Adder",
        ["viper"] = "Viper Mk III",
        ["cobramkiii"] = "Cobra Mk III",
        ["type6"] = "Type-6 Transporter",
        ["dolphin"] = "Dolphin",
        ["type7"] = "Type-7 Transporter",
        ["asp"] = "Asp Explorer",
        ["vulture"] = "Vulture",
        ["empire_trader"] = "Imperial Clipper",
        ["federation_dropship"] = "Federal Dropship",
        ["orca"] = "Orca",
        ["type9"] = "Type-9 Heavy",
        ["python"] = "Python",
        ["belugaliner"] = "Beluga Liner",
        ["ferdelance"] = "Fer-de-Lance",
        ["anaconda"] = "Anaconda",
        ["federation_corvette"] = "Federal Corvette",
        ["cutter"] = "Imperial Cutter",
        ["diamondback"] = "Diamondback Scout",
        ["empire_courier"] = "Imperial Courier",
        ["diamondbackxl"] = "Diamondback Explorer",
        ["empire_eagle"] = "Imperial Eagle",
        ["federation_dropship_mkii"] = "Federal Assault Ship",
        ["federation_gunship"] = "Federal Gunship",
        ["viper_mkiv"] = "Viper Mk IV",
        ["cobramkiv"] = "Cobra Mk IV",
        ["independant_trader"] = "Keelback",
        ["asp_scout"] = "Asp Scout",
        ["type9_military"] = "Type-10 Defender",
        ["krait_mkii"] = "Krait Mk II",
        ["typex"] = "Alliance Chieftain",
        ["typex_2"] = "Alliance Crusader",
        ["typex_3"] = "Alliance Challenger",
        ["krait_light"] = "Krait Phantom",
        ["mamba"] = "Mamba",
        ["python_nx"] = "Python Mk II",
        ["type8"] = "Type-8 Transporter",
        ["mandalay"] = "Mandalay",
        ["cobramkv"] = "Cobra Mk V",
        ["corsair"] = "Corsair",
        ["panthermkii"] = "Panther Clipper Mk II",
        ["lakonminer"] = "Type-11 Prospector",
        ["explorer_nx"] = "Caspian Explorer",
        ["smallcombat01_nx"] = "Kestrel Mk II",
        ["mediumtransport01"] = "Lynx Highliner",
        ["anacondamkii"] = "Anaconda Mk II",
        ["mediumsmuggler01"] = "Copperhead",
    };

    /// <summary>
    /// The in-game name for a ship symbol. Anything else passes through unchanged: a name the journal
    /// already localised, or a ship newer than this table, which then still shows as its symbol.
    /// </summary>
    [return: NotNullIfNotNull(nameof(ship))]
    public static string? DisplayName(string? ship)
        => ship is not null && Names.TryGetValue(ship, out var name) ? name : ship;

    /// <summary>
    /// True when <paramref name="symbol"/> is a ship this table knows. <c>LoadGame</c> reuses its
    /// <c>Ship</c>/<c>ShipID</c> fields for a suit or an SRV when the session starts off the ship, so
    /// callers that key on the ship id use this to tell the cases apart.
    /// </summary>
    public static bool IsKnownShip(string? symbol) => symbol is not null && Names.ContainsKey(symbol);

    // Ships that need a large landing pad (EDCD FDevIDs / in-game shipyard, Dec 2026). Every other known
    // ship fits a medium pad or smaller.
    private static readonly HashSet<string> LargeShips = new(StringComparer.OrdinalIgnoreCase)
    {
        "empire_trader", "orca", "type9", "type9_military", "belugaliner", "anaconda", "anacondamkii",
        "federation_corvette", "cutter", "panthermkii", "explorer_nx",
    };

    /// <summary>
    /// Whether the ship needs a large landing pad: true or false for a ship this table knows, null for
    /// anything else (a suit, an SRV, or a ship newer than the table), so callers can leave the choice to
    /// the commander rather than guess.
    /// </summary>
    public static bool? NeedsLargePad(string? symbol)
        => IsKnownShip(symbol) ? LargeShips.Contains(symbol!) : null;
}
