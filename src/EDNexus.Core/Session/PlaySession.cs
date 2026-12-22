using SignalThread.Elite.Journal;

namespace EDNexus.Core.Session;

/// <summary>Why a play session came to an end.</summary>
public enum SessionEndReason
{
    /// <summary>The game logged <c>Shutdown</c>: the commander quit.</summary>
    Shutdown,

    /// <summary>
    /// A <c>LoadGame</c> arrived after more than <see cref="PlaySessionOptions.Gap"/> with no journal
    /// writes, so the game was closed (or crashed) in between; the session ended at its last activity.
    /// </summary>
    Gap,

    /// <summary>A <c>LoadGame</c> for a different commander.</summary>
    CommanderChanged,
}

/// <summary>Tunables for <see cref="PlaySession"/>.</summary>
/// <param name="Gap">
/// How long the journal may stay silent before the next <c>LoadGame</c> counts as a new session. A relog
/// (mode switch, crash and restart) inside this gap continues the same session. Default 30 minutes.
/// </param>
/// <param name="ActiveThreshold">
/// The most a single silence between two journal writes adds to <see cref="PlaySessionInfo.ActiveTime"/>.
/// An hour AFK in a station therefore counts for at most this long. Default 10 minutes.
/// </param>
public sealed record PlaySessionOptions(TimeSpan Gap, TimeSpan ActiveThreshold)
{
    /// <summary>30-minute gap, 10-minute active threshold.</summary>
    public static readonly PlaySessionOptions Default = new(TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(10));
}

/// <summary>An immutable picture of one play session.</summary>
/// <param name="Number">1 for the first session this <see cref="PlaySession"/> saw, then 2, 3, …</param>
/// <param name="StartedAt">The journal time of the <c>LoadGame</c> that opened it.</param>
/// <param name="LastActivityAt">The latest journal time seen inside it.</param>
/// <param name="ActiveTime">Time with journal activity: every silence capped at <see cref="PlaySessionOptions.ActiveThreshold"/>.</param>
/// <param name="EndedAt">When it ended, or null while it is still open.</param>
/// <param name="EndReason">Why it ended, or null while it is still open.</param>
/// <param name="Commander">The commander named on the opening <c>LoadGame</c>.</param>
/// <param name="OpeningBalance">The credit balance on the opening <c>LoadGame</c>, when it carried one.</param>
public sealed record PlaySessionInfo(
    int Number,
    DateTimeOffset StartedAt,
    DateTimeOffset LastActivityAt,
    TimeSpan ActiveTime,
    DateTimeOffset? EndedAt = null,
    SessionEndReason? EndReason = null,
    string? Commander = null,
    long? OpeningBalance = null)
{
    /// <summary>True once the session has ended (by <c>Shutdown</c>, a gap or a commander switch).</summary>
    public bool HasEnded => EndedAt is not null;

    /// <summary>Wall-clock length, from the opening <c>LoadGame</c> to the end (or the latest activity).</summary>
    public TimeSpan Duration
    {
        get
        {
            var end = EndedAt ?? LastActivityAt;
            return end > StartedAt ? end - StartedAt : TimeSpan.Zero;
        }
    }
}

/// <summary>A session boundary, as raised by <see cref="PlaySession"/>.</summary>
/// <param name="Session">The session that started or ended.</param>
/// <param name="IsLive">
/// False when the boundary was found while replaying history at start-up. A summary popup, a voice line
/// or a Discord update should react only to live boundaries.
/// </param>
public sealed record PlaySessionBoundary(PlaySessionInfo Session, bool IsLive);

/// <summary>
/// The single definition of "a play session", for every feature that keeps per-session totals (the
/// session ledger today; Discord presence and the exploration tracker later). It owns its own state and
/// never writes <see cref="State.CommanderState"/>.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>A session starts at the first <c>LoadGame</c> after the game was closed: after a
/// <c>Shutdown</c>, or after more than <see cref="PlaySessionOptions.Gap"/> with no journal writes. A
/// <c>LoadGame</c> inside the gap (switching mode, a crash and a quick relog) continues the session.</item>
/// <item>A <c>LoadGame</c> for a different commander always starts a new one.</item>
/// <item>Time comes from journal timestamps, not the wall clock, so a replay rebuilds exactly what live
/// play built. Only <see cref="IsInProgress"/> compares against the clock: a replayed session whose last
/// write is older than the gap is the last session, not the current one.</item>
/// <item>Events that arrive while no session is open (before the first <c>LoadGame</c>, after a
/// <c>Shutdown</c>) belong to no session.</item>
/// </list>
/// It subscribes with <see cref="JournalEventBus.SubscribeAny"/>, which runs before every per-event
/// handler, so a feature handling an event can read <see cref="Current"/> already updated for it.
/// </remarks>
public sealed class PlaySession
{
    private readonly Lock _gate = new();
    private readonly TimeProvider _time;
    private PlaySessionOptions _options;

    private PlaySessionInfo? _current;
    private string? _commanderKey;
    private int _count;

    /// <summary>Raised (on the journal thread) when a session opens.</summary>
    public event Action<PlaySessionBoundary>? Started;

    /// <summary>Raised (on the journal thread) when a session ends, before any following one starts.</summary>
    public event Action<PlaySessionBoundary>? Ended;

    /// <param name="bus">Journal events.</param>
    /// <param name="options">Gap and active threshold; <see cref="PlaySessionOptions.Default"/> when null.</param>
    /// <param name="time">Clock for <see cref="IsInProgress"/>; the system's by default.</param>
    public PlaySession(JournalEventBus bus, PlaySessionOptions? options = null, TimeProvider? time = null)
    {
        _options = options ?? PlaySessionOptions.Default;
        _time = time ?? TimeProvider.System;
        bus.SubscribeAny(OnEvent);
    }

    /// <summary>The tunables in force. Settable so a change in Settings applies without a rebuild.</summary>
    public PlaySessionOptions Options
    {
        get { lock (_gate) return _options; }
        set { ArgumentNullException.ThrowIfNull(value); lock (_gate) _options = value; }
    }

    /// <summary>
    /// The latest session: still open, or the one that ended most recently. Null until a
    /// <c>LoadGame</c> has been seen.
    /// </summary>
    public PlaySessionInfo? Current
    {
        get { lock (_gate) return _current; }
    }

    /// <summary>
    /// True while <see cref="Current"/> is open and the journal has been written to within the gap,
    /// i.e. the game is (very probably) running this session right now.
    /// </summary>
    public bool IsInProgress
    {
        get
        {
            lock (_gate)
                return _current is { HasEnded: false } s && _time.GetUtcNow() - s.LastActivityAt <= _options.Gap;
        }
    }

    private void OnEvent(JournalEntry e)
    {
        if (e.Timestamp == default) return;

        PlaySessionBoundary? ended = null, started = null;
        lock (_gate)
        {
            var current = _current;
            if (string.Equals(e.Event, "LoadGame", StringComparison.OrdinalIgnoreCase))
            {
                var key = CommanderKey(e);
                var reason = current switch
                {
                    null => (SessionEndReason?)null,
                    { HasEnded: true } => null,
                    _ when key is not null && _commanderKey is not null && !string.Equals(key, _commanderKey, StringComparison.Ordinal)
                        => SessionEndReason.CommanderChanged,
                    _ when e.Timestamp - current.LastActivityAt > _options.Gap => SessionEndReason.Gap,
                    _ => null,
                };

                if (reason is { } r)
                {
                    // A gap means the game stopped somewhere in the silence; its last write is the best
                    // word on when. A commander switch happened now.
                    var endAt = r == SessionEndReason.Gap ? current!.LastActivityAt : Max(current!.LastActivityAt, e.Timestamp);
                    _current = current with { EndedAt = endAt, EndReason = r };
                    ended = new PlaySessionBoundary(_current, !e.IsHistorical);
                    current = _current;
                }

                if (current is null || current.HasEnded)
                {
                    _commanderKey = key;
                    _current = new PlaySessionInfo(
                        ++_count, e.Timestamp, e.Timestamp, TimeSpan.Zero,
                        Commander: e.GetString("Commander"),
                        OpeningBalance: e.GetInt64("Credits"));
                    started = new PlaySessionBoundary(_current, !e.IsHistorical);
                }
                else
                {
                    _commanderKey ??= key;
                    _current = Advance(current, e.Timestamp);
                }
            }
            else if (current is { HasEnded: false })
            {
                _current = Advance(current, e.Timestamp);
                if (string.Equals(e.Event, "Shutdown", StringComparison.OrdinalIgnoreCase))
                {
                    _current = _current with { EndedAt = _current.LastActivityAt, EndReason = SessionEndReason.Shutdown };
                    ended = new PlaySessionBoundary(_current, !e.IsHistorical);
                }
            }
        }

        if (ended is not null) Ended?.Invoke(ended);
        if (started is not null) Started?.Invoke(started);
    }

    /// <summary>Moves the session's clock to <paramref name="at"/>. Out-of-order (older) timestamps add nothing.</summary>
    private PlaySessionInfo Advance(PlaySessionInfo s, DateTimeOffset at)
    {
        if (at <= s.LastActivityAt) return s;
        var silence = at - s.LastActivityAt;
        var active = silence < _options.ActiveThreshold ? silence : _options.ActiveThreshold;
        return s with { LastActivityAt = at, ActiveTime = s.ActiveTime + active };
    }

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

    /// <summary>The frontier id when present (stable across renames), else the commander name.</summary>
    private static string? CommanderKey(JournalEntry e)
        => e.GetString("FID") is { Length: > 0 } fid ? "fid:" + fid
         : e.GetString("Commander") is { Length: > 0 } name ? "name:" + name
         : null;
}
