namespace StarCitizen.Telemetry;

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
/// Health, shields and both fuels are read as 0..1 fractions; the stream's units for them are taken from
/// community documentation and have not yet been checked against a live ship.
/// </remarks>
public sealed record ScVehicle(
    string Name,
    string ClassName,
    string Manufacturer,
    string Type,
    float Health,
    float? Shields,
    float Speed,
    float HydrogenFuel,
    float QuantumFuel,
    float Altitude,
    bool IsLanded,
    string? Gear,
    string? MasterMode,
    bool? MasterModeSpooled,
    bool? Powered,
    bool LightsOn)
{
    /// <summary>Cockpit warning lights that are not nominal/off, by short name (PWR, WPN, THR, SHLD, COOL, QDRV, RADR, PROX, HIT, MISL) → state.</summary>
    public IReadOnlyDictionary<string, ScWarning> Warnings { get; init; } = new Dictionary<string, ScWarning>();
    /// <summary>Systems the power state reports as off (engines, shields, ...); empty when all on or unknown.</summary>
    public IReadOnlyList<string> UnpoweredSystems { get; init; } = [];
    /// <summary>Flight assists currently active (Coupled, G-safe, ...).</summary>
    public IReadOnlyList<string> ActiveAssists { get; init; } = [];
    /// <summary>Boost reserve 0..1, or null when not reported.</summary>
    public float? BoostReserve { get; init; }
    /// <summary>Compass heading in degrees, as the flight instruments report it.</summary>
    public float Heading { get; init; }
    /// <summary>Per-group power state, or null when the frame carried none.</summary>
    public ScPowerGroups? PowerGroups { get; init; }
    /// <summary>Vertical speed, m/s.</summary>
    public float VerticalSpeed { get; init; }
    /// <summary>Altitude above ground, m (0 in space).</summary>
    public float RadarAltitude { get; init; }
    /// <summary>Current G load, or null.</summary>
    public float? GForce { get; init; }
    /// <summary>Doors: "open"/"closed" plus "locked"/"unlocked", or null.</summary>
    public string? Doors { get; init; }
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
/// <param name="Preset">The selected weapon group's name (or index).</param>
/// <param name="Weapons">Each weapon: name, powered, ready to fire.</param>
/// <param name="Decoys">Decoy countermeasures left, or null.</param>
/// <param name="Noise">Noise countermeasures left, or null.</param>
public sealed record ScWeapons(string Preset, IReadOnlyList<(string Name, bool Powered, bool Ready)> Weapons, uint? Decoys, uint? Noise);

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
    /// <summary>Ambient pressure (as the game reports it).</summary>
    public float Pressure { get; init; }
    /// <summary>Intoxication level (0 = sober).</summary>
    public int Intoxication { get; init; }
    /// <summary>Ambient radiation rate.</summary>
    public float Radiation { get; init; }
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

    /// <summary>The events that arrived after a snapshot whose <see cref="EventCount"/> was <paramref name="seenCount"/>, oldest first.</summary>
    public IReadOnlyList<ScTelemetryEvent> EventsSince(long seenCount)
    {
        var fresh = EventCount - seenCount;
        if (fresh <= 0) return [];
        return fresh >= LastEvents.Count ? LastEvents : LastEvents.Skip(LastEvents.Count - (int)fresh).ToArray();
    }
}
