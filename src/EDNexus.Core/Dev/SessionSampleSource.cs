using System.Text.Json.Nodes;

namespace EDNexus.Core.Dev;

/// <summary>
/// Sample source for the Session card: a whole play session in one batch. It closes whatever session was
/// open (<c>Shutdown</c>), opens a new one with a <c>LoadGame</c> about ninety minutes back, then plays a
/// spread of earning and spending events across that time (trade, mining, missions, combat, exploration,
/// exobiology, fuel and repairs, a module purchase) and ends with a <c>Shutdown</c>, so the ledger, the
/// per-activity rates and the end-of-session summary are all exercised through the real parsers.
/// </summary>
/// <remarks>
/// Timestamps are spaced through the past ninety minutes rather than all "now", because the session's
/// active time and every per-hour figure are measured on journal time.
/// </remarks>
public sealed class SessionSampleSource : JournalSampleSource
{
    public override string CardKey => "session";
    public override string DisplayName => "Session";

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var now = DateTimeOffset.UtcNow;
        var start = now.AddMinutes(-90);
        var minute = 0;
        var lines = new List<string>();

        string At(string name, Action<JsonObject> build, int advance = 1)
        {
            minute = Math.Min(89, minute + advance);
            var o = new JsonObject
            {
                ["timestamp"] = start.AddMinutes(minute).ToString("o"),
                ["event"] = name,
            };
            build(o);
            return o.ToJsonString();
        }

        // Close whatever came before, so this batch is a session of its own.
        lines.Add(Event("Shutdown", _ => { }));
        lines.Add(new JsonObject
        {
            ["timestamp"] = start.ToString("o"),
            ["event"] = "LoadGame",
            ["FID"] = SamplePools.CommanderFid,
            ["Commander"] = Pick(rng, SamplePools.Commanders),
            ["Ship"] = "python",
            ["Ship_Localised"] = "Python",
            ["GameMode"] = "Solo",
            ["Credits"] = rng.NextInt64(50_000_000, 2_000_000_000),
        }.ToJsonString());

        // Trade: buy low, sell higher a jump or two later.
        var (sym, loc) = Pick(rng, SamplePools.Commodities);
        var count = rng.Next(100, 720);
        var buy = rng.Next(2_000, 30_000);
        var sell = buy + rng.Next(-500, 9_000);
        lines.Add(At("MarketBuy", o => { o["MarketID"] = 3_221_000_001L; o["Type"] = sym; o["Type_Localised"] = loc; o["Count"] = count; o["BuyPrice"] = buy; o["TotalCost"] = (long)buy * count; }));
        for (var i = 0; i < 3; i++) lines.Add(At("FSDJump", o => o["StarSystem"] = Pick(rng, SamplePools.Systems), advance: 3));
        lines.Add(At("MarketSell", o => { o["MarketID"] = 3_221_000_002L; o["Type"] = sym; o["Type_Localised"] = loc; o["Count"] = count; o["SellPrice"] = sell; o["TotalSale"] = (long)sell * count; o["AvgPricePaid"] = buy; }, advance: 4));
        lines.Add(At("RefuelAll", o => { o["Cost"] = rng.Next(200, 3_000); o["Amount"] = 12.5; }));

        // Mining: prospect, refine, sell what was refined.
        var refined = rng.Next(8, 24);
        lines.Add(At("ProspectedAsteroid", o => { o["Content"] = "$AsteroidMaterialContent_High;"; o["Remaining"] = 100.0; }, advance: 3));
        for (var i = 0; i < refined; i++)
            lines.Add(At("MiningRefined", o => { o["Type"] = "$painite_name;"; o["Type_Localised"] = "Painite"; }));
        var painite = rng.Next(150_000, 320_000);
        lines.Add(At("MarketSell", o => { o["MarketID"] = 3_221_000_003L; o["Type"] = "painite"; o["Count"] = refined; o["SellPrice"] = painite; o["TotalSale"] = (long)painite * refined; o["AvgPricePaid"] = 0; }, advance: 4));
        lines.Add(At("Repair", o => { o["Items"] = new JsonArray("Hull"); o["Cost"] = rng.Next(300, 6_000); }));
        lines.Add(At("BuyDrones", o => { o["Type"] = "Drones"; o["Count"] = 40; o["BuyPrice"] = 101; o["TotalCost"] = 4_040; }));

        // Missions and combat.
        lines.Add(At("MissionAccepted", o => { o["Name"] = "Mission_Massacre"; o["MissionID"] = 1; }, advance: 2));
        for (var i = 0; i < 4; i++)
            lines.Add(At("Bounty", o => { o["TotalReward"] = rng.Next(20_000, 400_000); o["Target"] = "python"; }, advance: 2));
        lines.Add(At("RedeemVoucher", o => { o["Type"] = "bounty"; o["Amount"] = rng.Next(200_000, 1_500_000); }, advance: 2));
        lines.Add(At("MissionCompleted", o => { o["Name"] = "Mission_Massacre"; o["LocalisedName"] = "Kill pirates"; o["MissionID"] = 1; o["Reward"] = rng.Next(1_000_000, 12_000_000); }));
        if (rng.Next(100) < 30)
            lines.Add(At("Resurrect", o => { o["Option"] = "rebuy"; o["Cost"] = rng.Next(1_000_000, 8_000_000); o["Bankrupt"] = false; }));

        // Exploration and exobiology.
        for (var i = 0; i < 4; i++)
            lines.Add(At("Scan", o => { o["ScanType"] = "Detailed"; o["BodyName"] = "Sample body " + i; }, advance: 2));
        lines.Add(At("ScanOrganic", o => { o["ScanType"] = "Analyse"; o["Genus"] = "$Codex_Ent_Stratum_Genus_Name;"; o["Species"] = "$Codex_Ent_Stratum_07_Name;"; o["SystemAddress"] = 1L; o["Body"] = 1; }, advance: 3));
        lines.Add(At("MultiSellExplorationData", o => { o["Discovered"] = new JsonArray(); o["BaseValue"] = 2_000_000; o["Bonus"] = 40_000; o["TotalEarnings"] = rng.Next(500_000, 6_000_000); }, advance: 3));
        lines.Add(At("SellOrganicData", o =>
        {
            o["MarketID"] = 3_221_000_004L;
            o["BioData"] = new JsonArray(new JsonObject
            {
                ["Genus"] = "$Codex_Ent_Stratum_Genus_Name;",
                ["Species"] = "$Codex_Ent_Stratum_07_Name;",
                ["Species_Localised"] = "Stratum Tectonicas",
                ["Value"] = 19_010_800,
                ["Bonus"] = rng.Next(100) < 30 ? 76_043_200 : 0,
            });
        }));

        // A little investment, kept apart from the rate.
        lines.Add(At("ModuleBuy", o => { o["Slot"] = "Slot01_Size6"; o["BuyItem"] = "$int_shieldgenerator_size6_class5_name;"; o["BuyItem_Localised"] = "Shield Generator"; o["BuyPrice"] = rng.Next(1_000_000, 16_000_000); o["SellPrice"] = 0; }, advance: 2));

        lines.Add(At("Shutdown", _ => { }, advance: 89));
        return lines;
    }
}
