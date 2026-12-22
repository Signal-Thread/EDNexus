using System;
using System.IO;
using System.Linq;
using SignalThread.Elite.Journal;
using EDNexus.Core.Powerplay;
using Xunit;

namespace EDNexus.Tests.Powerplay;

public class PowerplayTrackerTests
{
    // A Friday, so the default Thursday tick at 07:00 UTC started the cycle the day before.
    private static readonly DateTimeOffset Now = new(2026, 10, 23, 12, 0, 0, TimeSpan.Zero);
    private static readonly PowerplayCycleSchedule Schedule = new(DayOfWeek.Thursday, TimeSpan.FromHours(7));

    private static (JournalEventBus Bus, PowerplayTracker Tracker, ManualTimeProvider Clock) NewTracker()
    {
        var bus = new JournalEventBus();
        var clock = new ManualTimeProvider(Now);
        return (bus, new PowerplayTracker(bus, clock, Schedule), clock);
    }

    private static void Publish(JournalEventBus bus, string json, bool historical = false)
    {
        Assert.True(JournalEntry.TryParse(json, historical, out var entry));
        bus.Publish(entry);
    }

    private static string At(DateTimeOffset t) => t.ToString("yyyy-MM-ddTHH:mm:ssZ");

    private static string Merits(DateTimeOffset t, long gained, long total) =>
        $$"""{ "timestamp":"{{At(t)}}", "event":"PowerplayMerits", "Power":"Li Yong-Rui", "MeritsGained":{{gained}}, "TotalMerits":{{total}} }""";

    private static string Ev(DateTimeOffset t, string name) =>
        $$"""{ "timestamp":"{{At(t)}}", "event":"{{name}}" }""";

    private static long Session(PowerplaySummary s, PowerplayActivity a) =>
        s.Session.FirstOrDefault(t => t.Activity == a)?.Merits ?? 0;

    private static long Cycle(PowerplaySummary s, PowerplayActivity a) =>
        s.Cycle.FirstOrDefault(t => t.Activity == a)?.Merits ?? 0;

    [Fact]
    public void A_grant_shortly_after_an_earning_event_is_attributed_to_it()
    {
        var (bus, tracker, _) = NewTracker();
        var t = Now.AddHours(-1);

        Publish(bus, Ev(t, "Bounty"));
        Publish(bus, Merits(t.AddSeconds(1), 20, 100));
        Publish(bus, Ev(t.AddSeconds(30), "MultiSellExplorationData"));
        Publish(bus, Merits(t.AddSeconds(32), 9, 109));

        var s = tracker.Summary(Now);
        Assert.Equal(20, Session(s, PowerplayActivity.Combat));
        Assert.Equal(9, Session(s, PowerplayActivity.Exploration));
        Assert.Equal(29, s.SessionMerits);
    }

    [Fact]
    public void A_grant_written_just_before_its_event_is_claimed_by_that_event()
    {
        // Real journals write a mission's grant a second before the MissionCompleted that caused it.
        var (bus, tracker, _) = NewTracker();
        var t = Now.AddHours(-1);

        Publish(bus, Merits(t, 1248, 61148));
        Assert.Equal(1248, Session(tracker.Summary(Now), PowerplayActivity.Other));   // provisional

        Publish(bus, Ev(t.AddSeconds(1), "MissionCompleted"));
        var s = tracker.Summary(Now);
        Assert.Equal(1248, Session(s, PowerplayActivity.Missions));
        Assert.Equal(0, Session(s, PowerplayActivity.Other));
    }

    [Fact]
    public void A_closer_following_event_wins_over_an_older_preceding_one()
    {
        var (bus, tracker, _) = NewTracker();
        var t = Now.AddHours(-1);

        Publish(bus, Ev(t, "MarketSell"));
        Publish(bus, Merits(t.AddSeconds(8), 50, 150));            // 8 s after the sale…
        Publish(bus, Ev(t.AddSeconds(9), "MissionCompleted"));      // …but 1 s before the hand-in

        var s = tracker.Summary(Now);
        Assert.Equal(50, Session(s, PowerplayActivity.Missions));
        Assert.Equal(0, Session(s, PowerplayActivity.Trade));
    }

    [Fact]
    public void Events_outside_the_attribution_window_leave_the_grant_in_Other()
    {
        var (bus, tracker, _) = NewTracker();
        var t = Now.AddHours(-1);

        Publish(bus, Ev(t, "Bounty"));
        Publish(bus, Merits(t + PowerplayTracker.LookbackWindow + TimeSpan.FromSeconds(1), 7, 107));
        Publish(bus, Ev(t + PowerplayTracker.LookbackWindow + PowerplayTracker.FollowWindow + TimeSpan.FromSeconds(2), "MissionCompleted"));
        // Not an earning event at all.
        Publish(bus, Ev(t.AddMinutes(5), "NpcCrewPaidWage"));
        Publish(bus, Merits(t.AddMinutes(5), 3, 110));

        var s = tracker.Summary(Now);
        Assert.Equal(10, Session(s, PowerplayActivity.Other));
        Assert.Equal(PowerplayActivity.Other, s.Session.Last().Activity);
    }

    [Fact]
    public void Exactly_at_the_window_edges_still_attributes()
    {
        var (bus, tracker, _) = NewTracker();
        var t = Now.AddHours(-1);

        Publish(bus, Ev(t, "SellOrganicData"));
        Publish(bus, Merits(t + PowerplayTracker.LookbackWindow, 5, 105));
        Publish(bus, Merits(t.AddMinutes(1), 6, 111));
        Publish(bus, Ev(t.AddMinutes(1) + PowerplayTracker.FollowWindow, "PowerplayDeliver"));

        var s = tracker.Summary(Now);
        Assert.Equal(5, Session(s, PowerplayActivity.Exobiology));
        Assert.Equal(6, Session(s, PowerplayActivity.PowerplayGoods));
    }

    [Fact]
    public void Replayed_history_counts_for_the_cycle_but_never_the_session()
    {
        var (bus, tracker, _) = NewTracker();

        Publish(bus, Ev(Now.AddHours(-3), "Bounty"), historical: true);
        Publish(bus, Merits(Now.AddHours(-3), 40, 140), historical: true);
        Publish(bus, Ev(Now.AddMinutes(-1), "Bounty"));
        Publish(bus, Merits(Now.AddMinutes(-1), 2, 142));

        var s = tracker.Summary(Now);
        Assert.Equal(2, s.SessionMerits);
        Assert.Equal(42, s.CycleMerits);
        Assert.Equal(42, Cycle(s, PowerplayActivity.Combat));
    }

    [Fact]
    public void The_cycle_rolls_over_at_the_weekly_tick()
    {
        var (bus, tracker, clock) = NewTracker();
        var start = Schedule.CycleStart(Now);
        Assert.Equal(new DateTimeOffset(2026, 10, 22, 7, 0, 0, TimeSpan.Zero), start);

        Publish(bus, Merits(start.AddMinutes(-1), 10, 110), historical: true);   // last cycle
        Publish(bus, Merits(start.AddMinutes(1), 20, 130), historical: true);    // this cycle
        Assert.Equal(20, tracker.Summary().CycleMerits);

        // Advance past the next tick: this cycle's merits are last cycle's now.
        clock.Advance(start.AddDays(7).AddSeconds(1) - Now);
        var after = tracker.Summary();
        Assert.Equal(0, after.CycleMerits);
        Assert.Equal(start.AddDays(7), after.CycleStart);
        Assert.Equal(start.AddDays(14), after.NextTick);
    }

    [Fact]
    public void Cycle_boundaries_follow_the_schedule()
    {
        // Thursday 06:59 is still the previous cycle; 07:00 starts a new one.
        var before = new DateTimeOffset(2026, 10, 22, 6, 59, 0, TimeSpan.Zero);
        var at = new DateTimeOffset(2026, 10, 22, 7, 0, 0, TimeSpan.Zero);
        Assert.Equal(at.AddDays(-7), Schedule.CycleStart(before));
        Assert.Equal(at, Schedule.NextTick(before));
        Assert.Equal(at, Schedule.CycleStart(at));
        Assert.Equal(at.AddDays(7), Schedule.NextTick(at));

        var summary = new PowerplaySummary(0, 0, [], [], at, at.AddDays(7), at.AddDays(6).AddHours(23));
        Assert.Equal(TimeSpan.FromHours(1), summary.UntilTick);
    }

    [Fact]
    public void The_same_grant_read_twice_is_counted_once()
    {
        var (bus, tracker, _) = NewTracker();
        var grant = Merits(Now.AddHours(-2), 74, 65106);

        Publish(bus, grant, historical: true);
        Publish(bus, grant, historical: true);

        Assert.Equal(74, tracker.Summary(Now).CycleMerits);
    }

    [Fact]
    public void Switching_commander_drops_the_previous_commanders_tally()
    {
        var (bus, tracker, _) = NewTracker();
        Publish(bus, """{ "timestamp":"2026-10-23T10:00:00Z", "event":"Commander", "FID":"F1", "Name":"Alpha" }""");
        Publish(bus, Merits(Now.AddHours(-2), 30, 130));
        Publish(bus, """{ "timestamp":"2026-10-23T11:00:00Z", "event":"LoadGame", "Commander":"Beta" }""");

        Assert.Equal(0, tracker.Summary(Now).CycleMerits);
        Assert.False(tracker.HasData);
    }

    [Fact]
    public void Switching_back_restores_the_first_commanders_cycle_but_not_their_session()
    {
        var (bus, tracker, _) = NewTracker();
        Publish(bus, """{ "timestamp":"2026-10-23T08:00:00Z", "event":"Commander", "FID":"F1", "Name":"Alpha" }""");
        Publish(bus, Merits(Now.AddHours(-4), 30, 130));
        Publish(bus, """{ "timestamp":"2026-10-23T09:00:00Z", "event":"LoadGame", "Commander":"Beta" }""");
        Publish(bus, Merits(Now.AddHours(-3), 20, 520));

        Assert.Equal(20, tracker.Summary(Now).CycleMerits);
        Assert.Equal(20, tracker.Summary(Now).SessionMerits);

        Publish(bus, """{ "timestamp":"2026-10-23T10:00:00Z", "event":"LoadGame", "Commander":"Alpha" }""");
        Publish(bus, Merits(Now.AddHours(-1), 10, 140));

        var summary = tracker.Summary(Now);
        Assert.Equal(40, summary.CycleMerits);     // 30 earlier in the cycle + 10 now; Beta's 20 excluded
        Assert.Equal(10, summary.SessionMerits);   // the switch ended the earlier session
    }

    [Fact]
    public void A_grant_without_a_timestamp_is_ignored_and_does_not_block_attribution()
    {
        var (bus, tracker, _) = NewTracker();
        var t = Now.AddHours(-1);
        Publish(bus, Merits(t, 25, 125));
        Publish(bus, """{ "event":"PowerplayMerits", "MeritsGained":5, "TotalMerits":130 }""");
        Publish(bus, Ev(t.AddSeconds(1), "MissionCompleted"));

        var summary = tracker.Summary(Now);
        Assert.Equal(25, summary.CycleMerits);
        Assert.Equal(25, Cycle(summary, PowerplayActivity.Missions));
    }

    [Theory]
    [InlineData("""{ "timestamp":"2026-10-23T10:00:00Z", "event":"PowerplayMerits" }""")]
    [InlineData("""{ "timestamp":"2026-10-23T10:00:00Z", "event":"PowerplayMerits", "MeritsGained":"lots" }""")]
    [InlineData("""{ "timestamp":"2026-10-23T10:00:00Z", "event":"PowerplayMerits", "MeritsGained":0, "TotalMerits":5 }""")]
    [InlineData("""{ "timestamp":"2026-10-23T10:00:00Z", "event":"PowerplayMerits", "MeritsGained":-4 }""")]
    public void Malformed_grants_are_ignored_without_throwing(string json)
    {
        var (bus, tracker, _) = NewTracker();
        Exception? error = null;
        bus.HandlerError += (_, ex) => error = ex;

        Publish(bus, json);

        Assert.Null(error);
        Assert.Equal(0, tracker.Summary(Now).CycleMerits);
    }

    [Fact]
    public void Cycle_history_is_read_from_earlier_journals_and_overlaps_with_the_replay_harmlessly()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ednexus-pp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // Two sessions this cycle, one before it. Names carry the game's local start time; the
            // dates are far enough apart that the local-time offset cannot reorder them.
            File.WriteAllLines(Path.Combine(dir, "Journal.2026-10-10T120000.01.log"), new[]
            {
                Merits(new DateTimeOffset(2026, 10, 10, 12, 5, 0, TimeSpan.Zero), 500, 500),
            });
            var older = new[]
            {
                Ev(new DateTimeOffset(2026, 10, 22, 20, 0, 0, TimeSpan.Zero), "MarketSell"),
                Merits(new DateTimeOffset(2026, 10, 22, 20, 0, 1, TimeSpan.Zero), 100, 600),
                "not json at all",
            };
            File.WriteAllLines(Path.Combine(dir, "Journal.2026-10-22T200000.01.log"), older);
            var latest = new[]
            {
                Ev(new DateTimeOffset(2026, 10, 23, 9, 0, 0, TimeSpan.Zero), "MissionCompleted"),
                Merits(new DateTimeOffset(2026, 10, 23, 9, 0, 1, TimeSpan.Zero), 30, 630),
            };
            File.WriteAllLines(Path.Combine(dir, "Journal.2026-10-23T090000.01.log"), latest);

            var (bus, tracker, _) = NewTracker();
            tracker.LoadCycleHistory(dir);
            // The start-up replay then re-reads the newest file.
            foreach (var line in latest) Publish(bus, line, historical: true);

            var s = tracker.Summary(Now);
            Assert.Equal(130, s.CycleMerits);
            Assert.Equal(100, Cycle(s, PowerplayActivity.Trade));
            Assert.Equal(30, Cycle(s, PowerplayActivity.Missions));
            Assert.Equal(0, s.SessionMerits);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void A_missing_journal_folder_is_not_an_error()
    {
        var (_, tracker, _) = NewTracker();
        tracker.LoadCycleHistory(Path.Combine(Path.GetTempPath(), "ednexus-no-such-dir-" + Guid.NewGuid().ToString("N")));
        Assert.False(tracker.HasData);
    }
}
