namespace StarCitizen.Telemetry;

/// <summary>A condition worth telling the player about, read from the telemetry stream.</summary>
public enum ScAlertKind
{
    /// <summary>Character health is low.</summary>
    HealthLow,
    /// <summary>Suit or ambient oxygen is running low.</summary>
    OxygenLow,
    /// <summary>The character needs to eat.</summary>
    Hungry,
    /// <summary>The character needs to drink.</summary>
    Thirsty,
    /// <summary>Body temperature is above the safe band.</summary>
    BodyTooHot,
    /// <summary>Body temperature is below the safe band.</summary>
    BodyTooCold,
    /// <summary>The air around the character just stopped being breathable.</summary>
    AirNotBreathable,
    /// <summary>The character was downed.</summary>
    Downed,
    /// <summary>The vehicle's hull is badly damaged.</summary>
    HullLow,
    /// <summary>The vehicle's shields have collapsed.</summary>
    ShieldsDown,
    /// <summary>The vehicle is low on hydrogen.</summary>
    HydrogenLow,
    /// <summary>The vehicle is low on quantum fuel.</summary>
    QuantumFuelLow,
    /// <summary>A quantum destination is selected while quantum fuel is below the jump reserve.</summary>
    QuantumFuelLowForJump,
    /// <summary>The cockpit's missile warning light (MISL) went to a major state: a missile is locked or inbound.</summary>
    MissileWarning,
    /// <summary>Quantum travel ended at its destination (a one-off notice).</summary>
    QuantumArrived,
    /// <summary>An objective of the tracked contract was completed (a one-off notice).</summary>
    ContractObjectiveDone,
    /// <summary>The tracked contract has five minutes left (a one-off notice).</summary>
    ContractFiveMinutes,
    /// <summary>The tracked contract has one minute left (a one-off notice).</summary>
    ContractOneMinute,
    /// <summary>The player has a CrimeStat in the current jurisdiction; raised again when it rises.</summary>
    CrimeStatRaised,
    /// <summary>The CrimeStat went back to zero in the same jurisdiction (a one-off notice).</summary>
    CrimeStatCleared,
    /// <summary>The player entered an armistice zone (a one-off notice).</summary>
    ArmisticeEntered,
    /// <summary>The player left an armistice zone (a one-off notice).</summary>
    ArmisticeLeft,
}

/// <summary>One raised alert: what it is, a sentence to show or speak, and whether it is urgent.</summary>
public sealed record ScAlert(ScAlertKind Kind, string Text, bool Critical);

/// <summary>
/// The levels at which <see cref="ScAlertMonitor"/> raises each alert. Fractions are 0..1, temperatures °C.
/// An alert clears once its value is back past the level by <see cref="Hysteresis"/>, so a reading that
/// hovers at the line does not raise it again and again.
/// </summary>
public sealed record ScAlertThresholds
{
    /// <summary>Health fraction below which <see cref="ScAlertKind.HealthLow"/> is raised.</summary>
    public double Health { get; init; } = 0.30;
    /// <summary>Oxygen fraction below which <see cref="ScAlertKind.OxygenLow"/> is raised.</summary>
    public double Oxygen { get; init; } = 0.25;
    /// <summary>Hunger-bar fraction below which <see cref="ScAlertKind.Hungry"/> is raised (full bar = fed).</summary>
    public double Hunger { get; init; } = 0.20;
    /// <summary>Thirst-bar fraction below which <see cref="ScAlertKind.Thirsty"/> is raised (full bar = hydrated).</summary>
    public double Thirst { get; init; } = 0.20;
    /// <summary>Body temperature (°C) above which <see cref="ScAlertKind.BodyTooHot"/> is raised.</summary>
    public double BodyHot { get; init; } = 38.5;
    /// <summary>Body temperature (°C) below which <see cref="ScAlertKind.BodyTooCold"/> is raised.</summary>
    public double BodyCold { get; init; } = 35.0;
    /// <summary>Hull fraction below which <see cref="ScAlertKind.HullLow"/> is raised.</summary>
    public double Hull { get; init; } = 0.30;
    /// <summary>Hydrogen fraction below which <see cref="ScAlertKind.HydrogenLow"/> is raised.</summary>
    public double Hydrogen { get; init; } = 0.15;
    /// <summary>Quantum fuel fraction below which <see cref="ScAlertKind.QuantumFuelLow"/> is raised.</summary>
    public double QuantumFuel { get; init; } = 0.15;
    /// <summary>Quantum fuel fraction a selected jump should have at least (<see cref="ScAlertKind.QuantumFuelLowForJump"/>).</summary>
    public double QuantumJumpReserve { get; init; } = 0.35;
    /// <summary>How far a value must recover past its level (fraction, or °C for temperatures) before the alert re-arms.</summary>
    public double Hysteresis { get; init; } = 0.05;
}

/// <summary>
/// Watches telemetry snapshots and raises <see cref="ScAlert"/>s on the edge: once when a condition starts,
/// not on every frame while it lasts. <see cref="Active"/> lists the conditions that hold right now.
/// Not thread-safe; call from one thread. Pure logic, no I/O: the caller decides how to show or speak them.
/// </summary>
/// <remarks>
/// The hunger/thirst bars are read as "full = fine" and body temperature as °C, which is how the game's
/// own HUD presents them; the stream's documentation does not say so explicitly.
/// </remarks>
public sealed partial class ScAlertMonitor
{
    private readonly Dictionary<ScAlertKind, ScAlert> _active = new();
    private long _eventsSeen = -1;
    private bool _sawBreathable;
    private bool _shieldsWereUp;
    private string? _jumpWarnedFor;

    /// <summary>Creates a monitor with the given levels, or the defaults.</summary>
    public ScAlertMonitor(ScAlertThresholds? thresholds = null) => Thresholds = thresholds ?? new ScAlertThresholds();

    /// <summary>The levels in use.</summary>
    public ScAlertThresholds Thresholds { get; }

    /// <summary>Conditions that hold as of the last <see cref="Update"/>, in <see cref="ScAlertKind"/> order.</summary>
    public IReadOnlyList<ScAlert> Active => _active.OrderBy(kv => kv.Key).Select(kv => kv.Value).ToArray();

    /// <summary>Forgets everything (a new connection or game session).</summary>
    public void Reset()
    {
        _active.Clear();
        _eventsSeen = -1;
        _sawBreathable = false;
        _shieldsWereUp = false;
        _jumpWarnedFor = null;
        ResetJourney();
    }

    /// <summary>
    /// Takes the latest snapshot and returns the alerts that were raised by it, oldest condition first.
    /// <paramref name="pendingQuantumDestination"/> is the quantum destination selected and not yet reached
    /// (from Game.log), or null; the jump-reserve check warns once per destination. When the vehicle reports its
    /// quantum drive, the drive's own destination is used instead.
    /// </summary>
    public IReadOnlyList<ScAlert> Update(ScTelemetrySnapshot snapshot, string? pendingQuantumDestination = null)
    {
        var raised = new List<ScAlert>();
        if (snapshot.Game?.IsLoadingOrMenu == true)
        {
            // Loading screens and the front end report placeholder vitals; hold every alert as it is until in game.
            if (_eventsSeen >= 0) _eventsSeen = snapshot.EventCount;
            return raised;
        }
        var t = Thresholds;
        var h = t.Hysteresis;

        if (snapshot.Actor is { } a)
        {
            Low(ScAlertKind.HealthLow, a.Health?.Fraction, t.Health, h, "Health low", true, raised);
            Low(ScAlertKind.OxygenLow, a.Oxygen?.Fraction, t.Oxygen, h, "Oxygen low", true, raised);
            Low(ScAlertKind.Hungry, a.Hunger?.Fraction, t.Hunger, h, "You need to eat", false, raised);
            Low(ScAlertKind.Thirsty, a.Thirst?.Fraction, t.Thirst, h, "You need to drink", false, raised);
            if (a.BodyTemperature is { } bt && bt.Current != 0)
            {
                High(ScAlertKind.BodyTooHot, bt.Current, t.BodyHot, 0.5, "Body temperature high", raised);
                Low(ScAlertKind.BodyTooCold, bt.Current, t.BodyCold, 0.5, "Body temperature low", true, raised);
            }

            // Proto3 leaves a false bool out of the frame, so "not breathable" is indistinguishable from "not sent"
            // until the stream has said "breathable" once. Only a change from breathable to not counts.
            var outside = a.Locomotion is not ("Seated" or "");
            if (a.BreathableAtmosphere) { _sawBreathable = true; Clear(ScAlertKind.AirNotBreathable); }
            else if (_sawBreathable && outside) Raise(ScAlertKind.AirNotBreathable, "Air not breathable, on suit oxygen", true, raised);
            else if (!outside) Clear(ScAlertKind.AirNotBreathable);
        }

        if (snapshot.Vehicle is { } v)
        {
            Low(ScAlertKind.HullLow, v.Health, t.Hull, h, "Hull integrity low", true, raised);
            Low(ScAlertKind.HydrogenLow, v.HydrogenFuel, t.Hydrogen, h, "Hydrogen fuel low", false, raised);
            Low(ScAlertKind.QuantumFuelLow, v.QuantumFuel, t.QuantumFuel, h, "Quantum fuel low", false, raised);

            if (v.Shields is { } sh)
            {
                if (sh > 0.2) { _shieldsWereUp = true; Clear(ScAlertKind.ShieldsDown); }
                else if (sh <= 0.001 && _shieldsWereUp) { _shieldsWereUp = false; Raise(ScAlertKind.ShieldsDown, "Shields down", true, raised); }
            }

            if (v.Warnings.TryGetValue("MISL", out var misl) && misl is ScWarning.Major or ScWarning.MajorFlashing)
                Raise(ScAlertKind.MissileWarning, "Missile warning", true, raised);
            else Clear(ScAlertKind.MissileWarning);

            var destination = JumpDestination(v, pendingQuantumDestination);
            if (destination is not null && v.QuantumFuel < t.QuantumJumpReserve)
            {
                if (_jumpWarnedFor != destination)
                {
                    _jumpWarnedFor = destination;
                    _active.Remove(ScAlertKind.QuantumFuelLowForJump);
                    Raise(ScAlertKind.QuantumFuelLowForJump,
                        $"Quantum fuel at {v.QuantumFuel * 100:0} percent, check the route before you jump", true, raised);
                }
            }
            else if (destination is null)
            {
                _jumpWarnedFor = null;
                Clear(ScAlertKind.QuantumFuelLowForJump);
            }
        }
        else
        {
            foreach (var k in new[] { ScAlertKind.HullLow, ScAlertKind.HydrogenLow, ScAlertKind.QuantumFuelLow, ScAlertKind.ShieldsDown, ScAlertKind.QuantumFuelLowForJump, ScAlertKind.MissileWarning })
                Clear(k);
            _shieldsWereUp = false;
            _jumpWarnedFor = null;
        }

        // Downed is an event, not a level: raise it for each new one; it clears on respawn, or when health recovers.
        if (_eventsSeen >= 0)
        {
            foreach (var e in snapshot.EventsSince(_eventsSeen))
            {
                if (e.Kind == ScTelemetryEventKind.Downed) { _active.Remove(ScAlertKind.Downed); Raise(ScAlertKind.Downed, "You are downed", true, raised); }
                else if (e.Kind is ScTelemetryEventKind.Respawned or ScTelemetryEventKind.Spawned or ScTelemetryEventKind.Died) Clear(ScAlertKind.Downed);
            }
        }
        _eventsSeen = snapshot.EventCount;
        if (_active.ContainsKey(ScAlertKind.Downed) && snapshot.Actor?.Health?.Fraction is > 0.5) Clear(ScAlertKind.Downed);

        UpdateJourney(snapshot, raised);
        return raised;
    }

    private void Low(ScAlertKind kind, double? value, double level, double hysteresis, string text, bool critical, List<ScAlert> raised)
    {
        if (value is not { } v) return;
        if (v < level) Raise(kind, text, critical, raised);
        else if (v >= level + hysteresis) Clear(kind);
    }

    private void High(ScAlertKind kind, double value, double level, double hysteresis, string text, List<ScAlert> raised)
    {
        if (value > level) Raise(kind, text, true, raised);
        else if (value <= level - hysteresis) Clear(kind);
    }

    private void Raise(ScAlertKind kind, string text, bool critical, List<ScAlert> raised)
    {
        if (_active.ContainsKey(kind)) return;
        var alert = new ScAlert(kind, text, critical);
        _active[kind] = alert;
        raised.Add(alert);
    }

    private void Clear(ScAlertKind kind) => _active.Remove(kind);
}
