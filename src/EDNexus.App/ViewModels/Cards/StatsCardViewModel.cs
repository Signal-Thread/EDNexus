using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using EDNexus.Core.State;
using EDNexus.Core.Statistics;
using Strings = EDNexus.App.Resources.StatsCardStrings;

namespace EDNexus.App.ViewModels;

/// <summary>
/// Lifetime stats from the game's login <c>Statistics</c> snapshot: total wealth, time played, credits
/// earned per activity, and a few combat, exploration and trade highlights.
/// </summary>
/// <remarks>
/// The snapshot only changes at login, so the card rebuilds only when a newer one arrives. A figure
/// the game did not write is left off rather than shown as zero.
/// </remarks>
public sealed partial class StatsCardViewModel : CardViewModel
{
    private CommanderStatistics? _shown;

    public StatsCardViewModel(DashboardContext context) : base(context, "stats", Strings.Title, 452) { }

    /// <summary>False until the first snapshot arrives; the card then shows its empty note.</summary>
    [ObservableProperty] private bool _hasData;

    [ObservableProperty] private string _wealth = "";
    [ObservableProperty] private bool _hasWealth;
    [ObservableProperty] private string _timePlayed = "";
    [ObservableProperty] private bool _hasTimePlayed;
    [ObservableProperty] private string _snapshotNote = "";

    /// <summary>Credits earned per activity, highest first.</summary>
    public ObservableCollection<StatsEarningRow> Earnings { get; } = new();

    [ObservableProperty] private bool _hasEarnings;

    /// <summary>Highlight groups (combat, exploration, trade, ...), each with only the rows reported.</summary>
    public ObservableCollection<StatsGroup> Highlights { get; } = new();

    /// <summary>Static labels, exposed so the view binds through the view model.</summary>
    public string NoSnapshotText => Strings.NoSnapshot;
    public string WealthLabel => Strings.TotalWealth;
    public string TimePlayedLabel => Strings.TimePlayed;
    public string EarningsHeader => Strings.EarningsHeader;
    public string NoEarningsText => Strings.NoEarnings;
    public string HighlightsHeader => Strings.HighlightsHeader;

    /// <inheritdoc />
    protected override string BuildCollapsedSummary()
        => !HasData
            ? Strings.NoSnapshot
            : JoinSummary(HasWealth ? $"{Strings.TotalWealth} {Wealth}" : null, HasTimePlayed ? $"{Strings.TimePlayed} {TimePlayed}" : null, SnapshotNote);

    public override void Update(CommanderState s)
    {
        var stats = Context.Host.Statistics.Latest;
        if (ReferenceEquals(stats, _shown)) return;
        _shown = stats;

        Earnings.Clear();
        Highlights.Clear();
        HasData = stats is not null;
        if (stats is null)
        {
            HasEarnings = false;
            return;
        }

        HasWealth = stats.Bank?.CurrentWealth is not null;
        Wealth = stats.Bank?.CurrentWealth is { } wealth ? Strings.CreditsFull(wealth) : "";
        HasTimePlayed = stats.Exploration?.TimePlayed is not null;
        TimePlayed = stats.Exploration?.TimePlayed is { } played ? Strings.Hours(played) : "";
        SnapshotNote = Strings.SnapshotAt(stats.Timestamp);

        var earnings = stats.Earnings;
        var top = earnings.Count > 0 ? earnings[0].Credits : 0;
        foreach (var e in earnings)
            Earnings.Add(new StatsEarningRow(
                Strings.Activity(e.Activity),
                Strings.CreditsCompact(e.Credits),
                top > 0 ? (double)e.Credits / top : 0));
        HasEarnings = Earnings.Count > 0;

        foreach (var group in BuildHighlights(stats).Where(g => g.Rows.Count > 0))
            Highlights.Add(group);
    }

    public override void Reset()
    {
        _shown = null;
        HasData = false;
        Earnings.Clear();
        Highlights.Clear();
    }

    private static IEnumerable<StatsGroup> BuildHighlights(CommanderStatistics s)
    {
        yield return Group("Combat",
            Row("BountiesClaimed", Count(s.Combat?.BountiesClaimed)),
            Row("CombatBonds", Count(s.Combat?.CombatBonds)),
            Row("ConflictZonesWon", Count(s.Combat?.ConflictZonesWon)),
            Row("HighestReward", Credits(s.Combat?.HighestSingleReward)));

        yield return Group("Exploration",
            Row("SystemsVisited", Count(s.Exploration?.SystemsVisited)),
            Row("Jumps", Count(s.Exploration?.TotalHyperspaceJumps)),
            Row("DistanceJumped", Ly(s.Exploration?.TotalHyperspaceDistance)),
            Row("FurthestFromStart", Ly(s.Exploration?.GreatestDistanceFromStart)),
            Row("Footfalls", Count(s.Exploration?.FirstFootfalls)));

        yield return Group("Trade",
            Row("MarketsTradedWith", Count(s.Trading?.MarketsTradedWith)),
            Row("ResourcesTraded", Count(s.Trading?.ResourcesTraded)),
            Row("BiggestTrade", Credits(s.Trading?.HighestSingleTransaction)));

        yield return Group("Exobiology",
            Row("SpeciesEncountered", Count(s.Exobiology?.SpeciesEncountered)),
            Row("FirstLogged", Count(s.Exobiology?.FirstLogged)));

        // A carrier section of all zeros means no carrier: leave its rows off rather than show zeros.
        var carrier = s.FleetCarrier is { TotalJumps: > 0 } fc ? fc : null;
        yield return Group("Fleet",
            Row("ShipsOwned", Count(s.Bank?.OwnedShipCount)),
            Row("CarrierJumps", Count(carrier?.TotalJumps)),
            Row("CarrierDistance", Ly(carrier?.DistanceTravelled)));
    }

    private static StatsGroup Group(string key, params StatsRow?[] rows)
        => new(Strings.Group(key), rows.OfType<StatsRow>().ToList());

    private static StatsRow? Row(string key, string? value)
        => value is null ? null : new StatsRow(Strings.Label(key), value);

    private static string? Count(long? value) => value is { } v ? Strings.Count(v) : null;

    private static string? Credits(long? value) => value is { } v ? Strings.CreditsCompact(v) : null;

    private static string? Ly(double? value) => value is { } v ? Strings.LightYears(v) : null;
}

/// <summary>One activity's lifetime earnings, with a bar scaled against the top earner.</summary>
public sealed record StatsEarningRow(string Activity, string Credits, double Fraction);

/// <summary>A highlights group as the card renders it.</summary>
public sealed record StatsGroup(string Header, IReadOnlyList<StatsRow> Rows);

/// <summary>One label/value line in a highlights group.</summary>
public sealed record StatsRow(string Label, string Value);
