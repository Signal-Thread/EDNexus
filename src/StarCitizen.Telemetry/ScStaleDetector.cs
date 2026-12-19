namespace StarCitizen.Telemetry;

/// <summary>
/// Tells whether the game is still building frames: stale once the frame header's sequence has not risen for
/// <see cref="Window"/>, whether frames stopped arriving or the same frame keeps being sent again. Frames without
/// a header (pre-5.0 builds) count as progress each time one arrives. Not thread-safe; times are passed in, so
/// it is easy to test.
/// </summary>
public sealed class ScStaleDetector
{
    private ulong? _sequence;
    private DateTimeOffset? _lastProgress;

    /// <summary>Creates a detector that goes stale after <paramref name="window"/> without progress.</summary>
    public ScStaleDetector(TimeSpan window) => Window = window;

    /// <summary>How long the sequence may stand still before the stream counts as stale.</summary>
    public TimeSpan Window { get; }

    /// <summary>Records a received frame: <paramref name="sequence"/> is its header's, or null when it had none.</summary>
    public void Observe(ulong? sequence, DateTimeOffset now)
    {
        if (sequence is null || _sequence is null || sequence > _sequence)
        {
            _sequence = sequence;
            _lastProgress = now;
        }
        else if (sequence < _sequence)
        {
            // The game restarted (sequence never resets while it runs): a new run counts as progress.
            _sequence = sequence;
            _lastProgress = now;
        }
    }

    /// <summary>True when frames were seen and none rose for <see cref="Window"/> up to <paramref name="now"/>.</summary>
    public bool IsStale(DateTimeOffset now) => _lastProgress is { } t && now - t >= Window;

    /// <summary>Forgets everything (a new connection).</summary>
    public void Reset()
    {
        _sequence = null;
        _lastProgress = null;
    }
}
