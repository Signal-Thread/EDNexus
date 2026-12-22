using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDNexus.Core.Factions;
using EDNexus.Core.State;

namespace EDNexus.App.ViewModels;

/// <summary>
/// Factions: the minor factions in the current system with influence, trend and active / pending /
/// recovering states, the controlling faction and any conflicts. Journal data first, EliteBGS as
/// optional enrichment, with a clear line saying what EliteBGS did (off, checking, unavailable, ...).
/// </summary>
/// <remarks>
/// Pulls a snapshot from <c>EngineHost.Factions</c> each tick and only rebuilds its rows when the
/// snapshot's content changes. Every player-facing string comes from <see cref="FactionsText"/>.
/// </remarks>
public sealed partial class FactionsCardViewModel : CardViewModel
{
    private string _signature = "";

    public FactionsCardViewModel(DashboardContext context) : base(context, "factions", FactionsText.Title, 452) { }

    [ObservableProperty] private string _systemName = "";
    [ObservableProperty] private bool _hasSystem;
    [ObservableProperty] private string _emptyNote = FactionsText.NoSystem;
    [ObservableProperty] private bool _hasFactions;
    [ObservableProperty] private string _controllingFaction = "";
    [ObservableProperty] private bool _hasControlling;
    [ObservableProperty] private string _sourceNote = "";
    [ObservableProperty] private string _trendNote = "";
    [ObservableProperty] private bool _hasTrend;
    [ObservableProperty] private string _eliteBgsNote = "";
    [ObservableProperty] private string? _eliteBgsDetail;
    [ObservableProperty] private bool _eliteBgsUnavailable;
    [ObservableProperty] private bool _hasConflicts;

    /// <summary>One row per faction, highest influence first.</summary>
    public ObservableCollection<FactionRow> Factions { get; } = new();

    /// <summary>Conflicts in the system.</summary>
    public ObservableCollection<string> Conflicts { get; } = new();

    // Static labels, bound directly so the view holds no English of its own.
    public string ControllingLabel => FactionsText.ControllingLabel;
    public string ConflictsHeader => FactionsText.ConflictsHeader;
    public string RetryLabel => FactionsText.Retry;

    /// <inheritdoc />
    protected override string BuildCollapsedSummary()
        => !HasSystem
            ? FactionsText.NoSystem
            : JoinSummary(SystemName, HasFactions ? null : EmptyNote, HasControlling ? $"{ControllingLabel} {ControllingFaction}" : null, Conflicts.FirstOrDefault());

    public override void Update(CommanderState state)
    {
        var tracker = Context.Host.Factions;
        var snap = tracker.Current;
        // The opt-in may have been switched on since the last arrival: ask (a no-op when off, mid-replay or settled).
        if (snap is { EliteBgs: EliteBgsLookupStatus.Off }) tracker.RefreshLookup();
        Apply(snap, DateTimeOffset.UtcNow, CultureInfo.CurrentCulture);
    }

    /// <summary>Show <paramref name="snap"/>. Separate from <see cref="Update"/> so tests need no engine.</summary>
    internal void Apply(SystemFactionsSnapshot? snap, DateTimeOffset now, CultureInfo culture)
    {
        HasSystem = snap is not null;
        SystemName = snap?.SystemName ?? "";
        HasFactions = snap is { Factions.Count: > 0 };
        EmptyNote = snap is null ? FactionsText.NoSystem : HasFactions ? "" : FactionsText.NoFactions;
        HasControlling = snap?.ControllingFaction is not null;
        ControllingFaction = snap?.ControllingFaction ?? "";

        SourceNote = snap?.JournalAt is { } at
            ? (now - at) < TimeSpan.FromMinutes(1)
                ? FactionsText.JournalNow
                : string.Format(culture, FactionsText.JournalAgoFormat, TimeLeftFormatter.Format(now - at))
            : "";
        HasTrend = snap?.TrendSince is not null;
        TrendNote = snap?.TrendSince is { } since
            ? string.Format(culture, FactionsText.TrendSinceFormat, TimeLeftFormatter.Format(Positive(now - since)))
            : "";

        EliteBgsUnavailable = snap?.EliteBgs == EliteBgsLookupStatus.Unavailable;
        EliteBgsDetail = snap?.EliteBgsError;
        EliteBgsNote = snap is null ? "" : snap.EliteBgs switch
        {
            EliteBgsLookupStatus.Off => FactionsText.BgsOff,
            EliteBgsLookupStatus.Pending => FactionsText.BgsPending,
            EliteBgsLookupStatus.Found => snap.EliteBgsUpdatedAt is { } u
                ? string.Format(culture, FactionsText.BgsFoundFormat, TimeLeftFormatter.Format(Positive(now - u)))
                : FactionsText.BgsFound,
            EliteBgsLookupStatus.NotFound => FactionsText.BgsNotFound,
            _ => FactionsText.BgsUnavailable,
        };

        var factions = snap?.Factions ?? Array.Empty<FactionStanding>();
        var conflicts = snap?.Conflicts ?? Array.Empty<FactionConflictInfo>();
        var signature = string.Join("|", factions.Select(f =>
            $"{f.Name}:{f.Influence}:{f.InfluenceChange}:{f.IsControlling}:{f.Source}:{Keys(f.Active)}/{Keys(f.Pending)}/{Keys(f.Recovering)}"))
            + "#" + string.Join("|", conflicts);
        HasConflicts = conflicts.Count > 0;
        if (signature == _signature) return;
        _signature = signature;

        Factions.Clear();
        foreach (var f in factions) Factions.Add(FactionRow.From(f, culture));
        Conflicts.Clear();
        foreach (var c in conflicts)
            Conflicts.Add(FactionsText.State(c.WarType) + ": " + string.Format(culture, FactionsText.ConflictFormat,
                c.Faction1, c.Faction1Days ?? 0, c.Faction2, c.Faction2Days ?? 0));
    }

    /// <summary>Ask EliteBGS again after it was unavailable.</summary>
    [RelayCommand]
    private void Retry() => Context.Host.Factions.RefreshLookup();

    public override void Reset()
    {
        _signature = "";
        Factions.Clear();
        Conflicts.Clear();
    }

    private static string Keys(IReadOnlyList<FactionStateEntry> states) => string.Join(",", states.Select(s => s.Key));

    private static TimeSpan Positive(TimeSpan t) => t < TimeSpan.Zero ? TimeSpan.Zero : t;
}

/// <summary>One faction on the Factions card.</summary>
/// <param name="Name">The faction.</param>
/// <param name="Influence">Influence, formatted ("51.9%"), or empty when unknown.</param>
/// <param name="Fraction">Influence as 0..1, for the bar.</param>
/// <param name="Change">Change since the previous snapshot ("+1.2"), or empty.</param>
/// <param name="IsUp">True when influence rose.</param>
/// <param name="IsDown">True when influence fell.</param>
/// <param name="IsControlling">True for the controlling faction.</param>
/// <param name="States">Active, pending and recovering states as one line, or empty.</param>
/// <param name="Details">Government and allegiance, or empty.</param>
public sealed record FactionRow(
    string Name, string Influence, double Fraction, string Change, bool IsUp, bool IsDown,
    bool IsControlling, string States, string Details)
{
    /// <summary>Whether the row has any states to show.</summary>
    public bool HasStates => States.Length > 0;

    /// <summary>Whether the row has a change to show.</summary>
    public bool HasChange => Change.Length > 0;

    /// <summary>The controlling-faction mark, or empty.</summary>
    public string ControllingMark => IsControlling ? FactionsText.ControllingMark : "";

    internal static FactionRow From(FactionStanding f, CultureInfo culture)
    {
        var change = f.InfluenceChange is { } d && Math.Abs(d) >= 0.0005
            ? (d * 100).ToString("+0.0;-0.0", culture)
            : "";
        var groups = new List<string>();
        if (f.Active.Count > 0) groups.Add(string.Join(FactionsText.StateSeparator, f.Active.Select(s => FactionsText.State(s.Key))));
        if (f.Pending.Count > 0) groups.Add(FactionsText.PendingPrefix + string.Join(FactionsText.StateSeparator, f.Pending.Select(s => FactionsText.State(s.Key))));
        if (f.Recovering.Count > 0) groups.Add(FactionsText.RecoveringPrefix + string.Join(FactionsText.StateSeparator, f.Recovering.Select(s => FactionsText.State(s.Key))));
        var details = string.Join(FactionsText.GroupSeparator, new[] { f.Government, f.Allegiance }.Where(s => !string.IsNullOrEmpty(s)));
        return new FactionRow(
            f.Name,
            f.Influence is { } i ? i.ToString("P1", culture) : "",
            Math.Clamp(f.Influence ?? 0, 0, 1),
            change,
            change.Length > 0 && f.InfluenceChange > 0,
            change.Length > 0 && f.InfluenceChange < 0,
            f.IsControlling,
            string.Join(FactionsText.GroupSeparator, groups),
            details!);
    }
}
