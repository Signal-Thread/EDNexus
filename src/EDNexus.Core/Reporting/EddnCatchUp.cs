using System.Globalization;
using Nexus.Core.Telemetry;

namespace EDNexus.Core.Reporting;

/// <summary>
/// The on-disk mark behind EDDN catch-up: the timestamp up to which journal events have been handled.
/// On the next start, everything the game logged after it (while EDNexus was closed, for any length of
/// time) is read back from the journal files and sent (see <see cref="EddnBackfill"/>).
/// </summary>
/// <remarks>
/// <para>First run (no mark on disk): nothing is caught up; the mark is stamped with the current time.</para>
/// <para>Live events move the mark whether or not EDDN is enabled, so switching EDDN on never sends what
/// was logged while it was off.</para>
/// <para>While a backfill is running the saved mark is held at the backfill's own progress, the newest
/// event whose upload has finished, so closing EDNexus part-way resumes next time instead of skipping
/// the rest. The cost is that live events sent during that run are sent again then; EDDN's duplicate
/// detection absorbs that.</para>
/// <para>Switching EDDN off during a backfill ends it with the mark past everything it had left: that was
/// not to be shared, then or later.</para>
/// <para>A crash can lose the last few seconds of the mark, likewise re-sending a handful of events.</para>
/// </remarks>
public sealed class EddnCatchUp
{
    private static readonly TimeSpan SaveInterval = TimeSpan.FromSeconds(5);

    private readonly object _gate = new();
    private readonly string? _path;
    private readonly Func<DateTimeOffset> _clock;
    private DateTimeOffset _liveMark;
    private DateTimeOffset? _backfillProgress;   // non-null while a backfill is running
    private DateTimeOffset? _savedMark;
    private DateTimeOffset _lastSave;

    /// <param name="path">The file the mark is kept in; null keeps it in memory only (tests).</param>
    /// <param name="startMark">With no <paramref name="path"/>: the previous run's mark, or null for a first run.</param>
    /// <param name="clock">The wall clock; the current UTC time when omitted.</param>
    public EddnCatchUp(string? path, DateTimeOffset? startMark = null, Func<DateTimeOffset>? clock = null)
    {
        _path = path;
        _clock = clock ?? (static () => DateTimeOffset.UtcNow);
        StartMark = path is null ? startMark : Load(path);
        _savedMark = StartMark;

        // First run: stamp "now", so the next start catches up from here and not from all of history.
        _liveMark = StartMark ?? _clock();
        if (StartMark is null) Save(_clock());
    }

    /// <summary>The previous run's mark: events after it were never handled. Null on the first run.</summary>
    public DateTimeOffset? StartMark { get; }

    /// <summary>The mark as it would be saved now.</summary>
    public DateTimeOffset Current
    {
        get { lock (_gate) return _backfillProgress ?? _liveMark; }
    }

    /// <summary>Record a live event as handled; saves the mark every few seconds.</summary>
    public void AdvanceLive(DateTimeOffset timestamp)
    {
        if (timestamp == default) return;
        lock (_gate)
        {
            if (timestamp > _liveMark) _liveMark = timestamp;
            SaveIfDue();
        }
    }

    /// <summary>A backfill has started: hold the saved mark at <see cref="StartMark"/> until it makes progress.</summary>
    public void BeginBackfill()
    {
        lock (_gate) _backfillProgress = StartMark ?? _liveMark;
    }

    /// <summary>Every backfilled event up to <paramref name="timestamp"/> has finished uploading.</summary>
    public void BackfillProgress(DateTimeOffset timestamp)
    {
        lock (_gate)
        {
            if (_backfillProgress is not { } p || timestamp <= p) return;
            _backfillProgress = timestamp;
            SaveIfDue();
        }
    }

    /// <summary>The backfill finished everything up to <paramref name="reachedUpTo"/>: the mark is live again.</summary>
    public void EndBackfill(DateTimeOffset reachedUpTo)
    {
        lock (_gate)
        {
            _backfillProgress = null;
            if (reachedUpTo > _liveMark) _liveMark = reachedUpTo;
            Save(_clock());
        }
    }

    /// <summary>Write the mark now if it moved (on shutdown).</summary>
    public void Flush()
    {
        lock (_gate) Save(_clock());
    }

    private void SaveIfDue()
    {
        var now = _clock();
        if (now - _lastSave >= SaveInterval) Save(now);
    }

    // Caller holds _gate (or is the constructor).
    private void Save(DateTimeOffset now)
    {
        _lastSave = now;
        var mark = _backfillProgress ?? _liveMark;
        if (_path is null || mark == _savedMark) return;
        try
        {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, mark.ToString("O", CultureInfo.InvariantCulture));
            File.Move(tmp, _path, overwrite: true);
            _savedMark = mark;
        }
        catch (Exception ex)
        {
            // Best effort: a mark that failed to save only means re-sending a little next time.
            Failures.Report("EDDN: catch-up mark", ex);
        }
    }

    private static DateTimeOffset? Load(string path)
    {
        try
        {
            return File.Exists(path)
                   && DateTimeOffset.TryParse(File.ReadAllText(path).Trim(), CultureInfo.InvariantCulture,
                       DateTimeStyles.RoundtripKind, out var mark)
                ? mark
                : null;
        }
        catch (Exception ex)
        {
            Failures.Report("EDDN: catch-up mark", ex);
            return null;
        }
    }
}
