using System.Diagnostics;
using EDNexus.App.Telemetry;
using EDNexus.Core.Settings;
using Nexus.UI.Telemetry;

namespace EDNexus.App.Tests;

/// <summary>
/// The app log says whether crash reporting started and, when it didn't, why, so "Sentry has no data"
/// can be answered from a log file. Only the paths that never call <c>SentrySdk.Init</c> (process-global,
/// needs a DSN) are tested; the "on" line is not.
/// </summary>
public sealed class CrashReportingStatusLogTests
{
    [Fact]
    public void Logs_why_reporting_is_off_when_the_user_has_not_opted_in()
    {
        var log = Capture(() =>
        {
            using var crash = new CrashReporting();
            Assert.False(crash.TryStart(new AppSettings { CrashReportingEnabled = false }));
        });

        Assert.Contains("Crash reporting: off (the user has not opted in)", log);
    }

    [Fact]
    public void Logs_why_reporting_is_off_when_the_build_has_no_dsn()
    {
        // A developer machine may have the override set; then this path can't be reached.
        if (SentryConfig.ResolveDsn(EDNexus.Core.EDNexusApp.Identity, typeof(CrashReporting).Assembly) is not null) return;

        var log = Capture(() =>
        {
            using var crash = new CrashReporting();
            Assert.False(crash.TryStart(new AppSettings { CrashReportingEnabled = true }));
        });

        Assert.Contains("Crash reporting: off (opted in, but this build has no DSN", log);
    }

    private static string Capture(Action act)
    {
        var writer = new StringWriter();
        var listener = new TextWriterTraceListener(writer);
        Trace.Listeners.Add(listener);
        try { act(); }
        finally
        {
            listener.Flush();
            Trace.Listeners.Remove(listener);
        }
        return writer.ToString();
    }
}
