namespace Nexus.Core.Overlay;

/// <summary>
/// When a temporary overlay panel is on screen: it comes up for a few seconds when something worth a glance
/// happens, then goes away. "Something" is a cue, a short key such as "HULL:Bad" or "system:Sol": the panel
/// comes up when a cue appears that was not there before, never because one is still there or has gone.
/// Pure (no window, clock passed in) so it can be tested. Not thread-safe: use it from one thread.
/// </summary>
public sealed class OverlayPresence
{
    /// <summary>
    /// A cue that goes away and comes back within this time is not news, so a gauge hovering around its
    /// threshold does not keep bringing the panel up.
    /// </summary>
    public static readonly TimeSpan CueMemory = TimeSpan.FromSeconds(30);

    private readonly TimeProvider _clock;
    private readonly Dictionary<string, long> _lastSeen = new(StringComparer.Ordinal);
    private bool _always;
    private bool _held;
    private TimeSpan _duration = TimeSpan.FromSeconds(Settings.OverlaySettings.DefaultShowSeconds);
    private long? _pulsedAt;

    /// <param name="clock">The clock time is measured with; the system clock when null.</param>
    public OverlayPresence(TimeProvider? clock = null) => _clock = clock ?? TimeProvider.System;

    /// <summary>Whether the panel should be on screen right now.</summary>
    public bool IsVisible => _always || _held || (_pulsedAt is { } at && _clock.GetElapsedTime(at) < _duration);

    /// <summary>Applies the player's choice: always on screen, or for <paramref name="duration"/> per cue.</summary>
    public void Configure(bool always, TimeSpan duration)
    {
        _always = always;
        _duration = duration;
    }

    /// <summary>Brings the panel up now, e.g. when the overlay has just been switched on.</summary>
    public void Pulse() => _pulsedAt = _clock.GetTimestamp();

    /// <summary>Takes this tick's cues. Call it on every tick, also when nothing changed.</summary>
    /// <param name="cues">What is worth a glance right now.</param>
    /// <param name="hold">Keep the panel up while this is true (a timed alert line is showing).</param>
    /// <param name="onScreen">
    /// Whether the player could see the panel if it came up. While false (the overlay is hidden because another
    /// app is in front) news is kept back instead of being used up: a cue that is still there on return brings
    /// the panel up then.
    /// </param>
    public void Observe(IEnumerable<string> cues, bool hold = false, bool onScreen = true)
    {
        ArgumentNullException.ThrowIfNull(cues);
        _held = hold;
        var now = _clock.GetTimestamp();
        foreach (var cue in cues)
        {
            if (!_lastSeen.TryGetValue(cue, out var seen) || _clock.GetElapsedTime(seen, now) > CueMemory)
            {
                if (!onScreen) continue;
                _pulsedAt = now;
            }

            _lastSeen[cue] = now;
        }

        foreach (var (cue, seen) in _lastSeen)
        {
            if (_clock.GetElapsedTime(seen, now) > CueMemory) _lastSeen.Remove(cue);
        }
    }
}
