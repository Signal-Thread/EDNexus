using EDNexus.Core.Colonisation;
using EDNexus.Core.Exobio;
using EDNexus.Core.Ship;
using EDNexus.Core.State;
using EDNexus.Core.Voice;
using SignalThread.Elite.Journal;
using Xunit;

namespace EDNexus.Tests.Ship;

/// <summary>The low-ammo warning on docking. The counts and the event order follow real journals.</summary>
public class AmmoTrackerTests
{
    private readonly JournalEventBus _bus = new();
    private readonly AmmoTracker _ammo;
    private readonly List<string> _spoken = new();

    public AmmoTrackerTests()
    {
        var state = new CommanderState();
        _ = new StateTracker(_bus, state);
        _ammo = new AmmoTracker(_bus);
        var voice = new VoiceCalloutTracker(_bus, state, new ExobiologyTracker(_bus, state), new ColonisationTracker(_bus, state));
        voice.AttachAmmo(_ammo);
        voice.CalloutRaised += c =>
        {
            Assert.Equal(VoiceCalloutKind.AmmoLow, c.Kind);
            _spoken.Add(c.Text);
        };
    }

    private void Publish(string fields, bool historical = false)
    {
        Assert.True(JournalEntry.TryParse("{ \"timestamp\":\"2026-11-07T00:20:54Z\", " + fields + " }", historical, out var entry), "sample JSON failed to parse");
        _bus.Publish(entry);
    }

    private static string Module(string slot, string item, int clip, int hopper, string extra = "")
        => $$"""{ "Slot":"{{slot}}", "Item":"{{item}}", "On":true, "AmmoInClip":{{clip}}, "AmmoInHopper":{{hopper}}{{extra}} }""";

    private void Loadout(params string[] modules) => Publish($"\"event\":\"Loadout\", \"Ship\":\"anacondamkii\", \"ShipID\":35, \"Modules\":[ {string.Join(",", modules)} ]");

    private void Dock(bool rearm = true, bool taxi = false, bool historical = false) => Publish(
        $"\"event\":\"Docked\", \"StationName\":\"Jameson Memorial\", \"Taxi\":{(taxi ? "true" : "false")}, \"StationServices\":[ \"dock\", \"refuel\"{(rearm ? ", \"rearm\"" : "")} ]", historical);

    private void Undock() => Publish("\"event\":\"Undocked\", \"StationName\":\"Jameson Memorial\"");
    private void Kill() => Publish("\"event\":\"FactionKillBond\", \"Reward\":1000");
    private void BuyAmmo() => Publish("\"event\":\"BuyAmmo\", \"Cost\":3910");
    private void Flags(long flags) => Publish($"\"event\":\"Status\", \"Flags\":{flags}");

    private const long InShip = 1L << 24, WeaponsOut = 1L << 6, Supercruise = 1L << 4, InSrv = 1L << 26;

    private static string FullCannon => Module("SmallHardpoint1", "hpt_multicannon_gimbal_small", 90, 2100);
    private static string Missiles(int clip, int hopper) => Module("MediumHardpoint1", "hpt_dumbfiremissilerack_fixed_medium", clip, hopper);

    [Fact]
    public void Docking_with_low_missiles_and_empty_guns_says_which()
    {
        Loadout(Missiles(3, 0), Module("LargeHardpoint1", "hpt_multicannon_gimbal_large", 0, 0), Module("HugeHardpoint1", "Hpt_MultiCannon_Fixed_Huge", 0, 0));

        Assert.Null(_ammo.Warning);
        Dock();

        Assert.Equal("Ammo low: missiles 3 of 60, multi-cannons empty. Restock before you leave.", Assert.Single(_spoken));
        Assert.True(_ammo.Warning is { IsLow: true });
        Assert.Equal("missiles 3 of 60, multi-cannons empty", _ammo.Warning!.Detail);
    }

    [Fact]
    public void Big_magazines_are_given_as_a_percentage()
    {
        Loadout(Module("HugeHardpoint1", "hpt_multicannon_gimbal_huge", 83, 750));
        Dock();
        Assert.Equal("Ammo low: multi-cannons at 38%. Restock before you leave.", Assert.Single(_spoken));
    }

    [Fact]
    public void Low_countermeasures_count_too()
    {
        Loadout(FullCannon, Module("TinyHardpoint1", "hpt_heatsinklauncher_turret_tiny", 1, 0), Module("TinyHardpoint2", "hpt_chafflauncher_tiny", 0, 0));
        Dock();
        Assert.Equal("Ammo low: heat sinks 1 of 4, chaff empty. Restock before you leave.", Assert.Single(_spoken));
    }

    [Fact]
    public void Full_racks_stay_quiet()
    {
        Loadout(FullCannon, Missiles(12, 48), Module("TinyHardpoint1", "hpt_heatsinklauncher_turret_tiny", 1, 2), """{ "Slot":"Slot1", "Item":"int_passengercabin_size4_class1", "AmmoInClip":0 }""");
        Dock();
        Assert.Empty(_spoken);
        Assert.Null(_ammo.Warning);
    }

    [Fact]
    public void An_engineered_magazine_is_measured_against_its_own_size()
    {
        const string bigger = """, "Engineering":{ "Modifiers":[ { "Label":"AmmoMaximum", "Value":6400.0, "OriginalValue":2100.0 }, { "Label":"AmmoClipSize", "Value":400.0, "OriginalValue":100.0 } ] }""";
        Loadout(Module("LargeHardpoint1", "hpt_multicannon_fixed_medium", 400, 2000, bigger));
        Dock();
        Assert.Contains("multi-cannons at 35%", Assert.Single(_spoken));
    }

    [Fact]
    public void A_weapon_missing_from_the_table_is_reported_only_when_empty()
    {
        Loadout(Module("LargeHardpoint1", "hpt_somethingnew_fixed_large", 1, 0));
        Dock();
        Assert.Empty(_spoken);
        Undock();
        Loadout(Module("LargeHardpoint1", "hpt_somethingnew_fixed_large", 0, 0));
        Dock();
        Assert.Contains("other weapons empty", Assert.Single(_spoken));
    }

    [Fact]
    public void Kills_since_the_last_count_ask_for_a_check()
    {
        Loadout(FullCannon);
        Kill();
        Dock();
        Assert.Equal("Check your ammo: your weapons have been out since the last restock.", Assert.Single(_spoken));
        Assert.True(_ammo.Warning is { IsLow: false });
    }

    [Fact]
    public void Deployed_hardpoints_ask_for_a_check()
    {
        Loadout(FullCannon);
        Flags(InShip | WeaponsOut);
        Dock();
        Assert.StartsWith("Check your ammo", Assert.Single(_spoken));
    }

    [Theory]
    [InlineData(InShip)]
    [InlineData(InShip | WeaponsOut | Supercruise)]
    [InlineData(InSrv | WeaponsOut)]
    public void Flying_without_firing_position_asks_for_nothing(long flags)
    {
        Loadout(FullCannon);
        Flags(flags);
        Dock();
        Assert.Empty(_spoken);
    }

    [Fact]
    public void A_ship_with_only_lasers_and_countermeasures_is_never_asked_to_check()
    {
        Loadout("""{ "Slot":"LargeHardpoint1", "Item":"hpt_beamlaser_fixed_large", "On":true }""", Module("TinyHardpoint1", "hpt_plasmapointdefence_turret_tiny", 12, 10000));
        Kill();
        Flags(InShip | WeaponsOut);
        Dock();
        Assert.Empty(_spoken);
    }

    [Fact]
    public void Restocking_clears_the_warning()
    {
        Loadout(Missiles(0, 0));
        Dock();
        BuyAmmo();
        Assert.Null(_ammo.Warning);
        Undock();
        Dock();
        Assert.Single(_spoken);
    }

    [Fact]
    public void Leaving_without_restocking_warns_again_at_the_next_station()
    {
        Loadout(Missiles(0, 0));
        Dock();
        Undock();
        Assert.Null(_ammo.Warning);
        Dock();
        Assert.Equal(2, _spoken.Count);
    }

    [Fact]
    public void A_count_that_arrives_while_docked_warns_once()
    {
        Loadout(FullCannon);
        Kill();
        Dock();
        Loadout(Missiles(0, 0));
        Loadout(Missiles(0, 0));
        Assert.Equal(2, _spoken.Count);
        Assert.StartsWith("Ammo low: missiles empty", _spoken[1]);
    }

    [Fact]
    public void Switching_to_another_ship_judges_that_ship()
    {
        Loadout(Missiles(0, 0));
        Dock();
        Publish("\"event\":\"ShipyardSwap\", \"ShipType\":\"mandalay\", \"ShipID\":20");
        Assert.Null(_ammo.Warning);
        Loadout(Module("SmallHardpoint1", "hpt_railgun_fixed_small", 0, 0));
        Assert.Equal(2, _spoken.Count);
        Assert.Contains("rail guns empty", _spoken[1]);
    }

    [Fact]
    public void A_station_without_restock_says_so_and_does_not_ask_for_a_check()
    {
        Loadout(FullCannon);
        Kill();
        Dock(rearm: false);
        Assert.Empty(_spoken);
        Undock();

        Loadout(Missiles(0, 0));
        Dock(rearm: false);
        Assert.Equal("Ammo low: missiles empty. This station can't restock it.", Assert.Single(_spoken));
    }

    [Fact]
    public void Arriving_by_taxi_is_not_your_ship_docking()
    {
        Loadout(Missiles(0, 0));
        Dock(taxi: true);
        Assert.Empty(_spoken);
        Assert.Null(_ammo.Warning);
    }

    [Fact]
    public void A_replayed_docking_shows_the_warning_without_speaking()
    {
        Loadout(Missiles(0, 0));
        Dock(historical: true);
        Assert.Empty(_spoken);
        Assert.True(_ammo.Warning is { IsLow: true });
    }

    [Fact]
    public void Starting_the_game_docked_warns()
    {
        Loadout(Missiles(0, 0));
        Publish("\"event\":\"Location\", \"Docked\":true, \"StationServices\":[ \"rearm\" ]");
        Assert.Single(_spoken);
    }

    [Fact]
    public void Losing_the_ship_forgets_its_counts()
    {
        Loadout(Missiles(0, 0));
        Publish("\"event\":\"Died\"");
        Dock();
        Assert.Empty(_spoken);
    }
}
