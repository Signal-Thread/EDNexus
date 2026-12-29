using EDNexus.Core.Settings;

namespace EDNexus.Core.Reporting;

/// <summary>
/// Whether one service may be sent to right now, and whether that has held since something was captured.
/// Each reporter has its own, so one service's queue never depends on another's switch.
/// </summary>
internal sealed class ReportingConsent
{
    /// <param name="Allowed">Data may be captured for, and sent to, the service.</param>
    /// <param name="Suppressed">Events are fabricated (developer mode) and must not even be looked at.</param>
    /// <param name="Choices">How often the user has changed the setting: goes up even if it is back by now.</param>
    /// <param name="Suppressions">How often it has been suppressed.</param>
    /// <remarks>
    /// Data may go out only while the verdict equals the one it was captured under: both counts are part of
    /// it, so an interruption that has ended still shows.
    /// </remarks>
    public readonly record struct Verdict(bool Allowed, bool Suppressed, long Choices, long Suppressions);

    private readonly object _gate = new();
    private readonly Func<(ReportingChoice Choice, bool Enabled)> _read;
    private readonly Func<bool> _isSuppressed;
    private ReportingChoice? _choice;
    private long _revision;
    private bool _wasSuppressed;
    private long _choices;
    private long _suppressions;

    /// <param name="read">Reads the live choice, and whether it amounts to "yes".</param>
    public ReportingConsent(Func<(ReportingChoice Choice, bool Enabled)> read, Func<bool>? isSuppressed)
    {
        _read = read;
        _isSuppressed = isSuppressed ?? (static () => false);
        Look();
    }

    /// <summary>Reads the current state. Cheap; call it right before every use of the data.</summary>
    public Verdict Look()
    {
        lock (_gate)
        {
            var suppressed = _isSuppressed();
            var revision = _read().Choice.Revision;   // before the flag, so a change in between shows up next time
            var (choice, enabled) = _read();
            if (!ReferenceEquals(choice, _choice) || revision != _revision) _choices++;
            if (suppressed && !_wasSuppressed) _suppressions++;
            (_choice, _revision, _wasSuppressed) = (choice, revision, suppressed);
            return new Verdict(enabled && !suppressed, suppressed, _choices, _suppressions);
        }
    }
}
