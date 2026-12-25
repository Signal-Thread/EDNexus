using EDNexus.App.Telemetry;
using Nexus.UI.Telemetry;
using Nexus.Core.Radio;
using EDNexus.Core.Settings;

namespace EDNexus.App.Tests;

/// <summary>
/// Usage statistics: nothing leaves without consent, a Settings save reports only the features that
/// actually changed, and the radio is counted per play with its listening time. The Sentry send itself
/// is not covered (<c>SentrySdk.Init</c> is process-global and needs a DSN); the metrics it would be
/// given are.
/// </summary>
public sealed class UsageStatsTests
{
    private readonly List<UsageStats.Metric> _sent = new();
    private bool _enabled = true;

    private UsageStats Usage() => new(() => _enabled, _sent.Add);

    private static object? Attr(UsageStats.Metric m, string key) => m.Attributes.FirstOrDefault(a => a.Key == key).Value;

    [Fact]
    public void Nothing_is_sent_without_consent()
    {
        _enabled = false;
        var usage = Usage();

        usage.Count(UsageMetrics.SettingsOpened);
        usage.ReportLaunch(FeatureStates.Capture(new AppSettings()));
        usage.ReportChanges(new Dictionary<string, bool> { ["radio"] = false }, new Dictionary<string, bool> { ["radio"] = true });

        Assert.Empty(_sent);
    }

    [Fact]
    public void A_failing_send_never_reaches_the_caller()
    {
        var usage = new UsageStats(() => true, _ => throw new InvalidOperationException("sdk down"));
        usage.Count(UsageMetrics.SettingsOpened); // must not throw
    }

    [Fact]
    public void Only_features_that_changed_are_reported_as_toggled()
    {
        var settings = new AppSettings();
        var before = FeatureStates.Capture(settings);
        settings.Discord.Enabled = true;
        settings.Twitch.StreamCardEnabled = true;
        settings.Radio.RadioEnabled = false; // unchanged (off by default)

        Usage().ReportChanges(before, FeatureStates.Capture(settings));

        Assert.All(_sent, m => Assert.Equal(UsageMetrics.FeatureToggled, m.Name));
        Assert.Equal(
            new[] { "discord_presence", "twitch_stream_card" },
            _sent.Select(m => (string)Attr(m, "feature")!).OrderBy(f => f));
        Assert.All(_sent, m => Assert.Equal(true, Attr(m, "enabled")));
    }

    [Fact]
    public void Switching_a_feature_off_is_reported_as_disabled()
    {
        var settings = new AppSettings();
        settings.Radio.RadioEnabled = true;
        var before = FeatureStates.Capture(settings);
        settings.Radio.RadioEnabled = false;

        Usage().ReportChanges(before, FeatureStates.Capture(settings));

        var m = Assert.Single(_sent);
        Assert.Equal("radio", Attr(m, "feature"));
        Assert.Equal(false, Attr(m, "enabled"));
    }

    [Fact]
    public void Launch_reports_every_feature_state_as_a_boolean()
    {
        var settings = new AppSettings();
        settings.Twitch.Token = "secret-token";
        settings.Reporting.Inara.ApiKey = "secret-key";

        Usage().ReportLaunch(FeatureStates.Capture(settings));

        var m = Assert.Single(_sent);
        Assert.Equal(UsageMetrics.AppLaunch, m.Name);
        Assert.Equal(true, Attr(m, "feature.twitch_signed_in"));
        Assert.Equal(false, Attr(m, "feature.discord_presence"));
        // Only on/off states go out: never a token, key or anything typed.
        Assert.All(m.Attributes, a => Assert.IsType<bool>(a.Value));
    }

    [Fact]
    public void Radio_counts_each_play_and_how_long_it_lasted()
    {
        var now = DateTimeOffset.Parse("2026-12-06T00:00:00Z");
        var tracker = new RadioUsageTracker(Usage(), () => now);
        var station = RadioStationCatalog.Stations[0];
        var other = RadioStationCatalog.Stations[1];

        tracker.Observe(Snapshot(station, RadioPlaybackStatus.Buffering));   // not yet playing
        tracker.Observe(Snapshot(station, RadioPlaybackStatus.Playing));
        tracker.Observe(Snapshot(station, RadioPlaybackStatus.Playing));     // repeat snapshot: no new play
        now = now.AddSeconds(90);
        tracker.Observe(Snapshot(other, RadioPlaybackStatus.Playing));       // station change ends the first listen
        now = now.AddSeconds(30);
        tracker.Observe(Snapshot(other, RadioPlaybackStatus.Paused));

        Assert.Equal(
            new[]
            {
                (UsageMetrics.RadioPlayStarted, station.Id, 1.0),
                (UsageMetrics.RadioListenDuration, station.Id, 90.0),
                (UsageMetrics.RadioPlayStarted, other.Id, 1.0),
                (UsageMetrics.RadioListenDuration, other.Id, 30.0),
            },
            _sent.Select(m => (m.Name, (string)Attr(m, "station")!, m.Value)));
    }

    [Fact]
    public void Radio_flush_records_the_listen_in_progress_once()
    {
        var now = DateTimeOffset.Parse("2026-12-06T00:00:00Z");
        var tracker = new RadioUsageTracker(Usage(), () => now);
        tracker.Observe(Snapshot(RadioStationCatalog.Stations[0], RadioPlaybackStatus.Playing));
        now = now.AddSeconds(12);

        tracker.Flush();
        tracker.Flush();

        Assert.Equal(new[] { 1.0, 12.0 }, _sent.Select(m => m.Value));
    }

    [Fact]
    public void Metrics_are_dropped_when_reporting_has_not_started()
        => Assert.Null(new CrashReporting().FilterMetric(null!));

    private static RadioPlayerSnapshot Snapshot(RadioStation station, RadioPlaybackStatus status)
        => new(true, station, status, 50, false, null);
}
