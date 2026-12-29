using EDNexus.Core.State;
using SignalThread.Elite.Journal;

namespace EDNexus.Core.Statistics;

/// <summary>
/// Feature service holding the commander's latest lifetime statistics, from the <c>Statistics</c>
/// event the game writes at login. It owns its own derived state and never mutates
/// <see cref="State.CommanderState"/>.
/// </summary>
/// <remarks>
/// The event is a whole-picture snapshot, so the newest one simply replaces the last. An older
/// snapshot arriving after a newer one (a replay of an earlier journal) is ignored.
/// </remarks>
public sealed class StatisticsTracker
{
    private readonly object _gate = new();
    private CommanderStatistics? _latest;

    /// <summary>Raised after a new snapshot replaces the tracked one.</summary>
    public event Action? Changed;

    public StatisticsTracker(JournalEventBus bus)
    {
        _ = new CommanderSwitch(bus, () =>
        {
            lock (_gate) _latest = null;
            Changed?.Invoke();
        });
        bus.Subscribe("Statistics", OnStatistics);
    }

    /// <summary>The newest snapshot seen, or null before the first <c>Statistics</c> event.</summary>
    public CommanderStatistics? Latest
    {
        get { lock (_gate) return _latest; }
    }

    private void OnStatistics(JournalEntry e)
    {
        if (StatisticsParser.Parse(e) is not { } snapshot) return;

        lock (_gate)
        {
            if (_latest is { } current && snapshot.Timestamp < current.Timestamp) return;
            _latest = snapshot;
        }

        Changed?.Invoke();
    }
}
