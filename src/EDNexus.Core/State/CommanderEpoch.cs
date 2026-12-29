using SignalThread.Elite.Journal;

namespace EDNexus.Core.State;

/// <summary>
/// Which commander the journal is about, and for how long: everything seen under one
/// <see cref="Number"/> belongs to one commander's stay. Anything that outlives the event it came from
/// (a queued upload, a session tally, a snapshot being built) keeps the epoch it was made in and compares
/// <see cref="Number"/>, never the name.
/// </summary>
/// <param name="Number">
/// Goes up by one each time a different commander logs in, including one seen before (A, B, A is three
/// epochs). It does not change when the same commander is renamed or logs in again, nor when a missing
/// Frontier id or name becomes known.
/// </param>
/// <param name="FrontierId">The Frontier id (<c>FID</c>), or null until an event supplies one.</param>
/// <param name="Name">The commander's name, or null until an event supplies one.</param>
public sealed record CommanderEpoch(long Number, string? FrontierId, string? Name)
{
    /// <summary>Before any commander is identified.</summary>
    public static readonly CommanderEpoch Unidentified = new(0, null, null);

    /// <summary>True once the journal has said who this is.</summary>
    public bool IsIdentified => FrontierId is not null || Name is not null;

    /// <summary>
    /// The one identity rule. Frontier ids decide when both are known, so a rename is still the same
    /// commander and a reused name is not; otherwise names decide (ignoring case). With nothing to compare
    /// there is no evidence of a different commander, so it counts as the same one.
    /// </summary>
    public bool IsSameCommander(string? frontierId, string? name) => Matches(frontierId, name) ?? true;

    /// <summary>As <see cref="IsSameCommander"/>, but null when there is nothing to compare.</summary>
    internal bool? Matches(string? frontierId, string? name)
    {
        if (FrontierId is not null && frontierId is { Length: > 0 })
            return string.Equals(FrontierId, frontierId, StringComparison.OrdinalIgnoreCase);
        if (Name is not null && name is { Length: > 0 })
            return string.Equals(Name, name, StringComparison.OrdinalIgnoreCase);
        return null;
    }
}

/// <summary>
/// Follows the journal's <c>Commander</c> and <c>LoadGame</c> events and says which
/// <see cref="CommanderEpoch"/> is current. The only place a commander switch is decided:
/// <see cref="StateTracker"/> uses it for <see cref="CommanderState.Epoch"/>, and a service without the
/// state runs its own instance over the same events and so reaches the same answer. Not thread-safe.
/// </summary>
/// <remarks>
/// The first identification is not a switch. What was seen before it (a journal read from the middle, a
/// companion file) came from the same run of the game, so it is that commander's, and there is no other
/// commander whose data it could be.
/// </remarks>
public sealed class CommanderEpochTracker
{
    /// <summary>The current epoch.</summary>
    public CommanderEpoch Current { get; private set; } = CommanderEpoch.Unidentified;

    /// <summary>Feed every event, or at least these two. Returns true when it switches to a different commander.</summary>
    public bool Observe(JournalEntry e) => Identifies(e) && Identify(e.GetString("FID"), NameIn(e));

    /// <summary>Whether an event says who the commander is.</summary>
    public static bool Identifies(JournalEntry e)
        => e.Event.Equals("Commander", StringComparison.OrdinalIgnoreCase)
           || e.Event.Equals("LoadGame", StringComparison.OrdinalIgnoreCase);

    private static string? NameIn(JournalEntry e)
        => e.GetString(e.Event.Equals("LoadGame", StringComparison.OrdinalIgnoreCase) ? "Commander" : "Name");

    /// <summary>Applies an identity (blank parts count as not given). Returns true when it is a different commander.</summary>
    public bool Identify(string? frontierId, string? name)
    {
        if (string.IsNullOrEmpty(frontierId)) frontierId = null;
        if (string.IsNullOrEmpty(name)) name = null;
        if (frontierId is null && name is null) return false;

        if (Current.IsSameCommander(frontierId, name))
        {
            Current = Current with { FrontierId = frontierId ?? Current.FrontierId, Name = name ?? Current.Name };
            return false;
        }

        // Nothing carries over: an id or name the new commander's event left out is unknown, not the old one's.
        Current = new CommanderEpoch(Current.Number + 1, frontierId, name);
        return true;
    }
}

/// <summary>
/// Calls <paramref name="reset"/> when the journal switches to a different commander, so one commander's
/// data never shows under another's. Runs in the bus's any-event phase, before every handler subscribed
/// by event name, whatever order the services were built in.
/// </summary>
internal sealed class CommanderSwitch
{
    public CommanderSwitch(JournalEventBus bus, Action reset)
    {
        var gate = new object();
        var tracker = new CommanderEpochTracker();
        bus.SubscribeAny(e =>
        {
            bool switched;
            lock (gate) switched = tracker.Observe(e);
            if (switched) reset();
        });
    }
}

/// <summary>
/// One <typeparamref name="T"/> per commander, for data the journal does not repeat at login: a switch
/// away and back finds it again. The owner guards it with its own lock.
/// </summary>
internal sealed class PerCommander<T>(Func<T> create)
{
    private readonly CommanderEpochTracker _tracker = new();
    private readonly List<(CommanderEpoch Owner, T Value)> _others = [];

    /// <summary>The current commander's.</summary>
    public T Current { get; private set; } = create();

    /// <summary>Feed every event. Returns true when <see cref="Current"/> has become another commander's.</summary>
    public bool Observe(JournalEntry e)
    {
        var previous = _tracker.Current;
        if (!_tracker.Observe(e)) return false;

        _others.Add((previous, Current));
        var now = _tracker.Current;
        var i = _others.FindIndex(o => o.Owner.Matches(now.FrontierId, now.Name) == true);
        if (i < 0)
        {
            Current = create();
        }
        else
        {
            Current = _others[i].Value;
            _others.RemoveAt(i);
        }
        return true;
    }

    /// <summary>Forgets every commander's.</summary>
    public void Clear()
    {
        _others.Clear();
        Current = create();
    }
}
