using System;
using SignalThread.Elite.Journal;
using EDNexus.Core.Powerplay;
using EDNexus.Core.State;
using Xunit;

namespace EDNexus.Tests.Powerplay;

/// <summary>The pledge and system fields <see cref="StateTracker"/> writes, and the rank ladder.</summary>
public class PowerplayStateTests
{
    private static (JournalEventBus Bus, CommanderState State) NewState()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        return (bus, state);
    }

    private static void Publish(JournalEventBus bus, string json)
    {
        Assert.True(JournalEntry.TryParse(json, historical: false, out var entry));
        bus.Publish(entry);
    }

    // Shapes copied from a real journal (values unchanged).
    private const string LoginSnapshot =
        """{ "timestamp":"2026-12-04T03:26:37Z", "event":"Powerplay", "Power":"Li Yong-Rui", "Rank":11, "Merits":65106, "TimePledged":62293141 }""";

    [Fact]
    public void The_login_snapshot_sets_power_rank_merits_and_pledge_start()
    {
        var (bus, state) = NewState();
        Publish(bus, LoginSnapshot);

        Assert.Equal("Li Yong-Rui", state.PowerplayPower);
        Assert.Equal(11, state.PowerplayRank);
        Assert.Equal(65106, state.PowerplayMerits);
        Assert.Equal(DateTimeOffset.Parse("2026-12-04T03:26:37Z") - TimeSpan.FromSeconds(62293141), state.PowerplayPledgedSince);
    }

    [Fact]
    public void A_snapshot_for_a_different_power_does_not_keep_the_old_pledge_details()
    {
        var (bus, state) = NewState();
        Publish(bus, LoginSnapshot);
        Publish(bus, """{ "timestamp":"2026-12-05T03:00:00Z", "event":"Powerplay", "Power":"Aisling Duval" }""");

        Assert.Equal("Aisling Duval", state.PowerplayPower);
        Assert.Null(state.PowerplayRank);
        Assert.Null(state.PowerplayMerits);
        Assert.Null(state.PowerplayPledgedSince);
    }

    [Fact]
    public void An_out_of_range_time_pledged_is_ignored_and_the_rest_still_applies()
    {
        var (bus, state) = NewState();
        Publish(bus, LoginSnapshot);
        var before = state.PowerplayPledgedSince;

        Publish(bus, """{ "timestamp":"2026-12-05T03:00:00Z", "event":"Powerplay", "Power":"Li Yong-Rui", "Rank":12, "Merits":71500, "TimePledged":9223372036854775807 }""");

        Assert.Equal(12, state.PowerplayRank);
        Assert.Equal(71500, state.PowerplayMerits);
        Assert.Equal(before, state.PowerplayPledgedSince);
    }

    [Fact]
    public void A_time_pledged_reaching_before_year_one_on_an_offset_timestamp_is_ignored()
    {
        var (bus, state) = NewState();
        Publish(bus, """{ "timestamp":"0001-01-01T00:00:00-01:00", "event":"Powerplay", "Power":"Li Yong-Rui", "Rank":3, "Merits":5500, "TimePledged":1 }""");

        Assert.Equal(3, state.PowerplayRank);
        Assert.Equal(5500, state.PowerplayMerits);
        Assert.Null(state.PowerplayPledgedSince);
    }

    [Fact]
    public void Merits_and_rank_events_move_the_totals()
    {
        var (bus, state) = NewState();
        Publish(bus, LoginSnapshot);
        Publish(bus, """{ "timestamp":"2026-12-04T04:00:00Z", "event":"PowerplayMerits", "Power":"Li Yong-Rui", "MeritsGained":1248, "TotalMerits":66354 }""");
        Publish(bus, """{ "timestamp":"2026-12-04T04:00:00Z", "event":"PowerplayRank", "Power":"Li Yong-Rui", "Rank":12 }""");

        Assert.Equal(66354, state.PowerplayMerits);
        Assert.Equal(12, state.PowerplayRank);
    }

    [Fact]
    public void Join_leave_and_defect_change_the_pledge()
    {
        var (bus, state) = NewState();
        Publish(bus, """{ "timestamp":"2026-12-04T04:00:00Z", "event":"PowerplayJoin", "Power":"Zemina Torval" }""");
        Assert.Equal("Zemina Torval", state.PowerplayPower);
        Assert.Equal(1, state.PowerplayRank);
        Assert.Equal(0, state.PowerplayMerits);
        Assert.Equal(DateTimeOffset.Parse("2026-12-04T04:00:00Z"), state.PowerplayPledgedSince);

        Publish(bus, """{ "timestamp":"2026-12-05T04:00:00Z", "event":"PowerplayDefect", "FromPower":"Zemina Torval", "ToPower":"Yuri Grom" }""");
        Assert.Equal("Yuri Grom", state.PowerplayPower);
        Assert.Null(state.PowerplayRank);      // unknown until the game says
        Assert.Null(state.PowerplayMerits);

        Publish(bus, """{ "timestamp":"2026-12-06T04:00:00Z", "event":"PowerplayLeave", "Power":"Yuri Grom" }""");
        Assert.Null(state.PowerplayPower);
        Assert.Null(state.PowerplayRank);
        Assert.Null(state.PowerplayPledgedSince);
    }

    [Fact]
    public void A_different_commander_does_not_inherit_the_pledge()
    {
        var (bus, state) = NewState();
        Publish(bus, """{ "timestamp":"2026-12-04T03:00:00Z", "event":"Commander", "FID":"F1", "Name":"Alpha" }""");
        Publish(bus, LoginSnapshot);
        Publish(bus, """{ "timestamp":"2026-12-04T05:00:00Z", "event":"Commander", "FID":"F2", "Name":"Beta" }""");

        Assert.Null(state.PowerplayPower);
    }

    [Fact]
    public void Legacy_and_malformed_events_do_not_throw_or_pledge()
    {
        var (bus, state) = NewState();
        Exception? error = null;
        bus.HandlerError += (_, ex) => error = ex;

        Publish(bus, """{ "timestamp":"2026-12-04T03:00:00Z", "event":"Powerplay" }""");
        Publish(bus, """{ "timestamp":"2026-12-04T03:00:00Z", "event":"Powerplay", "Power":5, "Rank":"x" }""");
        Publish(bus, """{ "timestamp":"2026-12-04T03:00:00Z", "event":"PowerplayDefect" }""");
        Publish(bus, """{ "timestamp":"2026-12-04T03:00:00Z", "event":"PowerplaySalary", "Power":"Yuri Grom", "Amount":1000 }""");
        Publish(bus, """{ "timestamp":"2026-12-04T03:00:00Z", "event":"PowerplayVote", "Power":"Yuri Grom", "Votes":5, "System":"Sol" }""");

        Assert.Null(error);
        Assert.Null(state.PowerplayPower);
    }

    [Fact]
    public void A_jump_reads_the_system_powerplay_fields()
    {
        var (bus, state) = NewState();
        Publish(bus, """
            { "timestamp":"2026-12-04T03:00:00Z", "event":"FSDJump", "StarSystem":"Delphi",
              "ControllingPower":"Li Yong-Rui", "Powers":[ "Edmund Mahon", "Li Yong-Rui" ],
              "PowerplayState":"Exploited", "PowerplayStateControlProgress":0.233106,
              "PowerplayStateReinforcement":258, "PowerplayStateUndermining":1270 }
            """);

        var sys = Assert.IsType<SystemPowerplay>(state.SystemPowerplay);
        Assert.Equal("Li Yong-Rui", sys.ControllingPower);
        Assert.Equal(new[] { "Edmund Mahon", "Li Yong-Rui" }, sys.Powers);
        Assert.Equal("Exploited", sys.State);
        Assert.Equal(0.233106, sys.ControlProgress);
        Assert.Equal(258, sys.Reinforcement);
        Assert.Equal(1270, sys.Undermining);
        Assert.Empty(sys.Conflicts);
    }

    [Fact]
    public void A_contested_system_reads_conflict_progress_and_missing_fields_stay_null()
    {
        var (bus, state) = NewState();
        Publish(bus, """
            { "timestamp":"2026-12-04T03:00:00Z", "event":"Location", "StarSystem":"Contested",
              "Powers":[ "Li Yong-Rui", "Yuri Grom" ], "PowerplayState":"Unoccupied",
              "PowerplayConflictProgress":[ { "Power":"Li Yong-Rui", "ConflictProgress":0.000867 },
                                            { "Power":7 }, "junk", { "Power":"Yuri Grom", "ConflictProgress":0.5 } ] }
            """);

        var sys = Assert.IsType<SystemPowerplay>(state.SystemPowerplay);
        Assert.Null(sys.ControllingPower);
        Assert.Null(sys.ControlProgress);
        Assert.Null(sys.Reinforcement);
        Assert.Null(sys.Undermining);
        Assert.Equal(2, sys.Conflicts.Count);
        Assert.Equal(new PowerplayConflict("Li Yong-Rui", 0.000867), sys.Conflicts[0]);
    }

    [Fact]
    public void A_system_without_powerplay_clears_the_previous_one()
    {
        var (bus, state) = NewState();
        Publish(bus, """{ "timestamp":"2026-12-04T03:00:00Z", "event":"FSDJump", "StarSystem":"A", "ControllingPower":"Yuri Grom", "PowerplayState":"Fortified" }""");
        Assert.NotNull(state.SystemPowerplay);

        Publish(bus, """{ "timestamp":"2026-12-04T03:01:00Z", "event":"FSDJump", "StarSystem":"B", "Powers":"not-an-array" }""");
        Assert.Null(state.SystemPowerplay);
    }

    [Fact]
    public void The_shipped_rank_table_matches_the_rank_ups_seen_in_real_journals()
    {
        var table = PowerplayRankTable.Default;
        Assert.Equal(0, table.MeritsFor(1));
        // Real journal: rank 10 at 55,804 merits; rank 11 reached by the grant taking 62,396 to 63,644.
        Assert.InRange(table.MeritsFor(10), 0, 55_804);
        Assert.InRange(table.MeritsFor(11), 62_397, 63_644);
        Assert.Equal(table.StepAfterTable, table.MeritsFor(12) - table.MeritsFor(11));
    }

    [Fact]
    public void Rank_progress_measures_the_way_through_the_current_rank()
    {
        var table = new PowerplayRankTable(new long[] { 0, 2000, 5000 }, stepAfterTable: 8000, maxRank: null);
        Assert.Equal(13_000, table.MeritsFor(4));
        Assert.Equal(21_000, table.MeritsFor(5));

        var p = table.Progress(2, 3500);
        Assert.Equal(3, p.NextRank);
        Assert.Equal(5000, p.NextRankMerits);
        Assert.Equal(1500, p.MeritsToNext);
        Assert.Equal(0.5, p.Fraction, 3);

        // The game's rank is trusted even when the merit total disagrees with the table.
        var ahead = table.Progress(2, 9000);
        Assert.Equal(0, ahead.MeritsToNext);
        Assert.Equal(1, ahead.Fraction);
    }

    [Fact]
    public void A_capped_ladder_has_no_next_rank_at_the_top()
    {
        var table = new PowerplayRankTable(new long[] { 0, 2000 }, 8000, maxRank: 2);
        var top = table.Progress(2, 50_000);
        Assert.Null(top.NextRank);
        Assert.Equal(0, top.MeritsToNext);
        Assert.Equal(1, top.Fraction);
    }

    [Fact]
    public void The_shipped_cycle_schedule_loads()
    {
        var schedule = PowerplayCycleSchedule.Default;
        Assert.Equal(DayOfWeek.Thursday, schedule.Day);
        Assert.InRange(schedule.TimeOfDayUtc, TimeSpan.Zero, TimeSpan.FromHours(24));
    }
}
