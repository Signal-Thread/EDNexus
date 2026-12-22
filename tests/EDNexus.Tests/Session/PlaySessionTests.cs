using SignalThread.Elite.Journal;
using EDNexus.Core.Session;
using Xunit;

namespace EDNexus.Tests.Session;

public class PlaySessionTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 19, 0, 0, TimeSpan.Zero);

    internal static void Publish(JournalEventBus bus, string json, bool historical = false)
    {
        Assert.True(JournalEntry.TryParse(json, historical, out var entry), "sample JSON failed to parse: " + json);
        bus.Publish(entry);
    }

    internal static string At(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ");

    internal static string LoadGame(DateTimeOffset t, string fid = "F1", long credits = 1_000_000) =>
        $$"""{ "timestamp":"{{At(t)}}", "event":"LoadGame", "FID":"{{fid}}", "Commander":"Jameson", "Credits":{{credits}}, "GameMode":"Open" }""";

    internal static string Ev(DateTimeOffset t, string name) => $$"""{ "timestamp":"{{At(t)}}", "event":"{{name}}" }""";

    private static (JournalEventBus Bus, PlaySession Session, ManualTimeProvider Time, List<string> Log) New()
    {
        var bus = new JournalEventBus();
        var time = new ManualTimeProvider(T0);
        var session = new PlaySession(bus, PlaySessionOptions.Default, time);
        var log = new List<string>();
        session.Started += b => log.Add($"start#{b.Session.Number}{(b.IsLive ? "" : " (replay)")}");
        session.Ended += b => log.Add($"end#{b.Session.Number}:{b.Session.EndReason}{(b.IsLive ? "" : " (replay)")}");
        return (bus, session, time, log);
    }

    [Fact]
    public void Nothing_is_a_session_before_the_first_LoadGame()
    {
        var (bus, session, _, log) = New();
        Publish(bus, Ev(T0, "Fileheader"));
        Publish(bus, Ev(T0, "Commander"));

        Assert.Null(session.Current);
        Assert.False(session.IsInProgress);
        Assert.Empty(log);
    }

    [Fact]
    public void LoadGame_opens_a_session_and_Shutdown_ends_it()
    {
        var (bus, session, time, log) = New();
        Publish(bus, LoadGame(T0, credits: 5_000));
        Publish(bus, Ev(T0.AddMinutes(3), "FSDJump"));
        time.Advance(TimeSpan.FromMinutes(3));
        Assert.True(session.IsInProgress);

        Publish(bus, Ev(T0.AddMinutes(4), "Shutdown"));

        var s = session.Current!;
        Assert.Equal(SessionEndReason.Shutdown, s.EndReason);
        Assert.Equal(T0.AddMinutes(4), s.EndedAt);
        Assert.Equal(TimeSpan.FromMinutes(4), s.Duration);
        Assert.Equal(5_000, s.OpeningBalance);
        Assert.False(session.IsInProgress);
        Assert.Equal(["start#1", "end#1:Shutdown"], log);
    }

    [Fact]
    public void A_mode_switch_relog_inside_the_gap_continues_the_session()
    {
        var (bus, session, _, log) = New();
        Publish(bus, LoadGame(T0));
        Publish(bus, Ev(T0.AddMinutes(20), "Music"));
        // Back to the main menu and into Solo: a new LoadGame in the same journal, minutes later.
        Publish(bus, LoadGame(T0.AddMinutes(22)));

        Assert.Equal(1, session.Current!.Number);
        Assert.False(session.Current.HasEnded);
        Assert.Equal(["start#1"], log);
    }

    [Fact]
    public void A_crash_and_relog_inside_the_gap_continues_the_session()
    {
        var (bus, session, _, log) = New();
        Publish(bus, LoadGame(T0));
        Publish(bus, Ev(T0.AddMinutes(30), "FSDJump"));
        // The game died: no Shutdown. A new journal starts 12 minutes later.
        Publish(bus, Ev(T0.AddMinutes(42), "Fileheader"));
        Publish(bus, LoadGame(T0.AddMinutes(42)));
        Publish(bus, Ev(T0.AddMinutes(50), "FSDJump"));

        Assert.Equal(1, session.Current!.Number);
        Assert.Equal(TimeSpan.FromMinutes(50), session.Current.Duration);
        Assert.Equal(["start#1"], log);
    }

    [Fact]
    public void A_LoadGame_after_a_nights_gap_ends_the_old_session_at_its_last_activity_and_starts_a_new_one()
    {
        var (bus, session, _, log) = New();
        Publish(bus, LoadGame(T0));
        Publish(bus, Ev(T0.AddHours(2), "FSDJump"));
        PlaySessionInfo? ended = null;
        session.Ended += b => ended = b.Session;

        Publish(bus, LoadGame(T0.AddHours(11)));

        Assert.Equal(SessionEndReason.Gap, ended!.EndReason);
        Assert.Equal(T0.AddHours(2), ended.EndedAt);
        Assert.Equal(2, session.Current!.Number);
        Assert.Equal(T0.AddHours(11), session.Current.StartedAt);
        Assert.Equal(["start#1", "end#1:Gap", "start#2"], log);
    }

    [Fact]
    public void A_long_quiet_spell_without_a_LoadGame_is_still_the_same_session()
    {
        // AFK in a station for an hour: the game never closed, so there is no boundary.
        var (bus, session, _, log) = New();
        Publish(bus, LoadGame(T0));
        Publish(bus, Ev(T0.AddHours(1), "ReceiveText"));

        Assert.Equal(1, session.Current!.Number);
        Assert.Equal(["start#1"], log);
    }

    [Fact]
    public void After_Shutdown_the_next_LoadGame_starts_a_new_session_even_minutes_later()
    {
        var (bus, session, _, log) = New();
        Publish(bus, LoadGame(T0));
        Publish(bus, Ev(T0.AddMinutes(5), "Shutdown"));
        Publish(bus, Ev(T0.AddMinutes(6), "FSDJump"));   // stray: belongs to no session
        Publish(bus, LoadGame(T0.AddMinutes(7)));

        Assert.Equal(2, session.Current!.Number);
        Assert.Equal(["start#1", "end#1:Shutdown", "start#2"], log);
    }

    [Fact]
    public void A_different_commander_starts_a_new_session()
    {
        var (bus, session, _, log) = New();
        Publish(bus, LoadGame(T0, fid: "F1"));
        Publish(bus, LoadGame(T0.AddMinutes(3), fid: "F2"));

        Assert.Equal(2, session.Current!.Number);
        Assert.Equal(["start#1", "end#1:CommanderChanged", "start#2"], log);
    }

    [Fact]
    public void Active_time_caps_each_silence_at_the_threshold()
    {
        var (bus, session, _, _) = New();
        Publish(bus, LoadGame(T0));
        Publish(bus, Ev(T0.AddMinutes(4), "FSDJump"));    // +4
        Publish(bus, Ev(T0.AddMinutes(64), "Undocked"));  // an hour AFK: +10 (the threshold)
        Publish(bus, Ev(T0.AddMinutes(66), "FSDJump"));   // +2
        Publish(bus, Ev(T0.AddMinutes(65), "Music"));     // out of order: adds nothing

        Assert.Equal(TimeSpan.FromMinutes(16), session.Current!.ActiveTime);
        Assert.Equal(TimeSpan.FromMinutes(66), session.Current.Duration);
    }

    [Fact]
    public void App_started_mid_session_rebuilds_it_from_the_replay_without_live_boundaries()
    {
        var (bus, session, time, log) = New();
        Publish(bus, LoadGame(T0), historical: true);
        Publish(bus, Ev(T0.AddMinutes(40), "FSDJump"), historical: true);
        time.Advance(TimeSpan.FromMinutes(45));   // the app opens five minutes after that jump

        Assert.True(session.IsInProgress);
        Assert.Equal(["start#1 (replay)"], log);

        Publish(bus, Ev(T0.AddMinutes(46), "FSDJump"));   // and play carries on live
        Assert.Equal(1, session.Current!.Number);
        Assert.Equal(TimeSpan.FromMinutes(46), session.Current.Duration);
    }

    [Fact]
    public void A_replayed_session_older_than_the_gap_is_never_the_current_one()
    {
        var (bus, session, time, _) = New();
        Publish(bus, LoadGame(T0), historical: true);
        Publish(bus, Ev(T0.AddHours(1), "FSDJump"), historical: true);   // crashed: no Shutdown
        time.Advance(TimeSpan.FromDays(1));

        Assert.False(session.IsInProgress);
        Assert.False(session.Current!.HasEnded);   // still "the last session", just not in progress
    }

    [Fact]
    public void A_replayed_Shutdown_ends_the_session_and_says_it_was_not_live()
    {
        var (bus, session, _, log) = New();
        Publish(bus, LoadGame(T0), historical: true);
        Publish(bus, Ev(T0.AddHours(1), "Shutdown"), historical: true);

        Assert.True(session.Current!.HasEnded);
        Assert.Equal(["start#1 (replay)", "end#1:Shutdown (replay)"], log);
    }

    [Fact]
    public void The_gap_is_configurable()
    {
        var bus = new JournalEventBus();
        var session = new PlaySession(bus, new PlaySessionOptions(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10)));
        Publish(bus, LoadGame(T0));
        Publish(bus, LoadGame(T0.AddMinutes(6)));

        Assert.Equal(2, session.Current!.Number);
    }
}
