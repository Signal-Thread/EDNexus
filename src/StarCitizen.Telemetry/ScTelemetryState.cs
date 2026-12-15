using StarCitizen.Telemetry.Wire;

namespace StarCitizen.Telemetry;

/// <summary>Merges raw telemetry frames into <see cref="ScTelemetrySnapshot"/>s. Not thread-safe; one per stream.</summary>
internal sealed class ScTelemetryState
{
    private const int EventLimit = 20;
    private readonly List<ScTelemetryEvent> _events = new();
    private long _eventCount;
    private ScVehicle? _vehicle;
    private ScActor? _actor;
    private long _frames;

    public ScTelemetrySnapshot Current { get; private set; } = ScTelemetrySnapshot.Empty;

    public ScTelemetrySnapshot Apply(TelemetryStreamResponse frame, DateTimeOffset now)
    {
        _frames++;
        if (frame.Vehicle is { } vf)
        {
            // A vehicle frame with an empty state means "not in a vehicle".
            _vehicle = vf.State is { } vs && (vs.ClassName.Length > 0 || vs.Name.Length > 0) ? Map(vs) : null;
        }
        if (frame.Actor is { } af) _actor = Map(af, _actor);
        if (frame.Events is { } ef)
        {
            foreach (var e in ef.Events)
            {
                _events.Add(new ScTelemetryEvent(now, Kind(e.Type)));
                _eventCount++;
                if (e.Type is GameEvent.Types.GameEventType.ActorDead) _vehicle = null;
            }
            if (_events.Count > EventLimit) _events.RemoveRange(0, _events.Count - EventLimit);
        }
        return Current = new ScTelemetrySnapshot(_vehicle, _actor, _events.ToArray(), _frames, now) { EventCount = _eventCount };
    }

    private static ScVehicle Map(VehicleState s)
    {
        var inst = s.Flight?.Instruments;
        var state = s.Flight?.State;
        return new ScVehicle(
            s.Name, s.ClassName, s.Manufacturer, Enum(s.Type.ToString(), "Vehicle"),
            Frac(s.Health),
            s.Shields is { } sh ? Frac(sh.Level) : null,
            inst?.Speed ?? 0, Frac(inst?.HydrogenFuel ?? 0), Frac(inst?.QuantumFuel ?? 0), inst?.Altitude ?? 0,
            state?.IsLanded ?? false,
            state is { HasGear: true } ? Enum(state.Gear.ToString(), "") : null,
            s.MasterMode is { } mm ? Enum(mm.Mode.ToString(), "") : null,
            s.MasterMode?.Spooled,
            s.Power is { } p ? p.Powerplants : null,
            s.LightsEnabled)
        {
            Heading = inst?.Heading ?? 0,
            PowerGroups = s.Power is { } pw
                ? new ScPowerGroups(pw.Powerplants, pw.Engines, pw.Weapons, pw.Coolers, pw.LifeSupport,
                    pw.GravityGenerators, pw.Sensors, pw.ShieldGenerators, pw.ShieldEmitters)
                : null,
        };
    }

    private static ScActor Map(ActorFrame a, ScActor? previous)
    {
        // An actor frame without a part keeps the part from the previous frame.
        var v = a.Vitals;
        var st = a.State;
        var env = a.Environment;
        return new ScActor(
            v is null ? previous?.Health : G(v.Health),
            v is null ? previous?.Oxygen : G(v.Oxygen),
            v is null ? previous?.Hunger : G(v.Hunger),
            v is null ? previous?.Thirst : G(v.Thirst),
            v is null ? previous?.BodyTemperature : G(v.BodyTemperature),
            v?.HeartRate ?? previous?.HeartRate ?? 0,
            v?.Gravity ?? previous?.Gravity ?? 0,
            st is null ? previous?.Locomotion ?? "" : Enum(st.Locomotion.ToString(), ""),
            st is null ? previous?.CrewRole ?? "" : Enum(st.CrewRole.ToString(), ""),
            st?.SeatName ?? previous?.SeatName ?? "",
            st?.UecBalance ?? previous?.Balance ?? 0,
            env?.ExternalTemperature ?? previous?.ExternalTemperature ?? 0,
            env?.BreathableAtmosphere ?? previous?.BreathableAtmosphere ?? false);
    }

    /// <summary>
    /// Vehicle levels are documented as 0..1 fractions; a value above 1 is taken as a percentage instead, so a
    /// build that sends 0..100 still reads right. Clamped to 0..1.
    /// </summary>
    internal static float Frac(float v) => Math.Clamp(v > 1.0001f ? v / 100f : v, 0f, 1f);

    private static ScGauge? G(Gauge? g) => g is null ? null : new ScGauge(g.Current, g.Max);

    /// <summary>"OnFoot" → "On foot"; "Unspecified" → <paramref name="unknown"/>.</summary>
    private static string Enum(string name, string unknown)
    {
        if (name is "Unspecified" or "") return unknown;
        if (name is "Scm" or "Eva") return name.ToUpperInvariant(); // acronyms come out of codegen as Pascal case
        var sb = new System.Text.StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (i > 0 && char.IsUpper(c)) { sb.Append(' '); sb.Append(char.ToLowerInvariant(c)); }
            else sb.Append(c);
        }
        return sb.ToString();
    }

    private static ScTelemetryEventKind Kind(GameEvent.Types.GameEventType t) => t switch
    {
        GameEvent.Types.GameEventType.ActorSpawn => ScTelemetryEventKind.Spawned,
        GameEvent.Types.GameEventType.ActorDead => ScTelemetryEventKind.Died,
        GameEvent.Types.GameEventType.ActorEnterSeat => ScTelemetryEventKind.EnteredSeat,
        GameEvent.Types.GameEventType.ActorLeaveSeat => ScTelemetryEventKind.LeftSeat,
        GameEvent.Types.GameEventType.ActorRespawn => ScTelemetryEventKind.Respawned,
        GameEvent.Types.GameEventType.ActorDowned => ScTelemetryEventKind.Downed,
        _ => ScTelemetryEventKind.Other,
    };
}
