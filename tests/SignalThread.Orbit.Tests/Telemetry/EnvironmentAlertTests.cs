namespace SignalThread.Orbit.Telemetry.Tests;

/// <summary>The alerts added with the official 5.0 schema: warning lights, countermeasures, radiation, intoxication, pressure.</summary>
public class EnvironmentAlertTests
{
    private static readonly DateTimeOffset T = new(2026, 12, 19, 6, 0, 0, TimeSpan.Zero);

    private static ScActor Actor(float radiation = 0, int intox = 0, float pressure = 1, string loco = "On foot")
        => new(new ScGauge(100, 100), new ScGauge(1, 1), new ScGauge(100, 100), new ScGauge(100, 100),
            new ScGauge(36.5f, 100), 60, 1, loco, "", "", 1_000, 20, true)
        { Radiation = radiation, Intoxication = intox, Pressure = pressure };

    private static ScVehicle Ship(params (string Light, ScWarning State)[] lights)
        => new("Cutlass", "DRAK_Cutlass_Black", "Drake", "Spaceship", 1, 1, 0, 1, 1, 0, false, null, "SCM", false, true, false)
        { Warnings = lights.ToDictionary(l => l.Light, l => l.State) };

    private static ScTelemetrySnapshot Snap(ScActor? a = null, ScVehicle? v = null, ScWeapons? w = null, double seconds = 0)
        => new(v, a, [], 1, T.AddSeconds(seconds)) { Weapons = w };

    private static ScWeapons Counters(uint? decoys, uint? noise) => new("Group 1", [], decoys, noise);

    [Fact]
    public void Radiation_is_raised_above_the_catalog_warning_level_and_clears_with_hysteresis()
    {
        var m = new ScAlertMonitor();
        Assert.Empty(m.Update(Snap(Actor(radiation: 0.2f))));
        var a = Assert.Single(m.Update(Snap(Actor(radiation: 0.5f))));
        Assert.Equal(ScAlertKind.RadiationHigh, a.Kind);
        Assert.True(a.Critical);
        Assert.Empty(m.Update(Snap(Actor(radiation: 0.28f))));      // inside the hysteresis: still active
        Assert.Contains(m.Active, x => x.Kind == ScAlertKind.RadiationHigh);
        m.Update(Snap(Actor(radiation: 0)));
        Assert.Empty(m.Active);
    }

    [Fact]
    public void Intoxicated_then_overdosed_and_coming_down_is_not_announced_again()
    {
        var m = new ScAlertMonitor();
        Assert.Empty(m.Update(Snap(Actor(intox: 1))));               // mild: nothing
        Assert.Equal(ScAlertKind.Intoxicated, Assert.Single(m.Update(Snap(Actor(intox: 2)))).Kind);
        var od = Assert.Single(m.Update(Snap(Actor(intox: 3))));
        Assert.Equal(ScAlertKind.Overdosed, od.Kind);
        Assert.True(od.Critical);
        Assert.DoesNotContain(m.Active, x => x.Kind == ScAlertKind.Intoxicated);
        Assert.Empty(m.Update(Snap(Actor(intox: 2))));               // recovering: silent
        Assert.Equal(ScAlertKind.Intoxicated, Assert.Single(m.Active).Kind);
        m.Update(Snap(Actor(intox: 0)));
        Assert.Empty(m.Active);
    }

    [Fact]
    public void Low_pressure_only_on_foot_and_only_after_a_real_reading()
    {
        var m = new ScAlertMonitor();
        Assert.Empty(m.Update(Snap(Actor(pressure: 0))));            // 0 could be "not sent"
        m.Update(Snap(Actor(pressure: 1)));
        Assert.Empty(m.Update(Snap(Actor(pressure: 0.2f, loco: "Seated"))));
        Assert.Empty(m.Update(Snap(Actor(pressure: 0.2f, loco: "EVA"))));
        var a = Assert.Single(m.Update(Snap(Actor(pressure: 0.2f))));
        Assert.Equal(ScAlertKind.PressureLow, a.Kind);
        Assert.False(a.Critical);
        Assert.Empty(m.Update(Snap(Actor(pressure: 0.52f))));        // inside the hysteresis
        Assert.Single(m.Active);
        m.Update(Snap(Actor(pressure: 0.9f)));
        Assert.Empty(m.Active);
    }

    [Fact]
    public void Collision_and_hit_lights_hold_until_quiet_for_a_while()
    {
        var m = new ScAlertMonitor();
        var raised = m.Update(Snap(v: Ship(("PROX", ScWarning.MajorFlashing), ("HIT", ScWarning.Major))));
        Assert.Equal(new[] { ScAlertKind.CollisionWarning, ScAlertKind.HitWarning }, raised.Select(a => a.Kind).Order());
        Assert.Empty(m.Update(Snap(v: Ship(), seconds: 1)));        // the light blinks off between hits
        Assert.Empty(m.Update(Snap(v: Ship(("HIT", ScWarning.Major)), seconds: 2))); // another hit: not said again
        Assert.Empty(m.Update(Snap(v: Ship(), seconds: 5)));
        Assert.Contains(m.Active, a => a.Kind == ScAlertKind.HitWarning);
        m.Update(Snap(v: Ship(), seconds: 16));                      // quiet for more than 10 s
        Assert.DoesNotContain(m.Active, a => a.Kind is ScAlertKind.HitWarning or ScAlertKind.CollisionWarning);
        Assert.Single(m.Update(Snap(v: Ship(("HIT", ScWarning.MajorFlashing)), seconds: 17)));
    }

    [Fact]
    public void Minor_lights_say_nothing()
    {
        var m = new ScAlertMonitor();
        Assert.Empty(m.Update(Snap(v: Ship(("PROX", ScWarning.Minor), ("HIT", ScWarning.MinorFlashing)))));
    }

    [Fact]
    public void Countermeasures_low_only_after_a_drop_from_above_the_level()
    {
        var m = new ScAlertMonitor();
        Assert.Empty(m.Update(Snap(v: Ship(), w: Counters(0, 0))));  // a ship that carries none stays quiet
        Assert.Empty(m.Update(Snap(v: Ship(), w: Counters(8, 0))));
        var a = Assert.Single(m.Update(Snap(v: Ship(), w: Counters(2, 0))));
        Assert.Equal(ScAlertKind.CountermeasuresLow, a.Kind);
        Assert.Equal("Decoys low", a.Text);
        Assert.Empty(m.Update(Snap(v: Ship(), w: Counters(1, 0))));
        Assert.Empty(m.Update(Snap(v: Ship(), w: Counters(1, 8))));
        Assert.Empty(m.Update(Snap(v: Ship(), w: Counters(8, 2))));  // the other one is low now: renamed, not announced
        Assert.Equal("Noise countermeasures low", Assert.Single(m.Active).Text);
        Assert.Empty(m.Update(Snap(v: Ship())));                     // no weapons frame: no counts, no alert
        Assert.Empty(m.Active);
        m.Update(Snap(v: Ship(), w: Counters(12, 12)));              // rearmed
        Assert.Empty(m.Active);
        m.Update(Snap(a: Actor()));                                  // left the ship
        Assert.Empty(m.Update(Snap(v: Ship(), w: Counters(1, 0))));  // a new ship starts over
    }
}
