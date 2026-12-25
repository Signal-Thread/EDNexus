using EDNexus.Core;
using EDNexus.Core.Settings;
using EDNexus.Core.State;
using Nexus.Core.Settings;
using Nexus.Core.Telemetry;
using Nexus.UI.Telemetry;
using SignalThread.Elite.Journal;

namespace EDNexus.App.Telemetry;

/// <summary>
/// EDNexus's crash reports and usage statistics (<see cref="UsageStats"/>): the shared <see cref="CrashReporter"/>,
/// which also redacts the commander's name, API keys and journal folder, and never sends anything from a plugin.
/// </summary>
public sealed class CrashReporting : CrashReporter
{
    private static readonly string? JournalFolder = JournalPaths.Resolve();

    // Set on the UI thread but read on whichever thread Sentry sends from, hence volatile.
    private volatile CommanderState? _commander;
    private JournalEventBus? _attachedBus;
    private Action<JournalEntry, Exception>? _attachedHandler;

    /// <summary>Creates the client. It sends nothing until <see cref="CrashReporter.TryStart"/>.</summary>
    public CrashReporting() : this(null) { }

    internal CrashReporting(string? crashDirectory) : base(EDNexusApp.Identity, crashDirectory) { }

    /// <summary>
    /// Plugin code is third-party: its crash text (credits, systems, anything) is plugin-controlled and the bug is
    /// not EDNexus's, so it stays local. See <see cref="PluginCrashAttribution"/>.
    /// </summary>
    protected override bool MaySend(Exception? exception) => PluginCrashAttribution.ShouldSendToSentry(exception);

    /// <summary>Names the plugin first when the exception came from plugin code.</summary>
    protected override string DescribeCrash(DateTime utc, Exception exception) => PluginCrashAttribution.FormatCrashFile(utc, exception);

    /// <inheritdoc />
    protected override IEnumerable<string?> SensitiveValues(NexusSettings? settings) =>
    [
        JournalFolder,
        // The Inara key could ride out inside an HTTP-failure message; never let it.
        (settings as AppSettings)?.Reporting.Inara.ApiKey,
        // Likewise the Raven Colonial key, which rides in a request header.
        (settings as AppSettings)?.Colonisation.RavenApiKey,
        _commander?.Name,
    ];

    /// <summary>
    /// Forward journal-event handler errors to the reporter, and redact <paramref name="commander"/>'s
    /// name from every report. Called for each engine the app builds; the most recent one wins.
    /// </summary>
    public void Attach(JournalEventBus bus, CommanderState commander)
    {
        if (_attachedBus is not null && _attachedHandler is not null)
            _attachedBus.HandlerError -= _attachedHandler;

        _attachedHandler = (entry, ex) => Failures.Report($"Journal event: {entry.Event}", ex);
        _attachedBus = bus;
        bus.HandlerError += _attachedHandler;
        _commander = commander;
    }
}
