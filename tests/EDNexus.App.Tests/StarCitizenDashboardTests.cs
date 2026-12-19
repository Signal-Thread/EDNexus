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

    [Fact]
    public void Sample_feed_covers_the_official_telemetry()
    {
        var feed = new ScSampleFeed(seed: 11);
        var seen = new HashSet<ScSampleFeed.Scenario>();
        bool contract = false, pending = false, crime = false, quantum = false, warnings = false;
        for (var i = 0; i < 200; i++)
        {
            feed.Shuffle(DateTimeOffset.UtcNow);
            var s = feed.Snapshot;
            seen.Add(feed.CurrentScenario);
            Assert.NotNull(s.Header);
            Assert.Equal(ScGameState.InGame, s.Game!.State);
            Assert.NotNull(s.Game.Debug!.Network);
            var a = s.Actor!;
            Assert.NotNull(a.Location!.Local);
            Assert.Equal("DevPilot", a.PlayerName);
            Assert.Equal(s.Vehicle is not null, a.OperatorMode is not null);
            if (feed.CurrentScenario == ScSampleFeed.Scenario.Turret) Assert.NotNull(s.Turret);
            if (feed.CurrentScenario == ScSampleFeed.Scenario.Combat) Assert.NotNull(s.Weapons);
            contract |= a.TrackedContract is { DetailsPending: false };
            pending |= a.TrackedContract is { DetailsPending: true };
            crime |= a.CrimeStat > 0;
            quantum |= s.Vehicle?.QuantumTravel is { State: ScQuantumState.Traveling, EtaSeconds: not null };
            warnings |= s.Vehicle?.Warnings.Count > 0;
        }
        Assert.Equal(Enum.GetValues<ScSampleFeed.Scenario>().Length, seen.Count);
        Assert.True(contract && pending && crime && quantum && warnings);
    }
}
