using EDNexus.Core.Carrier;
using EDNexus.Core.Colonisation;
using EDNexus.Core.Exobio;
using SignalThread.Elite.Journal;
using EDNexus.Core.Mining;
using EDNexus.Core.Overlay;
using EDNexus.Core.Settings;
using EDNexus.Core.State;

namespace EDNexus.Core.Voice;

/// <summary>
/// Feature service that turns key journal moments into spoken callouts: low fuel, a completed
/// exobiology sample run, a colonisation shopping-list commodity fully covered by the cargo
/// hold, and arriving in a system with recorded planetary mining spots worth mining. It never speaks itself — it only decides *when* a callout should fire and hands the text to
/// whoever is listening (an <see cref="IVoice"/> in the UI layer, or a unit test). It reads
/// <see cref="CommanderState"/>, <see cref="ExobiologyTracker"/> and <see cref="ColonisationTracker"/>
/// but never mutates any of them.
/// </summary>
public sealed class VoiceCalloutTracker
{
    private readonly CommanderState _state;
    private readonly ExobiologyTracker _exobiology;
    private readonly ColonisationTracker _colonisation;
    private readonly object _gate = new();

    private bool _fuelLow;
    private readonly HashSet<string> _announcedScans = new();
    private readonly Dictionary<string, bool> _shoppingCovered = new();
    private long? _lastArrivalSystem;

    // Stolen tonnes in the ship's hold, from the last Cargo event that listed the ship's inventory.
    private int _stolenAboard;

    // Live scans waiting for the end of the watcher poll they arrived in (see AttachWatcher).
    private bool _deferScans;
    private int _pendingScans;

    // Fleet carrier: which booked departure / completed jump has already been announced, and whether the
    // balance is currently below the low-balance line (so it is said once per drop, not per event).
    private DateTimeOffset? _lockAnnouncedFor;
    private DateTimeOffset? _cooldownAnnouncedFor;
    private bool _carrierBalanceLow;
    private CarrierFinanceTracker? _carrierFinance;
    private Func<double>? _lowBalanceWeeks;

    /// <summary>How late a cooldown-over callout may still be said: starting the app long after the cooldown ended stays quiet.</summary>
    public static readonly TimeSpan CooldownCalloutWindow = TimeSpan.FromMinutes(1);

    /// <summary>Upkeep figures that set when a booked carrier jump locks in. The embedded table by default.</summary>
    public CarrierUpkeepTable CarrierTable { get; set; } = CarrierUpkeepTable.Default;

    /// <summary>Fraction of fuel capacity at/below which a low-fuel callout fires. Default 25%.</summary>
    public double FuelLowThreshold { get; set; } = 0.25;

    /// <summary>
    /// Recorded planetary mining spots worth mining in a system (address, name), or an empty list when
    /// there are none or the Mining option is off. Null (the default) turns the arrival callout off.
    /// </summary>
    public Func<long?, string?, IReadOnlyList<KnownMiningSpot>>? KnownMiningSpotsIn { get; set; }

    /// <summary>
    /// Raised whenever a callout fires. Never raised for events replayed at startup
    /// (<see cref="JournalEntry.IsHistorical"/>) — those just warm up the "already announced" state
    /// silently, the same way the rest of the engine treats a replay as catch-up rather than news.
    /// </summary>
    public event Action<VoiceCallout>? CalloutRaised;

    public VoiceCalloutTracker(JournalEventBus bus, CommanderState state, ExobiologyTracker exobiology, ColonisationTracker colonisation)
    {
        _state = state;
        _exobiology = exobiology;
        _colonisation = colonisation;

        _ = new CommanderSwitch(bus, ForgetCommander);
        bus.Subscribe("Status", OnStatus);
        bus.Subscribe("ScanOrganic", OnScanOrganic);
        bus.Subscribe("Cargo", OnCargo);
        bus.Subscribe("Cargo", OnStolenCargo);
        bus.Subscribe("Scanned", OnScanned);
        bus.Subscribe("FSDJump", OnArrival);
        bus.Subscribe("CarrierJump", OnArrival);
        bus.Subscribe("Location", OnArrival);
    }

    /// <summary>
    /// A different commander: nothing has been said to them yet, and the stolen goods aboard were not theirs.
    /// The carrier times are kept, being tied to one departure each.
    /// </summary>
    private void ForgetCommander()
    {
        lock (_gate)
        {
            _fuelLow = false;
            _announcedScans.Clear();
            _shoppingCovered.Clear();
            _lastArrivalSystem = null;
            _stolenAboard = 0;
            _pendingScans = 0;
            _carrierBalanceLow = false;
        }
    }

    /// <summary>
    /// Fuel dropping to or below <see cref="FuelLowThreshold"/> of capacity. Fires once per drop below
    /// the line and rearms once refuelled back above it, so a long haul running on fumes doesn't repeat
    /// the callout on every status tick.
    /// </summary>
    private void OnStatus(JournalEntry e)
    {
        if (_state.FuelFraction is not { } fraction) return;
        var low = fraction <= FuelLowThreshold;

        bool justCrossed;
        lock (_gate)
        {
            justCrossed = low && !_fuelLow;
            _fuelLow = low;
        }

        if (justCrossed && !e.IsHistorical)
            Raise(VoiceCalloutKind.FuelLow, $"Fuel low: {_state.FuelMain:N1} of {_state.FuelCapacity:N1} tonnes.");
    }

    /// <summary>
    /// The suit's "Analyse" step closes a three-sample run. <see cref="ExobiologyTracker"/> is wired
    /// to the same event ahead of this tracker (both subscribe to "ScanOrganic", and the bus invokes
    /// subscribers in subscription order), so by the time this handler runs its
    /// <see cref="ExobiologyTracker.Scans"/> already reflects the completed run. The scan just updated
    /// by this exact event is identified by body key + timestamp, rather than by species name, since
    /// the event's own species text can differ from the catalog's canonical name the tracker settles on.
    /// </summary>
    private void OnScanOrganic(JournalEntry e)
    {
        if (!string.Equals(e.GetString("ScanType"), "Analyse", StringComparison.OrdinalIgnoreCase)) return;
        if (BodyKeyOf(e) is not BodyKey key) return;

        var scan = _exobiology.Scans.FirstOrDefault(s => s.Complete && s.Key == key && s.Updated == e.Timestamp);
        if (scan is null) return;

        var announceKey = $"{key.SystemAddress}:{key.BodyId}:{scan.SpeciesName}";
        bool firstTime;
        lock (_gate) firstTime = _announcedScans.Add(announceKey);
        if (!firstTime) return;

        if (!e.IsHistorical)
            Raise(VoiceCalloutKind.ScanComplete, $"Scan complete: {scan.SpeciesName}.");
    }

    /// <summary>
    /// Mirrors <see cref="ExobiologyTracker"/>'s own body key: the sampler names the body via
    /// <c>Body</c> (an id number), paired with <c>SystemAddress</c>.
    /// </summary>
    private static BodyKey? BodyKeyOf(JournalEntry e)
    {
        if (e.GetInt64("SystemAddress") is not long system) return null;
        var bodyId = e.GetInt64("BodyID") ?? e.GetInt64("Body");
        return bodyId is long id ? new BodyKey(system, (int)id) : null;
    }

    /// <summary>
    /// A cargo change that fully covers an outstanding colonisation shopping-list commodity —
    /// announced once per commodity per site, and re-armed if the requirement grows again (a later
    /// depot snapshot raising the required amount past what's aboard).
    /// </summary>
    private void OnCargo(JournalEntry e)
    {
        var site = _colonisation.ActiveSite;
        if (site is null) return;

        foreach (var item in site.BuildShoppingList(_state.Cargo))
        {
            var key = $"{site.MarketId}:{item.Name}";
            var covered = item.CoveredByHold;

            bool justCovered;
            lock (_gate)
            {
                _shoppingCovered.TryGetValue(key, out var wasCovered);
                justCovered = covered && !wasCovered;
                _shoppingCovered[key] = covered;
            }

            if (justCovered && !e.IsHistorical)
                Raise(VoiceCalloutKind.ShoppingListItemAcquired, $"{item.Name} acquired — enough aboard for the build.");
        }
    }

    /// <summary>
    /// Keep count of the stolen tonnes in the ship's hold. Only a <c>Cargo</c> event for the ship that
    /// lists its inventory changes it: one without <c>Inventory</c> defers to <c>Cargo.json</c>, which
    /// arrives as its own <c>Cargo</c> event, and the SRV's hold is not the ship's.
    /// </summary>
    private void OnStolenCargo(JournalEntry e)
    {
        var vessel = e.GetString("Vessel");
        if (vessel is not null && !string.Equals(vessel, "Ship", StringComparison.OrdinalIgnoreCase)) return;
        if (!e.Raw.TryGetProperty("Inventory", out var inv) || inv.ValueKind != System.Text.Json.JsonValueKind.Array) return;

        var stolen = 0;
        foreach (var item in inv.EnumerateArray())
        {
            if (item.ValueKind == System.Text.Json.JsonValueKind.Object
                && item.TryGetProperty("Stolen", out var s) && s.ValueKind == System.Text.Json.JsonValueKind.Number
                && s.TryGetInt32(out var n) && n > 0)
                stolen += n;
        }

        lock (_gate) _stolenAboard = stolen;
    }

    /// <summary>
    /// Judge scans against the hold as it stands at the end of each watcher poll. The watcher publishes a
    /// poll's journal lines before its sidecar files, so a <c>Scanned</c> line and the <c>Cargo.json</c>
    /// rewrite from the same moment would otherwise be judged against the previous hold. Without a
    /// watcher (tests, the harness) a scan is judged when it arrives.
    /// </summary>
    public void AttachWatcher(JournalWatcher watcher)
    {
        lock (_gate) _deferScans = true;
        watcher.PollCompleted += FlushScans;
    }

    private void FlushScans()
    {
        int scans, stolen;
        lock (_gate)
        {
            scans = _pendingScans;
            _pendingScans = 0;
            stolen = _stolenAboard;
        }
        // Several scans in one poll are one warning.
        if (scans > 0) RaiseStolenCargoWarning(stolen);
    }

    private void RaiseStolenCargoWarning(int stolen)
    {
        if (stolen <= 0) return;
        Raise(VoiceCalloutKind.ScannedWithStolenCargo, stolen == 1
            ? "Warning: scanned with 1 tonne of stolen cargo aboard."
            : $"Warning: scanned with {stolen} tonnes of stolen cargo aboard.");
    }

    /// <summary>
    /// The ship being scanned while stolen cargo is aboard. Cargo and crime scans can find it, and the
    /// 4.5 journal also writes scans of type <c>Unknown</c>, so those count too; cabin and data scans
    /// do not look at the hold. The journal cannot say whether a commodity is illegal where the
    /// commander is, so only stolen cargo raises it.
    /// </summary>
    private void OnScanned(JournalEntry e)
    {
        if (e.IsHistorical) return;
        var type = e.GetString("ScanType");
        if (string.Equals(type, "Cabin", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "Data", StringComparison.OrdinalIgnoreCase))
            return;

        int stolen;
        lock (_gate)
        {
            if (_deferScans)
            {
                _pendingScans++;
                return;
            }
            stolen = _stolenAboard;
        }
        RaiseStolenCargoWarning(stolen);
    }

    /// <summary>
    /// Arriving in (or loading the game into) a system with recorded mining spots worth mining. Only
    /// live arrivals count, and a repeat <c>Location</c> in the system just announced (a respawn, say)
    /// stays quiet; arriving anywhere else re-arms it.
    /// </summary>
    private void OnArrival(JournalEntry e)
    {
        if (e.IsHistorical || KnownMiningSpotsIn is null) return;

        var address = e.GetInt64("SystemAddress");
        var name = e.GetString("StarSystem");

        bool repeat;
        lock (_gate)
        {
            repeat = address is not null && address == _lastArrivalSystem;
            _lastArrivalSystem = address;
        }
        if (repeat) return;

        var spots = KnownMiningSpotsIn(address, name);
        if (spots.Count == 0) return;

        Raise(VoiceCalloutKind.KnownMiningSpots, MiningSpotBook.DescribeForCallout(name ?? spots[0].StarSystem, spots));
    }

    /// <summary>
    /// Speak a low-balance callout when the own carrier's balance drops below
    /// <paramref name="lowBalanceWeeks"/> weeks of upkeep. Read live, so a changed threshold applies at the
    /// next carrier event. Replayed events only warm up the state.
    /// </summary>
    public void AttachCarrierFinance(CarrierFinanceTracker finance, Func<double> lowBalanceWeeks)
    {
        _carrierFinance = finance;
        _lowBalanceWeeks = lowBalanceWeeks;
        finance.Changed += OnCarrierFinanceChanged;
    }

    private void OnCarrierFinanceChanged(JournalEntry e)
    {
        if (_carrierFinance?.WeeksCovered is not double weeks || _lowBalanceWeeks is null) return;
        var low = weeks < _lowBalanceWeeks();

        bool justCrossed;
        lock (_gate)
        {
            justCrossed = low && !_carrierBalanceLow;
            _carrierBalanceLow = low;
        }

        if (justCrossed && !e.IsHistorical)
            Raise(VoiceCalloutKind.CarrierLowBalance, CarrierText.Format(CarrierText.VoiceLowBalance, weeks));
    }

    /// <summary>Speak a callout when the tracked ground target is reached; the tracker decides when that is, once per arrival.</summary>
    public void AttachGroundTargets(Surface.GroundTargetTracker targets)
        => targets.Arrived += t => Raise(VoiceCalloutKind.GroundTargetReached, $"Arrived at {t.Name}.");

    /// <summary>Speak a callout when the ship docks with little ammunition; the tracker decides when, once per visit unless it gets worse.</summary>
    public void AttachAmmo(Ship.AmmoTracker ammo)
        => ammo.WarningRaised += w => Raise(VoiceCalloutKind.AmmoLow, w switch
        {
            { IsLow: false } => "Check your ammo: your weapons have been out since the last restock.",
            { CanRestock: true } => $"Ammo low: {w.Detail}. Restock before you leave.",
            _ => $"Ammo low: {w.Detail}. This station can't restock it.",
        });

    /// <summary>
    /// Time-driven carrier callouts, which no journal event marks: the booked jump locking in
    /// (<see cref="CarrierUpkeepTable.JumpLockdownLead"/> before departure) and the cooldown after it ending
    /// (<see cref="OverlayContentBuilder.CarrierCooldown"/> after departure). Call it on a clock, a few times a
    /// second or less; each moment is said once. A cooldown that ended more than
    /// <see cref="CooldownCalloutWindow"/> ago stays quiet, so starting the app later does not announce it.
    /// </summary>
    public void Tick(DateTimeOffset now)
    {
        var departure = _state.CarrierPendingDeparture;
        var destination = _state.CarrierPendingSystem;

        if (destination is { Length: > 0 } && departure is { } leaves
            && now >= leaves - CarrierTable.JumpLockdownLead && now < leaves)
        {
            bool first;
            lock (_gate)
            {
                first = _lockAnnouncedFor != leaves;
                _lockAnnouncedFor = leaves;
            }
            if (first) Raise(VoiceCalloutKind.CarrierJumpLocked, CarrierText.Format(CarrierText.VoiceJumpLocked, destination));
        }

        // The cooldown runs from the booked departure as soon as it passes (as the overlay times it),
        // or from the last completed jump.
        DateTimeOffset? jumped = destination is { Length: > 0 } && departure is { } d && d <= now ? d : _state.CarrierLastJumpTime;
        if (jumped is not { } j) return;
        var readyAt = j + OverlayContentBuilder.CarrierCooldown;
        if (now < readyAt || now - readyAt > CooldownCalloutWindow) return;

        bool announce;
        lock (_gate)
        {
            announce = _cooldownAnnouncedFor != j;
            _cooldownAnnouncedFor = j;
        }
        if (announce) Raise(VoiceCalloutKind.CarrierCooldownOver, CarrierText.VoiceCooldownOver);
    }

    private void Raise(VoiceCalloutKind kind, string text) => CalloutRaised?.Invoke(new VoiceCallout(kind, text));
}
