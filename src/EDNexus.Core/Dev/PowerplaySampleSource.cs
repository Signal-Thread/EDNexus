using System.Text.Json.Nodes;
using EDNexus.Core.Powerplay;

namespace EDNexus.Core.Dev;

/// <summary>
/// Sample source for the Powerplay card. Emits what a pledged commander's journal shows: the login
/// <c>Powerplay</c> snapshot, a run of merit-earning activities each followed by its
/// <c>PowerplayMerits</c> grant (plus one grant with no activity, for the "Other" bucket), sometimes a
/// <c>PowerplayRank</c>, and an <c>FSDJump</c> carrying the Powerplay system fields.
/// </summary>
public sealed class PowerplaySampleSource : JournalSampleSource
{
    public override string CardKey => "powerplay";
    public override string DisplayName => "Powerplay";

    private static readonly string[] Powers =
    {
        "Aisling Duval", "Arissa Lavigny-Duval", "Archon Delaine", "Denton Patreus", "Edmund Mahon",
        "Felicia Winters", "Jerome Archer", "Li Yong-Rui", "Nakato Kaine", "Pranav Antal", "Yuri Grom",
        "Zemina Torval",
    };

    private static readonly string[] States = { "Exploited", "Fortified", "Stronghold", "Unoccupied" };

    // (event, payload builder) pairs for activities that earn merits.
    private static readonly (string Event, Action<JsonObject, Random> Build)[] Activities =
    {
        ("MarketSell", (o, r) => { o["Type"] = "gold"; o["Type_Localised"] = "Gold"; o["Count"] = r.Next(8, 300); o["SellPrice"] = 52000; o["TotalSale"] = 1_000_000; o["AvgPricePaid"] = 47000; }),
        ("Bounty", (o, r) => { o["Target"] = "python"; o["Target_Localised"] = "Python"; o["TotalReward"] = r.Next(20_000, 400_000); o["VictimFaction"] = "Pirates"; }),
        ("FactionKillBond", (o, r) => { o["Reward"] = r.Next(10_000, 100_000); o["AwardingFaction"] = "Alliance"; o["VictimFaction"] = "Federation"; }),
        ("MissionCompleted", (o, r) => { o["Faction"] = "Sirius Corporation"; o["Name"] = "Mission_Delivery_name"; o["LocalisedName"] = "Deliver goods"; o["MissionID"] = r.Next(1, int.MaxValue); o["Reward"] = r.Next(100_000, 2_000_000); }),
        ("MultiSellExplorationData", (o, r) => { o["Discovered"] = new JsonArray(); o["BaseValue"] = r.Next(100_000, 900_000); o["Bonus"] = 0; o["TotalEarnings"] = r.Next(100_000, 900_000); }),
        ("SellOrganicData", (o, r) => { o["MarketID"] = 128_000_000 + r.Next(1000); o["BioData"] = new JsonArray(); }),
        ("PowerplayDeliver", (o, r) => { o["Power"] = "Li Yong-Rui"; o["Type"] = "powerplay_goods"; o["Count"] = r.Next(10, 200); }),
        ("DataScanned", (o, _) => { o["Type"] = "$Datascan_DataLink;"; o["Type_Localised"] = "Data Link"; }),
    };

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var power = Pick(rng, Powers);
        var rank = rng.Next(1, 40);
        var table = PowerplayRankTable.Default;
        var low = table.MeritsFor(rank);
        var merits = low + (long)(rng.NextDouble() * (table.MeritsFor(rank + 1) - low - 1));

        var lines = new List<string>
        {
            Event("Powerplay", o =>
            {
                o["Power"] = power;
                o["Rank"] = rank;
                o["Merits"] = merits;
                o["TimePledged"] = rng.Next(3600, 60_000_000);
            }),
        };

        // A grant nothing explains, so the "Other" bucket shows too. Stamped a minute back so no
        // activity in this batch is close enough in time to claim it.
        var stray = rng.Next(5, 80);
        merits += stray;
        lines.Add(Merits(power, stray, merits, DateTimeOffset.UtcNow.AddMinutes(-1)));

        var count = rng.Next(3, 6);
        for (var i = 0; i < count; i++)
        {
            var (name, build) = Pick(rng, Activities);
            lines.Add(Event(name, o => build(o, rng)));
            var gained = rng.Next(5, 600);
            merits += gained;
            lines.Add(Merits(power, gained, merits));
        }

        // A rank-up only once the total has actually reached the next rank's threshold, as the game
        // does: top the total up with one more grant (after an activity that earns it) when needed.
        if (rng.Next(100) < 35)
        {
            var needed = table.MeritsFor(rank + 1) - merits;
            if (needed > 0)
            {
                var (name, build) = Pick(rng, Activities);
                lines.Add(Event(name, o => build(o, rng)));
                merits += needed;
                lines.Add(Merits(power, needed, merits));
            }
            lines.Add(Event("PowerplayRank", o => { o["Power"] = power; o["Rank"] = rank + 1; }));
        }

        var state = Pick(rng, States);
        lines.Add(Event("FSDJump", o =>
        {
            o["StarSystem"] = Pick(rng, SamplePools.Systems);
            o["SystemAddress"] = rng.NextInt64(1, 1L << 40);
            o["StarPos"] = new JsonArray(rng.Next(-500, 500), rng.Next(-100, 100), rng.Next(-500, 500));
            o["JumpDist"] = Math.Round(rng.NextDouble() * 40, 2);
            if (state == "Unoccupied")
            {
                o["Powers"] = new JsonArray(Pick(rng, Powers), power);
                o["PowerplayState"] = state;
                o["PowerplayConflictProgress"] = new JsonArray(
                    new JsonObject { ["Power"] = power, ["ConflictProgress"] = Math.Round(rng.NextDouble(), 4) },
                    new JsonObject { ["Power"] = Pick(rng, Powers), ["ConflictProgress"] = Math.Round(rng.NextDouble() * 0.5, 4) });
                return;
            }
            var controlling = rng.Next(100) < 60 ? power : Pick(rng, Powers);
            o["ControllingPower"] = controlling;
            o["Powers"] = new JsonArray(controlling, Pick(rng, Powers));
            o["PowerplayState"] = state;
            o["PowerplayStateControlProgress"] = Math.Round(rng.NextDouble(), 6);
            o["PowerplayStateReinforcement"] = rng.Next(0, 20_000);
            o["PowerplayStateUndermining"] = rng.Next(0, 20_000);
        }));

        return lines;
    }

    private static string Merits(string power, long gained, long total, DateTimeOffset? at = null) => Event("PowerplayMerits", o =>
    {
        if (at is { } when) o["timestamp"] = when.ToString("o");
        o["Power"] = power;
        o["MeritsGained"] = gained;
        o["TotalMerits"] = total;
    });
}
