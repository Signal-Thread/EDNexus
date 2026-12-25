using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexus.Core.Telemetry;
using Nexus.UI.Telemetry;
using OrbitOS.App.Services;
using OrbitOS.App.Settings;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.ViewModels;

/// <summary>
/// EXPERIMENTAL Star Citizen dashboard. While started it follows the game's local gRPC telemetry
/// (ship and character, live) and its Game.log (location, contracts, crime, party), and turns both into
/// display strings: pilot, vitals, flight, earnings, location, contracts, health &amp; crime, party and a
/// merged timeline, plus alerts (spoken through <c>onAlert</c> when the caller wants them).
/// <see cref="Refresh"/> runs on the UI thread from the main window's tick; the telemetry stream and the
/// log tail run off it. In developer mode both feeds are replaced by <see cref="ScSampleFeed"/>.
/// </summary>
public sealed partial class StarCitizenViewModel : ObservableObject, IDisposable
{
    private const string None = "—";
    private const int TimelineLimit = 200;
    private const int TimelineShown = 30;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly Func<OrbitOSSettings> _settings;
    private readonly Func<bool> _devMode;
    private readonly Action<ScAlert>? _onAlert;
    private readonly UsageStats? _usage;
    private StarCitizenSession _session = new();
    private ScEarningsTracker _earnings = new();
    private readonly ScAlertMonitor _alerts = new();
    private CancellationTokenSource? _cts;
    private ScTelemetryClient? _telemetry;
    private int _telemetryPort = ScTelemetryProbe.DefaultPort;
    private GameLogTailer? _tailer;
    private Task? _tailTask;
    private ScSampleFeed? _sample;
    private bool _runningDev;
    private DateTimeOffset? _lastFrameBeforeDrop;   // reconnected, the client still holds this frame until a new one arrives
    private IReadOnlyList<GameLogEvent> _pendingLog = [];
    private readonly object _logLock = new();
    private readonly List<(DateTimeOffset At, string Text)> _timeline = new();
    private long _telemetryEventsSeen = -1;
    private int _telemetryDeaths, _telemetryDowns;
    private string _contractsKey = "", _timelineKey = "", _alertsKey = "", _earningsKey = "", _partyKey = "";

    /// <summary>Creates the dashboard; nothing runs until <see cref="Start"/>.</summary>
    /// <param name="settings">The Star Citizen settings, read each time they are needed.</param>
    /// <param name="devMode">Whether developer mode is on (sample data instead of the game). Null: never.</param>
    /// <param name="onAlert">Called on the UI thread for each newly raised alert (e.g. to speak it). Optional.</param>
    /// <param name="saveSettings">Persists the settings after the dashboard layout changes. Optional.</param>
    /// <param name="usage">Opt-in usage statistics, for the buttons worth counting; never for anything the game reports. Optional.</param>
    public StarCitizenViewModel(Func<OrbitOSSettings> settings, Func<bool>? devMode = null, Action<ScAlert>? onAlert = null,
        Action? saveSettings = null, UsageStats? usage = null)
    {
        _settings = settings;
        _devMode = devMode ?? (() => false);
        _onAlert = onAlert;
        _usage = usage;
        InitMaterials();
        InitCards(saveSettings);
    }

    /// <summary>True between <see cref="Start"/> and <see cref="Stop"/>.</summary>
    public bool IsRunning => _cts is not null;

    // --- status
    [ObservableProperty] private string _telemetryStatus = "Telemetry: off";
    [ObservableProperty] private bool _telemetryLive;
    [ObservableProperty] private string _gameLogStatus = "Game.log: off";
    /// <summary>True while the dashboard shows developer-mode sample data.</summary>
    [ObservableProperty] private bool _isSampleData;

    // --- alerts
    [ObservableProperty] private bool _hasAlerts;

    // --- pilot
    [ObservableProperty] private string _handle = None;
    [ObservableProperty] private string _balance = None;
    [ObservableProperty] private string _activity = None;
    [ObservableProperty] private string _seat = None;

    // --- vitals
    [ObservableProperty] private string _health = None;
    [ObservableProperty] private string _oxygen = None;
    [ObservableProperty] private string _hunger = None;
    [ObservableProperty] private string _thirst = None;
    [ObservableProperty] private string _bodyTemperature = None;
    [ObservableProperty] private string _heartRate = None;
    [ObservableProperty] private string _gravity = None;
    [ObservableProperty] private string _outside = None;

    // --- flight
    [ObservableProperty] private bool _hasShip;
    [ObservableProperty] private string _shipName = "Not in a vehicle";
    [ObservableProperty] private string _shipMaker = "";
    [ObservableProperty] private string _shipHealth = None;
    [ObservableProperty] private string _shields = None;
    [ObservableProperty] private string _speed = None;
    [ObservableProperty] private string _altitude = None;
    [ObservableProperty] private string _heading = None;
    [ObservableProperty] private string _hydrogen = None;
    [ObservableProperty] private string _quantumFuel = None;
    [ObservableProperty] private string _flightState = None;
    [ObservableProperty] private string _masterMode = None;
    [ObservableProperty] private string _systems = None;

    // --- earnings
    [ObservableProperty] private string _earningsNet = None;
    [ObservableProperty] private string _earningsRate = None;
    [ObservableProperty] private string _earningsDetail = "Waiting for the first balance from telemetry";

    // --- location
    [ObservableProperty] private string _location = None;
    [ObservableProperty] private string _jurisdiction = None;
    [ObservableProperty] private string _zones = None;
    [ObservableProperty] private string _shard = None;
    [ObservableProperty] private string _quantum = None;

    // --- contracts / health & crime / party
    [ObservableProperty] private string _contractSummary = "No contracts yet";
    [ObservableProperty] private string _crime = None;
    [ObservableProperty] private string _injuries = None;
    [ObservableProperty] private string _deaths = None;
    [ObservableProperty] private string _partySummary = "Solo";
    [ObservableProperty] private string _money = None;

    /// <summary>Alerts that hold right now, most urgent first.</summary>
    public ObservableCollection<string> AlertLines { get; } = new();

    /// <summary>Active contracts, each followed by its objectives ("  ✓ ..." / "  ○ ...").</summary>
    public ObservableCollection<string> ContractLines { get; } = new();

    /// <summary>Per-activity earnings lines ("Contracts  +25,000  (≈ 50,000/h)").</summary>
    public ObservableCollection<string> EarningsLines { get; } = new();

    /// <summary>Party members online (with when they joined), then those who left.</summary>
    public ObservableCollection<string> PartyLines { get; } = new();

    /// <summary>Newest-first timeline merging Game.log and telemetry events.</summary>
    public ObservableCollection<string> EventLines { get; } = new();

    /// <summary>Starts following telemetry and Game.log (or the sample feed in developer mode). Idempotent.</summary>
    public void Start()
    {
        if (_cts is not null) return;
        _cts = new CancellationTokenSource();
        if (_devMode() is var dev && dev != _runningDev)
        {
            // Nothing from the sample feed may stay on screen as if it were live, or the other way round.
            ResetState();
            MiningMarket.Clear();
            SalvageMarket.Clear();
        }
        _runningDev = dev;
        IsSampleData = _runningDev;
        if (_runningDev)
        {
            _sample = new ScSampleFeed();
            TelemetryStatus = "Telemetry: developer mode (sample data)";
            GameLogStatus = "Game.log: developer mode (sample data)";
            PlaySample();
            return;
        }

        var settings = _settings();
        _telemetry = new ScTelemetryClient(ScTelemetryProbe.DefaultHost, _telemetryPort = TelemetryPortFor(settings), ResolvePassphrase);
        var client = _telemetry;
        var ct = _cts.Token;
        Task.Run(() => client.RunAsync(ct), CancellationToken.None).Forget("Game telemetry: stream");

        var path = string.IsNullOrWhiteSpace(settings.GameLogPath) ? GameLogPaths.Resolve() : settings.GameLogPath;
        _hasLog = path is not null;
        Volatile.Write(ref _logFailures, 0);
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
        _sample = null;
        StopActions();
        TelemetryStatus = "Telemetry: off";
        TelemetryLive = false;
    }

    /// <inheritdoc />
    public void Dispose() => Stop();

    /// <summary>Developer mode: a new random scenario on every card.</summary>
    [RelayCommand]
    private void Shuffle()
    {
        if (_sample is not null) PlaySample();
    }

    /// <summary>UI thread: pull new log lines (tailed off-thread) and the latest telemetry snapshot into the bindings.</summary>
    public void Refresh()
    {
        if (_cts is null) return;
        if (_devMode() != _runningDev)
        {
            // Developer mode was switched: Start drops everything the other feed produced.
            Stop();
            Start();
        }

        if (_sample is { } sample)
        {
            ShowTelemetry(sample.Snapshot, live: true);
        }
        else
        {
            PumpGameLog();
            if (_telemetry is { } t)
            {
                ShowStatus(t.Status, t.Snapshot);
                ShowTelemetry(t.Snapshot, t.Status == ScTelemetryStatus.Connected);
            }
        }
        ShowSession();
        var snap = _sample?.Snapshot ?? _telemetry?.Snapshot;
        ShowCombatAndCommunity(snap);
        ShowJourney(snap);
        ShowShip(snap);
        ShowShipStatus(snap);
        ShowLoadout(snap);
        ShowVitals(snap);
        ShowPerformance(snap);
        ShowActions(snap);
        foreach (var card in _allCards)
            if (card.IsCollapsed) card.RefreshCollapsedSummary();
    }

    private void ResetState()
    {
        _session = new StarCitizenSession();
        _earnings = new ScEarningsTracker();
        _alerts.Reset();
        _lastFrameBeforeDrop = null;
        _feedProblems = [];
        Volatile.Write(ref _logFailures, 0);
        _timeline.Clear();
        _telemetryEventsSeen = -1;
        _telemetryDeaths = _telemetryDowns = 0;
        ResetPerformance();
        _pendingLog = [];
        _tailTask = null;
        ResetJourney();
    }

    private void PlaySample()
    {
        if (_sample is not { } sample) return;
        ResetState();
        var now = DateTimeOffset.UtcNow;
        var events = sample.Shuffle(now);
        var readings = sample.BalanceReadings(events);
        // Play log events and balance readings in time order, as the two live feeds would deliver them.
        var merged = events.Select(e => (e.Timestamp, (object)e))
            .Concat(readings.Select(r => (r.At, (object)r.Balance)))
            .OrderBy(x => x.Item1);
        foreach (var (at, item) in merged)
        {
            if (item is GameLogEvent e) ApplyLog(e);
            else _earnings.ObserveBalance((long)item, at);
        }
        ShowTelemetry(sample.Snapshot, live: true);
        ShowSession();
    }

    private void PumpGameLog()
    {
        IReadOnlyList<GameLogEvent> ready;
        lock (_logLock) { ready = _pendingLog; _pendingLog = []; }
        foreach (var e in ready) ApplyLog(e);

        // One poll in flight at a time; the first one replays the whole file, so it must not block the UI.
        if (_tailer is { } tailer && (_tailTask is null || _tailTask.IsCompleted))
            _tailTask = Task.Run(() => PollGameLog(tailer));
    }

    /// <summary>Reads what is new in Game.log, and notes whether the file is there and readable for the alerts.</summary>
    internal void PollGameLog(GameLogTailer tailer)
    {
        try
        {
            var events = tailer.Poll();
            _hasLog = tailer.OpenError is not (FileNotFoundException or DirectoryNotFoundException);
            if (_hasLog && tailer.OpenError is { } error)
            {
                Interlocked.Increment(ref _logFailures);
                Failures.Report("Game.log: open", error);
            }
            else Volatile.Write(ref _logFailures, 0);
            if (events.Count == 0) return;
            lock (_logLock) _pendingLog = _pendingLog.Count == 0 ? events : [.. _pendingLog, .. events];
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _logFailures);
            Failures.Report("Game.log: read", ex);
        }
    }

    private void ApplyLog(GameLogEvent e)
    {
        if (e is LogStarted)
        {
            _timeline.Clear();
            _telemetryDeaths = _telemetryDowns = 0;
        }
        _session.Apply(e);
        _earnings.Apply(e);
        NoteRefinery(e);
        if (Describe(e) is { } text) AddTimelineOnce(TimelineKind(e), e.Timestamp, text, fromTelemetry: false);
    }

    private void AddTimeline(DateTimeOffset at, string text)
    {
        // Telemetry and the log can both report one moment (a death, a seat change): keep the first.
        if (_timeline.Any(x => x.Text == text && (x.At - at).Duration() < TimeSpan.FromSeconds(15))) return;
        var i = _timeline.Count;
        while (i > 0 && _timeline[i - 1].At > at) i--;
        _timeline.Insert(i, (at, text));
        if (_timeline.Count > TimelineLimit) _timeline.RemoveRange(0, _timeline.Count - TimelineLimit);
    }

    /// <summary>The passphrase last sent to the game, so crash reports can scrub it. Null: none.</summary>
    internal static volatile string? LastPassphrase;

    /// <summary>
    /// Asked before every connection attempt (thread pool): the passphrase in the game profile when that is
    /// on and found, else the one pasted in Settings. Re-reading the profile each time picks up a passphrase
    /// the player regenerated in game.
    /// </summary>
    private ScTelemetryPassphrase? ResolvePassphrase()
    {
        var settings = _settings();
        ScTelemetryPassphrase? found = null;
        if (settings.ReadPassphraseFromGame)
        {
            try { found = ScPassphraseLocator.Find(ChannelRoots(settings)); }
            catch (Exception ex)
            {
                // The type only: the message could quote the file, and the file holds the passphrase.
                Failures.Report("Star Citizen: read passphrase", new InvalidOperationException(ex.GetType().Name), FailureClassifier.Classify(ex));
            }
        }
        found ??= ScTelemetryPassphrase.Parse(settings.TelemetryPassphrase);
        LastPassphrase = found?.Value;
        return found;
    }

    /// <summary>The channel folders (LIVE, PTU...) whose profiles may hold the passphrase: where Game.log lives.</summary>
    /// <summary>
    /// The telemetry port: the one set in Settings when changed from the default, else <c>grpc.client.server.port</c>
    /// from the game's <c>user.cfg</c>, else 2942.
    /// </summary>
    internal static int TelemetryPortFor(OrbitOSSettings settings)
        => settings.TelemetryPort != ScTelemetryProbe.DefaultPort
            ? settings.TelemetryPort
            : ActiveChannel(settings) is { } channel
                ? ScUserConfig.ReadPort([channel]) ?? ScTelemetryProbe.DefaultPort
                : ScTelemetryProbe.DefaultPort;

    /// <summary>
    /// The channel folder being played (the configured or newest Game.log's), or null. Only its <c>user.cfg</c>
    /// counts: another channel's port (an idle PTU, say) must not move the connection.
    /// </summary>
    private static string? ActiveChannel(OrbitOSSettings settings)
    {
        foreach (var log in new[] { settings.GameLogPath, GameLogPaths.Resolve() })
        {
            if (string.IsNullOrWhiteSpace(log)) continue;
            var dir = Directory.Exists(log) ? log : Path.GetDirectoryName(log);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) return dir;
        }
        return null;
    }

    internal static IEnumerable<string> ChannelRoots(OrbitOSSettings settings)
    {
        var logs = new List<string>();
        if (!string.IsNullOrWhiteSpace(settings.GameLogPath)) logs.Add(settings.GameLogPath);
        if (GameLogPaths.Resolve() is { } resolved) logs.Add(resolved);
        logs.AddRange(GameLogPaths.Candidates());
        foreach (var log in logs)
        {
            var dir = Directory.Exists(log) ? log : Path.GetDirectoryName(log);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) yield return dir;
        }
    }

    internal void ShowStatus(ScTelemetryStatus status, ScTelemetrySnapshot snap)
    {
        // A stale stream (open, but the game has built no new frame for a few seconds) shows its last values greyed.
        TelemetryLive = status == ScTelemetryStatus.Connected && !snap.IsStale;
        if (status != ScTelemetryStatus.Connected) _lastFrameBeforeDrop = snap.ReceivedAt;
        _feedProblems = FeedProblems(status, hasPassphrase: LastPassphrase is not null,
            hasLog: _hasLog, logFailing: Volatile.Read(ref _logFailures) >= LogFailuresBeforeAlert);
        TelemetryStatus = status switch
        {
            ScTelemetryStatus.Connected when snap.Frames == 0 => "Telemetry: connected, waiting for you to spawn",
            ScTelemetryStatus.Connected when !snap.IsStale && snap.Game is { State: ScGameState.Loading } => "Telemetry: live, loading (alerts paused)",
            ScTelemetryStatus.Connected when !snap.IsStale && snap.Game is { State: ScGameState.FrontEnd } => "Telemetry: live, in the main menu (alerts paused)",
            ScTelemetryStatus.Connected when snap.IsStale => "Telemetry: stale, the game has stopped sending new frames (last values shown)",
            ScTelemetryStatus.Connected => $"Telemetry: live ({snap.Frames.ToString("N0", Inv)} frames)" + (snap.Game is { MenuOpen: true } ? ", menu open" : ""),
            ScTelemetryStatus.Connecting => $"Telemetry: waiting for the game on port {_telemetryPort}",
            ScTelemetryStatus.Unauthenticated when LastPassphrase is null =>
                "Telemetry: the game wants its passphrase. Turn on Game Telemetry in the game, or paste the passphrase in Settings",
            ScTelemetryStatus.Unauthenticated => "Telemetry: " + (_telemetry?.LastError ?? ScTelemetryPassphrase.Hint) + " Paste it in Settings",
            ScTelemetryStatus.NoPassphraseInGame => "Telemetry: " + (_telemetry?.LastError ?? "the game has no passphrase yet"),
            _ => "Telemetry: off",
        };
    }

    internal void ShowTelemetry(ScTelemetrySnapshot snap, bool live)
    {
        if (_runningDev) TelemetryLive = true;

        // Game events (seat changes, downed, death): into the timeline and the death/down counts.
        if (snap.EventCount < _telemetryEventsSeen) _telemetryEventsSeen = 0; // a new connection starts counting again
        if (_telemetryEventsSeen >= 0)
        {
            foreach (var e in snap.EventsSince(_telemetryEventsSeen))
            {
                if (e.Kind == ScTelemetryEventKind.Died) _telemetryDeaths++;
                if (e.Kind == ScTelemetryEventKind.Downed) _telemetryDowns++;
                if (e.Kind != ScTelemetryEventKind.Other) AddTimeline(e.At, e.Description);
            }
        }
        _telemetryEventsSeen = snap.EventCount;

        if (live && snap.Frames > 0)
        {
            foreach (var alert in _alerts.Update(snap, _session.QuantumDestination))
            {
                AddAlertTimeline(snap.ReceivedAt, alert);
                try { _onAlert?.Invoke(alert); }
                catch (Exception ex) { Failures.Report("Voice: speak an alert", ex); }
            }
        }
        ShowAlerts(snap);

        if (snap.Actor is { } a)
        {
            if (snap.Frames > 0 && !_runningDev) _earnings.ObserveBalance(a.Balance, snap.ReceivedAt);
            Balance = snap.Frames > 0 ? a.Balance.ToString("N0", Inv) + " aUEC" : None;
            Health = Pct(a.Health?.Fraction);
            Oxygen = Pct(a.Oxygen?.Fraction);
            Hunger = Pct(a.Hunger?.Fraction);
            Thirst = Pct(a.Thirst?.Fraction);
            (HealthFraction, OxygenFraction) = (a.Health?.Fraction, a.Oxygen?.Fraction);
            (HungerFraction, ThirstFraction) = (a.Hunger?.Fraction, a.Thirst?.Fraction);
            BodyTemperature = a.BodyTemperature is { Current: not 0 } bt ? $"{bt.Current.ToString("0.0", Inv)} °C" : None;
            HeartRate = a.HeartRate > 0 ? $"{a.HeartRate.ToString("0", Inv)} bpm" : None;
            Gravity = $"{a.Gravity.ToString("0.00", Inv)} g";
            Outside = $"{a.ExternalTemperature.ToString("0", Inv)} °C · {(a.BreathableAtmosphere ? "breathable" : "not breathable")}";
            var where = a.Locomotion.Length > 0 ? a.Locomotion : None;
            Activity = a.CrewRole.Length > 0 ? $"{where}, {a.CrewRole.ToLowerInvariant()}" : where;
            Seat = a.SeatName.Length > 0 ? ScNames.Seat(a.SeatName) : None;
        }

        if (snap.Vehicle is { } v)
        {
            HasShip = true;
            ShipName = v.Name.Length > 0 ? v.Name : ScNames.Ship(v.ClassName);
            ShipMaker = v.Manufacturer.Length > 0 ? $"{v.Manufacturer} · {v.Type}" : v.Type;
            ShipHealth = Pct(v.Health);
            Shields = v.Shields is { } s ? Pct(s) : None;
            (HullFraction, ShieldFraction) = (v.Health, v.Shields);
            (HydrogenFraction, QuantumFuelFraction) = (v.HydrogenFuel, v.QuantumFuel);
            Speed = $"{v.Speed.ToString("N0", Inv)} m/s";
            Altitude = v.IsLanded ? "Landed" : v.Altitude is { } alt ? Distance(alt) : "In space";
            Heading = $"{((v.Heading % 360 + 360) % 360).ToString("000", Inv)}°";
            Hydrogen = Pct(v.HydrogenFuel);
            QuantumFuel = Pct(v.QuantumFuel);
            var lights = v.LightsOn ? ", lights on" : "";
            FlightState = (v.IsLanded ? "Landed" : v.Gear is { Length: > 0 } g ? $"Flying, gear {g.ToLowerInvariant()}" : "Flying") + lights;
            MasterMode = v.MasterMode is null ? None : v.MasterModeSpooled == true ? $"{v.MasterMode} (quantum spooled)" : v.MasterMode;
            Systems = v.PowerGroups is { } pg
                ? pg.Off() is { Count: > 0 } off ? "Off: " + string.Join(", ", off) : "All power groups on"
                : v.Powered == false ? "Powered down" : None;
        }
        else if (snap.Frames > 0)
        {
            HasShip = false;
            ShipName = "Not in a vehicle";
            ShipMaker = _session.LastShip is { } last ? "Last flown: " + ScNames.Ship(last) : "";
        }
    }

    private void ShowAlerts(ScTelemetrySnapshot snap)
    {
        // The monitor holds its alerts while there is nothing to judge them by (the game closed or stalled, no
        // new frame since reconnecting, a loading screen, the main menu). They may be long over by then, so nothing
        // stays lit; they return if they still hold.
        IReadOnlyList<ScAlert> active = TelemetryLive && snap.ReceivedAt != _lastFrameBeforeDrop
            && snap.Game?.IsLoadingOrMenu != true ? _alerts.Active : [];
        var lines = active.OrderByDescending(x => x.Critical).Select(x => (x.Critical ? "⚠ " : "• ") + x.Text)
            .Concat(_feedProblems.Select(x => "• " + x)).ToList();
        HasAlerts = lines.Count > 0;
        SyncLines(AlertLines, lines, ref _alertsKey);
        LightFrames(active, ShieldsMayBeOff(snap.Vehicle));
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
        if (_telemetry?.Snapshot.Vehicle is null && _sample is null && s.CurrentShip is { } piloting)
        {
            // No telemetry: the log still knows which ship the player is flying.
            HasShip = true;
            ShipName = ScNames.Ship(piloting);
        }

        var now = DateTimeOffset.UtcNow;
        ContractSummary = $"{s.ActiveContracts.Count} active · {s.ContractsCompleted} done · {s.ContractsFailed} failed";
        var lines = new List<string>();
        foreach (var c in s.ActiveContracts.Values.OrderBy(c => c.AcceptedAt))
        {
            lines.Add($"{c.Title}  ({Elapsed(now - c.AcceptedAt)})");
            lines.AddRange(c.Objectives.Select(o => (o.Done ? "   ✓ " : "   ○ ") + o.Objective));
        }
        SyncLines(ContractLines, lines, ref _contractsKey);

        Crime = s.Crimes.Count == 0 && s.CrimeStatDelta == 0 ? "Clean" :
            $"{string.Join(", ", s.Crimes.Distinct())} (CrimeStat {s.CrimeStatDelta.ToString("+0;-0;0", Inv)})".TrimStart(' ');
        Injuries = s.Injuries.Count == 0 ? "None" : string.Join(", ", s.Injuries.Select(kv => $"{kv.Key} {kv.Value}"));
        var deaths = Math.Max(s.Deaths, _telemetryDeaths);
        var parts = new List<string> { $"{deaths} deaths" };
        if (_telemetryDowns > 0) parts.Add($"{_telemetryDowns} downed");
        Deaths = string.Join(" · ", parts);
        Money = $"+{s.FundsReceived.ToString("N0", Inv)} received · −{s.ShopSpend.ToString("N0", Inv)} shops";

        PartySummary = s.Party.Count == 0 ? "Solo" : $"{s.Party.Count} online";
        var party = s.Party.OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .Select(p => s.PartyJoinedAt.TryGetValue(p, out var at) ? $"● {p}  (since {at.ToLocalTime().ToString("HH:mm", Inv)})" : "● " + p)
            .Concat(s.PartyLeftAt.OrderByDescending(kv => kv.Value).Select(kv => $"○ {kv.Key}  (left {kv.Value.ToLocalTime().ToString("HH:mm", Inv)})"))
            .ToList();
        SyncLines(PartyLines, party, ref _partyKey);

        ShowEarnings();

        var feed = _timeline.AsEnumerable().Reverse().Take(TimelineShown)
            .Select(x => $"{x.At.ToLocalTime().ToString("HH:mm", Inv)}  {x.Text}").ToList();
        SyncLines(EventLines, feed, ref _timelineKey);
    }

    private void ShowEarnings()
    {
        var e = _earnings;
        if (e.StartBalance is null)
        {
            EarningsNet = None;
            EarningsRate = None;
            EarningsDetail = _telemetry is null && _sample is null ? "Needs telemetry (the log has no balance)" : "Waiting for the first balance from telemetry";
            SyncLines(EarningsLines, [], ref _earningsKey);
            return;
        }
        EarningsNet = Signed(e.Net) + " aUEC";
        EarningsRate = e.PerHour is { } ph ? $"{Signed((long)Math.Round(ph))} aUEC/h" : "rate after 5 min";
        EarningsDetail = $"Since {e.StartedAt!.Value.ToLocalTime().ToString("HH:mm", Inv)} ({Elapsed(e.Elapsed ?? TimeSpan.Zero)}) · " +
                         $"earned {e.Earned.ToString("N0", Inv)}, spent {e.Spent.ToString("N0", Inv)}";
        var lines = e.BySource.OrderByDescending(kv => kv.Value)
            .Select(kv => $"{SourceName(kv.Key)}  {Signed(kv.Value)}" +
                          (e.PerHourOf(kv.Key) is { } r ? $"  (≈ {Signed((long)Math.Round(r))}/h)" : ""))
            .ToList();
        SyncLines(EarningsLines, lines, ref _earningsKey);
    }

    private static string SourceName(ScEarningsSource s) => s switch
    {
        ScEarningsSource.Contracts => "Contracts",
        ScEarningsSource.Sales => "Sales",
        ScEarningsSource.Purchases => "Purchases",
        ScEarningsSource.PlayerTransfers => "From players",
        _ => "Other",
    };

    private static void SyncLines(ObservableCollection<string> target, List<string> lines, ref string key)
    {
        var k = string.Join('\n', lines);
        if (k == key) return;
        key = k;
        target.Clear();
        foreach (var l in lines) target.Add(l);
    }

    private static string? Describe(GameLogEvent e) => e switch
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
        FundsReceived f => $"{f.From} sent {f.Amount.ToString("N0", Inv)} aUEC",
        ShopResult { Success: true } r => $"{r.Kind} at {r.Shop}",
        CrimeCommitted c => "Crime: " + c.Crime,
        CrimeStatChanged cs => cs.Direction switch { > 0 => "CrimeStat increased", < 0 => "CrimeStat decreased", _ => "CrimeStat cleared" },
        InjuryDetected i => $"{i.Severity} injury: {i.BodyPart}",
        MedBedHealed => "Treated in a med bed",
        PlayerDied => "Died",
        PlayerSpawned => "Spawned",
        PartyMemberChanged p => $"{p.Member} {(p.Connected ? "joined" : "left")} the party",
        JoinedShard s => "Joined shard " + ScNames.ShardRegion(s.Shard),
        EnteredUniverse => "Entered the universe",
        Disconnected d => "Disconnected: " + d.Reason,
        GameQuit => "Game closed",
        // Game.log: "Medical Bed: The bed has restored your health and reset your BDL. Use the Treatment tab..." (injuries stay).
        HudNotification n when n.Text.StartsWith("Medical Bed:", StringComparison.Ordinal) && n.Text.Contains("restored your health", StringComparison.Ordinal)
            => "Medical bed restored your health",
        HudNotification n => n.Text.Replace('\n', ' '),
        _ => null,
    };

    private static string Elapsed(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1
            ? $"{((int)t.TotalHours).ToString(Inv)} h {t.Minutes.ToString("00", Inv)} min"
            : $"{((int)t.TotalMinutes).ToString(Inv)} min";
    }

    private static string Distance(float metres) => metres >= 10_000
        ? $"{(metres / 1000).ToString("N1", Inv)} km"
        : $"{metres.ToString("N0", Inv)} m";

    private static string Signed(long v) => (v >= 0 ? "+" : "−") + Math.Abs(v).ToString("N0", Inv);
    private static string Pct(double? fraction) => fraction is { } f ? $"{(Math.Clamp(f, 0, 1) * 100).ToString("0", Inv)}%" : None;
    private static string Pct(float fraction) => Pct((double)fraction);
}
