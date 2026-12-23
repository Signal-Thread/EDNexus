using CommunityToolkit.Mvvm.ComponentModel;
using Nexus.UI.Dashboard;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.ViewModels;

// What the alerts light up: the card frames, the chip in the window header and the dials. The dials' fractions are
// filled with the other telemetry in ShowTelemetry.
public sealed partial class StarCitizenViewModel
{
    /// <summary>The most urgent alert, for the chip in the window header; empty for none.</summary>
    [ObservableProperty] private string _alertText = "";

    /// <summary>Whether the alerts turn every frame red.</summary>
    [ObservableProperty] private bool _isAlertCritical;

    /// <summary>How the alert banner's own frame is lit.</summary>
    [ObservableProperty] private CardAlert _alertLevel;

    [ObservableProperty] private double? _healthFraction;
    [ObservableProperty] private double? _oxygenFraction;
    [ObservableProperty] private double? _hungerFraction;
    [ObservableProperty] private double? _thirstFraction;
    [ObservableProperty] private double? _hullFraction;
    [ObservableProperty] private double? _shieldFraction;
    [ObservableProperty] private double? _hydrogenFraction;
    [ObservableProperty] private double? _quantumFuelFraction;

    [ObservableProperty] private bool _healthAlert;
    [ObservableProperty] private bool _oxygenAlert;
    [ObservableProperty] private bool _hungerAlert;
    [ObservableProperty] private bool _thirstAlert;
    [ObservableProperty] private bool _hullAlert;
    [ObservableProperty] private bool _shieldAlert;
    [ObservableProperty] private bool _hydrogenAlert;
    [ObservableProperty] private bool _quantumFuelAlert;

    /// <summary>The card an alert is about, or null when it is about none.</summary>
    internal static string? CardFor(ScAlertKind kind) => kind switch
    {
        ScAlertKind.HullLow or ScAlertKind.ShieldsDown or ScAlertKind.MissileWarning or ScAlertKind.HitWarning
            or ScAlertKind.CountermeasuresLow => "sc.status",
        ScAlertKind.HydrogenLow or ScAlertKind.QuantumFuelLow or ScAlertKind.QuantumFuelLowForJump
            or ScAlertKind.CollisionWarning => "sc.flight",
        ScAlertKind.HealthLow or ScAlertKind.OxygenLow or ScAlertKind.Hungry or ScAlertKind.Thirsty or ScAlertKind.Downed
            or ScAlertKind.BodyTooHot or ScAlertKind.BodyTooCold or ScAlertKind.AirNotBreathable or ScAlertKind.PressureLow
            or ScAlertKind.RadiationHigh or ScAlertKind.Intoxicated or ScAlertKind.Overdosed => "sc.vitals",
        ScAlertKind.CrimeStatRaised => "sc.health",
        _ => null,
    };

    /// <summary>
    /// Whether an alert turns every frame red. Fewer than are <see cref="ScAlert.Critical"/>, which decides how one is
    /// spoken: being on suit oxygen is worth saying once, but lasts for the whole of a normal walk outside. Nor do shields
    /// that are down on a <paramref name="parked"/> ship (landed or powered off), where they may simply be switched off.
    /// </summary>
    internal static bool LightsEveryFrame(ScAlertKind kind, bool parked = false)
        => !(parked && kind == ScAlertKind.ShieldsDown) && kind is ScAlertKind.HealthLow or ScAlertKind.OxygenLow
        or ScAlertKind.Downed or ScAlertKind.Overdosed or ScAlertKind.HullLow or ScAlertKind.ShieldsDown
        or ScAlertKind.MissileWarning or ScAlertKind.HitWarning or ScAlertKind.CollisionWarning;

    private void LightFrames(IReadOnlyList<ScAlert> active, bool parked)
    {
        AlertLevel = CardAlerts.Apply(_allCards, [.. active.Select(a => (CardFor(a.Kind), LightsEveryFrame(a.Kind, parked)))]);
        IsAlertCritical = AlertLevel == CardAlert.Critical;
        AlertText = active.OrderByDescending(a => LightsEveryFrame(a.Kind, parked)).ThenByDescending(a => a.Critical)
            .FirstOrDefault()?.Text.ToUpper(System.Globalization.CultureInfo.CurrentCulture) ?? "";

        var kinds = active.Select(a => a.Kind).ToHashSet();
        HealthAlert = kinds.Contains(ScAlertKind.HealthLow);
        OxygenAlert = kinds.Contains(ScAlertKind.OxygenLow);
        HungerAlert = kinds.Contains(ScAlertKind.Hungry);
        ThirstAlert = kinds.Contains(ScAlertKind.Thirsty);
        HullAlert = kinds.Contains(ScAlertKind.HullLow);
        ShieldAlert = kinds.Contains(ScAlertKind.ShieldsDown);
        HydrogenAlert = kinds.Contains(ScAlertKind.HydrogenLow);
        QuantumFuelAlert = kinds.Contains(ScAlertKind.QuantumFuelLow) || kinds.Contains(ScAlertKind.QuantumFuelLowForJump);
    }
}
