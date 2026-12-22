namespace SignalThread.Orbit.Telemetry;

/// <summary>A 0..max reading (health, oxygen, hunger...). <see cref="Fraction"/> is 0..1, or null when max is 0.</summary>
public readonly record struct ScGauge(float Current, float Max)
{
    /// <summary>Current / Max, clamped to 0..1; null when the game sent no max.</summary>
    public double? Fraction => Max > 0 ? Math.Clamp(Current / Max, 0, 1) : null;
}

/// <summary>
/// Which of the vehicle's power groups are switched on, as the telemetry reports them. Every member is
/// false when the frame carried no power state at all; see <see cref="ScVehicle.PowerGroups"/>.
/// </summary>
public sealed record ScPowerGroups(
    bool Powerplants,
    bool Engines,
    bool Weapons,
    bool Coolers,
    bool LifeSupport,
    bool GravityGenerators,
    bool Sensors,
    bool ShieldGenerators,
    bool ShieldEmitters)
{
    /// <summary>The groups that are off, by display name, in the order the game lists them.</summary>
    public IReadOnlyList<string> Off()
    {
        var off = new List<string>(9);
        if (!Powerplants) off.Add("Power plants");
        if (!Engines) off.Add("Engines");
        if (!Weapons) off.Add("Weapons");
        if (!Coolers) off.Add("Coolers");
        if (!LifeSupport) off.Add("Life support");
        if (!GravityGenerators) off.Add("Gravity");
        if (!Sensors) off.Add("Sensors");
        if (!ShieldGenerators) off.Add("Shield generators");
        if (!ShieldEmitters) off.Add("Shield emitters");
        return off;
    }
}

/// <summary>The ship or vehicle the player is in, as the last telemetry frame described it.</summary>
/// <remarks>
/// Units follow the official schema: levels (hull, shields, fuels, boost) are 0..1 fractions, speeds m/s
/// (the in-game HUD shows km/h: <see cref="SpeedKmh"/>), distances and altitudes m. <see cref="Health"/>,
/// <see cref="HydrogenFuel"/>, <see cref="QuantumFuel"/>, <see cref="Altitude"/> and <see cref="RadarAltitude"/>
/// are null when the game did not send them (no health source, no flight data, no quantum fuel tank, in space).
/// Text members are "" when unknown.
/// </remarks>
/// <param name="Name">Localised display name; falls back to the class name in game.</param>
/// <param name="ClassName">Internal class name, e.g. "RSI_Aurora_MR".</param>
/// <param name="Manufacturer">Localised manufacturer, or "".</param>
/// <param name="Type">Vehicle type as display text ("Spaceship", "Ground"...); see <see cref="VehicleType"/>.</param>
/// <param name="Health">Overall health 0..1 (1 = undamaged), or null when the game has no health source for it.</param>
/// <param name="Shields">Overall shield level 0..1, or null without a shield controller.</param>
/// <param name="Speed">Speed, m/s.</param>
/// <param name="HydrogenFuel">Hydrogen fuel 0..1, or null when the frame carried no flight instruments.</param>
/// <param name="QuantumFuel">Quantum fuel 0..1, or null when the vehicle has no quantum fuel capacity.</param>
/// <param name="Altitude">Altitude above sea level, m; null away from a planet (in space), including the field catalog's "space" sentinel (non-finite or 1,000,000 m and beyond).</param>
/// <param name="IsLanded">Resting on a surface.</param>
/// <param name="Gear">Landing gear as display text ("Deployed"...), or null when not sent; see <see cref="GearState"/>.</param>
/// <param name="MasterMode">"NAV"/"SCM"/"Stealth" style text, or null; see <see cref="MasterModeKind"/>.</param>
/// <param name="MasterModeSpooled">False while still spooling into the master mode; null without master modes.</param>
/// <param name="Powered">Power plants on; null when no power state was sent.</param>
/// <param name="LightsOn">External lights on.</param>
public sealed record ScVehicle(
    string Name,
    string ClassName,
    string Manufacturer,
    string Type,
    float? Health,
    float? Shields,
    float Speed,
    float? HydrogenFuel,
    float? QuantumFuel,
    float? Altitude,
    bool IsLanded,
    string? Gear,
    string? MasterMode,
    bool? MasterModeSpooled,
    bool? Powered,
    bool LightsOn)
{
    /// <summary>Cockpit warning lights that are not nominal/off, by short name (PWR, WPN, THR, SHLD, COOL, QDRV, RADR, PROX, HIT, MISL) → state.</summary>
    public IReadOnlyDictionary<string, ScWarning> Warnings { get; init; } = new Dictionary<string, ScWarning>();
    /// <summary>Every warning light including nominal/off ones, or null when the vehicle sent no warning panel.</summary>
    public ScAnnunciators? Annunciators { get; init; }
    /// <summary>Systems the power state reports as off (engines, shields, ...); empty when all on or unknown.</summary>
    public IReadOnlyList<string> UnpoweredSystems { get; init; } = [];
    /// <summary>Flight assists currently active (Coupled, G-safe, ...).</summary>
    public IReadOnlyList<string> ActiveAssists { get; init; } = [];
    /// <summary>Every flight setting with its tri-state, or null when the frame carried no settings.</summary>
    public ScFlightSettings? FlightSettings { get; init; }
    /// <summary>Boost reserve 0..1, or null when not reported. Same as <see cref="Boost"/>.Reserves.</summary>
    public float? BoostReserve { get; init; }
    /// <summary>Afterburner state, or null when not reported.</summary>
    public ScBoost? Boost { get; init; }
    /// <summary>Compass heading in degrees (0..360), as the flight instruments report it.</summary>
    public float Heading { get; init; }
    /// <summary>Per-group power state, or null when the frame carried none.</summary>
    public ScPowerGroups? PowerGroups { get; init; }
    /// <summary>Vertical speed, m/s.</summary>
    public float VerticalSpeed { get; init; }
    /// <summary>
    /// Altitude above the terrain directly below, m; null in space or when the frame carried no flight instruments
    /// (a non-finite value or one at or beyond 1,000,000 m is the field catalog's "space" sentinel).
    /// </summary>
    public float? RadarAltitude { get; init; }
    /// <summary>Atmospheric density at the vehicle, kg/m³ (0 in vacuum).</summary>
    public float AtmosphericDensity { get; init; }
    /// <summary>Current G load, or null. Same as <see cref="GMeter"/>.Current.</summary>
    public float? GForce { get; init; }
    /// <summary>G meter: current G and peak G endured (Max), or null when not reported.</summary>
    public ScGauge? GMeter { get; init; }
    /// <summary>Doors: "open"/"closed" plus "locked"/"unlocked", or null. See <see cref="DoorState"/>.</summary>
    public string? Doors { get; init; }
    /// <summary>Door open and lock state, or null when the vehicle has no doors.</summary>
    public ScDoors? DoorState { get; init; }
    /// <summary>Per-face shield health 0..1 in face order Front, Back, Left, Right (1, 2 or 4 faces); empty without shields.</summary>
    public IReadOnlyList<float> ShieldFaces { get; init; } = [];
    /// <summary>The vehicle type, typed.</summary>
    public ScVehicleType VehicleType { get; init; }
    /// <summary>The master mode, typed; null when the vehicle has no master modes.</summary>
    public ScMasterMode? MasterModeKind { get; init; }
    /// <summary>Landing gear, typed; null when not sent.</summary>
    public ScDeployment? GearState { get; init; }
    /// <summary>VTOL thrusters, typed; null when the vehicle has none.</summary>
    public ScDeployment? VtolState { get; init; }
    /// <summary>Transformation (ship mode change), typed; null when the vehicle has none.</summary>
    public ScDeployment? TransformationState { get; init; }
    /// <summary>Quantum drive state, or null when the vehicle has no quantum drive.</summary>
    public ScQuantumTravel? QuantumTravel { get; init; }

    /// <summary><see cref="Speed"/> in km/h, the unit of the in-game HUD.</summary>
    public float SpeedKmh => Speed * 3.6f;
}

/// <summary>How a cockpit warning light is lit.</summary>
public enum ScWarning
{
    /// <summary>Minor, flashing.</summary>
    MinorFlashing,
    /// <summary>Minor, steady.</summary>
    Minor,
    /// <summary>Major, flashing.</summary>
    MajorFlashing,
    /// <summary>Major, steady.</summary>
    Major,
}

/// <summary>Ship weapons, as the last weapons frame described them.</summary>
/// <param name="Preset">The selected weapon group's name, or "Group n" when the game sent no name.</param>
/// <param name="Weapons">Each weapon: name, powered, ready to fire. <see cref="Items"/> has every field.</param>
/// <param name="Decoys">Decoy countermeasures left, or null.</param>
/// <param name="Noise">Noise countermeasures left, or null.</param>
public sealed record ScWeapons(string Preset, IReadOnlyList<(string Name, bool Powered, bool Ready)> Weapons, uint? Decoys, uint? Noise)
{
    /// <summary>Index of the active preset group (0-based).</summary>
    public uint PresetIndex { get; init; }
    /// <summary>Every weapon, with whether it is in the active preset.</summary>
    public IReadOnlyList<ScWeapon> Items { get; init; } = [];
    /// <summary>Weapon display and control settings, or null when not sent.</summary>
    public ScWeaponSettings? Settings { get; init; }
}

/// <summary>A game event the telemetry stream reported (spawn, death, seat changes...).</summary>
public enum ScTelemetryEventKind
{
    /// <summary>A type this client does not know.</summary>
    Other,
    /// <summary>The character spawned.</summary>
    Spawned,
    /// <summary>The character died.</summary>
    Died,
    /// <summary>The character sat down in a seat (pilot, gunner, crew...).</summary>
    EnteredSeat,
    /// <summary>The character got up from a seat.</summary>
    LeftSeat,
    /// <summary>The character respawned after death.</summary>
    Respawned,
    /// <summary>The character was downed (incapacitated, not yet dead).</summary>
    Downed,
}

/// <summary>One game event from the stream, stamped with the local time its frame arrived.</summary>
/// <param name="At">Local receive time of the frame that carried it.</param>
/// <param name="Kind">What happened.</param>
public sealed record ScTelemetryEvent(DateTimeOffset At, ScTelemetryEventKind Kind)
{
    /// <summary>A short display description, e.g. "Took a seat".</summary>
    public string Description => Kind switch
    {
        ScTelemetryEventKind.Spawned => "Spawned",
        ScTelemetryEventKind.Died => "Died",
        ScTelemetryEventKind.EnteredSeat => "Took a seat",
        ScTelemetryEventKind.LeftSeat => "Left a seat",
        ScTelemetryEventKind.Respawned => "Respawned",
        ScTelemetryEventKind.Downed => "Downed",
        _ => "Event",
    };

    /// <inheritdoc />
    public override string ToString() => Description;
}

/// <summary>The player's character, as the last telemetry frame described it.</summary>
/// <remarks>
/// Units follow the official schema: body and outside temperatures °C, heart rate bpm, gravity G,
/// <see cref="Pressure"/> atmospheres. Oxygen arrives as 0..1 over a max of 1; the other vitals as 0..100.
/// Text members are "" when unknown; <see cref="Balance"/> is 0 when unknown (see <see cref="KnownBalance"/>).
/// </remarks>
/// <param name="Health">Health pool.</param>
/// <param name="Oxygen">Blood oxygen saturation.</param>
/// <param name="Hunger">Hunger (falls over time, eating refills it).</param>
/// <param name="Thirst">Hydration (falls over time, drinking refills it).</param>
/// <param name="BodyTemperature">Core body temperature, °C.</param>
/// <param name="HeartRate">Heart rate, bpm.</param>
/// <param name="Gravity">Local gravity, G (1 = Earth).</param>
/// <param name="Locomotion">"On foot", "EVA", "Seated", or ""; see <see cref="LocomotionState"/>.</param>
/// <param name="CrewRole">"Pilot", "Gunner", "Crew", or ""; see <see cref="Role"/>.</param>
/// <param name="SeatName">Name of the occupied seat, or "".</param>
/// <param name="Balance">aUEC balance; 0 means unknown, not broke.</param>
/// <param name="ExternalTemperature">Apparent temperature outside the suit, °C.</param>
/// <param name="BreathableAtmosphere">The surrounding air is safe to breathe without a helmet.</param>
public sealed record ScActor(
    ScGauge? Health,
    ScGauge? Oxygen,
    ScGauge? Hunger,
    ScGauge? Thirst,
    ScGauge? BodyTemperature,
    float HeartRate,
    float Gravity,
    string Locomotion,
    string CrewRole,
    string SeatName,
    long Balance,
    float ExternalTemperature,
    bool BreathableAtmosphere)
{
    /// <summary>Atmospheric pressure around the player, in atmospheres (official field 9; once mistaken for stamina).</summary>
    public float Pressure { get; init; }
    /// <summary>Intoxication level, 0 = sober .. 3 = overdosed. See <see cref="IntoxicationLevel"/>.</summary>
    public int Intoxication { get; init; }
    /// <summary>Ambient radiation exposure rate at the player.</summary>
    public float Radiation { get; init; }
    /// <summary>Movement mode, typed.</summary>
    public ScLocomotion LocomotionState { get; init; }
    /// <summary>Crew role, typed (Unknown when not seated).</summary>
    public ScCrewRole Role { get; init; }
    /// <summary>Operator mode of the occupied seat; null when not seated or not sent.</summary>
    public ScOperatorMode? OperatorMode { get; init; }
    /// <summary>Location in the star map and the law there; null while unknown.</summary>
    public ScLocation? Location { get; init; }
    /// <summary>CrimeStat in the current jurisdiction, as the HUD shows it; 0 = clean.</summary>
    public uint CrimeStat { get; init; }
    /// <summary>The player's handle; null until the server sends it.</summary>
    public string? PlayerName { get; init; }
    /// <summary>The tracked contract; null while none is tracked.</summary>
    public ScTrackedContract? TrackedContract { get; init; }

    /// <summary><see cref="Balance"/>, or null when it is 0 (proto3 cannot tell "0" from "not sent").</summary>
    public long? KnownBalance => Balance != 0 ? Balance : null;
    /// <summary><see cref="Pressure"/> in hectopascals (1 atm = 1013.25 hPa).</summary>
    public float PressureHpa => Pressure * 1013.25f;
    /// <summary><see cref="Intoxication"/> as a level, clamped to 0..3.</summary>
    public ScIntoxication IntoxicationLevel => (ScIntoxication)Math.Clamp(Intoxication, 0, 3);
}

/// <summary>
/// Everything the telemetry stream has said so far, merged across frames (a frame may carry only some
/// parts; proto3 leaves zero values out). Immutable; a new snapshot is produced for each frame.
/// </summary>
/// <param name="Vehicle">The current vehicle, or null on foot / before the first vehicle frame.</param>
/// <param name="Actor">The player's character, or null before the first actor frame.</param>
/// <param name="LastEvents">Game events from the most recent frames, newest last (spawn, dead, seat enter/leave, downed...).</param>
/// <param name="Frames">Frames received on this connection.</param>
/// <param name="ReceivedAt">Local time of the last frame.</param>
public sealed record ScTelemetrySnapshot(
    ScVehicle? Vehicle,
    ScActor? Actor,
    IReadOnlyList<ScTelemetryEvent> LastEvents,
    long Frames,
    DateTimeOffset ReceivedAt)
{
    /// <summary>
    /// Every event received on this connection, counting those that have since dropped out of
    /// <see cref="LastEvents"/>: compare two snapshots' counts to find the events that are new.
    /// </summary>
    public long EventCount { get; init; }

    /// <summary>Nothing received yet.</summary>
    public static ScTelemetrySnapshot Empty { get; } = new(null, null, [], 0, DateTimeOffset.MinValue);

    /// <summary>Ship weapons, or null when no weapons frame has arrived (or not in a vehicle).</summary>
    public ScWeapons? Weapons { get; init; }

    /// <summary>The last frame's header (sequence, game time); null before the first frame.</summary>
    public ScFrameHeader? Header { get; init; }

    /// <summary>The game session (front end / loading / in game, menu, mode, debug stats); null before the first game frame.</summary>
    public ScGameInfo? Game { get; init; }

    /// <summary>Manned turret state, or null when the player is not operating one.</summary>
    public ScTurret? Turret { get; init; }

    /// <summary>Force feedback for input devices, or null when not sent (5.0 does not fill it yet).</summary>
    public ScForceFeedback? ForceFeedback { get; init; }

    /// <summary>
    /// True when the stream is open but the game has stopped building new frames (the header's sequence has
    /// not risen for <see cref="ScTelemetryClient.StaleAfter"/>): the values are the last known, not live.
    /// Set by <see cref="ScTelemetryClient"/>.
    /// </summary>
    public bool IsStale { get; init; }

    /// <summary>The events that arrived after a snapshot whose <see cref="EventCount"/> was <paramref name="seenCount"/>, oldest first.</summary>
    public IReadOnlyList<ScTelemetryEvent> EventsSince(long seenCount)
    {
        var fresh = EventCount - seenCount;
        if (fresh <= 0) return [];
        return fresh >= LastEvents.Count ? LastEvents : LastEvents.Skip(LastEvents.Count - (int)fresh).ToArray();
    }
}
