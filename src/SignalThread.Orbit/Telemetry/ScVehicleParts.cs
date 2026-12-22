namespace SignalThread.Orbit.Telemetry;

/// <summary>Quantum drive state (<c>VehicleQuantumTravel</c>), present when the vehicle has a quantum drive.</summary>
/// <param name="State">Off, idle, aligning, traveling or cooldown.</param>
/// <param name="SpoolRatio">Spool progress, 0..1.</param>
/// <param name="CalibrationRatio">Calibration progress toward the target, 0..1.</param>
/// <param name="Destination">The travel target; only set while aligning or traveling to a visible named location.</param>
/// <param name="EtaSeconds">Seconds to the planned arrival; only set while traveling.</param>
/// <param name="RemainingDistanceMeters">Distance left along the travel path, m; only set while traveling.</param>
public sealed record ScQuantumTravel(
    ScQuantumState State,
    float SpoolRatio,
    float CalibrationRatio,
    ScLocationName? Destination,
    float? EtaSeconds,
    double? RemainingDistanceMeters);

/// <summary>
/// The pilot's flight control settings (<c>VehicleFlightSettings</c>). The IFCS members are tri-states: see
/// <see cref="ScAvailability"/>.
/// </summary>
public sealed record ScFlightSettings
{
    /// <summary>Coupled flight (on) vs decoupled (off).</summary>
    public ScAvailability Coupled { get; init; }
    /// <summary>Enhanced Stick Precision.</summary>
    public ScAvailability Esp { get; init; }
    /// <summary>Gravity compensation.</summary>
    public ScAvailability GravityCompensation { get; init; }
    /// <summary>G-Safe.</summary>
    public ScAvailability GSafe { get; init; }
    /// <summary>Cruise control.</summary>
    public ScAvailability Cruise { get; init; }
    /// <summary>Speed limiter.</summary>
    public ScAvailability SpeedLimiter { get; init; }
    /// <summary>Proximity assist.</summary>
    public ScAvailability ProximityAssist { get; init; }
    /// <summary>Proximity assist while the landing gear is out.</summary>
    public ScAvailability ProximityAssistLanding { get; init; }
    /// <summary>Stability assist.</summary>
    public ScAvailability Stability { get; init; }
    /// <summary>IFCS core (rotational stabilisation and the other core functions).</summary>
    public ScAvailability Core { get; init; }
    /// <summary>Wind compensation.</summary>
    public ScAvailability WindCompensation { get; init; }
    /// <summary>Command behaviour (control surfaces hold the attitude).</summary>
    public ScAvailability CommandBehaviour { get; init; }
    /// <summary>Holding the spacebrake also engages the afterburner.</summary>
    public bool SpacebrakeEnablesBoost { get; init; }
    /// <summary>G-Safe is turned off while the afterburner is engaged.</summary>
    public bool GSafeDisabledByBoost { get; init; }
    /// <summary>Advanced HUD in SCM mode.</summary>
    public bool AdvancedHudScm { get; init; }
    /// <summary>Advanced HUD in NAV mode.</summary>
    public bool AdvancedHudNav { get; init; }
    /// <summary>Extra target and waypoint labels on the HUD.</summary>
    public bool AdvancedHudLabels { get; init; }
    /// <summary>Predicted flight path on the HUD (larger ships only).</summary>
    public bool CoursePrediction { get; init; }
    /// <summary>Night vision on the canopy and cockpit windows.</summary>
    public bool LightAmplification { get; init; }
}

/// <summary>Every light on the vehicle's warning panel (<c>VehicleAnnunciator</c>).</summary>
/// <param name="Power">PWR: power.</param>
/// <param name="Weapons">WPN: weapons.</param>
/// <param name="Thrusters">THR: thrusters.</param>
/// <param name="Shields">SHLD: shields.</param>
/// <param name="Cooling">COOL: cooling.</param>
/// <param name="QuantumDrive">QDRV: quantum drive.</param>
/// <param name="Radar">RADR: radar and sensors.</param>
/// <param name="Proximity">PROX: proximity alert.</param>
/// <param name="Hit">HIT: incoming projectile hit.</param>
/// <param name="Missile">MISL: incoming missile.</param>
public sealed record ScAnnunciators(
    ScAnnunciatorState Power,
    ScAnnunciatorState Weapons,
    ScAnnunciatorState Thrusters,
    ScAnnunciatorState Shields,
    ScAnnunciatorState Cooling,
    ScAnnunciatorState QuantumDrive,
    ScAnnunciatorState Radar,
    ScAnnunciatorState Proximity,
    ScAnnunciatorState Hit,
    ScAnnunciatorState Missile)
{
    /// <summary>Each light by its panel label (PWR, WPN, THR, SHLD, COOL, QDRV, RADR, PROX, HIT, MISL), in panel order.</summary>
    public IReadOnlyList<(string Label, ScAnnunciatorState State)> All =>
    [
        ("PWR", Power), ("WPN", Weapons), ("THR", Thrusters), ("SHLD", Shields), ("COOL", Cooling),
        ("QDRV", QuantumDrive), ("RADR", Radar), ("PROX", Proximity), ("HIT", Hit), ("MISL", Missile),
    ];
}

/// <summary>Afterburner state (<c>VehicleThrusterBoost</c>).</summary>
/// <param name="Engaged">The pilot is engaging the afterburner.</param>
/// <param name="Output">Current thrust output, 0..1.</param>
/// <param name="Reserves">Remaining boost reserves, 0..1.</param>
/// <param name="Critical">Reserves below the critical threshold: boost auto-disengages until replenished.</param>
public sealed record ScBoost(bool Engaged, float Output, float Reserves, bool Critical);

/// <summary>The vehicle's doors (<c>VehicleDoorState</c>).</summary>
/// <param name="Open">Open or closed.</param>
/// <param name="Lock">Locked or unlocked.</param>
public sealed record ScDoors(ScDoorOpenState Open, ScDoorLockState Lock);
