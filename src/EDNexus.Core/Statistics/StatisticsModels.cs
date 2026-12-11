namespace EDNexus.Core.Statistics;

/// <summary>
/// The commander's lifetime statistics as of the last <c>Statistics</c> journal event (written once at
/// login). Each section is null when the event left it out, and each figure inside a section is null
/// when the game did not write that field — so the card can tell "zero" from "not reported".
/// </summary>
/// <param name="Timestamp">When the game wrote the snapshot.</param>
public sealed record CommanderStatistics(
    DateTimeOffset Timestamp,
    BankStatistics? Bank,
    CombatStatistics? Combat,
    CrimeStatistics? Crime,
    SmugglingStatistics? Smuggling,
    TradingStatistics? Trading,
    MiningStatistics? Mining,
    ExplorationStatistics? Exploration,
    ExobiologyStatistics? Exobiology,
    PassengerStatistics? Passengers,
    SearchAndRescueStatistics? SearchAndRescue,
    CraftingStatistics? Crafting,
    MulticrewStatistics? Multicrew,
    MaterialTraderStatistics? MaterialTrader,
    FleetCarrierStatistics? FleetCarrier,
    CqcStatistics? Cqc)
{
    /// <summary>
    /// Lifetime credits earned per activity, highest first. Only activities the snapshot reports with
    /// a figure above zero are listed. Fleet-carrier trade is left out: the game reports its gross
    /// sales, not a profit, so it would not compare fairly with the others.
    /// </summary>
    public IReadOnlyList<ActivityEarnings> Earnings
    {
        get
        {
            var all = new (StatisticsActivity Activity, long? Credits)[]
            {
                (StatisticsActivity.Trading, Trading?.MarketProfits),
                (StatisticsActivity.Exobiology, Exobiology?.OrganicDataProfits),
                (StatisticsActivity.Mining, Mining?.MiningProfits),
                (StatisticsActivity.Exploration, Exploration?.ExplorationProfits),
                (StatisticsActivity.BountyHunting, Combat?.BountyHuntingProfit),
                (StatisticsActivity.CombatBonds, Sum(Combat?.CombatBondProfits, Combat?.OnFootCombatBondProfits)),
                (StatisticsActivity.Assassinations, Combat?.AssassinationProfits),
                (StatisticsActivity.Smuggling, Sum(Smuggling?.StolenGoodsProfits, Smuggling?.IllegalGoodsProfits)),
                (StatisticsActivity.SearchAndRescue, SearchAndRescue?.SearchRescueProfit),
                (StatisticsActivity.Multicrew, Multicrew?.CreditsTotal),
                (StatisticsActivity.Cqc, Cqc?.CreditsEarned),
            };

            return all
                .Where(a => a.Credits is > 0)
                .Select(a => new ActivityEarnings(a.Activity, a.Credits!.Value))
                .OrderByDescending(a => a.Credits)
                .ToList();
        }
    }

    private static long? Sum(long? a, long? b) => a is null && b is null ? null : (a ?? 0) + (b ?? 0);
}

/// <summary>An activity the commander earns credits from, as the Stats card groups them.</summary>
public enum StatisticsActivity
{
    Trading,
    Exobiology,
    Mining,
    Exploration,
    BountyHunting,
    CombatBonds,
    Assassinations,
    Smuggling,
    SearchAndRescue,
    Multicrew,
    Cqc,
}

/// <summary>Lifetime credits earned from one activity.</summary>
public sealed record ActivityEarnings(StatisticsActivity Activity, long Credits);

/// <summary>The <c>Bank_Account</c> section.</summary>
public sealed record BankStatistics(
    long? CurrentWealth,
    long? OwnedShipCount,
    long? SpentOnShips,
    long? SpentOnOutfitting,
    long? SpentOnRepairs,
    long? SpentOnInsurance,
    long? InsuranceClaims);

/// <summary>The <c>Combat</c> section.</summary>
public sealed record CombatStatistics(
    long? BountiesClaimed,
    long? BountyHuntingProfit,
    long? CombatBonds,
    long? CombatBondProfits,
    long? OnFootCombatBondProfits,
    long? Assassinations,
    long? AssassinationProfits,
    long? HighestSingleReward,
    long? ConflictZonesWon);

/// <summary>The <c>Crime</c> section.</summary>
public sealed record CrimeStatistics(
    long? Fines,
    long? TotalFines,
    long? BountiesReceived,
    long? TotalBounties,
    long? HighestBounty);

/// <summary>The <c>Smuggling</c> section.</summary>
public sealed record SmugglingStatistics(
    long? BlackMarketsTradedWith,
    long? StolenGoodsProfits,
    long? IllegalGoodsProfits);

/// <summary>The <c>Trading</c> section.</summary>
public sealed record TradingStatistics(
    long? MarketsTradedWith,
    long? MarketProfits,
    long? ResourcesTraded,
    long? HighestSingleTransaction);

/// <summary>The <c>Mining</c> section.</summary>
public sealed record MiningStatistics(
    long? MiningProfits,
    long? QuantityMined,
    long? MaterialsCollected);

/// <summary>The <c>Exploration</c> section, which also carries the lifetime time played.</summary>
public sealed record ExplorationStatistics(
    long? SystemsVisited,
    long? ExplorationProfits,
    long? HighestPayout,
    long? TotalHyperspaceJumps,
    double? TotalHyperspaceDistance,
    double? GreatestDistanceFromStart,
    TimeSpan? TimePlayed,
    long? FirstFootfalls,
    long? PlanetFootfalls);

/// <summary>The <c>Exobiology</c> section.</summary>
public sealed record ExobiologyStatistics(
    long? OrganicDataProfits,
    long? OrganicDataSold,
    long? FirstLogged,
    long? FirstLoggedProfits,
    long? SpeciesEncountered,
    long? OrganicSystems,
    long? OrganicPlanets);

/// <summary>The <c>Passengers</c> section.</summary>
public sealed record PassengerStatistics(
    long? Bulk,
    long? Vip,
    long? Delivered,
    long? Ejected);

/// <summary>The <c>Search_And_Rescue</c> section.</summary>
public sealed record SearchAndRescueStatistics(
    long? SearchRescueTraded,
    long? SearchRescueProfit,
    long? SearchRescueCount);

/// <summary>The <c>Crafting</c> section.</summary>
public sealed record CraftingStatistics(
    long? EngineersUsed,
    long? RecipesGenerated);

/// <summary>The <c>Multicrew</c> section.</summary>
public sealed record MulticrewStatistics(
    TimeSpan? TimeTotal,
    long? CreditsTotal);

/// <summary>The <c>Material_Trader_Stats</c> section.</summary>
public sealed record MaterialTraderStatistics(
    long? TradesCompleted,
    long? MaterialsTraded);

/// <summary>The fleet-carrier section (<c>FLEETCARRIER</c> in the 4.x journal).</summary>
public sealed record FleetCarrierStatistics(
    long? TotalJumps,
    double? DistanceTravelled,
    long? TradeProfitTotal,
    long? ExportTotal,
    long? ImportTotal);

/// <summary>The <c>CQC</c> section (absent from many journals).</summary>
public sealed record CqcStatistics(
    long? CreditsEarned,
    TimeSpan? TimePlayed,
    long? Kills);
