using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using EDNexus.Core.Powerplay;
using EDNexus.Core.State;

namespace EDNexus.App.ViewModels;

/// <summary>
/// Powerplay: the pledged power, rank and merits with progress to the next rank, the merits earned
/// this session and this weekly cycle by activity, the countdown to the cycle tick, and the current
/// system's Powerplay state. The card takes itself off the dashboard while the commander is not
/// pledged (<see cref="CardViewModel.IsApplicable"/>), without touching their own show/hide choice.
/// </summary>
/// <remarks>
/// Every player-facing string comes from <see cref="PowerplayText"/>, so translating the card means
/// replacing that one class's values. System rows are hidden, not zeroed, when the journal leaves the
/// field out.
/// </remarks>
public sealed partial class PowerplayCardViewModel : CardViewModel
{
    private string _breakdownSignature = "";

    public PowerplayCardViewModel(DashboardContext context) : base(context, "powerplay", PowerplayText.Title, 452)
    {
        IsApplicable = false;   // until a pledge is seen
    }

    [ObservableProperty] private string _power = "";
    [ObservableProperty] private string _rank = "";
    [ObservableProperty] private string _merits = "";
    [ObservableProperty] private string _pledged = "";
    [ObservableProperty] private bool _hasPledged;
    [ObservableProperty] private string _nextRank = "";
    [ObservableProperty] private double _rankFraction;
    [ObservableProperty] private bool _showRankBar;

    [ObservableProperty] private string _sessionTotal = "";
    [ObservableProperty] private string _cycleTotal = "";
    [ObservableProperty] private string _tickCountdown = "";
    [ObservableProperty] private bool _hasBreakdown;

    [ObservableProperty] private string _systemName = "";
    [ObservableProperty] private bool _hasSystem;
    [ObservableProperty] private string _noSystemNote = "";
    [ObservableProperty] private string _controllingPower = "";
    [ObservableProperty] private bool _hasControllingPower;
    [ObservableProperty] private string _systemState = "";
    [ObservableProperty] private bool _hasSystemState;
    [ObservableProperty] private string _controlProgress = "";
    [ObservableProperty] private double _controlFraction;
    [ObservableProperty] private bool _hasControlProgress;
    [ObservableProperty] private string _reinforcement = "";
    [ObservableProperty] private bool _hasReinforcement;
    [ObservableProperty] private string _undermining = "";
    [ObservableProperty] private bool _hasUndermining;
    [ObservableProperty] private string _powers = "";
    [ObservableProperty] private bool _hasPowers;

    /// <summary>Merits by activity: one row per activity with merits this cycle or session.</summary>
    public ObservableCollection<PowerplayActivityRow> Activities { get; } = new();

    /// <summary>Rival powers' progress in a contested system.</summary>
    public ObservableCollection<PowerplayConflictRow> Conflicts { get; } = new();

    // Static labels, bound directly so the view holds no English of its own.
    public string SessionLabel => PowerplayText.SessionLabel;
    public string CycleLabel => PowerplayText.CycleLabel;
    public string ActivityHeader => PowerplayText.ActivityHeader;
    public string SystemHeader => PowerplayText.SystemHeader;
    public string ControllingLabel => PowerplayText.ControllingLabel;
    public string StateLabel => PowerplayText.StateLabel;
    public string ControlLabel => PowerplayText.ControlLabel;
    public string ReinforcementLabel => PowerplayText.ReinforcementLabel;
    public string UnderminingLabel => PowerplayText.UnderminingLabel;
    public string PowersLabel => PowerplayText.PowersLabel;
    public string NoMeritsNote => PowerplayText.NoMeritsNote;

    /// <inheritdoc />
    protected override string BuildCollapsedSummary()
        => IsApplicable && Power.Length > 0
            ? JoinSummary(Power, Rank, Merits, NextRank)
            : PowerplayText.NotPledged;

    public override void Update(CommanderState s)
    {
        var culture = CultureInfo.CurrentCulture;
        IsApplicable = s.PowerplayPower is { Length: > 0 };
        if (!IsApplicable) return;

        Power = s.PowerplayPower!;
        Rank = s.PowerplayRank is int rank ? string.Format(culture, PowerplayText.RankFormat, rank) : PowerplayText.RankUnknown;
        Merits = s.PowerplayMerits is long merits ? string.Format(culture, PowerplayText.MeritsFormat, merits) : "";

        if (s.PowerplayRank is int r && s.PowerplayMerits is long m)
        {
            var progress = PowerplayRankTable.Default.Progress(r, m);
            ShowRankBar = progress.NextRank is not null;
            RankFraction = progress.Fraction;
            NextRank = progress.NextRank is int next
                ? string.Format(culture, PowerplayText.NextRankFormat, progress.MeritsToNext, next)
                : PowerplayText.TopRank;
        }
        else
        {
            ShowRankBar = false;
            NextRank = "";
        }

        var now = DateTimeOffset.UtcNow;
        HasPledged = s.PowerplayPledgedSince is not null;
        Pledged = s.PowerplayPledgedSince is { } since
            ? string.Format(culture, PowerplayText.PledgedFormat, PledgeDuration(now - since))
            : "";

        var summary = Context.Host.Powerplay.Summary(now);
        SessionTotal = string.Format(culture, PowerplayText.MeritsFormat, summary.SessionMerits);
        CycleTotal = string.Format(culture, PowerplayText.MeritsFormat, summary.CycleMerits);
        TickCountdown = string.Format(culture, PowerplayText.TickFormat, TimeLeftFormatter.Format(summary.UntilTick));
        UpdateBreakdown(summary, culture);
        UpdateSystem(s, culture);
    }

    private void UpdateBreakdown(PowerplaySummary summary, CultureInfo culture)
    {
        var session = summary.Session.ToDictionary(t => t.Activity, t => t.Merits);
        var cycle = summary.Cycle.ToDictionary(t => t.Activity, t => t.Merits);
        // Cycle order (largest first, Other last), then anything earned this session but not in the
        // cycle — which only happens for a session that straddles the tick.
        var order = summary.Cycle.Select(t => t.Activity)
            .Concat(summary.Session.Select(t => t.Activity))
            .Distinct()
            .OrderBy(a => a == PowerplayActivity.Other)
            .ToList();

        var signature = string.Join("|", order.Select(a => $"{a}:{session.GetValueOrDefault(a)}:{cycle.GetValueOrDefault(a)}"));
        HasBreakdown = order.Count > 0;
        if (signature == _breakdownSignature) return;
        _breakdownSignature = signature;

        Activities.Clear();
        foreach (var a in order)
            Activities.Add(new PowerplayActivityRow(
                PowerplayText.Activity(a),
                session.GetValueOrDefault(a).ToString("N0", culture),
                cycle.GetValueOrDefault(a).ToString("N0", culture)));
    }

    private void UpdateSystem(CommanderState s, CultureInfo culture)
    {
        var sys = s.SystemPowerplay;
        SystemName = s.StarSystem ?? "";
        HasSystem = sys is not null;
        NoSystemNote = sys is null ? PowerplayText.NoSystemData : "";

        HasControllingPower = sys?.ControllingPower is not null;
        ControllingPower = sys?.ControllingPower ?? "";
        HasSystemState = sys?.State is not null;
        SystemState = sys?.State is { } st ? PowerplayText.SystemState(st) : "";
        HasControlProgress = sys?.ControlProgress is not null;
        ControlProgress = sys?.ControlProgress is double cp ? cp.ToString("P1", culture) : "";
        ControlFraction = Math.Clamp(sys?.ControlProgress ?? 0, 0, 1);
        HasReinforcement = sys?.Reinforcement is not null;
        Reinforcement = sys?.Reinforcement is long re ? re.ToString("N0", culture) : "";
        HasUndermining = sys?.Undermining is not null;
        Undermining = sys?.Undermining is long un ? un.ToString("N0", culture) : "";
        HasPowers = sys is { Powers.Count: > 0 };
        Powers = sys is null ? "" : string.Join(PowerplayText.ListSeparator, sys.Powers);

        var conflicts = (sys?.Conflicts ?? Array.Empty<PowerplayConflict>()).OrderByDescending(c => c.Progress).ToList();
        if (!Conflicts.Select(c => (c.Power, c.Raw)).SequenceEqual(conflicts.Select(c => (c.Power, c.Progress))))
        {
            Conflicts.Clear();
            foreach (var c in conflicts)
                Conflicts.Add(new PowerplayConflictRow(c.Power, c.Progress, c.Progress.ToString("P1", culture)));
        }
    }

    private static string PledgeDuration(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalDays >= 1
            ? string.Format(CultureInfo.CurrentCulture, PowerplayText.DaysFormat, (int)t.TotalDays)
            : TimeLeftFormatter.Format(t);
    }

    public override void Reset()
    {
        _breakdownSignature = "";
        Activities.Clear();
        Conflicts.Clear();
    }
}

/// <summary>One activity's merits this session and this cycle.</summary>
/// <param name="Label">The activity, as shown.</param>
/// <param name="Session">Merits this session, formatted.</param>
/// <param name="Cycle">Merits this cycle, formatted.</param>
public sealed record PowerplayActivityRow(string Label, string Session, string Cycle);

/// <summary>One rival power's progress in a contested system.</summary>
/// <param name="Power">The power.</param>
/// <param name="Raw">Its progress as reported (a fraction).</param>
/// <param name="Progress">The progress, formatted.</param>
public sealed record PowerplayConflictRow(string Power, double Raw, string Progress)
{
    /// <summary>The progress clamped to 0–1, for the bar.</summary>
    public double Fraction => Math.Clamp(Raw, 0, 1);
}
