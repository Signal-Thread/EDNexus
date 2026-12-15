using StarCitizen.Telemetry.Wire;

namespace StarCitizen.Telemetry;

/// <summary>Merges raw telemetry frames into <see cref="ScTelemetrySnapshot"/>s. Not thread-safe; one per stream.</summary>
internal sealed class ScTelemetryState
{
    private const int EventLimit = 20;
    private readonly List<string> _events = new();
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
                _events.Add(Describe(e.Type));
                if (e.Type is GameEvent.Types.GameEventType.ActorDead) _vehicle = null;
            }
            if (_events.Count > EventLimit) _events.RemoveRange(0, _events.Count - EventLimit);
        }
        return Current = new ScTelemetrySnapshot(_vehicle, _actor, _events.ToArray(), _frames, now);
    }

    private static ScVehicle Map(VehicleState s)
    {
        var inst = s.Flight?.Instruments;
        var state = s.Flight?.State;
        return new ScVehicle(
            s.Name, s.ClassName, s.Manufacturer, Enum(s.Type.ToString(), "Vehicle"),
            s.Health,
            s.Shields?.Level,
            inst?.Speed ?? 0, inst?.HydrogenFuel ?? 0, inst?.QuantumFuel ?? 0, inst?.Altitude ?? 0,
            state?.IsLanded ?? false,
            state is { HasGear: true } ? Enum(state.Gear.ToString(), "") : null,
            s.MasterMode is { } mm ? Enum(mm.Mode.ToString(), "") : null,
            s.MasterMode?.Spooled,
            s.Power is { } p ? p.Powerplants : null,
            s.LightsEnabled);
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

    private static string Describe(GameEvent.Types.GameEventType t) => t switch
    {
        GameEvent.Types.GameEventType.ActorSpawn => "Spawned",
        GameEvent.Types.GameEventType.ActorDead => "Died",
        GameEvent.Types.GameEventType.ActorEnterSeat => "Took a seat",
        GameEvent.Types.GameEventType.ActorLeaveSeat => "Left a seat",
        GameEvent.Types.GameEventType.ActorRespawn => "Respawned",
        GameEvent.Types.GameEventType.ActorDowned => "Downed",
        _ => "Event",
    };
}
