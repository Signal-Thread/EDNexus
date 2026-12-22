using SignalThread.Elite.Journal;

namespace EDNexus.Core.Holdings;

/// <summary>
/// Calls <paramref name="reset"/> when the journal switches to a different commander (from
/// <c>Commander</c> or <c>LoadGame</c>), so one commander's holdings never show under another's.
/// Logging back in as the same commander keeps them.
/// </summary>
internal sealed class CommanderSwitch
{
    private readonly Action _reset;
    private string? _current;

    public CommanderSwitch(JournalEventBus bus, Action reset)
    {
        _reset = reset;
        bus.Subscribe("Commander", e => Seen(e.GetString("Name")));
        bus.Subscribe("LoadGame", e => Seen(e.GetString("Commander")));
    }

    private void Seen(string? name)
    {
        if (string.IsNullOrEmpty(name)) return;
        if (_current is not null && !string.Equals(_current, name, StringComparison.OrdinalIgnoreCase)) _reset();
        _current = name;
    }
}
