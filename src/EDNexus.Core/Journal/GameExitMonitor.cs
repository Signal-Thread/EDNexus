using SignalThread.Elite.Journal;

namespace EDNexus.Core.Journal;

/// <summary>
/// Says when the app should close because the commander quit Elite Dangerous. The game writes
/// <c>Shutdown</c> to the journal only on a deliberate quit, so a crash leaves the app open, and
/// this works wherever the journal does — no process watching. The exit waits out
/// <see cref="Grace"/>: the reporters get time to send what the quit produced, and a game started
/// again straight away keeps the app up.
/// </summary>
public sealed class GameExitMonitor
{
    /// <summary>How long after the quit the app waits before closing.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(10);

    private readonly Lock _gate = new();
    private readonly Func<bool> _enabled;
    private readonly TimeProvider _time;
    private long? _quitAt;

    /// <param name="bus">Journal events.</param>
    /// <param name="enabled">The commander's setting, read live.</param>
    /// <param name="isSuppressed">True while events are fabricated (developer mode) and say nothing about the game.</param>
    /// <param name="time">Clock; the system's by default.</param>
    public GameExitMonitor(JournalEventBus bus, Func<bool> enabled, Func<bool>? isSuppressed = null, TimeProvider? time = null)
    {
        _enabled = enabled;
        _time = time ?? TimeProvider.System;

        bus.Subscribe("Shutdown", e =>
        {
            // A replayed quit is from before the app was opened. And the setting has to be on at the
            // moment of quitting: ticking the box afterwards must not close the app mid-click.
            if (e.IsHistorical || isSuppressed?.Invoke() == true || !enabled()) return;
            lock (_gate) _quitAt = _time.GetTimestamp();
        });
        bus.Subscribe("Fileheader", GameStarted);
        bus.Subscribe("LoadGame", GameStarted);
    }

    /// <summary>The game was quit, the grace period has passed and the setting is still on.</summary>
    public bool ExitDue
    {
        get
        {
            long quitAt;
            lock (_gate)
            {
                if (_quitAt is not long at) return false;
                quitAt = at;
            }
            return _enabled() && _time.GetElapsedTime(quitAt) >= Grace;
        }
    }

    private void GameStarted(JournalEntry e)
    {
        if (e.IsHistorical) return;
        lock (_gate) _quitAt = null;
    }
}
