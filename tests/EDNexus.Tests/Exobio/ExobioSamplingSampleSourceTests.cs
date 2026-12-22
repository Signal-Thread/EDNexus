using EDNexus.Core.Dev;
using EDNexus.Core.Exobio;
using SignalThread.Elite.Journal;
using EDNexus.Core.State;
using Xunit;

namespace EDNexus.Tests.Exobio;

public class ExobioSamplingSampleSourceTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void The_sample_walk_drives_the_guide(int seed)
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        var exo = new ExobiologyTracker(bus, state);
        var sites = new SampleSiteTracker(bus, state);

        foreach (var line in new ExobioSamplingSampleSource().Sample(new Random(seed)))
        {
            Assert.True(JournalEntry.TryParse(line, historical: false, out var e), line);
            bus.Publish(e);
        }

        var guide = sites.Guide(exo.ActiveScan, state.Position);
        Assert.NotNull(guide);
        Assert.True(guide.OnBody);
        Assert.Equal(2, guide.Samples.Count);
        Assert.NotNull(guide.Clear);   // radius and genus distance are both known
    }
}
