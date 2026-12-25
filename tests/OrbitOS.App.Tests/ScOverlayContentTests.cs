using OrbitOS.App.Services;
using Nexus.Core.Overlay;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.Tests;

/// <summary>The Star Citizen overlay panel: ship, on foot, warning lights, whereabouts and transient alerts.</summary>
public class ScOverlayContentTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 15, 20, 0, 0, TimeSpan.Zero);

    private static ScVehicle Ship(float health = 0.9f, float? shields = 0.6f, float h2 = 0.5f, float qt = 0.1f,
        IReadOnlyDictionary<string, ScWarning>? warnings = null) =>
        new("Cutlass Black", "DRAK_Cutlass_Black", "Drake", "Ship", health, shields, 212.4f, h2, qt,
            Altitude: 0, IsLanded: false, Gear: null, MasterMode: "Nav", MasterModeSpooled: false, Powered: true, LightsOn: false)
        {
            Warnings = warnings ?? new Dictionary<string, ScWarning>(),
        };

    private static ScActor Actor(float radiation = 0) =>
        new(new ScGauge(80, 100), new ScGauge(10, 100), new ScGauge(50, 100), new ScGauge(70, 100),
            new ScGauge(36.6f, 100), 70, 1, "OnFoot", "", "", 0, 20, true)
        { Radiation = radiation };

    private static ScTelemetrySnapshot Snap(ScVehicle? vehicle, ScActor? actor, ScWeapons? weapons = null) =>
        new(vehicle, actor, [], 10, T0) { Weapons = weapons };

    private static StarCitizenSession Session()
    {
        var s = new StarCitizenSession();
        s.Apply(new LocationChanged(T0, "RR_P3_LEO"));
        s.Apply(new JurisdictionEntered(T0, "Crusader"));
        s.Apply(new ArmisticeChanged(T0, true));
        s.Apply(new ContractUpdated(T0, ContractChange.Accepted, "Deliver cargo", "m1"));
        s.Apply(new ContractUpdated(T0, ContractChange.Accepted, "Bounty", "m2"));
        return s;
    }

    private static OverlayPanelRow Row(OverlayPanel panel, string text)
        => Assert.Single(panel.Rows, r => r.Text == text);

    [Fact]
    public void In_a_ship_shows_hull_shields_fuel_speed_mode_and_countermeasures()
    {
        var panel = ScOverlayContent.BuildPanel(Snap(Ship(), Actor(), new ScWeapons("Group 1", [], 8, 0)), Session());

        Assert.Equal("STAR CITIZEN · CUTLASS BLACK", panel.Title);
        var hull = Row(panel, "HULL");
        Assert.Equal(0.9, hull.Fraction!.Value, 3);
        Assert.Equal("90%", hull.Value);
        Assert.Equal(OverlayEmphasis.Good, hull.Emphasis);
        Assert.Equal(OverlayEmphasis.Good, Row(panel, "SHIELDS").Emphasis);
        Assert.Equal(OverlayEmphasis.Good, Row(panel, "H2").Emphasis); // 50% hydrogen
        Assert.Equal(OverlayEmphasis.Bad, Row(panel, "QT").Emphasis); // 10% quantum fuel
        Row(panel, "212 m/s · NAV");
        Assert.Equal(OverlayEmphasis.Warning, Row(panel, "Decoys 8 · Noise 0").Emphasis); // one ran out
        // On-foot vitals are not shown while flying.
        Assert.DoesNotContain(panel.Rows, r => r.Text == "HEALTH");
    }

    [Fact]
    public void A_ship_without_shields_has_no_shield_gauge()
    {
        var panel = ScOverlayContent.BuildPanel(Snap(Ship(shields: null), null), null);
        Assert.DoesNotContain(panel.Rows, r => r.Text == "SHIELDS");
    }

    [Fact]
    public void Major_warning_lights_are_emphasised_apart_from_minor_ones()
    {
        var warnings = new Dictionary<string, ScWarning>
        {
            ["MISL"] = ScWarning.MajorFlashing,
            ["HIT"] = ScWarning.Major,
            ["COOL"] = ScWarning.Minor,
            ["QDRV"] = ScWarning.MinorFlashing,
        };
        var panel = ScOverlayContent.BuildPanel(Snap(Ship(warnings: warnings), null), null);

        Assert.Equal(OverlayEmphasis.Bad, Row(panel, "▲ HIT  MISL").Emphasis);
        Assert.Equal(OverlayEmphasis.Warning, Row(panel, "△ COOL  QDRV").Emphasis);
        Assert.True(panel.Rows.ToList().FindIndex(r => r.Text.StartsWith('▲'))
            < panel.Rows.ToList().FindIndex(r => r.Text.StartsWith('△')));
    }

    [Fact]
    public void No_warning_lights_no_warning_rows()
    {
        var panel = ScOverlayContent.BuildPanel(Snap(Ship(), null), null);
        Assert.DoesNotContain(panel.Rows, r => r.Text.StartsWith('▲') || r.Text.StartsWith('△'));
    }

    [Fact]
    public void On_foot_shows_vitals_temperature_and_radiation_only_when_present()
    {
        var panel = ScOverlayContent.BuildPanel(Snap(null, Actor()), Session());

        Assert.Equal(ScOverlayContent.Title, panel.Title);
        Assert.Equal(OverlayEmphasis.Good, Row(panel, "HEALTH").Emphasis);
        Assert.Equal(OverlayEmphasis.Bad, Row(panel, "O2").Emphasis); // 10%
        Assert.Equal("50%", Row(panel, "HUNGER").Value);
        Assert.Equal("70%", Row(panel, "THIRST").Value);
        Row(panel, "Body 36.6 °C");
        Assert.DoesNotContain(panel.Rows, r => r.Text.StartsWith("Radiation", StringComparison.Ordinal));
        Assert.DoesNotContain(panel.Rows, r => r.Text == "HULL");

        var irradiated = ScOverlayContent.BuildPanel(Snap(null, Actor(radiation: 0.25f)), null);
        Assert.Equal(OverlayEmphasis.Warning, Row(irradiated, "Radiation 0.25").Emphasis);
    }

    [Fact]
    public void Whereabouts_and_contract_count_are_always_shown()
    {
        var panel = ScOverlayContent.BuildPanel(Snap(null, Actor()), Session());

        Row(panel, "RR P3 LEO");
        Assert.Equal(OverlayEmphasis.Good, Row(panel, "Crusader · Armistice").Emphasis);
        Row(panel, "2 active contracts");

        var empty = ScOverlayContent.BuildPanel(null, new StarCitizenSession());
        Row(empty, "Waiting for telemetry");
        Row(empty, "0 active contracts");
    }

    [Fact]
    public void A_quantum_destination_is_shown_after_the_location()
    {
        var s = Session();
        s.Apply(new QuantumTargetSelected(T0, "Stanton_ArcCorp", null));
        Row(ScOverlayContent.BuildPanel(null, s), "RR P3 LEO → Stanton ArcCorp");
    }

    [Fact]
    public void Alerts_come_first_and_are_drawn_as_alerts()
    {
        var panel = ScOverlayContent.BuildPanel(Snap(Ship(), null), Session(), ["Missile lock", "  "]);
        Assert.Equal(new OverlayPanelRow("Missile lock", OverlayEmphasis.Alert), panel.Rows[0]);
        Assert.Single(panel.Rows, r => r.Emphasis == OverlayEmphasis.Alert);
    }

    [Fact]
    public void An_unchanged_snapshot_builds_the_same_content()
    {
        var a = ScOverlayContent.BuildPanel(Snap(Ship(), null), Session());
        var b = ScOverlayContent.BuildPanel(Snap(Ship(), null), Session());
        Assert.True(a.SameAs(b));
        Assert.False(a.SameAs(ScOverlayContent.BuildPanel(Snap(Ship(health: 0.2f), null), Session())));
        Assert.False(a.SameAs(new OverlayPanel(ScOverlayContent.Title, [])));
    }

    [Fact]
    public void Odd_telemetry_values_do_not_break_the_panel()
    {
        var panel = ScOverlayContent.BuildPanel(Snap(Ship(health: float.NaN, h2: 3f), null), null);
        Assert.Equal("0%", Row(panel, "HULL").Value);
        Assert.Equal("100%", Row(panel, "H2").Value);
    }

    [Fact]
    public void Alerts_expire_after_their_lifetime()
    {
        var clock = new ManualClock(T0);
        var alerts = new ScOverlayAlerts(clock);
        Assert.Equal(TimeSpan.FromSeconds(8), alerts.Lifetime);

        alerts.Add("Shields down");
        clock.Advance(TimeSpan.FromSeconds(5));
        alerts.Add("Missile lock");
        Assert.Equal(["Missile lock", "Shields down"], alerts.Current()); // newest first

        clock.Advance(TimeSpan.FromSeconds(3)); // 8 s after the first
        Assert.Equal(["Missile lock"], alerts.Current());

        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Empty(alerts.Current());
    }

    [Fact]
    public void A_repeated_alert_restarts_its_time_and_blank_ones_are_ignored()
    {
        var clock = new ManualClock(T0);
        var alerts = new ScOverlayAlerts(clock);
        alerts.Add("Low fuel");
        clock.Advance(TimeSpan.FromSeconds(6));
        alerts.Add("Low fuel");
        alerts.Add("   ");
        clock.Advance(TimeSpan.FromSeconds(6));
        Assert.Equal(["Low fuel"], alerts.Current());
    }

    [Fact]
    public void Only_the_newest_alerts_are_kept()
    {
        var alerts = new ScOverlayAlerts(new ManualClock(T0));
        for (var i = 1; i <= ScOverlayAlerts.MaxLines + 2; i++) alerts.Add($"Alert {i}");
        var current = alerts.Current();
        Assert.Equal(ScOverlayAlerts.MaxLines, current.Count);
        Assert.Equal($"Alert {ScOverlayAlerts.MaxLines + 2}", current[0]);
    }

    [Fact]
    public void Star_citizen_or_OrbitOS_in_front_shows_the_overlay_and_another_game_does_not()
    {
        var sc = ScOverlayContent.GameProcessNames;
        Assert.True(OverlayFocusRule.ShouldShow(true, true, "StarCitizen.exe", "OrbitOS", sc));
        Assert.True(OverlayFocusRule.ShouldShow(true, true, "OrbitOS", "OrbitOS", sc));
        Assert.False(OverlayFocusRule.ShouldShow(true, true, "EliteDangerous64", "OrbitOS", sc));
        Assert.True(OverlayFocusRule.ShouldShow(true, false, "EliteDangerous64", "OrbitOS", sc)); // not only in front
        Assert.False(OverlayFocusRule.ShouldShow(false, false, "StarCitizen", "OrbitOS", sc));    // switched off
    }

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public void Advance(TimeSpan by) => _now += by;
        public override DateTimeOffset GetUtcNow() => _now;
    }

    [Fact]
    public void Running_figures_give_no_cue_but_low_gauges_lights_and_places_do()
    {
        var calm = ScOverlayContent.BuildPanel(Snap(Ship(qt: 0.9f), null), null);
        Assert.Equal(["vehicle:DRAK_Cutlass_Black"], calm.Cues);
        Assert.False(calm.HasAlert);

        var warnings = new Dictionary<string, ScWarning> { ["MISL"] = ScWarning.Major };
        var trouble = ScOverlayContent.BuildPanel(Snap(Ship(health: 0.1f, warnings: warnings), null), Session(), ["Missile!"]);
        Assert.Contains("HULL:low", trouble.Cues);
        Assert.Contains("HULL:critical", trouble.Cues);
        Assert.Contains("major:MISL", trouble.Cues);
        Assert.Contains("location:RR_P3_LEO", trouble.Cues);
        Assert.True(trouble.HasAlert);
    }

    [Fact]
    public void Shields_the_ship_switched_off_itself_give_no_cue()
    {
        var flying = Ship(shields: 0) with { MasterMode = "SCM" };
        Assert.Contains("SHIELDS:critical", ScOverlayContent.BuildPanel(Snap(flying, null), null).Cues);
        Assert.DoesNotContain("SHIELDS:critical", ScOverlayContent.BuildPanel(Snap(flying with { IsLanded = true }, null), null).Cues);
    }
}
