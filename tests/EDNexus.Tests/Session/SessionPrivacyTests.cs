using EDNexus.Core.Discord;
using EDNexus.Core.Exobio;
using SignalThread.Elite.Journal;
using EDNexus.Core.Overlay;
using EDNexus.Core.Session;
using EDNexus.Core.Settings;
using EDNexus.Core.State;
using EDNexus.Core.Twitch;
using Xunit;
using static EDNexus.Tests.Session.PlaySessionTests;

namespace EDNexus.Tests.Session;

/// <summary>Session earnings leave the machine (Twitch, Discord) or go on screen (overlay) only when switched on.</summary>
public class SessionPrivacyTests
{
    private static (CommanderState State, SessionLedger Ledger) InProgressSession()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState { Name = "Jameson", Ship = "python" };
        var exobio = new ExobiologyTracker(bus, state);
        var start = DateTimeOffset.UtcNow.AddMinutes(-30);
        var session = new PlaySession(bus);
        var ledger = new SessionLedger(bus, session, exobio, state);
        Publish(bus, LoadGame(start));
        for (var m = 1; m <= 30; m++) Publish(bus, Ev(start.AddMinutes(m), "Music"));
        Publish(bus, $$"""{ "timestamp":"{{At(start.AddMinutes(30))}}", "event":"MissionCompleted", "Reward":6000000 }""");
        return (state, ledger);
    }

    [Fact]
    public void Defaults_keep_session_earnings_off_everywhere_and_leave_the_balance_toggle_alone()
    {
        var settings = new AppSettings();
        Assert.False(settings.Twitch.Card.SessionEarnings);
        Assert.False(settings.Twitch.Card.Credits);
        Assert.False(settings.Discord.ShowSessionEarnings);
        Assert.False(settings.Overlay.ShowCreditsPerHour);
        Assert.False(StreamCardVisibility.Default.SessionEarnings);
        Assert.False(StreamCardVisibility.Default.Credits);
        Assert.Equal(30, settings.Session.GapMinutes);
    }

    [Fact]
    public void The_stream_card_carries_the_session_only_when_switched_on()
    {
        var (state, ledger) = InProgressSession();
        var sources = new StreamCardSources(Ledger: ledger);

        var hidden = StreamCardMapper.Map(state, sources);
        Assert.Null(hidden.Session);
        Assert.DoesNotContain("\"session\"", hidden.ToJsonElement().GetRawText());

        var shown = StreamCardMapper.Map(state, sources, StreamCardVisibility.Default with { SessionEarnings = true });
        Assert.Equal(6_000_000, shown.Session!.Net);
        Assert.Equal(12_000_000, shown.Session.PerHour);
        Assert.Equal("missions", shown.Session.Top);
        Assert.Null(shown.Commander!.Credits);   // the balance toggle is separate
    }

    [Fact]
    public void Discord_shows_the_rate_only_when_switched_on()
    {
        var state = new CommanderState { Ship = "python" };
        var off = DiscordPresenceMapper.Map(state, DateTimeOffset.UtcNow, creditsPerHour: 12_400_000);
        Assert.DoesNotContain("cr/h", off.Details);

        var on = DiscordPresenceMapper.Map(state, DateTimeOffset.UtcNow,
            privacy: DiscordPrivacyOptions.Default with { ShowEarnings = true }, creditsPerHour: 12_400_000);
        Assert.Contains("cr/h", on.Details);
    }

    [Fact]
    public void The_overlay_line_is_only_filled_when_asked_for()
    {
        var state = new CommanderState();
        Assert.Null(OverlayContentBuilder.Build(state, null, null, null).CreditsPerHour);
        var content = OverlayContentBuilder.Build(state, null, null, null, creditsPerHour: 12_400_000.4);
        Assert.Equal(12_400_000, content.CreditsPerHour);
        Assert.False(content.SameAs(content with { CreditsPerHour = 1 }));
    }
}
