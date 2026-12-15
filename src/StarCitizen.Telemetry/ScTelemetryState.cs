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
    private ScWeapons? _weapons;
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
        if (frame.Weapons is { } wf) _weapons = Map(wf);
        if (frame.Events is { } ef)
        {
            foreach (var e in ef.Events)
            {
                _events.Add(new ScTelemetryEvent(now, Kind(e.Type)));
                _eventCount++;
                if (e.Type is GameEvent.Types.GameEventType.ActorDead) { _vehicle = null; _weapons = null; }
            }
            if (_events.Count > EventLimit) _events.RemoveRange(0, _events.Count - EventLimit);
        }
        if (_vehicle is null) _weapons = null;
        return Current = new ScTelemetrySnapshot(_vehicle, _actor, _events.ToArray(), _frames, now) { EventCount = _eventCount, Weapons = _weapons };
    }

    private static ScVehicle Map(VehicleState s)
    {
        var inst = s.Flight?.Instruments;
        var state = s.Flight?.State;
        var vehicle = new ScVehicle(
            s.Name, s.ClassName, s.Manufacturer, Enum(s.Type.ToString(), "Vehicle"),
            Frac(s.Health),
            s.Shields is { } sh ? Frac(sh.Level) : null,
            inst?.Speed ?? 0, Frac(inst?.HydrogenFuel ?? 0), Frac(inst?.QuantumFuel ?? 0), inst?.Altitude ?? 0,
            state?.IsLanded ?? false,
            state is { HasGear: true } ? Enum(state.Gear.ToString(), "") : null,
            s.MasterMode is { } mm ? Enum(mm.Mode.ToString(), "") : null,
            s.MasterMode?.Spooled,
            s.Power is { } p ? p.Powerplants : null,
            s.LightsEnabled);
        return vehicle with
        {
            Warnings = Warnings(s.Annunciators),
            UnpoweredSystems = Unpowered(s.Power),
            ActiveAssists = Assists(s.Flight?.Settings),
            BoostReserve = inst?.Boost?.Reserves,
            VerticalSpeed = inst?.VerticalSpeedIndicator ?? 0,
            RadarAltitude = inst?.RadarAltitude ?? 0,
            GForce = inst?.GMeter?.Current,
            Heading = inst?.Heading ?? 0,
            PowerGroups = s.Power is { } pw
                ? new ScPowerGroups(pw.Powerplants, pw.Engines, pw.Weapons, pw.Coolers, pw.LifeSupport,
                    pw.GravityGenerators, pw.Sensors, pw.ShieldGenerators, pw.ShieldEmitters)
                : null,
            Doors = s.Doors is { } d ? $"{Enum(d.OpenState.ToString(), "?").ToLowerInvariant()}, {Enum(d.LockState.ToString(), "?").ToLowerInvariant()}" : null,
        };
    }

    private static Dictionary<string, ScWarning> Warnings(VehicleAnnunciator? a)
    {
        var result = new Dictionary<string, ScWarning>(StringComparer.Ordinal);
        if (a is null) return result;
        void Add(string name, VehicleAnnunciator.Types.AnnunciatorState st)
        {
            ScWarning? w = st switch
            {
                VehicleAnnunciator.Types.AnnunciatorState.MinorFlashing => ScWarning.MinorFlashing,
                VehicleAnnunciator.Types.AnnunciatorState.MinorOn => ScWarning.Minor,
                VehicleAnnunciator.Types.AnnunciatorState.MajorFlashing => ScWarning.MajorFlashing,
                VehicleAnnunciator.Types.AnnunciatorState.MajorOn => ScWarning.Major,
                _ => null,
            };
            if (w is { } v) result[name] = v;
        }
        Add("PWR", a.Pwr); Add("WPN", a.Wpn); Add("THR", a.Thr); Add("SHLD", a.Shld); Add("COOL", a.Cool);
        Add("QDRV", a.Qdrv); Add("RADR", a.Radr); Add("PROX", a.Prox); Add("HIT", a.Hit); Add("MISL", a.Misl);
        return result;
    }

    private static List<string> Unpowered(VehiclePowerState? p)
    {
        if (p is null) return [];
        var off = new List<string>();
        if (!p.Powerplants) off.Add("power plant");
        if (!p.Engines) off.Add("engines");
        if (!p.Weapons) off.Add("weapons");
        if (!p.Coolers) off.Add("coolers");
        if (!p.LifeSupport) off.Add("life support");
        if (!p.Sensors) off.Add("sensors");
        if (!p.ShieldGenerators) off.Add("shields");
        return off;
    }

    private static List<string> Assists(VehicleFlightSettings? f)
    {
        if (f is null) return [];
        var on = new List<string>();
        void Add(string name, Availability? a) { if (a is { Enabled: true, Active: true }) on.Add(name); }
        Add("Coupled", f.IfcsCoupled); Add("ESP", f.IfcsEsp); Add("Gravity comp", f.IfcsGravityCompensation);
        Add("G-safe", f.IfcsGSafe); Add("Cruise", f.IfcsCruiseMode); Add("Speed limiter", f.IfcsSpeedLimiter);
        Add("Proximity assist", f.IfcsProximityAssist); Add("Landing assist", f.IfcsProximityAssistLanding);
        return on;
    }

    private static ScWeapons Map(WeaponsFrame w)
    {
        uint? decoys = null, noise = null;
        foreach (var c in w.Countermeasures)
        {
            if (c.Type == Countermeasures.Types.CountermeasureType.Decoy) decoys = c.Amount;
            else if (c.Type == Countermeasures.Types.CountermeasureType.Noise) noise = c.Amount;
        }
        var preset = w.PresetName.Length > 0 ? w.PresetName : $"Group {w.PresetIndex + 1}";
        return new ScWeapons(preset, w.Weapons.Select(x => (x.Name, x.IsPowered, x.ReadyToFire)).ToArray(), decoys, noise);
    }

    private static ScActor Map(ActorFrame a, ScActor? previous)
    {
        // An actor frame without a part keeps the part from the previous frame.
        var v = a.Vitals;
        var st = a.State;
        var env = a.Environment;
        var actor = new ScActor(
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
        return actor with
        {
            Pressure = v?.Pressure ?? previous?.Pressure ?? 0,
            Intoxication = v?.IntoxicationLevel ?? previous?.Intoxication ?? 0,
            Radiation = env?.AmbientRadiationRate ?? previous?.Radiation ?? 0,
        };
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
