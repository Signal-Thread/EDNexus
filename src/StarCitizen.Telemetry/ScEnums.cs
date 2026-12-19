namespace StarCitizen.Telemetry;

// Typed mirrors of the official sc.game.telemetry.v1 enums. Every enum has Unknown = 0: the proto's
// *_UNSPECIFIED member, and any ordinal a newer game build adds that this library does not know yet,
// read as Unknown rather than as a guess.

/// <summary>Coarse game session state (<c>GameFrame.state</c>).</summary>
public enum ScGameState
{
    /// <summary>Not reported (or a pre-5.0 build, which has no game frame).</summary>
    Unknown,
    /// <summary>Main menu, or no game session running.</summary>
    FrontEnd,
    /// <summary>Loading screen or level load in progress.</summary>
    Loading,
    /// <summary>Level loaded and running.</summary>
    InGame,
}

/// <summary>How the player's character is moving (<c>ActorState.locomotion</c>).</summary>
public enum ScLocomotion
{
    /// <summary>Not reported.</summary>
    Unknown,
    /// <summary>Walking or running on a surface.</summary>
    OnFoot,
    /// <summary>Floating in zero-G (extravehicular activity).</summary>
    Eva,
    /// <summary>Seated in a vehicle, turret or other seat.</summary>
    Seated,
}

/// <summary>The player's role in a vehicle crew (<c>ActorState.crew_role</c>); only set when seated.</summary>
public enum ScCrewRole
{
    /// <summary>Not reported, or not seated.</summary>
    Unknown,
    /// <summary>Pilot, driver or helmsman.</summary>
    Pilot,
    /// <summary>Manned turret gunner.</summary>
    Gunner,
    /// <summary>Any other crew station (co-pilot, engineer, remote operator...).</summary>
    Crew,
}

/// <summary>Operator mode of the seat the player occupies (<c>ActorState.operator_mode</c>); only set when seated.</summary>
public enum ScOperatorMode
{
    /// <summary>A mode this library does not know.</summary>
    Unknown,
    /// <summary>The seat is powered but no mode is selected.</summary>
    Inactive,
    /// <summary>Navigation (flight) mode.</summary>
    Flight,
    /// <summary>Gunnery mode.</summary>
    Combat,
    /// <summary>Turret control.</summary>
    Turret,
    /// <summary>Missile operator mode.</summary>
    Missile,
    /// <summary>Scanning mode.</summary>
    Scanning,
    /// <summary>Mining mode.</summary>
    Mining,
    /// <summary>Quantum travel navigation mode.</summary>
    QuantumNavigation,
    /// <summary>Refuelling mode.</summary>
    Refuel,
    /// <summary>Salvage mode.</summary>
    Salvage,
}

/// <summary>Quantum drive state, reduced to what the HUD shows (<c>VehicleQuantumTravel.state</c>).</summary>
public enum ScQuantumState
{
    /// <summary>Not reported.</summary>
    Unknown,
    /// <summary>The drive is powered off.</summary>
    Off,
    /// <summary>The drive is ready; no travel in progress.</summary>
    Idle,
    /// <summary>Spooling and calibrating toward a target.</summary>
    Aligning,
    /// <summary>Travel in progress, from ramp-up to arrival.</summary>
    Traveling,
    /// <summary>The drive is cooling down after a travel.</summary>
    Cooldown,
}

/// <summary>Deployment state of a mechanical vehicle component: landing gear, VTOL, transformation.</summary>
public enum ScDeployment
{
    /// <summary>Not reported.</summary>
    Unknown,
    /// <summary>Retracted.</summary>
    Retracted,
    /// <summary>Deploying.</summary>
    Deploying,
    /// <summary>Deployed.</summary>
    Deployed,
    /// <summary>Retracting.</summary>
    Retracting,
}

/// <summary>Classification of a vehicle (<c>VehicleState.type</c>).</summary>
public enum ScVehicleType
{
    /// <summary>Not reported.</summary>
    Unknown,
    /// <summary>A spaceship.</summary>
    Spaceship,
    /// <summary>A ground vehicle.</summary>
    Ground,
    /// <summary>A gravlev (hover) vehicle.</summary>
    Gravlev,
    /// <summary>A boat.</summary>
    Boat,
}

/// <summary>A ship's master mode (<c>VehicleMasterModeState.mode</c>).</summary>
public enum ScMasterMode
{
    /// <summary>Not reported.</summary>
    Unknown,
    /// <summary>Navigation (NAV) mode.</summary>
    Navigation,
    /// <summary>Space Combat Manoeuvring (SCM) mode.</summary>
    Scm,
    /// <summary>Stealth mode.</summary>
    Stealth,
}

/// <summary>One light on the vehicle's warning panel (<c>VehicleAnnunciator</c>).</summary>
public enum ScAnnunciatorState
{
    /// <summary>Not reported.</summary>
    Unknown,
    /// <summary>The system is operating normally.</summary>
    Nominal,
    /// <summary>The system is powered off.</summary>
    Off,
    /// <summary>Minor issue, indicator flashing.</summary>
    MinorFlashing,
    /// <summary>Minor issue, indicator steady.</summary>
    MinorOn,
    /// <summary>Major issue, indicator flashing.</summary>
    MajorFlashing,
    /// <summary>Major issue, indicator steady.</summary>
    MajorOn,
}

/// <summary>
/// A flight setting's tri-state (<c>Availability { enabled, active }</c>): <see cref="NotInstalled"/> when the
/// pilot cannot toggle it (enabled = false, or not sent), else <see cref="Off"/> or <see cref="On"/>.
/// </summary>
public enum ScAvailability
{
    /// <summary>The system is not installed or cannot be toggled.</summary>
    NotInstalled,
    /// <summary>Installed, currently not in effect.</summary>
    Off,
    /// <summary>Installed and currently in effect.</summary>
    On,
}

/// <summary>Whether the vehicle's doors are open (<c>VehicleDoorState.open_state</c>).</summary>
public enum ScDoorOpenState
{
    /// <summary>Not reported.</summary>
    Unknown,
    /// <summary>Opened.</summary>
    Open,
    /// <summary>Closed.</summary>
    Closed,
}

/// <summary>Whether the vehicle's doors are locked (<c>VehicleDoorState.lock_state</c>).</summary>
public enum ScDoorLockState
{
    /// <summary>Not reported.</summary>
    Unknown,
    /// <summary>Unlocked.</summary>
    Unlocked,
    /// <summary>Locked.</summary>
    Locked,
}

/// <summary>Drug intoxication level (<c>ActorVitals.intoxication_level</c>, 0..3, clamped).</summary>
public enum ScIntoxication
{
    /// <summary>Sober (also what an unreported level reads as).</summary>
    Sober,
    /// <summary>Mildly intoxicated.</summary>
    Mild,
    /// <summary>Intoxicated.</summary>
    Intoxicated,
    /// <summary>Overdosed.</summary>
    Overdosed,
}
