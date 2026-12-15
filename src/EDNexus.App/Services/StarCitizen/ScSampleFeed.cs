using StarCitizen.GameLog;
using StarCitizen.Telemetry;

namespace EDNexus.App.Services.StarCitizen;

/// <summary>
/// Developer mode for the EXPERIMENTAL Star Citizen dashboard: random-but-plausible telemetry snapshots and
/// Game.log events, so every Star Citizen card (and its alerts) can be exercised without the game running.
/// The log events go through the same <see cref="StarCitizenSession"/> and <see cref="ScEarningsTracker"/>
/// as the real ones. Only used behind <c>FeatureFlags.DeveloperTools</c> with developer mode on.
/// </summary>
public sealed class ScSampleFeed
{
    private static readonly string[] Ships = ["DRAK_Cutlass_Black", "RSI_Constellation_Taurus", "ANVL_Carrack", "MISC_Freelancer_MAX", "AEGS_Gladius"];
    private static readonly string[] Locations = ["RR_P3_LEO", "RR_MIC_LEO", "RR_HUR_LEO", "Area18", "Lorville", "Outpost_OLP_Pyro2_Ashgrove"];
    private static readonly string[] Jurisdictions = ["microTech", "Hurston Dynamics", "ArcCorp", "Crusader Industries", "Ungoverned"];
    private static readonly string[] Contracts = ["Covalex Local Delivery", "Bounty: Kill VLRT Target", "Salvage Contract: Derelict", "Hauling: Stanton to Pyro"];
    private static readonly string[] Objectives = ["Pick up the package", "Travel to the drop-off", "Deliver the package", "Eliminate the target"];
    private static readonly string[] Party = ["NovaRider", "Kestrel_7", "DustDevil"];

    private readonly Random _rng;
    private long _balance;
    private long _events;
    private readonly List<ScTelemetryEvent> _recentEvents = new();

    /// <summary>Creates a feed; pass a seed for a repeatable one.</summary>
    public ScSampleFeed(int? seed = null)
    {
        _rng = seed is { } s ? new Random(s) : new Random();
        _balance = _rng.Next(200_000, 3_000_000);
    }

    /// <summary>The snapshot the dashboard shows until the next <see cref="Shuffle"/>.</summary>
    public ScTelemetrySnapshot Snapshot { get; private set; } = ScTelemetrySnapshot.Empty;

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
        events.Add(new GameVersionDetected(t, "4.10.201.48085"));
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

        var inShip = _rng.Next(3) != 0;
        if (!inShip) events.Add(new ShipControlChanged(Next(), ship, false));
        if (inShip && _rng.Next(2) == 0) events.Add(new QuantumTargetSelected(now.AddSeconds(-5), Pick(Locations), ship));

        Snapshot = BuildSnapshot(now, ship, inShip);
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

    private ScTelemetrySnapshot BuildSnapshot(DateTimeOffset now, string ship, bool inShip)
    {
        float Level(double lowChance) => _rng.NextDouble() < lowChance ? (float)_rng.NextDouble() * 0.2f : 0.5f + (float)_rng.NextDouble() * 0.5f;

        var eva = !inShip && _rng.Next(4) == 0;
        var actor = new ScActor(
            new ScGauge(Level(0.2) * 100, 100),
            new ScGauge(Level(eva ? 0.5 : 0.1) * 100, 100),
            new ScGauge(Level(0.25) * 100, 100),
            new ScGauge(Level(0.25) * 100, 100),
            new ScGauge(_rng.Next(5) == 0 ? 39.2f : 36.5f + (float)_rng.NextDouble(), 100),
            60 + _rng.Next(0, 70),
            inShip ? 1f : (float)Math.Round(_rng.NextDouble() * 1.2, 2),
            inShip ? "Seated" : eva ? "EVA" : "On foot",
            inShip ? "Pilot" : "",
            inShip ? "Pilot seat" : "",
            _balance,
            eva ? -180 : _rng.Next(-20, 45),
            !eva);

        ScVehicle? vehicle = null;
        if (inShip)
        {
            var landed = _rng.Next(3) == 0;
            vehicle = new ScVehicle(
                ScNames.Ship(ship), ship, ScNames.Ship(ship).Split(' ')[0], "Spaceship",
                Level(0.2), _rng.Next(5) == 0 ? 0f : Level(0.1),
                landed ? 0 : _rng.Next(0, 1_200), Level(0.2), Level(0.3), landed ? 0 : _rng.Next(0, 40_000),
                landed, landed ? "Deployed" : "Retracted", Pick(["NAV", "SCM"]), _rng.Next(2) == 0, true, _rng.Next(2) == 0)
            {
                Heading = _rng.Next(0, 360),
                PowerGroups = new ScPowerGroups(true, true, _rng.Next(3) != 0, true, true, true, true, _rng.Next(4) != 0, true),
            };
        }

        if (_rng.Next(3) == 0) { _recentEvents.Add(new ScTelemetryEvent(now.AddSeconds(-20), ScTelemetryEventKind.Downed)); _events++; }
        _recentEvents.Add(new ScTelemetryEvent(now.AddSeconds(-10), inShip ? ScTelemetryEventKind.EnteredSeat : ScTelemetryEventKind.LeftSeat));
        _events++;
        if (_recentEvents.Count > 20) _recentEvents.RemoveRange(0, _recentEvents.Count - 20);
        return new ScTelemetrySnapshot(vehicle, actor, _recentEvents.ToArray(), _rng.Next(1_000, 50_000), now) { EventCount = _events };
    }

    private string Pick(string[] options) => options[_rng.Next(options.Length)];
}
