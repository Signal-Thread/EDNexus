using System;
using EDNexus.Core.Dev;
using SignalThread.Elite.Journal;
using EDNexus.Core.Modes;
using EDNexus.Core.State;
using Xunit;

namespace EDNexus.Tests.Dev;

public class ModesSampleSourceTests
{
    [Fact]
    public void Every_seed_activates_a_mode()
    {
        for (var seed = 0; seed < 40; seed++)
        {
            var bus = new JournalEventBus();
            using var detector = new ModeDetector(bus, new CommanderState(), _ => false);
            foreach (var line in new ModesSampleSource().Sample(new Random(seed)))
            {
                Assert.True(JournalEntry.TryParse(line, false, out var e), line);
                bus.Publish(e);
            }
            Assert.NotEmpty(detector.ActiveModes);
        }
    }

    [Fact]
    public void Is_registered()
        => Assert.Contains(new DeveloperMode().Sources, s => s.CardKey == "modes");
}
