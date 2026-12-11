using System.Text.Json.Nodes;

namespace EDNexus.Core.Dev;

/// <summary>
/// Drives the Stats card offline: one <c>Statistics</c> event shaped like the 4.5 journal's, with
/// figures scaled to a random career length so the numbers hang together (a long career has more
/// jumps, more wealth and more hours than a short one).
/// </summary>
public sealed class StatisticsSampleSource : JournalSampleSource
{
    public override string CardKey => "stats";
    public override string DisplayName => "Stats";

    public override IReadOnlyList<string> Sample(Random rng)
    {
        // Career length drives everything else, from a fortnight's casual play to a veteran's decade.
        var hours = rng.Next(20, 3000);
        long Scaled(double perHour) => (long)(hours * perHour * (0.3 + rng.NextDouble() * 1.4));

        // Each commander leans into a couple of activities; the rest stay small or untouched.
        double Focus() => rng.Next(100) < 35 ? 1 : rng.Next(100) < 50 ? 0.1 : 0;
        var trade = Focus();
        var exo = Focus();
        var mining = Focus();
        var combat = Focus();
        var explore = Math.Max(0.1, Focus());

        var tradeProfit = Scaled(3_000_000 * trade);
        var exoProfit = Scaled(2_000_000 * exo);
        var miningProfit = Scaled(2_500_000 * mining);
        var bountyProfit = Scaled(300_000 * combat);
        var exploreProfit = Scaled(400_000 * explore);
        var jumps = Scaled(5 * Math.Max(explore, 0.4));

        return new[]
        {
            Event("Statistics", o =>
            {
                o["Bank_Account"] = new JsonObject
                {
                    ["Current_Wealth"] = 1_000_000 + (tradeProfit + exoProfit + miningProfit + bountyProfit + exploreProfit) * 3 / 4,
                    ["Spent_On_Ships"] = Scaled(60_000),
                    ["Spent_On_Outfitting"] = Scaled(200_000),
                    ["Spent_On_Repairs"] = Scaled(10_000),
                    ["Spent_On_Insurance"] = Scaled(8_000),
                    ["Insurance_Claims"] = rng.Next(0, 40),
                    ["Owned_Ship_Count"] = rng.Next(1, 30),
                };
                o["Combat"] = new JsonObject
                {
                    ["Bounties_Claimed"] = Scaled(2 * combat),
                    ["Bounty_Hunting_Profit"] = bountyProfit,
                    ["Combat_Bonds"] = Scaled(0.5 * combat),
                    ["Combat_Bond_Profits"] = Scaled(40_000 * combat),
                    ["OnFoot_Combat_Bonds_Profits"] = Scaled(2_000 * combat),
                    ["Assassinations"] = Scaled(0.05 * combat),
                    ["Assassination_Profits"] = Scaled(20_000 * combat),
                    ["Highest_Single_Reward"] = rng.Next(10_000, 3_000_000),
                    ["ConflictZone_Total_Wins"] = Scaled(0.02 * combat),
                };
                o["Crime"] = new JsonObject
                {
                    ["Fines"] = rng.Next(0, 120),
                    ["Total_Fines"] = rng.Next(0, 400_000),
                    ["Bounties_Received"] = rng.Next(0, 90),
                    ["Total_Bounties"] = rng.Next(0, 200_000),
                    ["Highest_Bounty"] = rng.Next(0, 20_000),
                };
                o["Smuggling"] = new JsonObject
                {
                    ["Black_Markets_Traded_With"] = rng.Next(0, 20),
                    ["stolenGoods_Profits"] = rng.Next(0, 500_000),
                    ["illegalGoods_Profits"] = rng.Next(0, 500_000),
                };
                o["Trading"] = new JsonObject
                {
                    ["Markets_Traded_With"] = rng.Next(1, 300),
                    ["Market_Profits"] = tradeProfit,
                    ["Resources_Traded"] = Scaled(150 * Math.Max(trade, 0.05)),
                    // The game writes this one as a fraction; the parser must cope.
                    ["Average_Profit"] = Math.Round(rng.NextDouble() * 9_000_000, 7),
                    ["Highest_Single_Transaction"] = rng.Next(10_000, 200_000_000),
                };
                o["Mining"] = new JsonObject
                {
                    ["Mining_Profits"] = miningProfit,
                    ["Quantity_Mined"] = Scaled(2 * mining),
                    ["Materials_Collected"] = Scaled(3),
                };
                o["Exploration"] = new JsonObject
                {
                    ["Systems_Visited"] = jumps * 3 / 5,
                    ["Exploration_Profits"] = exploreProfit,
                    ["Highest_Payout"] = rng.Next(5_000, 8_000_000),
                    ["Total_Hyperspace_Distance"] = jumps * rng.Next(12, 45),
                    ["Total_Hyperspace_Jumps"] = jumps,
                    ["Greatest_Distance_From_Start"] = Math.Round(rng.NextDouble() * 66_000, 6),
                    ["Time_Played"] = hours * 3600L + rng.Next(0, 3600),
                    ["First_Footfalls"] = rng.Next(0, 80),
                    ["Planet_Footfalls"] = rng.Next(0, 200),
                };
                o["Passengers"] = new JsonObject
                {
                    ["Passengers_Missions_Bulk"] = rng.Next(0, 50),
                    ["Passengers_Missions_VIP"] = rng.Next(0, 50),
                    ["Passengers_Missions_Delivered"] = rng.Next(0, 500),
                    ["Passengers_Missions_Ejected"] = rng.Next(0, 5),
                };
                o["Search_And_Rescue"] = new JsonObject
                {
                    ["SearchRescue_Traded"] = rng.Next(0, 300),
                    ["SearchRescue_Profit"] = rng.Next(0, 8_000_000),
                    ["SearchRescue_Count"] = rng.Next(0, 80),
                };
                o["Crafting"] = new JsonObject
                {
                    ["Count_Of_Used_Engineers"] = rng.Next(0, 30),
                    ["Recipes_Generated"] = rng.Next(0, 600),
                };
                o["Multicrew"] = new JsonObject
                {
                    ["Multicrew_Time_Total"] = rng.Next(0, 200_000),
                    ["Multicrew_Credits_Total"] = rng.Next(0, 2_000_000),
                };
                o["Material_Trader_Stats"] = new JsonObject
                {
                    ["Trades_Completed"] = rng.Next(0, 150),
                    ["Materials_Traded"] = rng.Next(0, 4_000),
                };
                // About half of commanders own a carrier; the rest have an all-zero section.
                o["FLEETCARRIER"] = rng.Next(2) == 0
                    ? new JsonObject
                    {
                        ["FLEETCARRIER_TOTAL_JUMPS"] = 0,
                        ["FLEETCARRIER_DISTANCE_TRAVELLED"] = 0,
                        ["FLEETCARRIER_TRADEPROFIT_TOTAL"] = 0,
                    }
                    : new JsonObject
                    {
                        ["FLEETCARRIER_TOTAL_JUMPS"] = rng.Next(1, 600),
                        ["FLEETCARRIER_DISTANCE_TRAVELLED"] = Math.Round(rng.NextDouble() * 200_000, 6),
                        ["FLEETCARRIER_TRADEPROFIT_TOTAL"] = rng.Next(0, 1_500_000_000),
                        ["FLEETCARRIER_EXPORT_TOTAL"] = rng.Next(0, 200_000),
                        ["FLEETCARRIER_IMPORT_TOTAL"] = rng.Next(0, 200_000),
                    };
                o["Exobiology"] = new JsonObject
                {
                    ["Organic_Data_Profits"] = exoProfit,
                    ["Organic_Data"] = Scaled(0.1 * exo),
                    ["First_Logged_Profits"] = exoProfit * 2 / 3,
                    ["First_Logged"] = Scaled(0.08 * exo),
                    ["Organic_Species_Encountered"] = rng.Next(0, 120),
                    ["Organic_Systems"] = rng.Next(0, 80),
                    ["Organic_Planets"] = rng.Next(0, 150),
                };
            }),
        };
    }
}
