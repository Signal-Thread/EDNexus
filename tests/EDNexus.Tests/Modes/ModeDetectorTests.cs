using System;
using System.Collections.Generic;
using SignalThread.Elite.Journal;
using EDNexus.Core.Modes;
using EDNexus.Core.State;
using Xunit;

namespace EDNexus.Tests.Modes;

public class ModeDetectorTests
{
    private sealed class FakeTime : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public void Advance(double seconds) => Now = Now.AddSeconds(seconds);
    }

    private sealed class Rig
    {
        public readonly JournalEventBus Bus = new();
        public readonly CommanderState State = new();
        public readonly FakeTime Time = new();
        public readonly ModeDetector Detector;
        public int Changes;

        public Rig(Func<string, bool>? need = null, bool followHistory = false)
        {
            Detector = new ModeDetector(Bus, State, need, Time, followHistory);
            Detector.ActiveModesChanged += () => Changes++;
        }

        public void Publish(string json, bool historical = false)
        {
            Assert.True(JournalEntry.TryParse(json, historical, out var e), "sample JSON failed to parse");
            Bus.Publish(e);
        }

        public void Tick(double seconds)
        {
            Time.Advance(seconds);
            Detector.Evaluate(Time.Now);
        }
    }

    private static string Ev(string name, string extra = "", string ts = "2026-12-11T12:00:00Z")
        => $$"""{ "timestamp":"{{ts}}", "event":"{{name}}"{{(extra.Length > 0 ? ", " + extra : "")}} }""";

    [Fact]
    public void UnderAttack_activates_combat_then_expires_after_delay()
    {
        var rig = new Rig();
        rig.Publish(Ev("UnderAttack", "\"Target\":\"You\""));
        Assert.Equal(new[] { ModeIds.Combat }, rig.Detector.ActiveModes);

        rig.Tick(59);
        Assert.Equal(new[] { ModeIds.Combat }, rig.Detector.ActiveModes);

        rig.Tick(2);
        Assert.Empty(rig.Detector.ActiveModes);
    }

    [Fact]
    public void Hardpoints_hold_combat_past_delay()
    {
        var rig = new Rig();
        rig.State.Flight = FlightMode.InSpace;
        rig.State.HardpointsDeployed = true;
        rig.Publish(Ev("Status", "\"Flags\":64"));
        rig.Tick(600);
        Assert.Equal(new[] { ModeIds.Combat }, rig.Detector.ActiveModes);

        rig.State.HardpointsDeployed = false;
        rig.Publish(Ev("Status", "\"Flags\":0"));
        Assert.Empty(rig.Detector.ActiveModes);
    }

    [Fact]
    public void Hardpoints_in_srv_do_not_count()
    {
        var rig = new Rig();
        rig.State.Flight = FlightMode.Srv;
        rig.State.HardpointsDeployed = true;
        rig.Publish(Ev("Status", "\"Flags\":64"));
        Assert.Empty(rig.Detector.ActiveModes);
    }

    [Fact]
    public void Combat_outranks_trading()
    {
        var rig = new Rig();
        rig.Publish(Ev("MarketSell", "\"Type\":\"gold\",\"Count\":4"));
        rig.Publish(Ev("Interdicted", "\"Submitted\":false"));

        Assert.Equal(new[] { ModeIds.Combat, ModeIds.Trading }, rig.Detector.ActiveModes);
    }

    [Fact]
    public void Historical_entries_are_ignored()
    {
        var rig = new Rig();
        rig.Publish(Ev("UnderAttack"), historical: true);
        rig.Publish(Ev("MarketBuy", "\"Type\":\"gold\""), historical: true);

        Assert.Empty(rig.Detector.ActiveModes);
        Assert.Equal(0, rig.Changes);
    }

    [Fact]
    public void FollowHistory_uses_entry_timestamps()
    {
        var rig = new Rig(followHistory: true);
        rig.Publish(Ev("UnderAttack", ts: "2026-12-01T10:00:00Z"), historical: true);
        Assert.Equal(new[] { ModeIds.Combat }, rig.Detector.ActiveModes);

        // Two minutes of journal time later: combat has lapsed before the scan is counted.
        rig.Publish(Ev("FSSDiscoveryScan", "\"BodyCount\":5", ts: "2026-12-01T10:02:00Z"), historical: true);
        Assert.Equal(new[] { ModeIds.Exploration }, rig.Detector.ActiveModes);
    }

    [Fact]
    public void Colonisation_buy_counts_as_hauling_not_trading()
    {
        var rig = new Rig(need: t => string.Equals(t, "steel", StringComparison.OrdinalIgnoreCase));
        rig.Publish(Ev("MarketBuy", "\"Type\":\"steel\",\"Count\":200"));
        Assert.Equal(new[] { ModeIds.Hauling }, rig.Detector.ActiveModes);

        rig.Publish(Ev("MarketBuy", "\"Type\":\"gold\",\"Count\":2"));
        Assert.Equal(new[] { ModeIds.Hauling, ModeIds.Trading }, rig.Detector.ActiveModes);
    }

    [Fact]
    public void Disembark_on_station_is_not_on_foot()
    {
        var rig = new Rig();
        rig.State.Flight = FlightMode.OnFoot;
        rig.Publish(Ev("Disembark", "\"OnStation\":true,\"OnPlanet\":false"));
        Assert.Empty(rig.Detector.ActiveModes);

        rig.Publish(Ev("Embark", "\"OnStation\":true"));
        rig.Publish(Ev("Disembark", "\"OnStation\":false,\"OnPlanet\":true"));
        rig.Tick(300);
        Assert.Equal(new[] { ModeIds.OnFoot }, rig.Detector.ActiveModes);   // held while on foot
    }

    [Fact]
    public void Docked_at_own_carrier_holds_carrier()
    {
        var rig = new Rig();
        rig.State.CarrierId = 3700000001;
        rig.State.Docked = true;
        rig.State.MarketId = 3700000001;
        rig.Publish(Ev("Docked", "\"MarketID\":3700000001,\"StationType\":\"FleetCarrier\""));
        rig.Tick(600);
        Assert.Equal(new[] { ModeIds.Carrier }, rig.Detector.ActiveModes);

        rig.State.Docked = false;
        rig.Publish(Ev("Undocked", "\"MarketID\":3700000001"));
        rig.Tick(61);
        Assert.Empty(rig.Detector.ActiveModes);
    }

    [Fact]
    public void Wanted_scanned_target_is_combat_but_clean_is_not()
    {
        var rig = new Rig();
        rig.Publish(Ev("ShipTargeted", "\"TargetLocked\":true,\"ScanStage\":3,\"LegalStatus\":\"Clean\""));
        Assert.Empty(rig.Detector.ActiveModes);
        rig.Publish(Ev("ShipTargeted", "\"TargetLocked\":true,\"ScanStage\":3,\"LegalStatus\":\"Wanted\""));
        Assert.Equal(new[] { ModeIds.Combat }, rig.Detector.ActiveModes);
    }

    [Fact]
    public void Mining_and_exobio_pulses()
    {
        var rig = new Rig();
        rig.Publish(Ev("LaunchDrone", "\"Type\":\"Prospector\""));
        rig.Publish(Ev("ScanOrganic", "\"ScanType\":\"Sample\""));
        Assert.Equal(new[] { ModeIds.Exobio, ModeIds.Mining }, rig.Detector.ActiveModes);
    }

    [Fact]
    public void Malformed_events_do_not_throw_or_trigger()
    {
        var rig = new Rig();
        rig.Publish(Ev("Status"));
        rig.Publish(Ev("ShipTargeted"));
        rig.Publish(Ev("LaunchDrone"));
        rig.Publish(Ev("MarketBuy"));
        rig.Publish(Ev("Disembark"));
        rig.Publish(Ev("Scan", "\"ScanType\":\"AutoScan\""));

        Assert.Empty(rig.Detector.ActiveModes);
    }

    [Fact]
    public void Changed_raised_only_on_change()
    {
        var rig = new Rig();
        rig.Publish(Ev("UnderAttack"));
        rig.Publish(Ev("UnderAttack"));
        rig.Tick(10);
        Assert.Equal(1, rig.Changes);

        rig.Tick(60);
        Assert.Equal(2, rig.Changes);
    }

    [Fact]
    public void Exploration_lasts_across_jumps_between_scans()
    {
        var rig = new Rig();
        rig.Publish(Ev("FSSDiscoveryScan", "\"BodyCount\":5"));
        rig.Tick(150);   // a jump or two later, no new honk yet
        Assert.Contains(ModeIds.Exploration, rig.Detector.ActiveModes);
        rig.Tick(200);   // over five minutes quiet
        Assert.DoesNotContain(ModeIds.Exploration, rig.Detector.ActiveModes);
    }

    [Fact]
    public void Stale_timestamp_does_not_revive_lapsed_modes_when_following_history()
    {
        var rig = new Rig(followHistory: true);
        rig.Publish(Ev("UnderAttack", "\"Target\":\"You\"", ts: "2026-12-10T02:00:00Z"), historical: true);
        rig.Publish(Ev("Music", "\"MusicTrack\":\"Exploration\"", ts: "2026-12-10T02:10:00Z"), historical: true);
        Assert.Empty(rig.Detector.ActiveModes);

        rig.Publish(Ev("Cargo", "\"Vessel\":\"Ship\"", ts: "2026-12-10T00:12:00Z"), historical: true);   // companion file, older stamp
        Assert.Empty(rig.Detector.ActiveModes);
    }

    [Fact]
    public void Held_state_rebuilt_by_replay_does_not_count_until_a_live_entry()
    {
        var rig = new Rig();
        rig.State.Flight = FlightMode.InSpace;
        rig.State.HardpointsDeployed = true;       // as left by the startup replay
        rig.Publish(Ev("Status", "\"Flags\":64"), historical: true);
        rig.Tick(1);                               // the lapse timer runs
        Assert.Empty(rig.Detector.ActiveModes);

        rig.Publish(Ev("Status", "\"Flags\":64"));  // the game is live
        Assert.Equal(new[] { ModeIds.Combat }, rig.Detector.ActiveModes);
    }

    [Fact]
    public void Srv_cargo_transfer_is_not_hauling()
    {
        var rig = new Rig();
        rig.Publish(Ev("CargoTransfer", "\"Transfers\":[{\"Type\":\"gold\",\"Count\":4,\"Direction\":\"toship\"}]"));
        Assert.Empty(rig.Detector.ActiveModes);
        rig.Publish(Ev("CargoTransfer", "\"Transfers\":[{\"Type\":\"steel\",\"Count\":400,\"Direction\":\"tocarrier\"}]"));
        Assert.Equal(new[] { ModeIds.Hauling }, rig.Detector.ActiveModes);
    }
}
