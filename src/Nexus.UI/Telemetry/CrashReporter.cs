using Nexus.Core;
using Nexus.Core.Settings;
using Nexus.Core.Telemetry;
using Sentry;

namespace Nexus.UI.Telemetry;

/// <summary>
/// The app's one Sentry client, shared by two separate opt-ins: anonymized crash &amp; error reports
/// (<see cref="NexusSettings.CrashReportingEnabled"/>) and anonymous usage statistics
/// (<see cref="NexusSettings.UsageStatsEnabled"/>, sent as Sentry metrics by an app that has them).
/// The SDK starts when either is on and a DSN was baked in at release build time (or supplied via the
/// dev env var). Each kind of data is only sent while its own consent is on: errors are dropped in
/// <see cref="ScrubEvent"/> and metrics in <see cref="FilterMetric"/> otherwise. Every outgoing event
/// is run through a <see cref="PiiScrubber"/> and stripped of user/host identity. Each app derives its own
/// reporter to say what else is sensitive there and what must never be sent.
/// </summary>
public abstract class CrashReporter : IDisposable
{
    private readonly AppIdentity _identity;
    private IDisposable? _sentry;
    private PiiScrubber _scrubber = new();
    private string _installId = "";

    // Where both consents are read live. Set on the UI thread but read on whichever thread Sentry sends
    // from, hence volatile.
    private volatile NexusSettings? _settings;

    /// <summary>True while the Sentry SDK is running, for either consent.</summary>
    public bool IsSdkActive { get; private set; }

    /// <summary>True while crash &amp; error reports are being sent.</summary>
    public bool IsActive => IsSdkActive && _settings?.CrashReportingEnabled == true;

    /// <summary>True while usage statistics are being sent.</summary>
    public bool IsUsageActive => IsSdkActive && _settings?.UsageStatsEnabled == true;

    /// <summary>
    /// Start the SDK if either consent is granted and a DSN is available; otherwise no-op and return
    /// false.
    /// </summary>
    public bool TryStart(NexusSettings settings)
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

        var dsn = SentryConfig.ResolveDsn(_identity, GetType().Assembly);
        if (string.IsNullOrWhiteSpace(dsn))
        {
            System.Diagnostics.Trace.TraceInformation(
                $"Crash reporting: off (opted in, but this build has no DSN; set {SentryConfig.DsnEnvVar(_identity)} to test)");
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
            o.AutoSessionTracking = crash && SendsReleaseHealth;
            o.Release = AppVersion();
            o.Environment = "production";
            o.MaxBreadcrumbs = 50;
            o.SetBeforeSend(ScrubEvent);
            o.SetBeforeBreadcrumb(ScrubBreadcrumb);
            o.SetBeforeSendMetric(FilterMetric);
            // Only the counters the app emits itself are wanted, not the runtime's own System.Diagnostics meters.
            o.DisableSystemDiagnosticsMetricsIntegration();
            // UnhandledExceptions reports these, and only the ones that are faults should be sent.
            o.DisableUnobservedTaskExceptionCapture();
        });

        SentrySdk.ConfigureScope(s =>
        {
            s.User = new SentryUser { Id = _installId };
            s.SetTag("app", _identity.Name);   // the apps may share a Sentry project
        });
        IsSdkActive = true;
        // The DSN itself is never logged, only where it came from.
        var source = string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SentryConfig.DsnEnvVar(_identity))) ? "build" : SentryConfig.DsnEnvVar(_identity);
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
    public void Restart(NexusSettings settings)
    {
        Stop();
        TryStart(settings);
    }

    // Metrics are only ever emitted while usage consent is on, but one emitted just before an opt-out
    // may still be queued; this drops it. Null settings (not started) has nothing to send anyway.
    internal SentryMetric? FilterMetric(SentryMetric metric)
    {
        if (_settings?.UsageStatsEnabled != true) return null;
        // The scope's tags and user don't reach metrics. The apps may share a project, and the random install id is what
        // tells one install from another (the consent prompts say it is sent).
        metric.SetAttribute("app", _identity.Name);
        metric.SetAttribute("user.id", _installId);
        return metric;
    }

    private readonly string? _crashDirectory;

    /// <summary>Creates the client. It sends nothing until <see cref="TryStart"/>.</summary>
    /// <param name="identity">The app, which decides whose DSN is used.</param>
    /// <param name="crashDirectory">Where last_crash.txt goes. Null: the app's own data folder. Tests only.</param>
    protected CrashReporter(AppIdentity identity, string? crashDirectory = null)
    {
        _identity = identity;
        _crashDirectory = crashDirectory;
        Failures.Reported += OnFailure;
    }

    /// <summary>False: this exception stays on this machine, whatever the user agreed to. Null: an event without one.</summary>
    protected virtual bool MaySend(Exception? exception) => true;

    /// <summary>
    /// False: only an exception's type and stack trace are sent, never its message or data, for an app whose
    /// messages could quote something that must not leave this machine.
    /// </summary>
    protected virtual bool SendsExceptionText => true;

    /// <summary>
    /// False: no release health, the note Sentry otherwise gets at each start and exit to count crash-free runs, for an
    /// app that keeps every kind of usage count behind its usage-statistics opt-in.
    /// </summary>
    protected virtual bool SendsReleaseHealth => true;

    /// <summary>
    /// Values to redact that change or only become known while the app runs: API keys, the player's name. Read on
    /// every scrub, on whichever thread that happens, so it doesn't matter when they were saved.
    /// </summary>
    protected virtual IEnumerable<string?> SensitiveValues(NexusSettings? settings) => [];

    /// <summary>The text of <c>last_crash.txt</c>.</summary>
    protected virtual string DescribeCrash(DateTime utc, Exception exception) => $"{utc:o}\n{Failures.Describe(exception)}";

    /// <summary>
    /// Whether a failure the app recovered from belongs in crash reports: only one a developer has to fix. The
    /// rest (the network, a refused key) and whatever <see cref="MaySend"/> refuses stay in the local log, where
    /// <see cref="Failures"/> has already written them.
    /// </summary>
    internal bool ShouldSend(Failure failure) => failure.Kind == FailureKind.Fault && MaySend(failure.Exception);

    private void OnFailure(Failure failure)
    {
        if (!IsActive || !ShouldSend(failure)) return;
        SentrySdk.CaptureException(failure.Exception, scope =>
        {
            scope.SetTag("area", failure.Area);
            if (failure.Exception is HttpRequestException { StatusCode: { } status })
                scope.SetTag("http_status", ((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture));
        });
    }

    /// <summary>
    /// Handle an exception nothing caught (see <see cref="UnhandledExceptions"/>, which logs it): send it, and
    /// when the runtime is terminating because of it, leave a crash marker file so the UI can offer the logs
    /// after a real crash (and only then).
    /// </summary>
    public void CaptureCrash(Exception ex, bool terminating)
    {
        try
        {
            if (terminating)
            {
                var dir = _crashDirectory ?? _identity.LocalDataPath();
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "last_crash.txt"), DescribeCrash(DateTime.UtcNow, ex));
            }
        }
        catch (Exception fault) { Failures.Report("Crash reporting: write last_crash.txt", fault); }

        if (IsActive && MaySend(ex)) SentrySdk.CaptureException(ex);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Failures.Reported -= OnFailure;
        Stop();
    }

    private PiiScrubber BuildScrubber()
        => new([Environment.UserName, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)], () => SensitiveValues(_settings));

    // Sentry's own integrations capture unhandled and unobserved exceptions too, without going through
    // OnFailure / CaptureCrash, so this is the one place every outgoing event passes: an event for an
    // exception the app may not send is dropped here (returning null), whoever raised it.
    internal SentryEvent? ScrubEvent(SentryEvent e, SentryHint hint)
    {
        // The SDK may be running for usage statistics alone; errors then stay on this machine.
        if (_settings is { CrashReportingEnabled: not true })
            return null;

        if (!MaySend(e.Exception))
            return null;

        e.ServerName = null; // never send the hostname

        if (!SendsExceptionText)
            e.Message = null;
        else if (e.Message is { } m)
            e.Message = new SentryMessage { Message = _scrubber.Scrub(m.Message), Formatted = _scrubber.Scrub(m.Formatted) };

        if (e.SentryExceptions is { } exceptions)
        {
            foreach (var ex in exceptions)
            {
                ex.Value = SendsExceptionText ? _scrubber.Scrub(ex.Value) : null;
                if (!SendsExceptionText) ex.Mechanism?.Data.Clear();
                var frames = ex.Stacktrace?.Frames;
                if (frames is null) continue;
                foreach (var frame in frames)
                {
                    frame.FileName = _scrubber.Scrub(frame.FileName);
                    frame.AbsolutePath = _scrubber.Scrub(frame.AbsolutePath);
                }
            }
        }

        // Where each loaded module is on disk: under the user's profile for a per-user install.
        foreach (var image in e.DebugImages ?? [])
        {
            image.CodeFile = _scrubber.Scrub(image.CodeFile);
            image.DebugFile = _scrubber.Scrub(image.DebugFile);
        }

        foreach (var (key, value) in e.Tags.ToArray())
            e.SetTag(key, _scrubber.Scrub(value) ?? string.Empty);

        // Extras (an exception's Data among them) can hold any object; only text values can be scrubbed in place.
        foreach (var (key, value) in e.Extra.ToArray())
        {
            if (!SendsExceptionText) e.SetExtra(key, null);
            else if (value is string text) e.SetExtra(key, _scrubber.Scrub(text));
        }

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
    internal Breadcrumb? ScrubBreadcrumb(Breadcrumb b, SentryHint hint)
    {
        if (!SendsExceptionText) return null;   // the SDK adds one with the message of each exception it sends
        var message = _scrubber.Scrub(b.Message);
        var data = b.Data?.ToDictionary(kv => kv.Key, kv => _scrubber.Scrub(kv.Value) ?? string.Empty);
        var dataChanged = b.Data is not null && b.Data.Any(kv => data![kv.Key] != kv.Value);
        if (message == b.Message && !dataChanged) return b; // common case: nothing sensitive, keep as-is
        // The timestamped constructor is internal to Sentry; this hook runs as the breadcrumb is recorded,
        // so the new breadcrumb's default "now" timestamp matches the original.
        return new Breadcrumb(message ?? string.Empty, b.Type ?? string.Empty, data, b.Category, b.Level);
    }

    private string AppVersion()
        => GetType().Assembly.GetName().Version?.ToString() ?? "0.0.0";
}
