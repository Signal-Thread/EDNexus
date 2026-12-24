using CommunityToolkit.Mvvm.ComponentModel;
using Nexus.UI.Dashboard;
using OrbitOS.App.Resources;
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

    /// <summary>Failed reads of Game.log in a row before it counts as a problem: one can fail while the game writes.</summary>
    private const int LogFailuresBeforeAlert = 3;

    private int _logFailures;
    private volatile bool _hasLog;
    private IReadOnlyList<string> _feedProblems = [];

    /// <summary>
    /// What is wrong with the feeds, for the alerts. Neither the game not running nor a stream that stands still
    /// (loading, or alt-tabbed to look at this very window) is a problem; the status bar says so. A missing Game.log only
    /// is one while the game answers on the telemetry port, even if just to refuse: then it runs on this computer.
    /// </summary>
    internal static IReadOnlyList<string> FeedProblems(
        ScTelemetryStatus status, bool hasPassphrase, bool hasLog, bool logFailing)
    {
        var problems = new List<string>();
        if (status == ScTelemetryStatus.Unauthenticated)
            problems.Add(hasPassphrase ? StarCitizenStrings.ProblemPassphraseRefused : StarCitizenStrings.ProblemNeedsPassphrase);
        if (status == ScTelemetryStatus.NoPassphraseInGame) problems.Add(StarCitizenStrings.ProblemTelemetryOff);
        if (logFailing) problems.Add(StarCitizenStrings.ProblemGameLogUnreadable);
        else if (!hasLog && status is ScTelemetryStatus.Connected or ScTelemetryStatus.Unauthenticated
            or ScTelemetryStatus.NoPassphraseInGame) problems.Add(StarCitizenStrings.ProblemNoGameLog);
        return problems;
    }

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
    /// that are down while <paramref name="shieldsMayBeOff"/>: that is no emergency.
    /// </summary>
    internal static bool LightsEveryFrame(ScAlertKind kind, bool shieldsMayBeOff = false)
        => !(shieldsMayBeOff && kind == ScAlertKind.ShieldsDown) && kind is ScAlertKind.HealthLow or ScAlertKind.OxygenLow
        or ScAlertKind.Downed or ScAlertKind.Overdosed or ScAlertKind.HullLow or ScAlertKind.ShieldsDown
        or ScAlertKind.MissileWarning or ScAlertKind.HitWarning or ScAlertKind.CollisionWarning;

    /// <summary>
    /// Whether the ship may have switched its shields off itself: landed, powered down, or in NAV mode, which
    /// deactivates them (CIG's Master Modes guide).
    /// </summary>
    internal static bool ShieldsMayBeOff(ScVehicle? v)
        => v is { IsLanded: true } or { Powered: false } or { MasterModeKind: ScMasterMode.Navigation };

    /// <summary>How far up the header an alert goes: what is about to hit the ship before what is already wrong with it.</summary>
    private static int Urgency(ScAlert alert, bool shieldsMayBeOff) => alert.Kind switch
    {
        ScAlertKind.MissileWarning or ScAlertKind.CollisionWarning or ScAlertKind.HitWarning => 3,
        _ when LightsEveryFrame(alert.Kind, shieldsMayBeOff) => 2,
        _ => alert.Critical ? 1 : 0,
    };

    /// <summary>The alert the header shows, or null for none.</summary>
    internal static ScAlert? MostUrgent(IReadOnlyList<ScAlert> active, bool shieldsMayBeOff)
        => active.MaxBy(a => Urgency(a, shieldsMayBeOff));

    private void LightFrames(IReadOnlyList<ScAlert> active, bool shieldsMayBeOff)
    {
        AlertLevel = CardAlerts.Apply(_allCards, [.. active.Select(a => (CardFor(a.Kind), LightsEveryFrame(a.Kind, shieldsMayBeOff)))]);
        IsAlertCritical = AlertLevel == CardAlert.Critical;
        if (AlertLevel == CardAlert.None && _feedProblems.Count > 0) AlertLevel = CardAlert.Warning;
        AlertText = (MostUrgent(active, shieldsMayBeOff)?.Text ?? _feedProblems.FirstOrDefault())
            ?.ToUpper(System.Globalization.CultureInfo.CurrentCulture) ?? "";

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
