using System.Globalization;
using EDNexus.Core.Journal;

namespace EDNexus.Core.Reporting;

/// <summary>
/// Lets EDDN still receive journal events the game wrote while EDNexus was closed — while an update
/// installed, or before the commander opened the app. On start-up those events arrive as replayed
/// history, which is otherwise never uploaded. This remembers (on disk) the newest event EDNexus has
/// handled; a replayed event newer than the previous run's mark, and no older than <see cref="Window"/>,
/// is sent after all.
/// </summary>
/// <remarks>
/// The mark advances on every event handled whether or not EDDN is enabled, so switching EDDN on never
/// uploads what was logged while it was off. With no mark on disk yet (first run) nothing is caught
/// up. A crash can lose the last few seconds of the mark, so at worst a handful of events are sent
/// twice; EDDN's own duplicate detection absorbs that.
/// </remarks>
public sealed class EddnCatchUp
{
    /// <summary>How old a missed event may be and still be sent: covers an update install or a late start, not yesterday's session.</summary>
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromHours(1);

    private static readonly TimeSpan SaveInterval = TimeSpan.FromSeconds(5);

    private readonly string? _path;
    private readonly Func<DateTimeOffset> _clock;
    private readonly DateTimeOffset? _startMark;
    private DateTimeOffset? _mark;
    private DateTimeOffset? _savedMark;
    private DateTimeOffset _lastSave;

    /// <param name="path">The file the mark is kept in; null keeps it in memory only (tests).</param>
    /// <param name="startMark">The mark to start from when <paramref name="path"/> is null.</param>
    /// <param name="window">Overrides <see cref="DefaultWindow"/>.</param>
    /// <param name="clock">The wall clock; the current UTC time when omitted.</param>
    public EddnCatchUp(string? path, DateTimeOffset? startMark = null, TimeSpan? window = null, Func<DateTimeOffset>? clock = null)
    {
        _path = path;
        _clock = clock ?? (static () => DateTimeOffset.UtcNow);
        Window = window ?? DefaultWindow;
        _startMark = path is null ? startMark : Load(path);
        _mark = _savedMark = _startMark;
    }

    /// <summary>The longest a missed event may have waited and still be sent.</summary>
    public TimeSpan Window { get; }

    /// <summary>The newest event handled by the previous run, or null when there was none.</summary>
    public DateTimeOffset? StartMark => _startMark;

    /// <summary>
    /// Whether a replayed (historical) event was missed by the previous run and is recent enough to send now.
    /// Live events are never "caught up": they are sent the normal way.
    /// </summary>
    public bool ShouldCatchUp(JournalEntry e)
        => e.IsHistorical
           && _startMark is { } mark
           && e.Timestamp > mark
           && _clock() - e.Timestamp <= Window;

    /// <summary>Record that EDNexus has handled <paramref name="e"/>; saves the mark every few seconds.</summary>
    public void Advance(JournalEntry e)
    {
        if (e.Timestamp == default) return;
        if (_mark is null || e.Timestamp > _mark) _mark = e.Timestamp;

        var now = _clock();
        if (now - _lastSave >= SaveInterval) Save(now);
    }

    /// <summary>Write the mark now if it moved (on shutdown).</summary>
    public void Flush() => Save(_clock());

    private void Save(DateTimeOffset now)
    {
        _lastSave = now;
        if (_path is null || _mark is not { } mark || mark == _savedMark) return;
        try
        {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, mark.ToString("O", CultureInfo.InvariantCulture));
            File.Move(tmp, _path, overwrite: true);
            _savedMark = mark;
        }
        catch
        {
            // Best effort: without the mark the next start simply catches up less, or not at all.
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
        catch
        {
            return null;
        }
    }
}
