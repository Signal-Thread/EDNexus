using SignalThread.Elite.Journal;
using EDNexus.Core.State;

namespace EDNexus.Core.Modes;

/// <summary>
/// Works out which activity modes the commander is in, from journal events and the live state.
/// </summary>
/// <remarks>
/// Each mode has <em>pulse</em> events (a market sale, being shot at) that keep it active for
/// <see cref="ReturnDelay"/> after the last one, and some have a <em>held</em> condition (weapons out,
/// on foot, docked at the commander's own carrier) that keeps it active while it lasts. The result is
/// <see cref="ActiveModes"/>, ranked by <see cref="ModeDefinition.Priority"/>.
/// <para>
/// Reads <see cref="CommanderState"/> but never writes it (only <c>StateTracker</c> does). Knows
/// nothing about settings: which modes are turned on, and whether to switch at all, is the
/// App's call. Historical entries (the startup replay) are ignored unless <c>followHistory</c>, which
/// the CLI timeline uses to replay a journal with journal time as the clock.
/// </para>
/// Subscribe after <c>StateTracker</c>, so state read in a handler is already up to date.
/// </remarks>
public sealed class ModeDetector : IDisposable
{
    private readonly CommanderState _state;
    private readonly Func<string, bool>? _isColonisationNeed;
    private readonly TimeProvider _time;
    private readonly bool _followHistory;
    private readonly Dictionary<string, DateTimeOffset> _lastPulse = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private IReadOnlyList<string> _active = Array.Empty<string>();
    private bool _disembarkedOffStation;
    // Held conditions read CommanderState, which the startup replay rebuilds from old sessions (docked on
    // the carrier, hardpoints out in a stale Status.json). They only count once the game is live.
    private bool _sawLive;
    private ITimer? _timer;
    private bool _disposed;

    /// <summary>Create the detector and subscribe it to <paramref name="bus"/>.</summary>
    /// <param name="isColonisationNeed">Whether a commodity (journal <c>Type</c>, lower-case symbol) is still needed by a colonisation project: buying it counts as hauling, not trading.</param>
    /// <param name="time">Clock for live play; the system clock when null.</param>
    /// <param name="followHistory">React to historical entries too, using their timestamps as the clock.</param>
    public ModeDetector(JournalEventBus bus, CommanderState state, Func<string, bool>? isColonisationNeed = null,
        TimeProvider? time = null, bool followHistory = false)
    {
        _state = state;
        _isColonisationNeed = isColonisationNeed;
        _time = time ?? TimeProvider.System;
        _followHistory = followHistory;
        bus.SubscribeAny(OnEntry);
    }

    /// <summary>How long a mode stays active after its last pulse. Default 60 seconds.</summary>
    public TimeSpan ReturnDelay { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Active modes, highest priority first. Empty when none.</summary>
    public IReadOnlyList<string> ActiveModes { get { lock (_gate) return _active; } }

    /// <summary>Raised (on the publishing or timer thread) when <see cref="ActiveModes"/> changes.</summary>
    public event Action? ActiveModesChanged;

    /// <summary>Start a once-a-second check so modes lapse when the game goes quiet.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _timer is not null) return;
            _timer = _time.CreateTimer(_ => Evaluate(_time.GetUtcNow()), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>Recompute <see cref="ActiveModes"/> as of <paramref name="now"/>.</summary>
    public void Evaluate(DateTimeOffset now)
    {
        bool changed;
        lock (_gate)
        {
            var held = Held();
            var next = ModeCatalog.All
                .Where(m => held.Contains(m.Id)
                            || (_lastPulse.TryGetValue(m.Id, out var at) && now - at < Linger(m.Id)))
                .Select(m => m.Id)
                .ToArray();
            changed = !next.SequenceEqual(_active, StringComparer.OrdinalIgnoreCase);
            if (changed) _active = next;
        }
        if (changed) ActiveModesChanged?.Invoke();
    }

    /// <summary>
    /// How long a pulse keeps its mode active. Exploration and exobiology signals come once per system or
    /// per sample, minutes apart, so they hold for at least five minutes: the tab would otherwise flip
    /// away and back on every jump.
    /// </summary>
    private TimeSpan Linger(string modeId)
        => modeId is ModeIds.Exploration or ModeIds.Exobio && ReturnDelay < SlowActivityHold ? SlowActivityHold : ReturnDelay;

    private static readonly TimeSpan SlowActivityHold = TimeSpan.FromMinutes(5);

    private DateTimeOffset _historyClock = DateTimeOffset.MinValue;

    private void OnEntry(JournalEntry e)
    {
        if (e.IsHistorical && !_followHistory) return;
        // Following history, journal time is the clock, but it never runs backwards: companion files
        // (Cargo.json, ShipLocker.json) carry older stamps and must not revive lapsed modes.
        DateTimeOffset now;
        if (_followHistory)
        {
            lock (_gate) { if (e.Timestamp > _historyClock) _historyClock = e.Timestamp; now = _historyClock; }
        }
        else now = _time.GetUtcNow();

        if (_followHistory) Evaluate(now);   // let modes lapse across gaps in journal time first

        var mode = PulseFor(e);
        lock (_gate)
        {
            if (!e.IsHistorical) _sawLive = true;
            if (e.Event == "Disembark") _disembarkedOffStation = e.GetBool("OnStation") == false;
            else if (e.Event == "Embark") _disembarkedOffStation = false;
            if (mode is not null) _lastPulse[mode] = now;
        }
        Evaluate(now);
    }

    /// <summary>The mode an entry is a pulse for, or null. Defensive: a missing field never triggers.</summary>
    private string? PulseFor(JournalEntry e)
    {
        switch (e.Event)
        {
            case "UnderAttack":
            case "Interdicted":
            case "Interdiction":
            case "Bounty":
            case "FactionKillBond":
                return ModeIds.Combat;
            case "ShipTargeted":
                return e.GetBool("TargetLocked") == true
                       && e.GetInt64("ScanStage") >= 3
                       && string.Equals(e.GetString("LegalStatus"), "Wanted", StringComparison.OrdinalIgnoreCase)
                    ? ModeIds.Combat : null;

            case "MarketBuy":
                if (e.GetString("Type") is not { Length: > 0 } bought) return null;
                return _isColonisationNeed?.Invoke(bought) == true ? ModeIds.Hauling : ModeIds.Trading;
            case "MarketSell":
                return e.GetString("Type") is { Length: > 0 } ? ModeIds.Trading : null;

            case "ColonisationContribution":
                return ModeIds.Hauling;
            case "CargoTransfer":
                return TouchesCarrier(e) ? ModeIds.Hauling : null;   // ship <-> SRV transfers are not hauling

            case "FSSDiscoveryScan":
            case "FSSAllBodiesFound":
            case "SAAScanComplete":
                return ModeIds.Exploration;
            case "Scan":
                return string.Equals(e.GetString("ScanType"), "Detailed", StringComparison.OrdinalIgnoreCase)
                    ? ModeIds.Exploration : null;

            case "ProspectedAsteroid":
            case "MiningRefined":
            case "AsteroidCracked":
                return ModeIds.Mining;
            case "LaunchDrone":
                return e.GetString("Type") is "Prospector" or "Collection" ? ModeIds.Mining : null;

            case "ScanOrganic":
                return ModeIds.Exobio;

            case "Disembark":
                return e.GetBool("OnStation") == false ? ModeIds.OnFoot : null;

            case "CarrierJumpRequest":
            case "CarrierStats":
            case "CarrierTradeOrder":
            case "CarrierDepositFuel":
                return ModeIds.Carrier;
            case "Docked":
                return _state.CarrierId is long own && e.GetInt64("MarketID") == own ? ModeIds.Carrier : null;

            default:
                return null;
        }
    }

    private static bool TouchesCarrier(JournalEntry e)
    {
        if (!e.Raw.TryGetProperty("Transfers", out var transfers) || transfers.ValueKind != System.Text.Json.JsonValueKind.Array)
            return false;
        foreach (var t in transfers.EnumerateArray())
            if (t.ValueKind == System.Text.Json.JsonValueKind.Object
                && t.TryGetProperty("Direction", out var d) && d.ValueKind == System.Text.Json.JsonValueKind.String
                && d.GetString()!.Contains("carrier", StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private HashSet<string> Held()
    {
        var held = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!_sawLive && !_followHistory) return held;
        if (_state.HardpointsDeployed && _state.Flight is not (FlightMode.Srv or FlightMode.OnFoot))
            held.Add(ModeIds.Combat);
        if (_state.Flight == FlightMode.OnFoot && _disembarkedOffStation)
            held.Add(ModeIds.OnFoot);
        if (_state.Docked && _state.CarrierId is long own && _state.MarketId == own)
            held.Add(ModeIds.Carrier);
        return held;
    }

    /// <summary>Stop the lapse timer.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _timer?.Dispose();
            _timer = null;
        }
    }
}
