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
    bool LightsOn);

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
    bool BreathableAtmosphere);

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
}
