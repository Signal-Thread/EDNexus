using System;
using System.Linq;
using EDNexus.Core.Dev;
using SignalThread.Elite.Journal;
using EDNexus.Core.Powerplay;
using EDNexus.Core.State;
using Xunit;

namespace EDNexus.Tests.Powerplay;

public class PowerplaySampleSourceTests
{
    [Fact]
    public void The_powerplay_sample_source_is_registered()
        => Assert.Single(new DeveloperMode().Sources, s => s is PowerplaySampleSource && s.CardKey == "powerplay");

    [Fact]
    public void The_sample_pledges_the_commander_and_fills_session_activities_and_the_system()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        var tracker = new PowerplayTracker(bus);
        Exception? error = null;
        bus.HandlerError += (_, ex) => error = ex;

        new DeveloperMode().Randomize(bus, new Random(20261205), cardKey: "powerplay");

        Assert.Null(error);
        Assert.False(string.IsNullOrEmpty(state.PowerplayPower));
        Assert.NotNull(state.PowerplayRank);
        Assert.NotNull(state.PowerplayMerits);
        Assert.NotNull(state.SystemPowerplay);

        var summary = tracker.Summary();
        Assert.True(summary.SessionMerits > 0);
        Assert.Contains(summary.Session, t => t.Activity == PowerplayActivity.Other);
        Assert.Contains(summary.Session, t => t.Activity != PowerplayActivity.Other);
    }
}
