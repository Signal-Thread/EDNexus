using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using EDNexus.Core.Settings;
using StarCitizen.GameLog;
using StarCitizen.Telemetry;

namespace EDNexus.App.ViewModels;

/// <summary>
/// EXPERIMENTAL Star Citizen dashboard. While started it follows the game's local gRPC telemetry
/// (ship and character, live) and its Game.log (location, contracts, crime, party), and turns both into
/// display strings. <see cref="Refresh"/> runs on the UI thread from the main window's tick; the
/// telemetry stream and the log tail run off it.
/// </summary>
public sealed partial class StarCitizenViewModel : ObservableObject, IDisposable
{
    private const string None = "—";
    private readonly Func<StarCitizenSettings> _settings;
    private readonly StarCitizenSession _session = new();
    private CancellationTokenSource? _cts;
    private ScTelemetryClient? _telemetry;
    private GameLogTailer? _tailer;
    private Task? _tailTask;
    private IReadOnlyList<GameLogEvent> _pendingLog = [];
    private readonly object _logLock = new();
    private string _contractsKey = "", _eventsKey = "";

    /// <summary>Creates the dashboard; nothing runs until <see cref="Start"/>.</summary>
    public StarCitizenViewModel(Func<StarCitizenSettings> settings) => _settings = settings;

    /// <summary>True between <see cref="Start"/> and <see cref="Stop"/>.</summary>
    public bool IsRunning => _cts is not null;

    // --- status
    [ObservableProperty] private string _telemetryStatus = "Telemetry: off";
    [ObservableProperty] private bool _telemetryLive;
    [ObservableProperty] private string _gameLogStatus = "Game.log: off";

    // --- pilot
    [ObservableProperty] private string _handle = None;
    [ObservableProperty] private string _balance = None;
    [ObservableProperty] private string _health = None;
    [ObservableProperty] private string _oxygen = None;
    [ObservableProperty] private string _hunger = None;
    [ObservableProperty] private string _thirst = None;
    [ObservableProperty] private string _bodyTemperature = None;
    [ObservableProperty] private string _activity = None;

    // --- ship
    [ObservableProperty] private bool _hasShip;
    [ObservableProperty] private string _shipName = "Not in a vehicle";
    [ObservableProperty] private string _shipMaker = "";
    [ObservableProperty] private string _shipHealth = None;
    [ObservableProperty] private string _shields = None;
    [ObservableProperty] private string _speed = None;
    [ObservableProperty] private string _hydrogen = None;
    [ObservableProperty] private string _quantumFuel = None;
    [ObservableProperty] private string _flightState = None;
    [ObservableProperty] private string _masterMode = None;

    // --- location
    [ObservableProperty] private string _location = None;
    [ObservableProperty] private string _jurisdiction = None;
    [ObservableProperty] private string _zones = None;
    [ObservableProperty] private string _shard = None;
    [ObservableProperty] private string _quantum = None;

    // --- contracts / session
    [ObservableProperty] private string _contractSummary = "No contracts yet";
    [ObservableProperty] private string _crime = None;
    [ObservableProperty] private string _injuries = None;
    [ObservableProperty] private string _deaths = None;
    [ObservableProperty] private string _party = None;
    [ObservableProperty] private string _money = None;

    /// <summary>Active contracts, each followed by its objectives ("  ✓ ..." / "  ○ ...").</summary>
    public ObservableCollection<string> ContractLines { get; } = new();

    /// <summary>Newest-first event feed from Game.log and telemetry.</summary>
    public ObservableCollection<string> EventLines { get; } = new();

    /// <summary>Starts following telemetry and Game.log. Idempotent.</summary>
    public void Start()
    {
        if (_cts is not null) return;
        _cts = new CancellationTokenSource();
        var settings = _settings();

        _telemetry = new ScTelemetryClient(ScTelemetryProbe.DefaultHost, settings.TelemetryPort);
        var client = _telemetry;
        var ct = _cts.Token;
        _ = Task.Run(() => client.RunAsync(ct));

        var path = string.IsNullOrWhiteSpace(settings.GameLogPath) ? GameLogPaths.Resolve() : settings.GameLogPath;
        if (path is not null)
        {
            _tailer = new GameLogTailer(path);
            GameLogStatus = "Game.log: " + path;
        }
        else
        {
            GameLogStatus = $"Game.log: not found (set {GameLogPaths.OverrideEnvVar})";
        }
    }

    /// <summary>Stops both feeds. The last values stay on screen. Idempotent.</summary>
    public void Stop()
    {
        if (_cts is null) return;
        _cts.Cancel();
        _cts.Dispose();
        _cts = null;
        _telemetry = null;
        _tailer = null;
        TelemetryStatus = "Telemetry: off";
        TelemetryLive = false;
    }

    /// <inheritdoc />
    public void Dispose() => Stop();

    /// <summary>UI thread: pull new log lines (tailed off-thread) and the latest telemetry snapshot into the bindings.</summary>
    public void Refresh()
    {
        if (_cts is null) return;
        PumpGameLog();
        if (_telemetry is { } t) ShowTelemetry(t.Status, t.Snapshot);
        ShowSession();
    }

    private void PumpGameLog()
    {
        IReadOnlyList<GameLogEvent> ready;
        lock (_logLock) { ready = _pendingLog; _pendingLog = []; }
        foreach (var e in ready) _session.Apply(e);

        // One poll in flight at a time; the first one replays the whole file, so it must not block the UI.
        if (_tailer is { } tailer && (_tailTask is null || _tailTask.IsCompleted))
        {
            _tailTask = Task.Run(() =>
            {
                try
                {
                    var events = tailer.Poll();
                    if (events.Count == 0) return;
                    lock (_logLock) _pendingLog = _pendingLog.Count == 0 ? events : [.. _pendingLog, .. events];
                }
                catch (Exception ex) { Trace.TraceWarning("Star Citizen: Game.log poll failed: " + ex.Message); }
            });
        }
    }

    private void ShowTelemetry(ScTelemetryStatus status, ScTelemetrySnapshot snap)
    {
        TelemetryLive = status == ScTelemetryStatus.Connected;
        TelemetryStatus = status switch
        {
            ScTelemetryStatus.Connected when snap.Frames == 0 => "Telemetry: connected, waiting for you to spawn",
            ScTelemetryStatus.Connected => $"Telemetry: live ({snap.Frames:N0} frames)",
            ScTelemetryStatus.Connecting => $"Telemetry: waiting for the game on port {_settings().TelemetryPort}",
            _ => "Telemetry: off",
        };

        if (snap.Actor is { } a)
        {
            Balance = a.Balance > 0 || snap.Frames > 0 ? a.Balance.ToString("N0", CultureInfo.InvariantCulture) + " aUEC" : None;
            Health = Pct(a.Health?.Fraction);
            Oxygen = Pct(a.Oxygen?.Fraction);
            Hunger = Pct(a.Hunger?.Fraction);
            Thirst = Pct(a.Thirst?.Fraction);
            BodyTemperature = a.BodyTemperature is { } bt ? $"{bt.Current:0.#} °C" : None;
            var where = a.Locomotion.Length > 0 ? a.Locomotion : None;
            Activity = a.CrewRole.Length > 0 ? $"{where}, {a.CrewRole.ToLowerInvariant()}" : where;
        }

        if (snap.Vehicle is { } v)
        {
            HasShip = true;
            ShipName = v.Name.Length > 0 ? v.Name : ScNames.Ship(v.ClassName);
            ShipMaker = v.Manufacturer.Length > 0 ? $"{v.Manufacturer} · {v.Type}" : v.Type;
            ShipHealth = Pct(v.Health);
            Shields = v.Shields is { } s ? Pct(s) : None;
            Speed = $"{v.Speed:N0} m/s";
            Hydrogen = Pct(v.HydrogenFuel);
            QuantumFuel = Pct(v.QuantumFuel);
            FlightState = v.IsLanded ? "Landed" : v.Gear is { Length: > 0 } g ? $"Flying, gear {g.ToLowerInvariant()}" : "Flying";
            MasterMode = v.MasterMode is null ? None : v.MasterModeSpooled == true ? $"{v.MasterMode} (spooled)" : v.MasterMode;
        }
        else if (snap.Frames > 0)
        {
            HasShip = false;
            ShipName = "Not in a vehicle";
            ShipMaker = _session.LastShip is { } last ? "Last flown: " + ScNames.Ship(last) : "";
        }
    }

    private void ShowSession()
    {
        var s = _session;
        if (s.Handle is { } h) Handle = h;
        Location = s.Location is null ? None : ScNames.Location(s.Location);
        Jurisdiction = s.Jurisdiction ?? None;
        var zones = new List<string>();
        if (s.InArmistice == true) zones.Add("Armistice");
        if (s.InMonitoredSpace is { } m) zones.Add(m ? "Monitored" : "Unmonitored");
        if (s.OnPrivateProperty == true) zones.Add("Private property");
        Zones = zones.Count == 0 ? None : string.Join(" · ", zones);
        Shard = s.Shard is null ? None : $"{ScNames.ShardRegion(s.Shard)} · {s.GameVersion ?? "?"} {s.Channel}".Trim();
        Quantum = s.QuantumDestination is { } dest ? $"Heading to {ScNames.Location(dest)}" : $"{s.QuantumJumps} jumps this session";
        if (_telemetry?.Snapshot.Vehicle is null && s.CurrentShip is { } piloting)
        {
            // No telemetry: the log still knows which ship the player is flying.
            HasShip = true;
            ShipName = ScNames.Ship(piloting);
        }

        ContractSummary = $"{s.ActiveContracts.Count} active · {s.ContractsCompleted} done · {s.ContractsFailed} failed";
        var lines = new List<string>();
        foreach (var c in s.ActiveContracts.Values.OrderBy(c => c.AcceptedAt))
        {
            lines.Add(c.Title);
            lines.AddRange(c.Objectives.Select(o => (o.Done ? "   ✓ " : "   ○ ") + o.Objective));
        }
        SyncLines(ContractLines, lines, ref _contractsKey);

        Crime = s.Crimes.Count == 0 && s.CrimeStatDelta == 0 ? "Clean" :
            $"{string.Join(", ", s.Crimes.Distinct())} (CrimeStat {s.CrimeStatDelta:+0;-0;0})".TrimStart(' ');
        Injuries = s.Injuries.Count == 0 ? "None" : string.Join(", ", s.Injuries.Select(kv => $"{kv.Key} {kv.Value}"));
        Deaths = s.Kills > 0 ? $"{s.Deaths} deaths · {s.Kills} kills" : $"{s.Deaths} deaths";
        Party = s.Party.Count == 0 ? "Solo" : string.Join(", ", s.Party);
        Money = $"+{s.FundsReceived.ToString("N0", CultureInfo.InvariantCulture)} received · −{s.ShopSpend.ToString("N0", CultureInfo.InvariantCulture)} shops";

        var feed = s.Recent.Reverse().Select(Describe).Where(d => d is not null).Take(14).Cast<string>().ToList();
        SyncLines(EventLines, feed, ref _eventsKey);
    }

    private static void SyncLines(ObservableCollection<string> target, List<string> lines, ref string key)
    {
        var k = string.Join('\n', lines);
        if (k == key) return;
        key = k;
        target.Clear();
        foreach (var l in lines) target.Add(l);
    }

    private static string? Describe(GameLogEvent e)
    {
        var text = e switch
        {
            LocationChanged l => "Arrived at " + ScNames.Location(l.Location),
            JurisdictionEntered j => "Entered " + j.Jurisdiction + " jurisdiction",
            ArmisticeChanged a => a.Inside ? "Entered armistice zone" : "Left armistice zone",
            QuantumTargetSelected q => "Quantum target " + ScNames.Location(q.Destination),
            QuantumArrived => "Quantum arrival",
            ShipControlChanged c => (c.Boarded ? "Took the controls of " : "Left the pilot seat of ") + ScNames.Ship(c.Ship),
            ContractUpdated c => $"Contract {c.Change.ToString().ToLowerInvariant()}: {c.Title}",
            ObjectiveUpdated o => (o.Completed ? "Objective done: " : "New objective: ") + o.Objective,
            BlueprintReceived b => "Blueprint: " + b.Blueprint,
            FundsReceived f => $"{f.From} sent {f.Amount.ToString("N0", CultureInfo.InvariantCulture)} aUEC",
            ShopResult { Success: true } r => $"{r.Kind} at {r.Shop}",
            CrimeCommitted c => "Crime: " + c.Crime,
            InjuryDetected i => $"{i.Severity} injury: {i.BodyPart}",
            MedBedHealed => "Treated in a med bed",
            PlayerDied => "Died",
            ActorKilled k => $"{k.Killer} killed {k.Victim}",
            PartyMemberChanged p => $"{p.Member} {(p.Connected ? "joined" : "left")}",
            JoinedShard s => "Joined shard " + ScNames.ShardRegion(s.Shard),
            Disconnected d => "Disconnected: " + d.Reason,
            HudNotification n => n.Text.Replace('\n', ' '),
            _ => null,
        };
        return text is null ? null : $"{e.Timestamp.ToLocalTime():HH:mm}  {text}";
    }

    private static string Pct(double? fraction) => fraction is { } f ? $"{Math.Clamp(f, 0, 1) * 100:0}%" : None;
    private static string Pct(float fraction) => Pct((double)fraction);
}
