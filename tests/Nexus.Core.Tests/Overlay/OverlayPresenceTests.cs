using Nexus.Core.Overlay;
using Nexus.Core.Settings;

namespace Nexus.Core.Tests.Overlay;

/// <summary>A temporary overlay panel: up for a few seconds on news, then gone.</summary>
public class OverlayPresenceTests
{
    private sealed class ManualClock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance(double seconds) => _ticks += TimeSpan.FromSeconds(seconds).Ticks;
    }

    private readonly ManualClock _clock = new();
    private readonly OverlayPresence _presence;

    public OverlayPresenceTests()
    {
        _presence = new OverlayPresence(_clock);
        _presence.Configure(always: false, TimeSpan.FromSeconds(8));
    }

    /// <summary>Ticks the same cues every 250 ms, as the apps do.</summary>
    private void Run(double seconds, params string[] cues)
    {
        for (var t = 0.0; t < seconds; t += 0.25)
        {
            _presence.Observe(cues);
            _clock.Advance(0.25);
        }
    }

    [Fact]
    public void Nothing_to_say_keeps_it_away()
    {
        Run(5);
        Assert.False(_presence.IsVisible);
    }

    [Fact]
    public void A_cue_shows_it_once_and_a_lasting_cue_does_not_keep_it_up()
    {
        Run(7, "HULL:low");
        Assert.True(_presence.IsVisible);
        Run(2, "HULL:low");
        Assert.False(_presence.IsVisible);
        Run(300, "HULL:low");
        Assert.False(_presence.IsVisible);

        _presence.Observe(["HULL:low", "HULL:critical"]);
        Assert.True(_presence.IsVisible);
    }

    [Fact]
    public void A_cue_going_away_is_not_news()
    {
        Run(20, "armistice", "system:Sol");
        _presence.Observe(["system:Sol"]);
        Assert.False(_presence.IsVisible);
    }

    [Fact]
    public void A_flickering_cue_is_not_news_until_it_has_been_away_a_while()
    {
        Run(20, "SHIELDS:low");
        Run(5);
        _presence.Observe(["SHIELDS:low"]);
        Assert.False(_presence.IsVisible);

        Run(OverlayPresence.CueMemory.TotalSeconds + 1);
        _presence.Observe(["SHIELDS:low"]);
        Assert.True(_presence.IsVisible);
    }

    [Fact]
    public void News_from_while_it_was_hidden_shows_on_return_if_it_still_holds()
    {
        Run(20, "system:Sol");
        for (var t = 0; t < 60; t++)
        {
            _presence.Observe(["system:Sol", "HULL:critical"], onScreen: false);
            _clock.Advance(1);
        }
        Assert.False(_presence.IsVisible);

        _presence.Observe(["system:Sol", "HULL:critical"]);
        Assert.True(_presence.IsVisible);
    }

    [Fact]
    public void Coming_back_to_what_was_already_shown_is_not_news()
    {
        Run(20, "HULL:low");
        for (var t = 0; t < 60; t++)
        {
            _presence.Observe(["HULL:low"], onScreen: false);
            _clock.Advance(1);
        }

        _presence.Observe(["HULL:low"]);
        Assert.False(_presence.IsVisible);
    }

    [Fact]
    public void It_is_held_up_for_as_long_as_an_alert_line_shows()
    {
        _presence.Observe([], hold: true);
        _clock.Advance(60);
        Assert.True(_presence.IsVisible);
        _presence.Observe([]);
        Assert.False(_presence.IsVisible);
    }

    [Fact]
    public void Always_visible_and_pulse_work_without_cues()
    {
        _presence.Pulse();
        Assert.True(_presence.IsVisible);
        _clock.Advance(8);
        Assert.False(_presence.IsVisible);

        _presence.Configure(always: true, TimeSpan.FromSeconds(8));
        Assert.True(_presence.IsVisible);
    }

    [Fact]
    public void Settings_default_to_temporary_and_see_through_and_clamp_bad_values()
    {
        var s = System.Text.Json.JsonSerializer.Deserialize<OverlaySettings>("""{ "Enabled": true }""")!;
        Assert.False(s.AlwaysVisible);
        Assert.Equal(OverlaySettings.DefaultShowSeconds, s.ShowSeconds);
        Assert.Equal(OverlaySettings.DefaultBackgroundOpacity, s.BackgroundOpacity);
        Assert.Null(s.X);

        s.ShowSeconds = 0;
        s.BackgroundOpacity = 7;
        Assert.Equal(OverlaySettings.MinShowSeconds, s.ShowSeconds);
        Assert.Equal(1, s.BackgroundOpacity);
    }
}
