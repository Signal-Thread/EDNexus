using EDNexus.App.Services.StarCitizen;
using EDNexus.App.ViewModels;
using EDNexus.Core.Settings;
using StarCitizen.Telemetry;

namespace EDNexus.App.Tests;

/// <summary>The EXPERIMENTAL Star Citizen dashboard, driven by its developer-mode sample feed (no game needed).</summary>
public class StarCitizenDashboardTests
{
    [Fact]
    public void Sample_feed_fills_every_card()
    {
        var spoken = new List<ScAlert>();
        using var vm = new StarCitizenViewModel(() => new StarCitizenSettings(), () => true, spoken.Add);
        vm.Start();
        vm.Refresh();

        Assert.True(vm.IsSampleData);
        Assert.Equal("DevPilot", vm.Handle);
        Assert.EndsWith("aUEC", vm.Balance);
        Assert.NotEqual("—", vm.Health);
        Assert.NotEqual("—", vm.Location);
        Assert.NotEqual("—", vm.EarningsNet);          // the sample plays balance readings through the tracker
        Assert.NotEqual("No contracts yet", vm.ContractSummary); // the one sample contract may already be completed
        Assert.NotEmpty(vm.EventLines);
        Assert.Equal(vm.HasAlerts, vm.AlertLines.Count > 0);
        Assert.All(vm.AlertLines, line => Assert.Contains(spoken, a => line.EndsWith(a.Text, StringComparison.Ordinal)));
    }

    [Fact]
    public void Shuffle_many_times_never_throws_and_alerts_are_raised_once_each()
    {
        var spoken = new List<ScAlert>();
        using var vm = new StarCitizenViewModel(() => new StarCitizenSettings(), () => true, spoken.Add);
        vm.Start();
        for (var i = 0; i < 40; i++)
        {
            vm.ShuffleCommand.Execute(null);
            var before = spoken.Count;
            vm.Refresh();
            vm.Refresh();                              // the same snapshot again: nothing new to say
            Assert.Equal(before, spoken.Count);
        }
    }

    [Fact]
    public void Leaving_developer_mode_drops_the_sample_state()
    {
        var dev = true;
        using var vm = new StarCitizenViewModel(() => new StarCitizenSettings { GameLogPath = Path.Combine(Path.GetTempPath(), "no-such-Game.log"), TelemetryPort = 1 }, () => dev);
        vm.Start();
        vm.Refresh();
        Assert.True(vm.IsSampleData);
        dev = false;
        vm.Refresh();
        Assert.False(vm.IsSampleData);
        Assert.Empty(vm.ContractLines);
        Assert.Empty(vm.EventLines);
        vm.Stop();
    }

    [Fact]
    public void Sample_snapshots_are_consistent()
    {
        var feed = new ScSampleFeed(seed: 7);
        for (var i = 0; i < 20; i++)
        {
            var events = feed.Shuffle(DateTimeOffset.UtcNow);
            var readings = feed.BalanceReadings(events);
            Assert.NotEmpty(events);
            Assert.Equal(readings[^1].Balance, feed.Snapshot.Actor!.Balance);
            if (feed.Snapshot.Vehicle is not null) Assert.Equal("Seated", feed.Snapshot.Actor.Locomotion);
        }
    }
}
