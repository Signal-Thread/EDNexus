using CommunityToolkit.Mvvm.ComponentModel;
using OrbitOS.App.Services;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.ViewModels;

// The tracked contract from telemetry (#377), on top of the Contracts card: giver, current objective, n/m
// objectives and the time left. The details arrive once per revision and are latched by SignalThread.Orbit.Telemetry.
// When all objectives are done the completion is handed to the earnings tracker, and the next contract payout
// is shown against the contract's title.
public sealed partial class StarCitizenViewModel
{
    private string? _trackedKey;
    private ScContractDetails? _trackedDetails;
    private bool _trackedCompletionNoted;
    private string? _payoutTitle;
    private DateTimeOffset _payoutNotedAt;
    private long _contractEarningsSeen;

    /// <summary>True while the player tracks a contract.</summary>
    [ObservableProperty] private bool _hasTrackedContract;
    /// <summary>True while the tracked contract's details for its current revision have not arrived.</summary>
    [ObservableProperty] private bool _trackedPending;
    [ObservableProperty] private string _trackedTitle = None;
    [ObservableProperty] private string _trackedGiver = None;
    [ObservableProperty] private string _trackedObjective = None;
    /// <summary>"2 of 5 objectives".</summary>
    [ObservableProperty] private string _trackedProgress = None;
    /// <summary>Objectives completed, 0..100.</summary>
    [ObservableProperty] private double _trackedProgressPercent;
    /// <summary>"12:34 left", "Expired" or "No time limit".</summary>
    [ObservableProperty] private string _trackedTimeLeft = None;
    /// <summary>The last contract payout put down to a tracked contract ("+25,000 aUEC for ..."), or "".</summary>
    [ObservableProperty] private string _lastPayout = "";

    private void ShowContract(ScTelemetrySnapshot? snap, DateTimeOffset now)
    {
        AttributePayout(now);
        if (snap?.Actor?.TrackedContract is not { } tracked)
        {
            HasTrackedContract = false;
            TrackedPending = false;
            if (snap?.Actor is not null) { _trackedKey = null; _trackedDetails = null; }
            return;
        }
        HasTrackedContract = true;
        TrackedPending = tracked.DetailsPending;
        // While a new revision's details are on their way, keep showing (and counting down) the last ones.
        if ((tracked.Details ?? _trackedDetails) is not { } d)
        {
            TrackedTitle = "Waiting for the contract details…";
            TrackedGiver = TrackedObjective = TrackedProgress = TrackedTimeLeft = None;
            TrackedProgressPercent = 0;
            return;
        }
        _trackedDetails = d;

        var key = d.ContractId ?? d.Title ?? ""; // "" (not null) for an unnamed contract: null means none seen yet
        if (key != _trackedKey)
        {
            _trackedKey = key;
            // A contract tracked with every objective already done is not news.
            _trackedCompletionNoted = d.ObjectivesTotal > 0 && d.ObjectivesCompleted >= d.ObjectivesTotal;
        }
        TrackedTitle = d.Title ?? "Tracked contract";
        TrackedGiver = d.GiverName ?? None;
        TrackedObjective = d.CurrentObjective ?? (d.ObjectivesTotal > 0 && d.ObjectivesCompleted >= d.ObjectivesTotal ? "All objectives complete" : None);
        TrackedProgress = d.ObjectivesTotal > 0 ? $"{d.ObjectivesCompleted} of {d.ObjectivesTotal} objectives" : None;
        TrackedProgressPercent = d.ObjectivesTotal > 0 ? Math.Clamp(100.0 * d.ObjectivesCompleted / d.ObjectivesTotal, 0, 100) : 0;
        TrackedTimeLeft = d.EndsAt is { } end
            ? end <= now ? "Expired" : ScHudFormat.Duration((end - now).TotalSeconds) + " left"
            : "No time limit";

        if (!tracked.DetailsPending && !_trackedCompletionNoted && d.ObjectivesTotal > 0 && d.ObjectivesCompleted >= d.ObjectivesTotal)
        {
            _trackedCompletionNoted = true;
            NoteTrackedCompletion(d, snap.ReceivedAt);
        }
    }

    /// <summary>
    /// The tracked contract's objectives are all done: a timeline entry (one with the log's "Contract completed"),
    /// and a contract cause for the earnings tracker so the reward is credited to contracts.
    /// </summary>
    private void NoteTrackedCompletion(ScContractDetails d, DateTimeOffset at)
    {
        var title = d.Title ?? "Tracked contract";
        var completed = new ContractUpdated(at, ContractChange.Completed, title, d.ContractId);
        var kind = TimelineKind(completed);
        var logHadIt = _timelineKinds.Any(k => k.Kind == kind && !k.FromTelemetry && (k.At - at).Duration() < SameMomentWindow);
        if (!logHadIt) _earnings.Apply(completed); // the log line already gave the tracker this cause
        AddTimelineOnce(kind, at, "Contract completed: " + title, fromTelemetry: true);
        _payoutTitle = title;
        _payoutNotedAt = at;
    }

    /// <summary>When the contracts total rises after a tracked completion, show that payout with the contract's title.</summary>
    private void AttributePayout(DateTimeOffset now)
    {
        var total = _earnings.BySource.TryGetValue(ScEarningsSource.Contracts, out var v) ? v : 0;
        if (total > _contractEarningsSeen && _payoutTitle is { } title && now - _payoutNotedAt <= ScEarningsTracker.ContractWindow)
        {
            LastPayout = $"Last payout: +{(total - _contractEarningsSeen).ToString("N0", Inv)} aUEC for {title}";
            _payoutTitle = null;
        }
        _contractEarningsSeen = total;
    }

    private void ResetContract()
    {
        _trackedKey = null;
        _trackedDetails = null;
        _trackedCompletionNoted = false;
        _payoutTitle = null;
        _contractEarningsSeen = 0;
        LastPayout = "";
        HasTrackedContract = false;
    }
}
