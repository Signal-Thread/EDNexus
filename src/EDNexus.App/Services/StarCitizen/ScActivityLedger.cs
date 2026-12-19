namespace EDNexus.App.Services.StarCitizen;

/// <summary>
/// Time spent and aUEC balance change per activity (flight, mining, salvage...), from the activity the telemetry
/// reports (operator mode, crew role, locomotion) at each reading. A balance change counts toward the activity
/// the player was doing when it landed. Pure logic; feed it from one thread.
/// </summary>
public sealed class ScActivityLedger
{
    /// <summary>The longest gap between two readings that still counts as time spent (frames stopped, game paused).</summary>
    public static readonly TimeSpan MaxStep = TimeSpan.FromSeconds(30);

    private readonly Dictionary<string, (TimeSpan Time, long Net)> _totals = new(StringComparer.Ordinal);
    private string? _activity;
    private DateTimeOffset? _lastAt;
    private long? _lastBalance;

    /// <summary>Time and net balance change per activity, only for activities seen.</summary>
    public IReadOnlyDictionary<string, (TimeSpan Time, long Net)> Totals => _totals;

    /// <summary>Starts over.</summary>
    public void Reset()
    {
        _totals.Clear();
        _activity = null;
        _lastAt = null;
        _lastBalance = null;
    }

    /// <summary>
    /// Takes one reading: the activity now (null: unknown, not counted) and the balance (null: unknown).
    /// Time since the previous reading goes to the previous activity.
    /// </summary>
    public void Observe(string? activity, long? balance, DateTimeOffset at)
    {
        if (_activity is { } previous && _lastAt is { } last && at > last)
        {
            var step = at - last;
            if (step <= MaxStep) Add(previous, step, 0);
        }
        if (balance is { } b)
        {
            if (_lastBalance is { } lb && b != lb && activity is not null) Add(activity, TimeSpan.Zero, b - lb);
            _lastBalance = b;
        }
        if (activity is not null && !_totals.ContainsKey(activity)) _totals[activity] = (TimeSpan.Zero, 0);
        _activity = activity;
        _lastAt = at;
    }

    private void Add(string activity, TimeSpan time, long net)
    {
        var (t, n) = _totals.TryGetValue(activity, out var v) ? v : (TimeSpan.Zero, 0L);
        _totals[activity] = (t + time, n + net);
    }
}
