using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using EDNexus.Core.CommunityGoals;
using EDNexus.Core.State;

namespace EDNexus.App.ViewModels;

/// <summary>
/// Community Goal tracker: every active goal seen nearby, with the tier reached, this commander's
/// contribution against the total, the current top-tier bonus, and time remaining.
/// </summary>
public sealed partial class CommunityGoalsCardViewModel : CardViewModel
{
    private string _signature = "";
    private IReadOnlyList<CommunityGoal> _tracked = [];

    public CommunityGoalsCardViewModel(DashboardContext context) : base(context, "community-goals", "COMMUNITY GOALS", 452) { }

    [ObservableProperty] private bool _hasGoals;

    /// <summary>Inverse of <see cref="HasGoals"/>, for the empty-state hint's visibility.</summary>
    public bool NoGoals => !HasGoals;

    partial void OnHasGoalsChanged(bool value) => OnPropertyChanged(nameof(NoGoals));

    public ObservableCollection<CommunityGoalLine> Goals { get; } = new();

    /// <inheritdoc />
    protected override string BuildCollapsedSummary()
    {
        if (_tracked.Count == 0) return "No active community goals";
        // The tracker keeps goals that have finished, so their reward can still be read. Soonest to end comes first.
        var now = DateTimeOffset.UtcNow;
        var open = _tracked.Where(g => !g.IsComplete && !g.Rewarded && !(g.TimeLeft(now) <= TimeSpan.Zero)).ToList();
        var first = open.Count > 0 ? open[0] : _tracked[0];
        return JoinSummary(open.Count > 1 ? $"{open.Count} active" : null, first.Title, TimeNote(first, now));
    }

    public override void Update(CommanderState s)
    {
        var tracker = Context.Host.CommunityGoals;
        var active = tracker.Active;

        if (active.Count == 0)
        {
            if (HasGoals) { HasGoals = false; Goals.Clear(); _tracked = []; _signature = ""; }
            return;
        }

        var now = DateTimeOffset.UtcNow;

        // Rebuild only when something actually moved: the dashboard ticks four times a second.
        var signature = string.Join("|", active.Select(g =>
            $"{g.CGID}:{g.PlayerContribution}:{g.CurrentTotal}:{g.TierReached}:{g.Joined}:{g.Rewarded}:{g.IsComplete}:{g.Expiry}"));
        if (signature == _signature) return;
        _signature = signature;

        HasGoals = true;
        _tracked = active;

        Goals.Clear();
        foreach (var goal in active)
        {
            var where = string.IsNullOrWhiteSpace(goal.Station)
                ? goal.System ?? "Unknown system"
                : $"{goal.Station} · {goal.System}";

            var tier = string.IsNullOrWhiteSpace(goal.TierReached)
                ? "No tier reached yet"
                : $"Reached {goal.TierReached}";
            if (!string.IsNullOrWhiteSpace(goal.TopTierName))
                tier += string.IsNullOrWhiteSpace(goal.TopTierBonus)
                    ? $" · top {goal.TopTierName}"
                    : $" · top {goal.TopTierName} ({goal.TopTierBonus} cr)";

            var contribution = $"{goal.PlayerContribution:N0} cr of {goal.CurrentTotal:N0} cr total";

            var rank = goal.PlayerPercentileBand is { } band
                ? goal.PlayerInTopRank == true ? $"Top rank · {band}th percentile" : $"{band}th percentile"
                : "";

            var timeNote = TimeNote(goal, now);

            Goals.Add(new CommunityGoalLine(
                Title: goal.Title,
                Where: where,
                Tier: tier,
                Contribution: contribution,
                Rank: rank,
                HasRank: !string.IsNullOrWhiteSpace(rank),
                TimeNote: timeNote,
                HasTimeNote: !string.IsNullOrWhiteSpace(timeNote),
                Joined: goal.Joined ? "Joined" : "",
                HasJoined: goal.Joined,
                Rewarded: goal.Rewarded));
        }
    }

    public override void Reset()
    {
        _signature = "";
        _tracked = [];
        Goals.Clear();
        Context.Host.CommunityGoals.Clear();
    }

    /// <summary>The reward, that the goal is over, or the time left; empty when the game gave no end time.</summary>
    private static string TimeNote(CommunityGoal goal, DateTimeOffset now)
    {
        if (goal.Rewarded)
            return goal.RewardAmount is { } reward
                ? $"Reward collected · {reward:N0} cr" + (goal.RewardBonus is { } bonus and > 0 ? $" +{bonus:N0} cr bonus" : "")
                : "Reward collected";
        if (goal.IsComplete) return "Goal complete";
        if (goal.TimeLeft(now) is not { } left) return "";
        return left <= TimeSpan.Zero ? "Expired" : $"{FormatTimeLeft(left)} remaining";
    }

    private static string FormatTimeLeft(TimeSpan left)
    {
        if (left.TotalDays >= 1) return $"{(int)left.TotalDays}d {left.Hours}h";
        if (left.TotalHours >= 1) return $"{(int)left.TotalHours}h {left.Minutes}m";
        return $"{(int)left.TotalMinutes}m";
    }
}

public sealed record CommunityGoalLine(
    string Title, string Where, string Tier, string Contribution, string Rank, bool HasRank,
    string TimeNote, bool HasTimeNote, string Joined, bool HasJoined, bool Rewarded);
