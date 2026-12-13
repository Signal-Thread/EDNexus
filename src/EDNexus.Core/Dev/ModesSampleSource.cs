using System.Text.Json.Nodes;

namespace EDNexus.Core.Dev;

/// <summary>
/// Developer-mode sample for activity modes: emits a short burst of one activity's signature events
/// (combat, trading, mining, exploration, exobiology or hauling), so the mode detector lights up and,
/// with auto-switch on, the dashboard jumps to that mode's tab and back a minute later.
/// </summary>
public sealed class ModesSampleSource : JournalSampleSource
{
    /// <inheritdoc />
    public override string CardKey => "modes";

    /// <inheritdoc />
    public override string DisplayName => "Activity modes";

    private static readonly string[] Commodities = { "gold", "silver", "palladium", "tritium", "bertrandite" };

    /// <inheritdoc />
    public override IReadOnlyList<string> Sample(Random rng) => rng.Next(6) switch
    {
        0 => new[]
        {
            Event("UnderAttack", o => o["Target"] = "You"),
            Event("Bounty", o => { o["Target"] = "viper"; o["TotalReward"] = rng.Next(5, 200) * 1000; o["VictimFaction"] = "Kremainn Fleet"; }),
        },
        1 => new[]
        {
            Event("MarketSell", o =>
            {
                o["MarketID"] = 3228000000L + rng.Next(1000);
                o["Type"] = Pick(rng, Commodities);
                o["Count"] = rng.Next(1, 300);
                o["SellPrice"] = rng.Next(1000, 60000);
            }),
        },
        2 => new[]
        {
            Event("ProspectedAsteroid", o => { o["Content"] = "$AsteroidMaterialContent_High;"; o["Remaining"] = 100.0; o["Materials"] = new JsonArray(); }),
            Event("MiningRefined", o => o["Type"] = "$platinum_name;"),
        },
        3 => new[]
        {
            Event("FSSDiscoveryScan", o => { o["Progress"] = 0.4; o["BodyCount"] = rng.Next(3, 40); o["NonBodyCount"] = 0; }),
        },
        4 => new[]
        {
            Event("ScanOrganic", o => { o["ScanType"] = "Log"; o["Genus"] = "$Codex_Ent_Bacterial_Genus_Name;"; o["Species"] = "$Codex_Ent_Bacterial_01_Name;"; }),
        },
        _ => new[]
        {
            Event("ColonisationContribution", o =>
            {
                o["MarketID"] = 3960000000L + rng.Next(1000);
                o["Contributions"] = new JsonArray(new JsonObject { ["Name"] = "$steel_name;", ["Amount"] = rng.Next(1, 700) });
            }),
        },
    };
}
