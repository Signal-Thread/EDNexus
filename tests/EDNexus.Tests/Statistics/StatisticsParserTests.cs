using System;
using System.Linq;
using EDNexus.Core.Dev;
using SignalThread.Elite.Journal;
using EDNexus.Core.Statistics;
using Xunit;

namespace EDNexus.Tests.Statistics;

public class StatisticsParserTests
{
    private static JournalEntry Entry(string json)
    {
        Assert.True(JournalEntry.TryParse(json, historical: false, out var entry));
        return entry;
    }

    /// <summary>A trimmed copy of a real 4.5 Statistics event (field names as the game writes them).</summary>
    private const string Full = """
        { "timestamp":"2026-12-10T01:27:36Z", "event":"Statistics",
          "Bank_Account":{ "Current_Wealth":7813497466, "Spent_On_Ships":138414818, "Spent_On_Outfitting":646598692,
            "Spent_On_Repairs":34586664, "Spent_On_Insurance":22965852, "Insurance_Claims":34, "Owned_Ship_Count":13 },
          "Combat":{ "Bounties_Claimed":1569, "Bounty_Hunting_Profit":168643457, "Combat_Bonds":841,
            "Combat_Bond_Profits":36558652, "Assassinations":49, "Assassination_Profits":24330573,
            "Highest_Single_Reward":2129292, "OnFoot_Combat_Bonds_Profits":3887021, "ConflictZone_Total_Wins":17 },
          "Crime":{ "Fines":88, "Total_Fines":281066, "Bounties_Received":78, "Total_Bounties":106600, "Highest_Bounty":5000 },
          "Smuggling":{ "Black_Markets_Traded_With":11, "stolenGoods_Profits":140746, "illegalGoods_Profits":116896 },
          "Trading":{ "Markets_Traded_With":160, "Market_Profits":6160283731, "Resources_Traded":358485,
            "Average_Profit":8700965.7217514, "Highest_Single_Transaction":192491340 },
          "Mining":{ "Mining_Profits":439923738, "Quantity_Mined":3838, "Materials_Collected":7297 },
          "Exploration":{ "Systems_Visited":2788, "Exploration_Profits":94923993, "Highest_Payout":4653010,
            "Total_Hyperspace_Distance":80641, "Total_Hyperspace_Jumps":4781,
            "Greatest_Distance_From_Start":5269.6083922263, "Time_Played":4020120, "First_Footfalls":50, "Planet_Footfalls":99 },
          "Passengers":{ "Passengers_Missions_Bulk":0, "Passengers_Missions_VIP":0, "Passengers_Missions_Delivered":0,
            "Passengers_Missions_Ejected":0 },
          "Search_And_Rescue":{ "SearchRescue_Traded":171, "SearchRescue_Profit":3835663, "SearchRescue_Count":49 },
          "Crafting":{ "Count_Of_Used_Engineers":7, "Recipes_Generated":344 },
          "Multicrew":{ "Multicrew_Time_Total":99071, "Multicrew_Credits_Total":295321 },
          "Material_Trader_Stats":{ "Trades_Completed":71, "Materials_Traded":2540 },
          "FLEETCARRIER":{ "FLEETCARRIER_TOTAL_JUMPS":188, "FLEETCARRIER_DISTANCE_TRAVELLED":59770.075680605,
            "FLEETCARRIER_TRADEPROFIT_TOTAL":1037518073, "FLEETCARRIER_EXPORT_TOTAL":103320, "FLEETCARRIER_IMPORT_TOTAL":114456 },
          "Exobiology":{ "Organic_Data_Profits":2406699188, "Organic_Data":146, "First_Logged_Profits":1799327600,
            "First_Logged":122, "Organic_Species_Encountered":43, "Organic_Systems":39, "Organic_Planets":66 } }
        """;

    [Fact]
    public void A_full_4_5_snapshot_parses_every_section()
    {
        var s = StatisticsParser.Parse(Entry(Full));

        Assert.NotNull(s);
        Assert.Equal(DateTimeOffset.Parse("2026-12-10T01:27:36Z"), s!.Timestamp);
        Assert.Equal(7_813_497_466, s.Bank!.CurrentWealth);
        Assert.Equal(13, s.Bank.OwnedShipCount);
        Assert.Equal(1569, s.Combat!.BountiesClaimed);
        Assert.Equal(17, s.Combat.ConflictZonesWon);
        Assert.Equal(88, s.Crime!.Fines);
        Assert.Equal(6_160_283_731, s.Trading!.MarketProfits);
        Assert.Equal(192_491_340, s.Trading.HighestSingleTransaction);
        Assert.Equal(439_923_738, s.Mining!.MiningProfits);
        Assert.Equal(4781, s.Exploration!.TotalHyperspaceJumps);
        Assert.Equal(5269.6083922263, s.Exploration.GreatestDistanceFromStart);
        Assert.Equal(TimeSpan.FromSeconds(4_020_120), s.Exploration.TimePlayed);
        Assert.Equal(2_406_699_188, s.Exobiology!.OrganicDataProfits);
        Assert.Equal(0, s.Passengers!.Delivered);
        Assert.Equal(49, s.SearchAndRescue!.SearchRescueCount);
        Assert.Equal(7, s.Crafting!.EngineersUsed);
        Assert.Equal(TimeSpan.FromSeconds(99_071), s.Multicrew!.TimeTotal);
        Assert.Equal(71, s.MaterialTrader!.TradesCompleted);
        // The 4.x journal writes FLEETCARRIER, not the documented FLEET_CARRIER.
        Assert.Equal(188, s.FleetCarrier!.TotalJumps);
        // No CQC section in this journal.
        Assert.Null(s.Cqc);
    }

    [Fact]
    public void Earnings_are_listed_highest_first_and_omit_zero_or_missing_activities()
    {
        var s = StatisticsParser.Parse(Entry(Full))!;

        var earnings = s.Earnings;
        Assert.Equal(StatisticsActivity.Trading, earnings[0].Activity);
        Assert.Equal(StatisticsActivity.Exobiology, earnings[1].Activity);
        Assert.Equal(earnings.OrderByDescending(e => e.Credits).Select(e => e.Activity), earnings.Select(e => e.Activity));
        // Space and on-foot combat bonds are one activity.
        Assert.Equal(36_558_652 + 3_887_021, earnings.Single(e => e.Activity == StatisticsActivity.CombatBonds).Credits);
        Assert.Equal(140_746 + 116_896, earnings.Single(e => e.Activity == StatisticsActivity.Smuggling).Credits);
        Assert.DoesNotContain(earnings, e => e.Activity == StatisticsActivity.Cqc);
    }

    [Fact]
    public void A_snapshot_with_no_sections_parses_to_all_nulls_and_no_earnings()
    {
        var s = StatisticsParser.Parse(Entry("""{ "timestamp":"2026-12-10T01:00:00Z", "event":"Statistics" }"""));

        Assert.NotNull(s);
        Assert.Null(s!.Bank);
        Assert.Null(s.Combat);
        Assert.Null(s.Exploration);
        Assert.Null(s.FleetCarrier);
        Assert.Empty(s.Earnings);
    }

    [Fact]
    public void Missing_or_malformed_fields_come_back_null_without_throwing()
    {
        var s = StatisticsParser.Parse(Entry("""
            { "timestamp":"2026-12-10T01:00:00Z", "event":"Statistics",
              "Bank_Account":{ "Current_Wealth":"lots" },
              "Combat":"not an object",
              "Exploration":{ "Systems_Visited":12, "Time_Played":-5, "Total_Hyperspace_Distance":null },
              "Trading":{ "Market_Profits":1.5e30 } }
            """))!;

        Assert.NotNull(s.Bank);
        Assert.Null(s.Bank!.CurrentWealth);
        Assert.Null(s.Bank.OwnedShipCount);
        Assert.Null(s.Combat);
        Assert.Equal(12, s.Exploration!.SystemsVisited);
        Assert.Null(s.Exploration.TimePlayed);
        Assert.Null(s.Exploration.TotalHyperspaceDistance);
        Assert.Null(s.Exploration.TotalHyperspaceJumps);
        Assert.Null(s.Trading!.MarketProfits);   // out of range for a long: dropped, not wrapped
        Assert.Empty(s.Earnings);
    }

    [Fact]
    public void Fractional_counts_are_rounded_and_the_older_carrier_section_name_is_read()
    {
        var s = StatisticsParser.Parse(Entry("""
            { "timestamp":"2026-12-10T01:00:00Z", "event":"Statistics",
              "Mining":{ "Mining_Profits":1234.6 },
              "FLEET_CARRIER":{ "FLEETCARRIER_TOTAL_JUMPS":3 },
              "CQC":{ "CQC_Credits_Earned":5000, "CQC_Time_Played":600, "CQC_Kills":4 } }
            """))!;

        Assert.Equal(1235, s.Mining!.MiningProfits);
        Assert.Equal(3, s.FleetCarrier!.TotalJumps);
        Assert.Equal(TimeSpan.FromMinutes(10), s.Cqc!.TimePlayed);
        Assert.Equal(new[] { StatisticsActivity.Cqc, StatisticsActivity.Mining }, s.Earnings.Select(e => e.Activity));
    }

    [Fact]
    public void Other_events_are_not_parsed()
    {
        Assert.Null(StatisticsParser.Parse(Entry("""{ "timestamp":"2026-12-10T01:00:00Z", "event":"Rank" }""")));
    }

    [Fact]
    public void The_tracker_keeps_the_newest_snapshot_and_ignores_an_older_one()
    {
        var bus = new JournalEventBus();
        var tracker = new StatisticsTracker(bus);
        var changes = 0;
        tracker.Changed += () => changes++;

        Assert.Null(tracker.Latest);
        bus.Publish(Entry(Full));
        bus.Publish(Entry("""{ "timestamp":"2026-12-01T00:00:00Z", "event":"Statistics", "Bank_Account":{ "Current_Wealth":1 } }"""));

        Assert.Equal(7_813_497_466, tracker.Latest!.Bank!.CurrentWealth);
        Assert.Equal(1, changes);

        bus.Publish(Entry("""{ "timestamp":"2026-12-11T00:00:00Z", "event":"Statistics", "Bank_Account":{ "Current_Wealth":2 } }"""));
        Assert.Equal(2, tracker.Latest!.Bank!.CurrentWealth);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void The_sample_source_drives_the_tracker_with_a_complete_snapshot()
    {
        var bus = new JournalEventBus();
        var tracker = new StatisticsTracker(bus);

        new DeveloperMode().Randomize(bus, new Random(20261210), "stats");

        var s = tracker.Latest;
        Assert.NotNull(s);
        Assert.True(s!.Bank!.CurrentWealth > 0);
        Assert.True(s.Exploration!.TimePlayed > TimeSpan.Zero);
        Assert.NotEmpty(s.Earnings);
    }
}
