using Nexus.Core.Radio;
using Nexus.UI.Telemetry;

namespace EDNexus.App.Telemetry;

/// <summary>
/// Turns the radio player's snapshots into usage statistics: one <see cref="UsageMetrics.RadioPlayStarted"/>
/// each time a station starts playing, and a <see cref="UsageMetrics.RadioListenDuration"/> when it
/// stops, pauses or changes station. Fed from the real player only, never the developer-mode one.
/// Snapshots arrive from the player's background threads, hence the lock.
/// </summary>
public sealed class RadioUsageTracker
{
    private readonly UsageStats _usage;
    private readonly Func<DateTimeOffset> _now;
    private readonly object _gate = new();
    private string? _playingStation;
    private DateTimeOffset _startedAt;

    public RadioUsageTracker(UsageStats usage, Func<DateTimeOffset>? now = null)
    {
        _usage = usage;
        _now = now ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>Feed the player's latest snapshot.</summary>
    public void Observe(RadioPlayerSnapshot snapshot)
    {
        var station = snapshot.Status == RadioPlaybackStatus.Playing ? snapshot.Station?.Id : null;
        lock (_gate)
        {
            if (station == _playingStation) return;
            EndLocked();
            if (station is null) return;
            _playingStation = station;
            _startedAt = _now();
            _usage.Count(UsageMetrics.RadioPlayStarted, ("station", station));
        }
    }

    /// <summary>Record the listen in progress, if any (on shutdown).</summary>
    public void Flush()
    {
        lock (_gate) EndLocked();
    }

    private void EndLocked()
    {
        if (_playingStation is null) return;
        var seconds = Math.Max(0, (_now() - _startedAt).TotalSeconds);
        _usage.Distribution(UsageMetrics.RadioListenDuration, Math.Round(seconds), Sentry.MeasurementUnit.Duration.Second, ("station", _playingStation));
        _playingStation = null;
    }
}
