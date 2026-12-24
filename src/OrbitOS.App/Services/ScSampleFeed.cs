using Sc.Game.Telemetry.V1;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.Services;

/// <summary>
/// Developer mode for the EXPERIMENTAL Star Citizen dashboard: random-but-plausible telemetry and Game.log
/// events, so every Star Citizen card (and its alerts) can be exercised without the game running. The telemetry
/// is built as official 5.0 frames (<c>sc.game.telemetry.v1</c>) and merged by the same
/// <see cref="ScTelemetryState"/> as the live stream; the log events go through the same
/// <see cref="StarCitizenSession"/> and <see cref="ScEarningsTracker"/> as the real ones. Each shuffle picks a
/// scenario (on foot, EVA, flight, quantum, mining, combat, turret) covering location, the tracked contract,
/// CrimeStat, operator modes, quantum travel, warning lights and debug info. Only used behind <c>FeatureFlags.DeveloperTools</c> with developer mode on.
/// </summary>
public sealed class ScSampleFeed
{
    private static readonly string[] Ships = ["DRAK_Cutlass_Black", "RSI_Constellation_Taurus", "ANVL_Carrack", "MISC_Freelancer_MAX", "AEGS_Gladius"];
    private static readonly string[] Locations = ["RR_P3_LEO", "RR_MIC_LEO", "RR_HUR_LEO", "Area18", "Lorville", "Outpost_OLP_Pyro2_Ashgrove"];
    private static readonly string[] Jurisdictions = ["microTech", "Hurston Dynamics", "ArcCorp", "Crusader Industries", "Ungoverned"];
    private static readonly string[] Contracts = ["Covalex Local Delivery", "Bounty: Kill VLRT Target", "Salvage Contract: Derelict", "Hauling: Stanton to Pyro"];
    private static readonly string[] Objectives = ["Pick up the package", "Travel to the drop-off", "Deliver the package", "Eliminate the target"];
    private static readonly string[] Party = ["NovaRider", "Kestrel_7", "DustDevil"];

    /// <summary>What the player is doing in a sample snapshot.</summary>
    public enum Scenario
    {
        /// <summary>Walking around a landing zone or station.</summary>
        OnFoot,
        /// <summary>Floating outside in zero-G.</summary>
        Eva,
        /// <summary>Flying in atmosphere.</summary>
        Flight,
        /// <summary>Aligning for or in quantum travel.</summary>
        Quantum,
        /// <summary>Mining over a moon.</summary>
        Mining,
        /// <summary>A dogfight: weapons, countermeasures, warning lights.</summary>
        Combat,
        /// <summary>Crewing a manned turret.</summary>
        Turret,
    }

    private readonly Random _rng;
    private readonly ScTelemetryState _telemetry = new();
    private long _balance;
    private ulong _sequence = 10_000;
    private uint _contractRevision;

    /// <summary>Creates a feed; pass a seed for a repeatable one.</summary>
    public ScSampleFeed(int? seed = null)
    {
        _rng = seed is { } s ? new Random(s) : new Random();
        _balance = _rng.Next(200_000, 3_000_000);
    }

    /// <summary>The snapshot the dashboard shows until the next <see cref="Shuffle"/>.</summary>
    public ScTelemetrySnapshot Snapshot { get; private set; } = ScTelemetrySnapshot.Empty;

    /// <summary>The scenario of the current <see cref="Snapshot"/>.</summary>
    public Scenario CurrentScenario { get; private set; }

    /// <summary>The last official frame built, as the game would have sent it.</summary>
    public TelemetryStreamResponse? LastFrame { get; private set; }

    /// <summary>
    /// A fresh scenario: a log session (login, location, contracts, injuries, party, purchases...) and a matching
    /// telemetry snapshot, sometimes in a ship and sometimes on foot, with some vitals low enough to raise alerts.
    /// The returned events are timestamped over the last hour so the earnings rate and timers have something to show.
    /// </summary>
    public IReadOnlyList<GameLogEvent> Shuffle(DateTimeOffset now)
    {
        var events = new List<GameLogEvent>();
        var t = now.AddMinutes(-55);
        DateTimeOffset Next(int minSeconds = 30, int maxSeconds = 240) => t = t.AddSeconds(_rng.Next(minSeconds, maxSeconds));

        events.Add(new LogStarted(t));
        events.Add(new GameVersionDetected(t, "5.0.0.0"));
        events.Add(new ChannelDetected(t, "LIVE"));
        events.Add(new PlayerLoggedIn(Next(), "DevPilot"));
        events.Add(new JoinedShard(Next(), "pub_use1b_00000000_000"));
        events.Add(new EnteredUniverse(Next()));
        events.Add(new PlayerSpawned(Next()));
        var location = Pick(Locations);
        events.Add(new LocationChanged(Next(), location));
        events.Add(new JurisdictionEntered(Next(), Pick(Jurisdictions)));
        events.Add(new ArmisticeChanged(Next(), _rng.Next(2) == 0));
        events.Add(new MonitoredSpaceChanged(Next(), _rng.Next(4) != 0));

        foreach (var member in Party.Take(_rng.Next(0, Party.Length + 1)))
            events.Add(new PartyMemberChanged(Next(), member, true));

        var ship = Pick(Ships);
        events.Add(new ShipControlChanged(Next(), ship, true));
        var jumps = _rng.Next(1, 4);
        for (var i = 0; i < jumps; i++)
        {
            events.Add(new QuantumTargetSelected(Next(), Pick(Locations), ship));
            events.Add(new QuantumArrived(Next(60, 180), ship));
        }

        var contracts = Contracts.OrderBy(_ => _rng.Next()).Take(_rng.Next(1, 4)).ToList();
        foreach (var title in contracts)
        {
            events.Add(new ContractUpdated(Next(), ContractChange.Accepted, title, null));
            foreach (var o in Objectives.Take(_rng.Next(1, Objectives.Length)))
            {
                events.Add(new ObjectiveUpdated(Next(), o, false));
                if (_rng.Next(2) == 0) events.Add(new ObjectiveUpdated(Next(), o, true));
            }
        }
        if (_rng.Next(3) != 0) events.Add(new ContractUpdated(Next(), ContractChange.Completed, contracts[0], null));

        events.Add(new ShopPurchaseRequested(Next(), "Cubby Blast", "medpen_01", 2, 1_200));
        events.Add(new ShopResult(Next(5, 10), "Cubby Blast", true, "Buying"));
        if (_rng.Next(2) == 0) events.Add(new FundsReceived(Next(), Pick(Party), _rng.Next(1, 20) * 5_000));
        if (_rng.Next(2) == 0)
        {
            events.Add(new CrimeCommitted(Next(), "Trespassing"));
            events.Add(new CrimeStatChanged(Next(), +1));
        }
        if (_rng.Next(2) == 0) events.Add(new InjuryDetected(Next(), Pick(["Minor", "Moderate", "Severe"]), Pick(["Left Arm", "Torso", "Right Leg", "Head"]), _rng.Next(1, 4)));
        if (_rng.Next(3) == 0) events.Add(new HudNotification(Next(), "Hangar request accepted", null));
        if (_rng.Next(2) == 0) events.Add(new HudNotification(Next(), "Refinery work order completed (sample)", null));

        var inShip = _rng.Next(3) != 0;
        if (!inShip) events.Add(new ShipControlChanged(Next(), ship, false));
        if (inShip && _rng.Next(2) == 0) events.Add(new QuantumTargetSelected(now.AddSeconds(-5), Pick(Locations), ship));

        var scenario = inShip
            ? Pick([Scenario.Flight, Scenario.Quantum, Scenario.Mining, Scenario.Combat, Scenario.Turret])
            : _rng.Next(4) == 0 ? Scenario.Eva : Scenario.OnFoot;
        var tracked = _rng.Next(4) != 0 ? contracts[^1] : null;
        Snapshot = BuildSnapshot(now, ship, scenario, location, events.OfType<JurisdictionEntered>().Last().Jurisdiction,
            events.OfType<ArmisticeChanged>().Last().Inside, tracked);
        return events;
    }

    /// <summary>
    /// Moves the balance as the log events just played would have: contract rewards, purchases and transfers
    /// land a moment after their events, so the earnings card attributes them. Returns (time, balance) readings in order.
    /// </summary>
    public IReadOnlyList<(DateTimeOffset At, long Balance)> BalanceReadings(IReadOnlyList<GameLogEvent> played)
    {
        var readings = new List<(DateTimeOffset, long)>();
        if (played.Count == 0) return readings;
        readings.Add((played[0].Timestamp, _balance));
        foreach (var e in played)
        {
            long delta = e switch
            {
                ContractUpdated { Change: ContractChange.Completed } => _rng.Next(10, 60) * 1_000,
                ShopResult { Success: true, Kind: "Buying" } => -2_400,
                FundsReceived f => f.Amount,
                _ => 0,
            };
            if (delta == 0) continue;
            _balance += delta;
            readings.Add((e.Timestamp.AddSeconds(3), _balance));
        }
        if (_rng.Next(2) == 0)
        {
            _balance -= 3_500; // a fine or a refuel the log says nothing about
            readings.Add((played[^1].Timestamp.AddSeconds(30), _balance));
        }
        Snapshot = Snapshot with { Actor = Snapshot.Actor is { } a ? a with { Balance = _balance } : null };
        return readings;
    }

    /// <summary>Builds one official frame for <paramref name="scenario"/> and merges it like a live one.</summary>
    private ScTelemetrySnapshot BuildSnapshot(DateTimeOffset now, string ship, Scenario scenario, string location, string jurisdiction,
        bool armistice, string? trackedContract)
    {
        CurrentScenario = scenario;
        var frame = new TelemetryStreamResponse
        {
            Header = new FrameHeader { Sequence = ++_sequence, GameTimeUnixMs = now.ToUnixTimeMilliseconds() },
            Game = new GameFrame { State = GameState.InGame, GameMode = "SC_Default", MenuOpen = _rng.Next(10) == 0, Debug = Debug(now) },
            Actor = Actor(scenario, location, jurisdiction, armistice, trackedContract),
        };
        if (scenario is not (Scenario.OnFoot or Scenario.Eva)) frame.Vehicle = new VehicleFrame { State = Vehicle(ship, scenario) };
        if (scenario is Scenario.Combat or Scenario.Turret) frame.Weapons = Weapons(scenario);
        if (scenario is Scenario.Turret) frame.Turret = new TurretFrame { LightAmplification = _rng.Next(2) == 0 };

        frame.Events = new EventsFrame();
        if (_rng.Next(3) == 0) frame.Events.Events.Add(new GameEvent { Type = GameEvent.Types.GameEventType.ActorDowned });
        frame.Events.Events.Add(new GameEvent
        {
            Type = frame.Vehicle is null ? GameEvent.Types.GameEventType.ActorLeaveSeat : GameEvent.Types.GameEventType.ActorEnterSeat,
        });
        LastFrame = frame;
        var snapshot = _telemetry.Apply(frame, now);
        return snapshot with { Frames = _rng.Next(1_000, 50_000) };
    }

    private float Level(double lowChance) => _rng.NextDouble() < lowChance ? (float)_rng.NextDouble() * 0.2f : 0.5f + (float)_rng.NextDouble() * 0.5f;

    private GameDebugInfo Debug(DateTimeOffset now)
    {
        var fps = 25 + (float)_rng.NextDouble() * 60;
        return new GameDebugInfo
        {
            Fps = fps,
            FrameTimeMs = 1000 / fps,
            MainThreadMs = 600 / fps,
            RenderThreadMs = 450 / fps,
            GpuMs = 700 / fps,
            Vram = new VideoMemory { UsedMb = (uint)_rng.Next(5_000, 11_500), BudgetMb = 11_800 },
            Network = new NetworkStats
            {
                PingMs = _rng.Next(20, 220),
                PacketLossPercent = _rng.Next(5) == 0 ? (float)_rng.NextDouble() * 4 : 0,
                BitsPerSecondIn = (uint)_rng.Next(150_000, 900_000),
                BitsPerSecondOut = (uint)_rng.Next(40_000, 200_000),
            },
            Server = new ServerPerformance { Fps = _rng.Next(5, 31), MinFrameTimeMs = 30, MaxFrameTimeMs = _rng.Next(40, 400), HitchCount = (uint)_rng.Next(0, 12) },
            UniverseTimeUnixMs = now.AddYears(930).ToUnixTimeMilliseconds(),
            ShardId = "pub_use1b_00000000_000",
            ShardName = "US East 000",
        };
    }

    private ActorFrame Actor(Scenario scenario, string location, string jurisdiction, bool armistice, string? trackedContract)
    {
        var seated = scenario is not (Scenario.OnFoot or Scenario.Eva);
        var eva = scenario == Scenario.Eva;
        var vitals = new ActorVitals
        {
            Health = new Gauge { Current = Level(0.2) * 100, Max = 100 },
            Oxygen = new Gauge { Current = Level(eva ? 0.5 : 0.1), Max = 1 },
            Hunger = new Gauge { Current = Level(0.25) * 100, Max = 100 },
            Thirst = new Gauge { Current = Level(0.25) * 100, Max = 100 },
            BodyTemperature = new Gauge { Current = _rng.Next(5) == 0 ? 39.2f : 36.5f + (float)_rng.NextDouble(), Max = 100 },
            HeartRate = 60 + _rng.Next(0, 70),
            Gravity = seated ? 1f : (float)Math.Round(_rng.NextDouble() * 1.2, 2),
            Pressure = eva ? 0 : (float)Math.Round(0.6 + _rng.NextDouble() * 0.5, 2),
            IntoxicationLevel = _rng.Next(8) == 0 ? _rng.Next(1, 4) : 0,
        };
        var state = new ActorState
        {
            Locomotion = seated ? ActorLocomotionState.Seated : eva ? ActorLocomotionState.Eva : ActorLocomotionState.OnFoot,
            UecBalance = _balance,
            PlayerName = "DevPilot",
            CrimeStat = _rng.Next(3) == 0 ? (uint)_rng.Next(1, 6) : 0,
            Location = new ActorLocation
            {
                Hierarchy =
                {
                    new LocationName { Id = location.Contains("Pyro", StringComparison.Ordinal) ? "Pyro" : "Stanton", DisplayName = location.Contains("Pyro", StringComparison.Ordinal) ? "Pyro" : "Stanton" },
                    new LocationName { Id = location, DisplayName = ScNames.Location(location) },
                },
                ArmisticeZone = armistice,
            },
        };
        if (jurisdiction != "Ungoverned") state.Location.Jurisdiction = new LocationName { Id = jurisdiction.Replace(" ", "", StringComparison.Ordinal), DisplayName = jurisdiction };
        if (seated)
        {
            state.CrewRole = scenario == Scenario.Turret ? ActorCrewRole.Gunner : ActorCrewRole.Pilot;
            state.SeatName = scenario == Scenario.Turret ? "Top turret" : "Pilot seat";
            state.OperatorMode = scenario switch
            {
                Scenario.Quantum => ActorOperatorMode.QuantumNavigation,
                Scenario.Mining => ActorOperatorMode.Mining,
                Scenario.Combat => ActorOperatorMode.Combat,
                Scenario.Turret => ActorOperatorMode.Turret,
                _ => Pick([ActorOperatorMode.Flight, ActorOperatorMode.Scanning, ActorOperatorMode.Inactive]),
            };
        }
        if (trackedContract is not null)
        {
            _contractRevision++;
            state.TrackedContract = new ActorContract { Revision = _contractRevision };
            if (_rng.Next(5) != 0) // sometimes the details of the new revision have not arrived yet
            {
                var total = (uint)_rng.Next(2, Objectives.Length + 1);
                state.TrackedContract.Details = new ContractDetails
                {
                    ContractId = trackedContract.Replace(" ", "_", StringComparison.Ordinal),
                    Title = trackedContract,
                    GiverName = Pick(["Covalex Shipping", "Bounty Hunters Guild", "Hurston Security", "Red Wind Linehaul"]),
                    CurrentObjective = new ContractObjective { Text = Pick(Objectives) },
                    ObjectivesCompleted = (uint)_rng.Next(0, (int)total),
                    ObjectivesTotal = total,
                };
                if (_rng.Next(2) == 0) state.TrackedContract.Details.EndsAtUnixMs = DateTimeOffset.UtcNow.AddMinutes(_rng.Next(5, 90)).ToUnixTimeMilliseconds();
            }
        }
        return new ActorFrame
        {
            Vitals = vitals,
            State = state,
            Environment = new ActorEnvironment
            {
                ExternalTemperature = eva ? -180 : _rng.Next(-20, 45),
                BreathableAtmosphere = !eva,
                AmbientRadiationRate = _rng.Next(6) == 0 ? (float)_rng.NextDouble() : 0,
            },
        };
    }

    private VehicleState Vehicle(string ship, Scenario scenario)
    {
        var landed = scenario == Scenario.Flight && _rng.Next(3) == 0;
        var inAtmosphere = scenario is Scenario.Flight or Scenario.Mining;
        var name = ScNames.Ship(ship);
        VehicleAnnunciator.Types.AnnunciatorState Light(int warnOneIn) =>
            _rng.Next(warnOneIn) != 0 ? VehicleAnnunciator.Types.AnnunciatorState.Nominal
            : Pick([VehicleAnnunciator.Types.AnnunciatorState.MinorOn, VehicleAnnunciator.Types.AnnunciatorState.MinorFlashing,
                    VehicleAnnunciator.Types.AnnunciatorState.MajorOn, VehicleAnnunciator.Types.AnnunciatorState.MajorFlashing]);
        var combat = scenario == Scenario.Combat;
        var instruments = new VehicleFlightInstruments
        {
            Speed = landed ? 0 : scenario == Scenario.Mining ? (float)_rng.NextDouble() : _rng.Next(0, 1_200),
            HydrogenFuel = Level(0.2),
            QuantumFuel = Level(0.3),
            GMeter = new Gauge { Current = combat ? 2 + (float)_rng.NextDouble() * 5 : 1, Max = 7.5f },
            Boost = new VehicleThrusterBoost { Engaged = combat && _rng.Next(2) == 0, Output = combat ? 0.8f : 0, Reserves = Level(0.2), Critical = _rng.Next(8) == 0 },
            RadarAltitude = inAtmosphere && !landed ? _rng.Next(5, 2_000) : 0,
            VerticalSpeedIndicator = landed ? 0 : _rng.Next(-30, 30),
            AtmosphericDensity = inAtmosphere ? (float)Math.Round(_rng.NextDouble() * 1.2, 2) : 0,
            Heading = _rng.Next(0, 360),
        };
        if (inAtmosphere) instruments.Altitude = landed ? 120 : _rng.Next(200, 40_000);
        var shields = _rng.Next(5) == 0 ? 0f : Level(0.1);
        var state = new VehicleState
        {
            Name = name,
            ClassName = ship,
            Manufacturer = name.Split(' ')[0],
            Type = VehicleType.Spaceship,
            LightsEnabled = _rng.Next(2) == 0,
            Health = Level(0.2),
            Doors = new VehicleDoorState { OpenState = VehicleDoorState.Types.DoorOpenState.Closed, LockState = VehicleDoorState.Types.DoorLockState.Locked },
            Annunciators = new VehicleAnnunciator
            {
                Pwr = Light(12), Wpn = Light(8), Thr = Light(12), Shld = Light(combat ? 3 : 10), Cool = Light(scenario == Scenario.Mining ? 3 : 10),
                Qdrv = Light(scenario == Scenario.Quantum ? 3 : 12), Radr = Light(12), Prox = Light(landed ? 2 : 12),
                Hit = combat ? Light(2) : VehicleAnnunciator.Types.AnnunciatorState.Nominal,
                Misl = combat ? Light(3) : VehicleAnnunciator.Types.AnnunciatorState.Nominal,
            },
            Flight = new VehicleFlight
            {
                State = new VehicleFlightState
                {
                    IsLanded = landed,
                    Gear = landed ? VehicleComponentDeploymentState.Deployed : VehicleComponentDeploymentState.Retracted,
                },
                Settings = new VehicleFlightSettings
                {
                    IfcsCoupled = new Availability { Enabled = true, Active = _rng.Next(5) != 0 },
                    IfcsEsp = new Availability { Enabled = true, Active = combat },
                    IfcsGravityCompensation = new Availability { Enabled = true, Active = true },
                    IfcsGSafe = new Availability { Enabled = true, Active = _rng.Next(4) != 0 },
                    IfcsCruiseMode = new Availability { Enabled = true, Active = scenario == Scenario.Flight && _rng.Next(3) == 0 },
                    IfcsSpeedLimiter = new Availability { Enabled = true, Active = _rng.Next(2) == 0 },
                    IfcsProximityAssist = new Availability { Enabled = true, Active = true },
                    IfcsStability = new Availability { Enabled = true, Active = true },
                    IfcsCore = new Availability { Enabled = true, Active = true },
                    CoursePrediction = true,
                },
                Instruments = instruments,
            },
            Power = new VehiclePowerState
            {
                Powerplants = true, Engines = true, Weapons = _rng.Next(3) != 0, Coolers = true, LifeSupport = true,
                GravityGenerators = true, Sensors = true, ShieldGenerators = _rng.Next(4) != 0, ShieldEmitters = true,
            },
            Shields = new VehicleShields { Level = shields, Faces = { shields, shields, Math.Max(0, shields - 0.1f), shields } },
            MasterMode = new VehicleMasterModeState { Mode = combat || scenario == Scenario.Mining ? VehicleMasterMode.Scm : VehicleMasterMode.Navigation, Spooled = _rng.Next(4) != 0 },
            QuantumTravel = new VehicleQuantumTravel { State = QuantumTravelState.Idle },
        };
        if (scenario == Scenario.Quantum)
        {
            var dest = new LocationName { Id = Pick(Locations), DisplayName = "" };
            dest.DisplayName = ScNames.Location(dest.Id);
            if (_rng.Next(2) == 0)
                state.QuantumTravel = new VehicleQuantumTravel
                {
                    State = QuantumTravelState.Aligning, SpoolRatio = (float)_rng.NextDouble(), CalibrationRatio = (float)_rng.NextDouble(), Destination = dest,
                };
            else
                state.QuantumTravel = new VehicleQuantumTravel
                {
                    State = QuantumTravelState.Traveling, SpoolRatio = 1, CalibrationRatio = 1, Destination = dest,
                    EtaSeconds = _rng.Next(5, 240), RemainingDistanceM = _rng.Next(1, 60) * 1e9,
                };
        }
        return state;
    }

    private WeaponsFrame Weapons(Scenario scenario)
    {
        var frame = new WeaponsFrame
        {
            Settings = new WeaponsSettings { UseLagPips = true, GimbalsLocked = _rng.Next(2) == 0, StaggeredFire = _rng.Next(2) == 0 },
            PresetIndex = (uint)_rng.Next(0, 3),
        };
        frame.PresetName = frame.PresetIndex == 0 ? "All Weapons" : "";
        var names = scenario == Scenario.Turret ? new[] { "M5A Laser Cannon", "M5A Laser Cannon" } : new[] { "CF-337 Panther Repeater", "CF-337 Panther Repeater", "Behring M3A Laser Cannon", "MSD-442 Missile Rack", "MSD-442 Missile Rack" };
        foreach (var n in names)
            frame.Weapons.Add(new WeaponState { Name = n, IsPowered = _rng.Next(6) != 0, ReadyToFire = _rng.Next(4) != 0, ContainedInPreset = _rng.Next(4) != 0 });
        frame.Countermeasures.Add(new Countermeasures { Type = Countermeasures.Types.CountermeasureType.Decoy, Amount = (uint)_rng.Next(0, 16) });
        frame.Countermeasures.Add(new Countermeasures { Type = Countermeasures.Types.CountermeasureType.Noise, Amount = (uint)_rng.Next(0, 8) });
        return frame;
    }

    private T Pick<T>(T[] options) => options[_rng.Next(options.Length)];
}
