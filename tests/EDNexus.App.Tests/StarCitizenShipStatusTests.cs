using EDNexus.App.ViewModels;
using EDNexus.Core.Settings;
using Sc.Game.Telemetry.V1;
using StarCitizen.Telemetry;

namespace EDNexus.App.Tests;

/// <summary>
/// The ship status (combat) display: shield faces and hull as numbers around the outline, from frames that go
/// through the real <see cref="ScTelemetryState"/>, as on a live stream.
/// </summary>
public sealed class StarCitizenShipStatusTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 20, 6, 0, 0, TimeSpan.Zero);

    private ScTelemetryState _state = new();
    private readonly StarCitizenSettings _settings = new() { UseCommunityData = false };
    private readonly StarCitizenViewModel _vm;
    private ulong _sequence;
    private DateTimeOffset _now = T0;

    public StarCitizenShipStatusTests()
    {
        _vm = new StarCitizenViewModel(() => _settings) { Clock = () => _now };
    }

    public void Dispose() => _vm.Dispose();

    private void Send(VehicleState? vehicle)
    {
        var frame = new TelemetryStreamResponse
        {
            Header = new FrameHeader { Sequence = ++_sequence, GameTimeUnixMs = _now.ToUnixTimeMilliseconds() },
            Game = new GameFrame { State = GameState.InGame },
            Actor = new ActorFrame { State = new ActorState { Locomotion = ActorLocomotionState.Seated } },
        };
        if (vehicle is not null) frame.Vehicle = new VehicleFrame { State = vehicle };
        _vm.ShowLiveSnapshot(_state.Apply(frame, _now));
    }

    private static VehicleState Ship(float? health = 1f, float? level = null, params float[] faces)
    {
        var v = new VehicleState { Name = "Gladius", ClassName = "AEGS_Gladius" };
        if (health is { } h) v.Health = h;
        if (level is { } l || faces.Length > 0)
        {
            v.Shields = new VehicleShields { Level = level ?? faces.Average() };
            v.Shields.Faces.AddRange(faces);
        }
        return v;
    }

    [Fact]
    public void Quadrant_shields_show_each_face_in_front_back_left_right_order_with_the_hull()
    {
        Send(Ship(0.93f, 0.6f, 0.9f, 0.45f, 0.2f, 0.75f));

        Assert.Equal(ScShieldLayout.Quadrant, _vm.ShieldLayout);
        Assert.True(_vm.ShowsSideFaces);
        Assert.Equal("90%", _vm.ShieldFront.Value);
        Assert.Equal("45%", _vm.ShieldBack.Value);
        Assert.Equal("20%", _vm.ShieldLeft.Value);
        Assert.Equal("75%", _vm.ShieldRight.Value);
        Assert.Equal("93%", _vm.HullReadout.Value);
        Assert.Equal("60%", _vm.ShieldTotal.Value);

        Assert.False(_vm.ShieldFront.IsWarn || _vm.ShieldFront.IsBad);
        Assert.True(_vm.ShieldBack.IsWarn);
        Assert.True(_vm.ShieldLeft.IsBad);
        Assert.False(_vm.ShieldLeft.IsWarn);
    }

    [Fact]
    public void Front_back_and_bubble_layouts_hide_the_faces_the_ship_does_not_have()
    {
        Send(Ship(1f, 0.5f, 0.8f, 0.2f));
        Assert.Equal(ScShieldLayout.FrontBack, _vm.ShieldLayout);
        Assert.True(_vm.ShowsBackFace);
        Assert.False(_vm.ShowsSideFaces);
        Assert.Equal("80%", _vm.ShieldFront.Value);
        Assert.Equal("20%", _vm.ShieldBack.Value);

        Send(Ship(1f, 0.7f, 0.7f));
        Assert.Equal(ScShieldLayout.Bubble, _vm.ShieldLayout);
        Assert.Equal("SHIELD", _vm.ShieldFront.Label);
        Assert.Equal("70%", _vm.ShieldFront.Value);
        Assert.False(_vm.ShowsBackFace);
    }

    [Fact]
    public void A_ship_without_shields_or_health_says_so_instead_of_showing_zero()
    {
        Send(Ship(health: null));

        Assert.Equal(ScShieldLayout.None, _vm.ShieldLayout);
        Assert.True(_vm.HasNoShields);
        Assert.False(_vm.ShowsFrontFace);
        Assert.True(_vm.HullReadout.IsUnknown);
        Assert.Equal("—", _vm.HullReadout.Value);
    }

    [Fact]
    public void Without_vehicle_telemetry_the_shields_are_unknown_not_absent()
    {
        Send(null);

        Assert.Equal(ScShieldLayout.Unknown, _vm.ShieldLayout);
        Assert.True(_vm.ShieldsUnknown);
        Assert.False(_vm.HasNoShields);
        Assert.False(_vm.ShowsFrontFace);
    }

    [Fact]
    public void A_falling_face_shows_taking_damage_then_recovering_then_steady()
    {
        Send(Ship(1f, 1f, 1f, 1f, 1f, 1f));
        Assert.Equal("", _vm.ShieldFront.Trend);

        _now += TimeSpan.FromMilliseconds(250);
        Send(Ship(1f, 0.8f, 0.4f, 1f, 1f, 1f));
        Assert.Equal("▼", _vm.ShieldFront.Trend);
        Assert.Contains("taking damage", _vm.ShieldFront.Tip, StringComparison.Ordinal);
        Assert.Equal("", _vm.ShieldBack.Trend);

        // Regenerating within the hold window: being hit still wins.
        _now += TimeSpan.FromSeconds(1);
        Send(Ship(1f, 0.85f, 0.5f, 1f, 1f, 1f));
        Assert.Equal("▼", _vm.ShieldFront.Trend);

        _now += ScTrendTracker.Hold;
        Send(Ship(1f, 0.9f, 0.6f, 1f, 1f, 1f));
        Assert.Equal("▲", _vm.ShieldFront.Trend);

        _now += ScTrendTracker.Hold + TimeSpan.FromSeconds(1);
        Send(Ship(1f, 0.9f, 0.6f, 1f, 1f, 1f));
        Assert.Equal("", _vm.ShieldFront.Trend);
    }

    [Fact]
    public void Switching_ships_does_not_carry_arrows_across()
    {
        Send(Ship(health: 1f));
        _now += TimeSpan.FromMilliseconds(250);
        var other = Ship(health: 0.3f);
        other.ClassName = "DRAK_Cutlass_Black";
        other.Name = "Cutlass Black";
        Send(other);

        Assert.Equal("", _vm.HullReadout.Trend);
        Assert.Equal("30%", _vm.HullReadout.Value);
    }

    [Fact]
    public void A_reconnect_does_not_compare_across_the_gap()
    {
        Send(Ship(health: 1f));
        Send(Ship(health: 1f));
        _state = new ScTelemetryState(); // a new connection: the frame count starts again
        _now += TimeSpan.FromMilliseconds(250);
        Send(Ship(health: 0.5f));

        Assert.Equal("", _vm.HullReadout.Trend);
        Assert.Equal("50%", _vm.HullReadout.Value);
    }

    [Fact]
    public void Red_power_line_names_combat_groups_that_are_off()
    {
        var v = Ship(1f, 1f, 1f);
        v.Power = new VehiclePowerState
        {
            Powerplants = true, Engines = true, Weapons = false, Coolers = true, LifeSupport = false,
            GravityGenerators = false, Sensors = true, ShieldGenerators = false, ShieldEmitters = true,
        };
        Send(v);
        Assert.Equal("Not using all your power: Weapons, Shield generators off", _vm.PowerWarning);

        v = Ship(1f, 1f, 1f);
        v.Power = new VehiclePowerState
        {
            Powerplants = true, Engines = true, Weapons = true, Coolers = true, LifeSupport = false,
            GravityGenerators = false, Sensors = true, ShieldGenerators = true, ShieldEmitters = true,
        };
        Send(v);
        Assert.Equal("", _vm.PowerWarning); // life support and gravity off on purpose is fine

        v = Ship(1f, 1f, 1f);
        v.Power = new VehiclePowerState(); // ship powered down / no power state
        Send(v);
        Assert.Equal("", _vm.PowerWarning);
    }

    [Fact]
    public void Shield_power_warning_names_the_shield_systems_that_are_off()
    {
        var v = Ship(1f, 0f, 0f);
        v.Power = new VehiclePowerState { Powerplants = true, ShieldGenerators = false, ShieldEmitters = true };
        Send(v);
        Assert.Equal("Shield generators off", _vm.ShieldPowerWarning);

        v = Ship(1f, 1f, 1f);
        v.Power = new VehiclePowerState { Powerplants = true, ShieldGenerators = true, ShieldEmitters = true };
        Send(v);
        Assert.Equal("", _vm.ShieldPowerWarning);
    }

    [Fact]
    public void Hit_points_come_from_the_ship_specs_split_evenly_across_the_faces()
    {
        var r = StarCitizenViewModel.Readout("FRONT", "Front shield", 0.5, new ScTrendTracker(), T0, 1584);
        Assert.Equal("≈ 792 / 1,584 HP", r.Detail);
        Assert.True(r.HasDetail);
        Assert.Contains("792 / 1,584 HP", r.Tip, StringComparison.Ordinal);

        var none = StarCitizenViewModel.Readout("FRONT", "Front shield", 0.5, new ScTrendTracker(), T0);
        Assert.False(none.HasDetail);
    }

    [Fact]
    public void Without_online_lookups_the_card_says_how_to_get_hit_points()
    {
        Send(Ship(1f, 1f, 1f, 1f, 1f, 1f));
        Assert.Contains("online lookups", _vm.HpHint, StringComparison.Ordinal);
        Assert.Equal("", _vm.ShieldFront.Detail);
    }

    [Fact]
    public void Advice_is_off_by_default()
    {
        Send(Ship(1f, 0.7f, 0.6f, 0.9f, 0.9f, 0.9f));
        _now += TimeSpan.FromMilliseconds(250);
        Send(Ship(1f, 0.6f, 0.3f, 0.9f, 0.85f, 0.95f));
        Assert.Equal("", _vm.ShieldAdvice);
    }

    [Fact]
    public void Advice_turns_the_strongest_face_toward_fire_on_a_weak_falling_face()
    {
        _settings.ShieldAdvice = true;
        Send(Ship(1f, 0.7f, 0.6f, 0.9f, 0.9f, 0.9f));
        _now += TimeSpan.FromMilliseconds(250);
        Send(Ship(1f, 0.6f, 0.3f, 0.9f, 0.85f, 0.95f));

        Assert.Equal("Front is taking fire at 30%. Turn to put Right (95%) toward the attacker.", _vm.ShieldAdvice);

        _now += ScTrendTracker.Hold + TimeSpan.FromSeconds(1);
        Send(Ship(1f, 0.6f, 0.3f, 0.9f, 0.85f, 0.95f)); // no longer falling: no advice
        Assert.Equal("", _vm.ShieldAdvice);

        Send(Ship(1f, 0.1f, 0.1f, 0.2f, 0.05f, 0.25f));
        Assert.StartsWith("Every shield face is at or below 25%", _vm.ShieldAdvice, StringComparison.Ordinal);
    }

    [Fact]
    public void Console_rows_show_live_values_then_the_stock_figures_from_the_wiki()
    {
        var v = new ScVehicle("Gladius", "AEGS_Gladius", "", "Spaceship", 0.5f, 0.25f, 0, null, null, null, false, null, "SCM", true, true, false);
        var specs = new StarCitizen.Community.Wiki.ScShipSpecs("Gladius", "AEGS_Gladius", null, null, null, null, null, null, null, null, null,
            null, null, null, null, null, 6000, 6000, null, null, null, null, null)
        { ArmorHp = 3300, IrEmission = 8711, EmIdle = 22078, EmMax = 40520, CrossSection = 8654 };

        var rows = StarCitizenViewModel.ConsoleRowsFor(v, null, specs, "");

        Assert.Equal(["Master mode", "Shields", "Hull", "Armour (stock)", "IR signature (stock)", "EM signature (stock)", "Cross section (stock)"],
            rows.Select(r => r.Label));
        Assert.Equal("25%  ≈ 1,500 / 6,000 HP", rows[1].Value);
        Assert.True(rows[2].IsWarn); // hull at half
        Assert.Equal("22,078 idle · 40,520 max", rows[5].Value);
    }

    [Theory]
    [InlineData("KLWE_LaserRepeater_S3_1234567890123", "Laser Repeater", "S3", false)]
    [InlineData("MRCK_S02_BEHR_Dual_S02_MissileRack_1234567890123", "BEHR Dual Missile Rack", "S02", true)]
    [InlineData("CF-337 Panther Repeater", "CF-337 Panther Repeater", "", false)]
    public void Weapons_become_tiles_with_a_size_badge_and_missiles_apart(string entity, string label, string size, bool missile)
    {
        var (tile, isMissile) = StarCitizenViewModel.Hardpoint(new ScWeapon(entity, true, false, true));
        Assert.Equal(label, tile.Label);
        Assert.Equal(size, tile.Size);
        Assert.Equal(missile, isMissile);
        Assert.True(tile.IsPowered);
        Assert.False(tile.IsReady);
        Assert.Contains("powered · not ready · in group", tile.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void New_installs_get_a_combat_tab_led_by_the_ship_status_card()
    {
        var combat = StarCitizenViewModel.DefaultDashboard().Workspaces.Single(w => w.Id == "sc-combat");
        Assert.Equal("sc.status", combat.Cards.OrderBy(c => c.Order).First().Id);
        Assert.Contains(_vm.AllCards, c => c.Id == "sc.status");
    }
}
