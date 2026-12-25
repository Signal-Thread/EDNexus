using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.ViewModels;

// The official 5.0 telemetry on the location, contract and pilot cards (#376-#378): it runs after the Game.log
// values are shown, so whatever the telemetry knows replaces the log's version and the log stays the fallback.
// Also keeps the timeline free of the same moment reported once by each feed.
public sealed partial class StarCitizenViewModel
{
    /// <summary>Two feeds reporting the same kind of change this close together are one change.</summary>
    private static readonly TimeSpan SameMomentWindow = TimeSpan.FromSeconds(60);

    private readonly List<(DateTimeOffset At, string Kind, bool FromTelemetry)> _timelineKinds = new();

    /// <summary>Per refresh (UI thread), after <see cref="ShowSession"/>: the telemetry's view of the journey cards.</summary>
    private void ShowJourney(ScTelemetrySnapshot? snap)
    {
        var live = TelemetryLive && snap is { Frames: > 0 };
        // A stale stream keeps showing its last values (the status bar says it is stale); only the earnings clock needs fresh frames.
        var stale = !live && snap is { Frames: > 0, IsStale: true } && _telemetry?.Status == ScTelemetryStatus.Connected;
        var current = live || stale ? snap : null;
        var now = Clock();
        ShowActivityEarnings(snap, live);
        ShowLocation(current, now);
        ShowPilot(current);
        ShowContract(current, now);
    }

    private void ResetJourney()
    {
        _timelineKinds.Clear();
        ResetActivity();
        ResetLocation();
        ResetPilot();
        ResetContract();
        ResetTrade();
    }

    /// <summary>
    /// Adds a timeline entry unless the other feed already reported the same kind of change (an arrival, a
    /// jurisdiction, armistice, CrimeStat, a completed contract) within <see cref="SameMomentWindow"/>; the
    /// wording of the two feeds differs, so the text alone cannot tell. A null kind is always added.
    /// </summary>
    private void AddTimelineOnce(string? kind, DateTimeOffset at, string text, bool fromTelemetry)
    {
        if (kind is not null)
        {
            if (_timelineKinds.Any(k => k.Kind == kind && k.FromTelemetry != fromTelemetry && (k.At - at).Duration() < SameMomentWindow))
                return;
            _timelineKinds.Add((at, kind, fromTelemetry));
            if (_timelineKinds.Count > 64) _timelineKinds.RemoveAt(0);
        }
        AddTimeline(at, text);
    }

    /// <summary>The kind of change a Game.log event reports, for <see cref="AddTimelineOnce"/>; null for the rest.</summary>
    private static string? TimelineKind(GameLogEvent e) => e switch
    {
        LocationChanged => "location",
        JurisdictionEntered => "jurisdiction",
        ArmisticeChanged => "armistice",
        CrimeStatChanged => "crimestat",
        QuantumArrived => "arrived",
        ContractUpdated { Change: ContractChange.Completed } c => "contract-completed:" + c.Title,
        _ => null,
    };

    /// <summary>
    /// A raised alert into the timeline: the journey notices read as plain events (and stand in for the log's
    /// version of the same moment); everything else is marked as a warning.
    /// </summary>
    private void AddAlertTimeline(DateTimeOffset at, ScAlert alert)
    {
        var kind = alert.Kind switch
        {
            ScAlertKind.ArmisticeEntered or ScAlertKind.ArmisticeLeft => "armistice",
            ScAlertKind.CrimeStatRaised or ScAlertKind.CrimeStatCleared => "crimestat",
            ScAlertKind.QuantumArrived => "arrived",
            _ => null,
        };
        AddTimelineOnce(kind, at, kind is null ? "⚠ " + alert.Text : alert.Text, fromTelemetry: true);
    }

    /// <summary>Tests: show one snapshot as if it had just arrived on a live telemetry stream.</summary>
    internal void ShowLiveSnapshot(ScTelemetrySnapshot snap)
    {
        TelemetryLive = true;
        ShowTelemetry(snap, live: true);
        ShowSession();
        ShowCombatAndCommunity(snap);
        ShowJourney(snap);
        ShowShipStatus(snap);
        ShowLoadout(snap);
    }

    /// <summary>Tests: one Game.log event, as the log tail would deliver it.</summary>
    internal void ApplyLogEvent(GameLogEvent e) => ApplyLog(e);
}
