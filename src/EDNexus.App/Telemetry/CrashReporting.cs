using System.Reflection;
using SignalThread.Elite.Journal;
using EDNexus.Core.Settings;
using EDNexus.Core.State;
using Nexus.Core.Telemetry;
using Sentry;

namespace EDNexus.App.Telemetry;

/// <summary>
/// The app's one Sentry client, shared by two separate opt-ins: anonymized crash &amp; error reports
/// (<see cref="AppSettings.CrashReportingEnabled"/>) and anonymous usage statistics
/// (<see cref="AppSettings.UsageStatsEnabled"/>, sent as Sentry metrics by <see cref="UsageStats"/>).
/// The SDK starts when either is on and a DSN was baked in at release build time (or supplied via the
/// dev env var). Each kind of data is only sent while its own consent is on: errors are dropped in
/// <see cref="ScrubEvent"/> and metrics in <see cref="FilterMetric"/> otherwise. Every outgoing event
/// is run through a <see cref="PiiScrubber"/> and stripped of user/host identity.
/// </summary>
public sealed class CrashReporting : IDisposable
{
    private IDisposable? _sentry;
    private PiiScrubber _scrubber = new();
    private string _installId = "";

    // Where the scrubber reads the Inara API key and CMDR name from each time it runs, and where both
    // consents are read live. Set on the UI thread but read on whichever thread Sentry sends from,
    // hence volatile.
    private volatile AppSettings? _settings;
    private volatile CommanderState? _commander;

    /// <summary>True while the Sentry SDK is running, for either consent.</summary>
    public bool IsSdkActive { get; private set; }

    /// <summary>True while crash &amp; error reports are being sent.</summary>
    public bool IsActive => IsSdkActive && _settings?.CrashReportingEnabled == true;

    /// <summary>True while usage statistics are being sent.</summary>
    public bool IsUsageActive => IsSdkActive && _settings?.UsageStatsEnabled == true;

    /// <summary>
    /// Start the SDK if either consent is granted and a DSN is available; otherwise no-op and return
    /// false. The Inara API key is read from <paramref name="settings"/> whenever a report is scrubbed,
    /// so a key saved after reporting starts is still redacted.
    /// </summary>
    public bool TryStart(AppSettings settings)
    {
        if (IsSdkActive) return true;
        var crash = settings.CrashReportingEnabled == true;
        var usage = settings.UsageStatsEnabled == true;
        if (!crash && !usage)
        {
            System.Diagnostics.Trace.TraceInformation("Crash reporting: off (the user has not opted in)");
            System.Diagnostics.Trace.TraceInformation("Usage statistics: off (the user has not opted in)");
            return false;
        }

        var dsn = SentryConfig.ResolveDsn();
        if (string.IsNullOrWhiteSpace(dsn))
        {
            System.Diagnostics.Trace.TraceInformation(
                $"Crash reporting: off (opted in, but this build has no DSN; set {SentryConfig.DsnEnvVar} to test)");
            return false;
        }

        _installId = settings.InstallId;
        _settings = settings;
        _scrubber = BuildScrubber();

        _sentry = SentrySdk.Init(o =>
        {
            o.Dsn = dsn;
            o.SendDefaultPii = false;         // no IP address, OS user, or machine name
            o.AttachStacktrace = true;
            // Release health (crash-free sessions) belongs to crash reporting; aggregate only, no PII.
            // Read once here, so a change of consent restarts the SDK (see Restart).
            o.AutoSessionTracking = crash;
            o.Release = AppVersion();
            o.Environment = "production";
            o.MaxBreadcrumbs = 50;
            o.SetBeforeSend(ScrubEvent);
            o.SetBeforeBreadcrumb(ScrubBreadcrumb);
            o.SetBeforeSendMetric(FilterMetric);
            // Only the counters UsageStats emits are wanted, not the runtime's own System.Diagnostics meters.
            o.DisableSystemDiagnosticsMetricsIntegration();
            // UnhandledExceptions reports these, and only the ones that are faults should be sent.
            o.DisableUnobservedTaskExceptionCapture();
        });

        SentrySdk.ConfigureScope(s => s.User = new SentryUser { Id = _installId });
        IsSdkActive = true;
        // The DSN itself is never logged, only where it came from.
        var source = string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SentryConfig.DsnEnvVar)) ? "build" : SentryConfig.DsnEnvVar;
        System.Diagnostics.Trace.TraceInformation(
            $"Crash reporting: {(crash ? "on" : "off (the user has not opted in)")}; " +
            $"usage statistics: {(usage ? "on" : "off (the user has not opted in)")} (release {AppVersion()}, DSN from {source})");

        return true;
    }

    /// <summary>Stop reporting and flush. Called on opt-out and on shutdown.</summary>
    public void Stop()
    {
        if (IsSdkActive) System.Diagnostics.Trace.TraceInformation("Crash reporting / usage statistics: stopped");
        _sentry?.Dispose();
        _sentry = null;
        IsSdkActive = false;
    }

    /// <summary>
    /// Apply a change to either consent: the SDK's options (session tracking) are fixed at start, so
    /// it is stopped, flushed and started again with the current choices.
    /// </summary>
    public void Restart(AppSettings settings)
    {
        Stop();
        TryStart(settings);
    }

    // Metrics are only ever emitted while usage consent is on, but one emitted just before an opt-out
    // may still be queued; this drops it. Null settings (not started) has nothing to send anyway.
    internal SentryMetric? FilterMetric(SentryMetric metric)
        => _settings?.UsageStatsEnabled == true ? metric : null;

    // Where last_crash.txt goes; null: <LocalApplicationData>/EDNexus. Tests only (internal constructor).
    private readonly string? _crashDirectory;

    /// <summary>Creates the client. It sends nothing until <see cref="TryStart"/>.</summary>
    public CrashReporting() : this(null) { }

    internal CrashReporting(string? crashDirectory)
    {
        _crashDirectory = crashDirectory;
        Failures.Reported += OnFailure;
    }

    /// <summary>
    /// Whether a failure the app recovered from belongs in crash reports: only one a developer has to fix. The
    /// rest (the network, a refused key) and anything from a plugin (its text is plugin-controlled) stay in the
    /// local log, where <see cref="Failures"/> has already written them.
    /// </summary>
    internal static bool ShouldSend(Failure failure)
        => failure.Kind == FailureKind.Fault && PluginCrashAttribution.ShouldSendToSentry(failure.Exception);

    private void OnFailure(Failure failure)
    {
        if (IsActive && ShouldSend(failure))
            SentrySdk.CaptureException(failure.Exception, scope => scope.SetTag("area", failure.Area));
    }

    /// <summary>
    /// Handle an exception nothing caught (see <see cref="UnhandledExceptions"/>, which logs it): send it, and
    /// when the runtime is terminating because of it, leave a crash marker file so the UI can offer the logs
    /// after a real crash (and only then).
    /// </summary>
    internal void CaptureCrash(Exception ex, bool terminating)
    {
        try
        {
            if (terminating)
            {
                var dir = _crashDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EDNexus");
                Directory.CreateDirectory(dir);
                // Names the plugin first when the exception came from plugin code.
                File.WriteAllText(Path.Combine(dir, "last_crash.txt"), PluginCrashAttribution.FormatCrashFile(DateTime.UtcNow, ex));
            }
        }
        catch (Exception fault) { Failures.Report("Crash reporting: write last_crash.txt", fault); }

        // Plugin code is third-party: its crash text (credits, systems, anything) is plugin-controlled
        // and the bug is not EDNexus's, so it stays local. See PluginCrashAttribution.
        if (IsActive && PluginCrashAttribution.ShouldSendToSentry(ex)) SentrySdk.CaptureException(ex);
    }

    private JournalEventBus? _attachedBus;
    private Action<JournalEntry, Exception>? _attachedHandler;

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

    public void Dispose()
    {
        Failures.Reported -= OnFailure;
        Stop();
    }

    private PiiScrubber BuildScrubber()
    {
        var sensitive = new List<string>
        {
            Environment.UserName,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            JournalPaths.Resolve() ?? "",
        };
        return new PiiScrubber(sensitive, CurrentSensitive);
    }

    /// <summary>
    /// Values that change or only become known while the app runs. Re-read on every scrub, so it
    /// doesn't matter whether the key is saved before or after consent, or when the commander loads.
    /// </summary>
    private IEnumerable<string?> CurrentSensitive() => new[]
    {
        // The Inara key could ride out inside an HTTP-failure message; never let it.
        _settings?.Reporting.Inara.ApiKey,
        // Likewise the Raven Colonial key, which rides in a request header.
        _settings?.Colonisation.RavenApiKey,
        _commander?.Name,
    };

    // Sentry's own integrations capture unhandled and unobserved exceptions too, without going through
    // OnFailure / CaptureCrash, so this is the one place every outgoing event passes: an event for an
    // exception that came from plugin code is dropped here (returning null), whoever raised it.
    internal SentryEvent? ScrubEvent(SentryEvent e, SentryHint hint)
    {
        // The SDK may be running for usage statistics alone; errors then stay on this machine.
        if (_settings is { CrashReportingEnabled: not true })
            return null;

        if (!PluginCrashAttribution.ShouldSendToSentry(e.Exception))
            return null;

        e.ServerName = null; // never send the hostname

        if (e.Message is { } m)
            e.Message = new SentryMessage { Message = _scrubber.Scrub(m.Message), Formatted = _scrubber.Scrub(m.Formatted) };

        if (e.SentryExceptions is { } exceptions)
        {
            foreach (var ex in exceptions)
            {
                ex.Value = _scrubber.Scrub(ex.Value);
                var frames = ex.Stacktrace?.Frames;
                if (frames is null) continue;
                foreach (var frame in frames)
                {
                    frame.FileName = _scrubber.Scrub(frame.FileName);
                    frame.AbsolutePath = _scrubber.Scrub(frame.AbsolutePath);
                }
            }
        }

        foreach (var (key, value) in e.Tags.ToArray())
            e.SetTag(key, _scrubber.Scrub(value) ?? string.Empty);

        // Extras can hold any object; only text values can be scrubbed in place.
        foreach (var (key, value) in e.Extra.ToArray())
            if (value is string text) e.SetExtra(key, _scrubber.Scrub(text));

        // Keep only the anonymous correlation id on the user.
        e.User.Id = _installId;
        e.User.Username = null;
        e.User.Email = null;
        e.User.IpAddress = null;
        return e;
    }

    /// <summary>
    /// Runs as each breadcrumb is recorded (an event's breadcrumbs are read-only by the time it's sent),
    /// so it redacts whatever is sensitive at that moment.
    /// </summary>
    private Breadcrumb ScrubBreadcrumb(Breadcrumb b, SentryHint hint)
    {
        var message = _scrubber.Scrub(b.Message);
        var data = b.Data?.ToDictionary(kv => kv.Key, kv => _scrubber.Scrub(kv.Value) ?? string.Empty);
        var dataChanged = b.Data is not null && b.Data.Any(kv => data![kv.Key] != kv.Value);
        if (message == b.Message && !dataChanged) return b; // common case: nothing sensitive, keep as-is
        // The timestamped constructor is internal to Sentry; this hook runs as the breadcrumb is recorded,
        // so the new breadcrumb's default "now" timestamp matches the original.
        return new Breadcrumb(message ?? string.Empty, b.Type ?? string.Empty, data, b.Category, b.Level);
    }

    private static string AppVersion()
        => Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "0.0.0";
}
