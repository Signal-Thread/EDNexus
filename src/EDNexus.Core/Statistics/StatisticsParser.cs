using System.Text.Json;
using SignalThread.Elite.Journal;

namespace EDNexus.Core.Statistics;

/// <summary>
/// Reads a <c>Statistics</c> journal event into a <see cref="CommanderStatistics"/>. Defensive
/// throughout: a section the event leaves out, or one that is not an object, comes back null; a field
/// that is missing or not a number comes back null; nothing throws.
/// </summary>
/// <remarks>
/// Frontier renames and adds sections between updates (the 4.x journal writes <c>FLEETCARRIER</c>
/// where the documentation says <c>FLEET_CARRIER</c>, and <c>CQC</c> is often missing), so each
/// section is looked up under every name it has been seen with. Counts are sometimes written as
/// fractions (<c>Average_Profit</c> is), so a whole-number field that arrives fractional is rounded
/// rather than dropped.
/// </remarks>
public static class StatisticsParser
{
    /// <summary>Parse one <c>Statistics</c> event. Returns null for any other event.</summary>
    public static CommanderStatistics? Parse(JournalEntry e)
    {
        if (e.Event != "Statistics" || e.Raw.ValueKind != JsonValueKind.Object) return null;

        var raw = e.Raw;
        return new CommanderStatistics(
            e.Timestamp,
            Read(raw, s => new BankStatistics(
                s.Long("Current_Wealth"),
                s.Long("Owned_Ship_Count"),
                s.Long("Spent_On_Ships"),
                s.Long("Spent_On_Outfitting"),
                s.Long("Spent_On_Repairs"),
                s.Long("Spent_On_Insurance"),
                s.Long("Insurance_Claims")), "Bank_Account"),
            Read(raw, s => new CombatStatistics(
                s.Long("Bounties_Claimed"),
                s.Long("Bounty_Hunting_Profit"),
                s.Long("Combat_Bonds"),
                s.Long("Combat_Bond_Profits"),
                s.Long("OnFoot_Combat_Bonds_Profits"),
                s.Long("Assassinations"),
                s.Long("Assassination_Profits"),
                s.Long("Highest_Single_Reward"),
                s.Long("ConflictZone_Total_Wins")), "Combat"),
            Read(raw, s => new CrimeStatistics(
                s.Long("Fines"),
                s.Long("Total_Fines"),
                s.Long("Bounties_Received"),
                s.Long("Total_Bounties"),
                s.Long("Highest_Bounty")), "Crime"),
            Read(raw, s => new SmugglingStatistics(
                s.Long("Black_Markets_Traded_With"),
                s.Long("stolenGoods_Profits") ?? s.Long("Black_Markets_Profits"),
                s.Long("illegalGoods_Profits")), "Smuggling"),
            Read(raw, s => new TradingStatistics(
                s.Long("Markets_Traded_With"),
                s.Long("Market_Profits"),
                s.Long("Resources_Traded"),
                s.Long("Highest_Single_Transaction")), "Trading"),
            Read(raw, s => new MiningStatistics(
                s.Long("Mining_Profits"),
                s.Long("Quantity_Mined"),
                s.Long("Materials_Collected")), "Mining"),
            Read(raw, s => new ExplorationStatistics(
                s.Long("Systems_Visited"),
                s.Long("Exploration_Profits"),
                s.Long("Highest_Payout"),
                s.Long("Total_Hyperspace_Jumps"),
                s.Double("Total_Hyperspace_Distance"),
                s.Double("Greatest_Distance_From_Start"),
                s.Seconds("Time_Played"),
                s.Long("First_Footfalls"),
                s.Long("Planet_Footfalls")), "Exploration"),
            Read(raw, s => new ExobiologyStatistics(
                s.Long("Organic_Data_Profits"),
                s.Long("Organic_Data"),
                s.Long("First_Logged"),
                s.Long("First_Logged_Profits"),
                s.Long("Organic_Species_Encountered"),
                s.Long("Organic_Systems"),
                s.Long("Organic_Planets")), "Exobiology"),
            Read(raw, s => new PassengerStatistics(
                s.Long("Passengers_Missions_Bulk"),
                s.Long("Passengers_Missions_VIP"),
                s.Long("Passengers_Missions_Delivered"),
                s.Long("Passengers_Missions_Ejected")), "Passengers"),
            Read(raw, s => new SearchAndRescueStatistics(
                s.Long("SearchRescue_Traded"),
                s.Long("SearchRescue_Profit"),
                s.Long("SearchRescue_Count")), "Search_And_Rescue"),
            Read(raw, s => new CraftingStatistics(
                s.Long("Count_Of_Used_Engineers"),
                s.Long("Recipes_Generated")), "Crafting"),
            Read(raw, s => new MulticrewStatistics(
                s.Seconds("Multicrew_Time_Total"),
                s.Long("Multicrew_Credits_Total")), "Multicrew"),
            Read(raw, s => new MaterialTraderStatistics(
                s.Long("Trades_Completed"),
                s.Long("Materials_Traded")), "Material_Trader_Stats"),
            Read(raw, s => new FleetCarrierStatistics(
                s.Long("FLEETCARRIER_TOTAL_JUMPS"),
                s.Double("FLEETCARRIER_DISTANCE_TRAVELLED"),
                s.Long("FLEETCARRIER_TRADEPROFIT_TOTAL"),
                s.Long("FLEETCARRIER_EXPORT_TOTAL"),
                s.Long("FLEETCARRIER_IMPORT_TOTAL")), "FLEETCARRIER", "FLEET_CARRIER"),
            Read(raw, s => new CqcStatistics(
                s.Long("CQC_Credits_Earned"),
                s.Seconds("CQC_Time_Played"),
                s.Long("CQC_Kills")), "CQC"));
    }

    private static T? Read<T>(JsonElement raw, Func<Section, T> build, params string[] names) where T : class
    {
        foreach (var name in names)
            if (raw.TryGetProperty(name, out var section) && section.ValueKind == JsonValueKind.Object)
                return build(new Section(section));
        return null;
    }

    /// <summary>One section object, with the same forgiving scalar reads as <see cref="JournalEntry"/>.</summary>
    private readonly struct Section(JsonElement element)
    {
        public long? Long(string prop)
        {
            if (!element.TryGetProperty(prop, out var e) || e.ValueKind != JsonValueKind.Number) return null;
            if (e.TryGetInt64(out var whole)) return whole;
            return e.TryGetDouble(out var d) && double.IsFinite(d) && Math.Abs(d) < long.MaxValue
                ? (long)Math.Round(d)
                : null;
        }

        public double? Double(string prop)
            => element.TryGetProperty(prop, out var e) && e.ValueKind == JsonValueKind.Number
               && e.TryGetDouble(out var d) && double.IsFinite(d)
                ? d
                : null;

        /// <summary>A duration the game writes as whole seconds. Negative values are treated as absent.</summary>
        public TimeSpan? Seconds(string prop)
            => Long(prop) is { } s and >= 0 && s <= (long)TimeSpan.MaxValue.TotalSeconds
                ? TimeSpan.FromSeconds(s)
                : null;
    }
}
