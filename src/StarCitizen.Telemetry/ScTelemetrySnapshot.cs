namespace StarCitizen.Telemetry;

/// <summary>A 0..max reading (health, oxygen, hunger...). <see cref="Fraction"/> is 0..1, or null when max is 0.</summary>
public readonly record struct ScGauge(float Current, float Max)
{
    /// <summary>Current / Max, clamped to 0..1; null when the game sent no max.</summary>
    public double? Fraction => Max > 0 ? Math.Clamp(Current / Max, 0, 1) : null;
}

/// <summary>The ship or vehicle the player is in, as the last telemetry frame described it.</summary>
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
    /// <summary>Vertical speed, m/s.</summary>
    public float VerticalSpeed { get; init; }
    /// <summary>Altitude above ground, m (0 in space).</summary>
    public float RadarAltitude { get; init; }
    /// <summary>Current G load, or null.</summary>
    public float? GForce { get; init; }
    /// <summary>Heading, degrees.</summary>
    public float Heading { get; init; }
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
    IReadOnlyList<string> LastEvents,
    long Frames,
    DateTimeOffset ReceivedAt)
{
    /// <summary>Nothing received yet.</summary>
    public static ScTelemetrySnapshot Empty { get; } = new(null, null, [], 0, DateTimeOffset.MinValue);

    /// <summary>Ship weapons, or null when no weapons frame has arrived (or not in a vehicle).</summary>
    public ScWeapons? Weapons { get; init; }

    /// <summary>Events from the latest frame only (for edge-triggered alerts), with their kinds.</summary>
    public IReadOnlyList<ScGameEvent> NewEvents { get; init; } = [];
}

/// <summary>A telemetry game event kind.</summary>
public enum ScGameEvent { Spawn, Dead, EnterSeat, LeaveSeat, Respawn, Downed }
