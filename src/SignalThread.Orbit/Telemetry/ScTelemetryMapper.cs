using Sc.Game.Telemetry.V1;

namespace SignalThread.Orbit.Telemetry;

/// <summary>
/// Pure translations from the generated <c>Sc.Game.Telemetry.V1</c> messages to the public model. Proto3
/// presence is respected (<c>Has*</c> for <c>optional</c> scalars, null checks for messages), and the fields the
/// SDK's field catalog marks as zero sentinels (empty text, *_UNSPECIFIED) read as unknown.
/// </summary>
internal static class ScTelemetryMapper
{
    public static ScFrameHeader Map(FrameHeader h)
        => new(h.Sequence, UnixMs(h.GameTimeUnixMs));

    public static ScGameInfo Map(GameFrame g) => new(Map(g.State), g.MenuOpen, Text(g.GameMode))
    {
        Debug = g.Debug is { } d ? Map(d) : null,
    };

    private static ScDebugInfo Map(GameDebugInfo d) => new(
        d.Fps, d.FrameTimeMs, d.MainThreadMs, d.RenderThreadMs,
        d.HasGpuMs ? d.GpuMs : null,
        d.Vram is { } v ? new ScVideoMemory(v.UsedMb, v.BudgetMb) : null,
        d.Network is { } n ? new ScNetworkStats(n.PingMs, n.PacketLossPercent, n.BitsPerSecondIn, n.BitsPerSecondOut) : null,
        d.Server is { } s ? new ScServerPerformance(s.Fps, s.MinFrameTimeMs, s.MaxFrameTimeMs, s.HitchCount) : null,
        UnixMs(d.UniverseTimeUnixMs),
        d.HasShardId ? Text(d.ShardId) : null,
        d.HasShardName ? Text(d.ShardName) : null);

    public static ScVehicle Map(VehicleState s)
    {
        var inst = s.Flight?.Instruments;
        var state = s.Flight?.State;
        var vehicle = new ScVehicle(
            s.Name, s.ClassName, s.Manufacturer, Words(s.Type.ToString(), "Vehicle"),
            s.HasHealth ? Frac(s.Health) : null,
            s.Shields is { } sh ? Frac(sh.Level) : null,
            inst?.Speed ?? 0,
            inst is null ? null : Frac(inst.HydrogenFuel),
            inst is { HasQuantumFuel: true } ? Frac(inst.QuantumFuel) : null,
            inst is { HasAltitude: true } ? Altitude(inst.Altitude) : null,
            state?.IsLanded ?? false,
            state is { HasGear: true } && Map(state.Gear) is not ScDeployment.Unknown ? Words(state.Gear.ToString(), "") : null,
            s.MasterMode is { } mm ? Words(mm.Mode.ToString(), "") : null,
            s.MasterMode?.Spooled,
            s.Power is { } p ? p.Powerplants : null,
            s.LightsEnabled);
        return vehicle with
        {
            Warnings = Warnings(s.Annunciators),
            Annunciators = s.Annunciators is { } a ? Map(a) : null,
            UnpoweredSystems = Unpowered(s.Power),
            ActiveAssists = Assists(s.Flight?.Settings),
            FlightSettings = s.Flight?.Settings is { } fs ? Map(fs) : null,
            BoostReserve = inst?.Boost?.Reserves,
            Boost = inst?.Boost is { } b ? new ScBoost(b.Engaged, b.Output, b.Reserves, b.Critical) : null,
            VerticalSpeed = inst?.VerticalSpeedIndicator ?? 0,
            RadarAltitude = inst is null ? null : Altitude(inst.RadarAltitude),
            AtmosphericDensity = inst?.AtmosphericDensity ?? 0,
            GForce = inst?.GMeter?.Current,
            GMeter = inst?.GMeter is { } g ? new ScGauge(g.Current, g.Max) : null,
            Heading = inst?.Heading ?? 0,
            PowerGroups = s.Power is { } pw
                ? new ScPowerGroups(pw.Powerplants, pw.Engines, pw.Weapons, pw.Coolers, pw.LifeSupport,
                    pw.GravityGenerators, pw.Sensors, pw.ShieldGenerators, pw.ShieldEmitters)
                : null,
            Doors = s.Doors is { } d ? $"{Words(d.OpenState.ToString(), "?").ToLowerInvariant()}, {Words(d.LockState.ToString(), "?").ToLowerInvariant()}" : null,
            DoorState = s.Doors is { } ds ? new ScDoors(Map(ds.OpenState), Map(ds.LockState)) : null,
            ShieldFaces = s.Shields is { } shf ? shf.Faces.Select(Frac).ToArray() : [],
            VehicleType = Map(s.Type),
            MasterModeKind = s.MasterMode is { } mk ? Map(mk.Mode) : null,
            GearState = state is { HasGear: true } ? Map(state.Gear) : null,
            VtolState = state is { HasVtol: true } ? Map(state.Vtol) : null,
            TransformationState = state is { HasTransformation: true } ? Map(state.Transformation) : null,
            QuantumTravel = s.QuantumTravel is { } qt ? Map(qt) : null,
        };
    }

    private static ScQuantumTravel Map(VehicleQuantumTravel q) => new(
        q.State switch
        {
            QuantumTravelState.Off => ScQuantumState.Off,
            QuantumTravelState.Idle => ScQuantumState.Idle,
            QuantumTravelState.Aligning => ScQuantumState.Aligning,
            QuantumTravelState.Traveling => ScQuantumState.Traveling,
            QuantumTravelState.Cooldown => ScQuantumState.Cooldown,
            _ => ScQuantumState.Unknown,
        },
        Math.Clamp(q.SpoolRatio, 0f, 1f),
        Math.Clamp(q.CalibrationRatio, 0f, 1f),
        q.Destination is { } d ? Map(d) : null,
        q.HasEtaSeconds ? q.EtaSeconds : null,
        q.HasRemainingDistanceM ? q.RemainingDistanceM : null);

    private static ScFlightSettings Map(VehicleFlightSettings f) => new()
    {
        Coupled = Map(f.IfcsCoupled),
        Esp = Map(f.IfcsEsp),
        GravityCompensation = Map(f.IfcsGravityCompensation),
        GSafe = Map(f.IfcsGSafe),
        Cruise = Map(f.IfcsCruiseMode),
        SpeedLimiter = Map(f.IfcsSpeedLimiter),
        ProximityAssist = Map(f.IfcsProximityAssist),
        ProximityAssistLanding = Map(f.IfcsProximityAssistLanding),
        Stability = Map(f.IfcsStability),
        Core = Map(f.IfcsCore),
        WindCompensation = Map(f.IfcsWindCompensation),
        CommandBehaviour = Map(f.IfcsCommandBehaviour),
        SpacebrakeEnablesBoost = f.IfcsSpacebreakEnablesBoost,
        GSafeDisabledByBoost = f.IfcsGSafeDisabledByBoost,
        AdvancedHudScm = f.AdvancedHudEnabledScm,
        AdvancedHudNav = f.AdvancedHudEnabledNav,
        AdvancedHudLabels = f.AdvancedHudLabels,
        CoursePrediction = f.CoursePrediction,
        LightAmplification = f.FlightLightAmplification,
    };

    /// <summary>enabled = false (or not sent) is "not installed", else active picks on/off.</summary>
    internal static ScAvailability Map(Availability? a)
        => a is not { Enabled: true } ? ScAvailability.NotInstalled : a.Active ? ScAvailability.On : ScAvailability.Off;

    private static ScAnnunciators Map(VehicleAnnunciator a)
        => new(Map(a.Pwr), Map(a.Wpn), Map(a.Thr), Map(a.Shld), Map(a.Cool), Map(a.Qdrv), Map(a.Radr), Map(a.Prox), Map(a.Hit), Map(a.Misl));

    private static ScAnnunciatorState Map(VehicleAnnunciator.Types.AnnunciatorState s) => s switch
    {
        VehicleAnnunciator.Types.AnnunciatorState.Nominal => ScAnnunciatorState.Nominal,
        VehicleAnnunciator.Types.AnnunciatorState.Off => ScAnnunciatorState.Off,
        VehicleAnnunciator.Types.AnnunciatorState.MinorFlashing => ScAnnunciatorState.MinorFlashing,
        VehicleAnnunciator.Types.AnnunciatorState.MinorOn => ScAnnunciatorState.MinorOn,
        VehicleAnnunciator.Types.AnnunciatorState.MajorFlashing => ScAnnunciatorState.MajorFlashing,
        VehicleAnnunciator.Types.AnnunciatorState.MajorOn => ScAnnunciatorState.MajorOn,
        _ => ScAnnunciatorState.Unknown,
    };

    private static Dictionary<string, ScWarning> Warnings(VehicleAnnunciator? a)
    {
        var result = new Dictionary<string, ScWarning>(StringComparer.Ordinal);
        if (a is null) return result;
        foreach (var (label, st) in Map(a).All)
        {
            ScWarning? w = st switch
            {
                ScAnnunciatorState.MinorFlashing => ScWarning.MinorFlashing,
                ScAnnunciatorState.MinorOn => ScWarning.Minor,
                ScAnnunciatorState.MajorFlashing => ScWarning.MajorFlashing,
                ScAnnunciatorState.MajorOn => ScWarning.Major,
                _ => null,
            };
            if (w is { } v) result[label] = v;
        }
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
        void Add(string name, Availability? a) { if (Map(a) == ScAvailability.On) on.Add(name); }
        Add("Coupled", f.IfcsCoupled); Add("ESP", f.IfcsEsp); Add("Gravity comp", f.IfcsGravityCompensation);
        Add("G-safe", f.IfcsGSafe); Add("Cruise", f.IfcsCruiseMode); Add("Speed limiter", f.IfcsSpeedLimiter);
        Add("Proximity assist", f.IfcsProximityAssist); Add("Landing assist", f.IfcsProximityAssistLanding);
        Add("Stability", f.IfcsStability); Add("Wind comp", f.IfcsWindCompensation); Add("Command behaviour", f.IfcsCommandBehaviour);
        return on;
    }

    public static ScWeapons Map(WeaponsFrame w)
    {
        uint? decoys = null, noise = null;
        foreach (var c in w.Countermeasures)
        {
            if (c.Type == Countermeasures.Types.CountermeasureType.Decoy) decoys = c.Amount;
            else if (c.Type == Countermeasures.Types.CountermeasureType.Noise) noise = c.Amount;
        }
        var preset = w.PresetName.Length > 0 ? w.PresetName : $"Group {w.PresetIndex + 1}";
        return new ScWeapons(preset, w.Weapons.Select(x => (x.Name, x.IsPowered, x.ReadyToFire)).ToArray(), decoys, noise)
        {
            PresetIndex = w.PresetIndex,
            Items = w.Weapons.Select(x => new ScWeapon(x.Name, x.IsPowered, x.ReadyToFire, x.ContainedInPreset)).ToArray(),
            Settings = w.Settings is { } s
                ? new ScWeaponSettings
                {
                    FallbackConvergenceDistance = s.FallbackConvergenceDistance,
                    MagnifiedUi = s.MagnifiedUi,
                    PrecisionLines = s.PrecisionLines,
                    StaggeredFire = s.StaggeredFire,
                    LagPips = s.UseLagPips,
                    SinglePip = s.UseSinglePips,
                    FadingPips = s.UseFadingPips,
                    GimbalsLocked = s.GimbalsLocked,
                }
                : null,
        };
    }

    public static ScTurret Map(TurretFrame t) => new(t.LightAmplification);

    public static ScForceFeedback Map(ForceFeedbackFrame f) => new(Axes(f.Angular), Axes(f.Linear), f.Gunfire, f.StickShaker);

    private static ScFeedbackAxes Axes(FeedbackAxes? a) => new(Axis(a?.X), Axis(a?.Y), Axis(a?.Z));

    private static ScAxisFeedback Axis(AxisFeedback? a) => new(a?.Resistance ?? 0, a?.Damping ?? 0);

    /// <summary>
    /// The character; a part (vitals, state, environment) missing from the frame keeps the part from
    /// <paramref name="previous"/>. <paramref name="contract"/> is the latched tracked contract.
    /// </summary>
    public static ScActor Map(ActorFrame a, ScActor? previous, ScTrackedContract? contract)
    {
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
            st is null ? previous?.Locomotion ?? "" : Words(st.Locomotion.ToString(), ""),
            st is null ? previous?.CrewRole ?? "" : Words(st.CrewRole.ToString(), ""),
            st?.SeatName ?? previous?.SeatName ?? "",
            st?.UecBalance ?? previous?.Balance ?? 0,
            env?.ExternalTemperature ?? previous?.ExternalTemperature ?? 0,
            env?.BreathableAtmosphere ?? previous?.BreathableAtmosphere ?? false);
        return actor with
        {
            Pressure = v?.Pressure ?? previous?.Pressure ?? 0,
            Intoxication = v?.IntoxicationLevel ?? previous?.Intoxication ?? 0,
            Radiation = env?.AmbientRadiationRate ?? previous?.Radiation ?? 0,
            LocomotionState = st is null ? previous?.LocomotionState ?? ScLocomotion.Unknown : Map(st.Locomotion),
            Role = st is null ? previous?.Role ?? ScCrewRole.Unknown : Map(st.CrewRole),
            OperatorMode = st is null ? previous?.OperatorMode : st.HasOperatorMode ? Map(st.OperatorMode) : null,
            Location = st is null ? previous?.Location : st.Location is { } l ? Map(l) : null,
            CrimeStat = st?.CrimeStat ?? previous?.CrimeStat ?? 0,
            PlayerName = st is null ? previous?.PlayerName : Text(st.PlayerName),
            TrackedContract = contract,
        };
    }

    private static ScLocation? Map(ActorLocation l)
    {
        var hierarchy = l.Hierarchy.Select(Map).ToArray();
        var jurisdiction = l.Jurisdiction is { } j ? Map(j) : null;
        if (hierarchy.Length == 0 && jurisdiction is null && !l.ArmisticeZone) return null; // unknown
        return new ScLocation(hierarchy, jurisdiction, l.ArmisticeZone);
    }

    private static ScLocationName Map(LocationName n) => new(n.Id, n.DisplayName);

    public static ScContractDetails Map(ContractDetails d) => new(
        Text(d.ContractId), Text(d.Title), Text(d.GiverName),
        d.CurrentObjective is { } o ? Text(o.Text) : null,
        d.ObjectivesCompleted, d.ObjectivesTotal,
        d.HasEndsAtUnixMs ? DateTimeOffset.FromUnixTimeMilliseconds(d.EndsAtUnixMs) : null);

    private static ScGameState Map(GameState s) => s switch
    {
        GameState.FrontEnd => ScGameState.FrontEnd,
        GameState.Loading => ScGameState.Loading,
        GameState.InGame => ScGameState.InGame,
        _ => ScGameState.Unknown,
    };

    private static ScLocomotion Map(ActorLocomotionState s) => s switch
    {
        ActorLocomotionState.OnFoot => ScLocomotion.OnFoot,
        ActorLocomotionState.Eva => ScLocomotion.Eva,
        ActorLocomotionState.Seated => ScLocomotion.Seated,
        _ => ScLocomotion.Unknown,
    };

    private static ScCrewRole Map(ActorCrewRole r) => r switch
    {
        ActorCrewRole.Pilot => ScCrewRole.Pilot,
        ActorCrewRole.Gunner => ScCrewRole.Gunner,
        ActorCrewRole.Crew => ScCrewRole.Crew,
        _ => ScCrewRole.Unknown,
    };

    /// <summary>Unspecified is the zero sentinel: null, as if not sent.</summary>
    private static ScOperatorMode? Map(ActorOperatorMode m) => m switch
    {
        ActorOperatorMode.Unspecified => null,
        ActorOperatorMode.Inactive => ScOperatorMode.Inactive,
        ActorOperatorMode.Flight => ScOperatorMode.Flight,
        ActorOperatorMode.Combat => ScOperatorMode.Combat,
        ActorOperatorMode.Turret => ScOperatorMode.Turret,
        ActorOperatorMode.Missile => ScOperatorMode.Missile,
        ActorOperatorMode.Scanning => ScOperatorMode.Scanning,
        ActorOperatorMode.Mining => ScOperatorMode.Mining,
        ActorOperatorMode.QuantumNavigation => ScOperatorMode.QuantumNavigation,
        ActorOperatorMode.Refuel => ScOperatorMode.Refuel,
        ActorOperatorMode.Salvage => ScOperatorMode.Salvage,
        _ => ScOperatorMode.Unknown,
    };

    private static ScDeployment Map(VehicleComponentDeploymentState s) => s switch
    {
        VehicleComponentDeploymentState.Retracted => ScDeployment.Retracted,
        VehicleComponentDeploymentState.Deploying => ScDeployment.Deploying,
        VehicleComponentDeploymentState.Deployed => ScDeployment.Deployed,
        VehicleComponentDeploymentState.Retracting => ScDeployment.Retracting,
        _ => ScDeployment.Unknown,
    };

    private static ScVehicleType Map(VehicleType t) => t switch
    {
        VehicleType.Spaceship => ScVehicleType.Spaceship,
        VehicleType.Ground => ScVehicleType.Ground,
        VehicleType.Gravlev => ScVehicleType.Gravlev,
        VehicleType.Boat => ScVehicleType.Boat,
        _ => ScVehicleType.Unknown,
    };

    private static ScMasterMode Map(VehicleMasterMode m) => m switch
    {
        VehicleMasterMode.Navigation => ScMasterMode.Navigation,
        VehicleMasterMode.Scm => ScMasterMode.Scm,
        VehicleMasterMode.Stealth => ScMasterMode.Stealth,
        _ => ScMasterMode.Unknown,
    };

    private static ScDoorOpenState Map(VehicleDoorState.Types.DoorOpenState s) => s switch
    {
        VehicleDoorState.Types.DoorOpenState.Opened => ScDoorOpenState.Open,
        VehicleDoorState.Types.DoorOpenState.Closed => ScDoorOpenState.Closed,
        _ => ScDoorOpenState.Unknown,
    };

    private static ScDoorLockState Map(VehicleDoorState.Types.DoorLockState s) => s switch
    {
        VehicleDoorState.Types.DoorLockState.Unlocked => ScDoorLockState.Unlocked,
        VehicleDoorState.Types.DoorLockState.Locked => ScDoorLockState.Locked,
        _ => ScDoorLockState.Unknown,
    };

    /// <summary>
    /// A vehicle level (hull, shields, fuels), clamped to 0..1. The official field catalog types these as 0..1
    /// ratios (shown ×100 as percent), so a value above 1 is no longer read as a percentage.
    /// </summary>
    internal static float Frac(float v) => float.IsFinite(v) ? Math.Clamp(v, 0f, 1f) : 0f;

    /// <summary>
    /// An altitude, m; null in space. The field catalog's sentinel: older builds sent FLT_MAX instead of leaving the
    /// field unset, so a non-finite value or one at or beyond 1,000,000 m also reads as "in space".
    /// </summary>
    internal static float? Altitude(float v) => float.IsFinite(v) && Math.Abs(v) < 1_000_000f ? v : null;

    private static ScGauge? G(Gauge? g) => g is null ? null : new ScGauge(g.Current, g.Max);

    /// <summary>Empty text is the zero sentinel: null.</summary>
    private static string? Text(string s) => s.Length > 0 ? s : null;

    /// <summary>A Unix-ms clock; 0 (not sent) is null.</summary>
    private static DateTimeOffset? UnixMs(long ms) => ms != 0 ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;

    /// <summary>"OnFoot" → "On foot"; "Unspecified" → <paramref name="unknown"/>.</summary>
    internal static string Words(string name, string unknown)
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

    public static ScTelemetryEventKind Kind(GameEvent.Types.GameEventType t) => t switch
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
