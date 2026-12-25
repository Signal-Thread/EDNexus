using Nexus.Core.Telemetry;
using Nexus.UI.Telemetry;
using OrbitOS.App.Resources;
using OrbitOS.App.Settings;
using OrbitOS.App.Telemetry;
using OrbitOS.App.Views;
using Sentry;
using Sentry.Protocol;

namespace OrbitOS.App.Tests;

/// <summary>
/// Star Citizen Developer Terms (section 5): crash reports are off until the player agrees, and never carry telemetry or the
/// passphrase. An error message can quote either, so none is sent.
/// </summary>
public class CrashReportingTests
{
    private const string Quoted = "secret-passphrase at 12345.6";

    [Fact]
    public void Off_and_unasked_for_a_new_install()
    {
        Assert.Null(new OrbitOSSettings().CrashReportingEnabled);
        using var crash = new CrashReporting();
        Assert.False(crash.TryStart(new OrbitOSSettings()));
        Assert.False(crash.IsActive);
    }

    [Fact]
    public void An_error_is_sent_without_any_text_it_quotes()
    {
        using var crash = new CrashReporting();
        var e = new SentryEvent(new InvalidOperationException(Quoted))
        {
            Message = Quoted,
            ServerName = "my-pc",
            SentryExceptions = [new SentryException { Type = "System.InvalidOperationException", Value = Quoted, Mechanism = new Mechanism { Data = { ["quoted"] = Quoted } } }],
        };
        e.SetTag("area", "Game telemetry: stream");
        e.SetExtra("quoted", Quoted);

        var sent = crash.ScrubEvent(e, new SentryHint())!;

        var ex = Assert.Single(sent.SentryExceptions!);
        Assert.Equal("System.InvalidOperationException", ex.Type);
        Assert.Null(ex.Value);
        Assert.Empty(ex.Mechanism!.Data);
        Assert.Null(sent.Message);
        Assert.Null(sent.ServerName);
        Assert.All(sent.Extra, extra => Assert.Null(extra.Value));
        Assert.Equal("Game telemetry: stream", sent.Tags["area"]);
        Assert.Null(crash.ScrubBreadcrumb(new Breadcrumb(Quoted, "error"), new SentryHint()));
    }

    [Fact]
    public void Module_paths_do_not_name_the_user()
    {
        using var crash = new CrashReporting();
        Assert.True(TryStartOffline(crash));
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var e = new SentryEvent { DebugImages = [new DebugImage { CodeFile = Path.Combine(home, "OrbitOS.dll"), DebugFile = Path.Combine(home, "OrbitOS.pdb") }] };

        var image = Assert.Single(crash.ScrubEvent(e, new SentryHint())!.DebugImages!);

        Assert.DoesNotContain(home, image.CodeFile);
        Assert.DoesNotContain(home, image.DebugFile);
    }

    // Port 9 (discard) on this machine: nothing listens, so nothing is sent anywhere.
    private static bool TryStartOffline(CrashReporting crash)
    {
        Environment.SetEnvironmentVariable("ORBITOS_SENTRY_DSN", "http://key@127.0.0.1:9/1");
        try { return crash.TryStart(new OrbitOSSettings { CrashReportingEnabled = true }); }
        finally { Environment.SetEnvironmentVariable("ORBITOS_SENTRY_DSN", null); }
    }

    /// <summary>What usage statistics put on the wire, read back from a stand-in for Sentry on this machine.</summary>
    [Fact]
    public async Task Usage_statistics_alone_send_counts_and_nothing_that_names_the_player()
    {
        using var sentry = new FakeSentry();
        var settings = new OrbitOSSettings { UsageStatsEnabled = true, InstallId = "install-1", TelemetryPassphrase = Quoted };
        using (var crash = new CrashReporting())
        {
            Environment.SetEnvironmentVariable("ORBITOS_SENTRY_DSN", sentry.Dsn);
            try { Assert.True(crash.TryStart(settings)); }
            finally { Environment.SetEnvironmentVariable("ORBITOS_SENTRY_DSN", null); }
            Assert.False(crash.IsActive);

            var usage = new UsageStats(() => crash.IsUsageActive);
            usage.ReportLaunch(FeatureStates.Capture(settings));
            usage.Count(UsageMetrics.MarketPrices, ("card", "mining"));
            crash.CaptureCrash(new InvalidOperationException(Quoted), terminating: false);
        }

        var sent = string.Join("\n", await sentry.StopAsync());
        Assert.Contains("\"app.launch\"", sent);
        Assert.Contains("\"market.prices\"", sent);
        // Both apps share a Sentry project, and a scope tag does not reach metrics.
        Assert.Contains("\"app\":{\"value\":\"OrbitOS\"", sent);
        // On every metric, so installs can be counted; the SDK leaves it off by itself.
        Assert.Equal(2, sent.Split("\"user.id\":{\"value\":\"install-1\"").Length - 1);
        Assert.DoesNotContain("InvalidOperationException", sent);
        Assert.DoesNotContain("\"type\":\"session\"", sent);
        Assert.DoesNotContain(Quoted, sent);
        Assert.DoesNotContain("server.address", sent);
        Assert.DoesNotContain("user.name", sent);
        Assert.DoesNotContain("user.email", sent);
    }

    [Fact]
    public void Only_faults_are_sent()
    {
        using var crash = new CrashReporting();
        Assert.True(crash.ShouldSend(new Failure("Test", new FormatException(), FailureKind.Fault)));
        Assert.False(crash.ShouldSend(new Failure("Test", new FormatException(), FailureKind.UserAction)));
        Assert.False(crash.ShouldSend(new Failure("Test", new IOException(), FailureKind.Environmental)));
    }

    [Fact]
    public void OrbitOS_has_a_dsn_of_its_own()
        => Assert.Equal("ORBITOS_SENTRY_DSN", SentryConfig.DsnEnvVar(OrbitOSApp.Identity));

    [Fact]
    public void The_player_is_told_what_is_and_is_not_sent()
    {
        Assert.Contains("Crash reports", StarCitizenStrings.ModeDisclosure);
        Assert.Contains("telemetry", ConsentPrompts.CrashReports.NeverSent);
        Assert.Contains("install id", ConsentPrompts.CrashReports.Sent);
    }
}
