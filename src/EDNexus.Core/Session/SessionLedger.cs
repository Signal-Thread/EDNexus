using EDNexus.Core.Exobio;
using SignalThread.Elite.Journal;
using EDNexus.Core.State;

namespace EDNexus.Core.Session;

/// <summary>
/// The session's money, line by line and with a cause for each: what every activity earned, what was
/// spent running the ship, and what was invested, with the net per active hour overall and per activity.
/// Built from journal events rather than from the change in balance, which also moves for reasons that are
/// not earnings (a carrier bank transfer, buying a ship).
/// </summary>
/// <remarks>
/// <para>A feature service: it owns its state and only reads <see cref="CommanderState"/> (to recognise
/// the commander's own carrier). Session boundaries come from <see cref="PlaySession"/>; events outside an
/// open session are not counted.</para>
/// <para>Trade counts profit: a <c>MarketSell</c> is its <c>TotalSale</c> less <c>AvgPricePaid</c> ×
/// <c>Count</c>. Units refined this session (<c>MiningRefined</c>) are split out of a sale as mining.
/// Buying from or selling to the commander's own carrier is a transfer between their own accounts and is
/// not counted, nor is <c>CarrierBankTransfer</c>.</para>
/// <para>Exobiology is read from <see cref="ExobiologyTracker.Session"/> after it has handled each
/// <c>SellOrganicData</c>, so the two can never disagree about what a sale paid. Construct the ledger after
/// the tracker so its handler runs second.</para>
/// </remarks>
public sealed class SessionLedger
{
    /// <summary>Below this much active time a rate is noise (one sale a minute after a purchase), so none is given.</summary>
    public static readonly TimeSpan MinimumRateTime = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Two events of the same activity further apart than this (in journal time) are separate stretches:
    /// the time between them, spent on something else, is not that activity's.
    /// </summary>
    public static readonly TimeSpan ActivityLinkGap = TimeSpan.FromMinutes(20);

    private readonly Lock _gate = new();
    private readonly JournalEventBus _bus;
    private readonly PlaySession _session;
    private readonly ExobiologyTracker _exobio;
    private readonly CommanderState? _state;

    private readonly List<LedgerLine> _lines = new();
    private readonly Dictionary<LedgerCategory, TimeSpan> _activityTime = new();
    private readonly Dictionary<LedgerCategory, (DateTimeOffset At, TimeSpan Active)> _lastActivity = new();
    private readonly Dictionary<string, int> _refinedUnsold = new(StringComparer.Ordinal);
    private long _cargoOutlay;
    private long _ownCarrierTransfers;
    private long _exoSoldSeen;
    private SessionSummary? _lastSummary;

    /// <summary>Raised (on the journal thread) whenever a line is recorded or a new session clears the ledger.</summary>
    public event Action? Changed;

    /// <summary>Raised (on the journal thread) when a session ends, with its final ledger.</summary>
    public event Action<SessionSummary>? SessionSummarised;

    /// <param name="bus">Journal events.</param>
    /// <param name="session">The session boundary every total resets on.</param>
    /// <param name="exobio">Exobiology sales are read from here; it must already be subscribed to the bus.</param>
    /// <param name="state">Read only, to recognise the commander's own carrier. Optional.</param>
    public SessionLedger(JournalEventBus bus, PlaySession session, ExobiologyTracker exobio, CommanderState? state = null)
    {
        _bus = bus;
        _session = session;
        _exobio = exobio;
        _state = state;
        _exoSoldSeen = exobio.Session.SoldValue;

        session.Started += _ => Reset();
        session.Ended += OnSessionEnded;

        // --- Earnings ---
        bus.Subscribe("MarketSell", OnMarketSell);
        bus.Subscribe("MarketBuy", OnMarketBuy);
        bus.Subscribe("MiningRefined", OnMiningRefined);
        bus.Subscribe("MissionCompleted", OnMissionCompleted);
        bus.Subscribe("RedeemVoucher", OnRedeemVoucher);
        bus.Subscribe("SellExplorationData", OnSellExploration);
        bus.Subscribe("MultiSellExplorationData", OnSellExploration);
        bus.Subscribe("SellOrganicData", OnSellOrganicData);
        bus.Subscribe("CarrierBankTransfer", OnCarrierBankTransfer);
        Earn("SearchAndRescue", LedgerCategory.Other, "Reward", "Name");
        Earn("CommunityGoalReward", LedgerCategory.Other, "Reward", "Name");
        Earn("SellDrones", LedgerCategory.Other, "TotalSale", null);
        Earn("SellMicroResources", LedgerCategory.Other, "Price", null);
        Earn("ModuleSell", LedgerCategory.Other, "SellPrice", "SellItem");
        Earn("ModuleSellRemote", LedgerCategory.Other, "SellPrice", "SellItem");
        Earn("ShipyardSell", LedgerCategory.Other, "ShipPrice", "ShipType");
        Earn("SellShipOnRebuy", LedgerCategory.Other, "ShipPrice", "ShipType");
        Earn("PowerplaySalary", LedgerCategory.Other, "Amount", "Power");
        Earn("SellSuit", LedgerCategory.Other, "Price", "Name");
        Earn("SellWeapon", LedgerCategory.Other, "Price", "Name");

        // --- Running costs ---
        Earn("RefuelAll", LedgerCategory.RunningCosts, "Cost", null);
        Earn("RefuelPartial", LedgerCategory.RunningCosts, "Cost", null);
        Earn("Repair", LedgerCategory.RunningCosts, "Cost", null);
        Earn("RepairAll", LedgerCategory.RunningCosts, "Cost", null);
        Earn("BuyAmmo", LedgerCategory.RunningCosts, "Cost", null);
        Earn("RestockVehicle", LedgerCategory.RunningCosts, "Cost", "Type");
        Earn("BuyDrones", LedgerCategory.RunningCosts, "TotalCost", null);
        Earn("BuyMicroResources", LedgerCategory.RunningCosts, "Price", "Name");
        Earn("ShipyardTransfer", LedgerCategory.RunningCosts, "TransferPrice", "ShipType");
        Earn("FetchRemoteModule", LedgerCategory.RunningCosts, "TransferCost", "StoredItem");
        Earn("BookTaxi", LedgerCategory.RunningCosts, "Cost", "DestinationLocation");
        Earn("BookDropship", LedgerCategory.RunningCosts, "Cost", "DestinationLocation");
        // The NPC crew's share is taken from the commander's balance as it is earned (checked against real
        // journals: without it the net overstates the balance by about the sum of these).
        Earn("NpcCrewPaidWage", LedgerCategory.RunningCosts, "Amount", "NpcCrewName");

        // --- Losses ---
        Earn("Resurrect", LedgerCategory.Losses, "Cost", "Option");
        Earn("PayFines", LedgerCategory.Losses, "Amount", "Faction");
        Earn("PayBounties", LedgerCategory.Losses, "Amount", "Faction");
        Earn("PayLegacyFines", LedgerCategory.Losses, "Amount", null);

        // --- Investment ---
        bus.Subscribe("ModuleBuy", OnModuleBuy);
        bus.Subscribe("ShipyardBuy", OnShipyardBuy);
        bus.Subscribe("EngineerContribution", OnEngineerContribution);
        Earn("BuyTradeData", LedgerCategory.Investment, "Cost", "System");
        Earn("BuyExplorationData", LedgerCategory.Investment, "Cost", "System");
        Earn("BuySuit", LedgerCategory.Investment, "Price", "Name");
        Earn("BuyWeapon", LedgerCategory.Investment, "Price", "Name");
        Earn("UpgradeSuit", LedgerCategory.Investment, "Cost", "Name");
        Earn("UpgradeWeapon", LedgerCategory.Investment, "Cost", "Name");
        Earn("CrewHire", LedgerCategory.Investment, "Cost", "Name");

        // --- Activity markers: no money, but time spent on the activity. ---
        Mark("MissionAccepted", LedgerCategory.Missions);
        Mark("Bounty", LedgerCategory.Combat);
        Mark("FactionKillBond", LedgerCategory.Combat);
        Mark("ProspectedAsteroid", LedgerCategory.Mining);
        Mark("AsteroidCracked", LedgerCategory.Mining);
        Mark("Scan", LedgerCategory.Exploration);
        Mark("FSSDiscoveryScan", LedgerCategory.Exploration);
        Mark("FSSAllBodiesFound", LedgerCategory.Exploration);
        Mark("SAAScanComplete", LedgerCategory.Exploration);
        Mark("ScanOrganic", LedgerCategory.Exobiology);

        // Deliberately not counted as income or spending: CarrierBankTransfer and own-carrier market trades
        // (moving your own money; tallied apart, see LedgerSnapshot.OwnCarrierTransfers), CarrierDepositFuel and the
        // carrier's own finances.
    }

    /// <summary>The ledger of the current (or, once it has ended, the last) session.</summary>
    public LedgerSnapshot Snapshot
    {
        get
        {
            var session = _session.Current;
            var inProgress = _session.IsInProgress;
            lock (_gate) return Build(session, inProgress);
        }
    }

    /// <summary>
    /// The net per active hour of the session in progress, or null when none is in progress or it has too
    /// little active time for a rate. Cheaper than <see cref="Snapshot"/>, for frequent polling.
    /// </summary>
    public double? InProgressNetPerHour
    {
        get
        {
            if (!_session.IsInProgress || _session.Current is not { } session) return null;
            long net;
            lock (_gate)
                net = _lines.Sum(l => l.Category.IsEarning() ? l.Amount
                    : l.Category is LedgerCategory.RunningCosts or LedgerCategory.Losses ? -l.Amount : 0);
            return Rate(net, session.ActiveTime);
        }
    }

    /// <summary>The summary of the most recently ended session, or null when none has ended yet.</summary>
    public SessionSummary? LastSummary
    {
        get { lock (_gate) return _lastSummary; }
    }

    /// <summary>Credits per hour for <paramref name="credits"/> over <paramref name="active"/>, or null under <see cref="MinimumRateTime"/>.</summary>
    public static double? Rate(long credits, TimeSpan active)
        => active < MinimumRateTime ? null : credits / active.TotalHours;

    // --- Session boundaries ---

    private void Reset()
    {
        lock (_gate)
        {
            _lines.Clear();
            _activityTime.Clear();
            _lastActivity.Clear();
            _refinedUnsold.Clear();
            _cargoOutlay = 0;
            _ownCarrierTransfers = 0;
        }
        Changed?.Invoke();
    }

    private void OnSessionEnded(PlaySessionBoundary boundary)
    {
        SessionSummary summary;
        lock (_gate)
        {
            summary = new SessionSummary(Build(boundary.Session, inProgress: false), boundary.IsLive);
            _lastSummary = summary;
        }
        SessionSummarised?.Invoke(summary);
    }

    // --- Handlers ---

    private void OnMarketBuy(JournalEntry e)
    {
        if (OpenSession() is not { } active) return;
        if (IsOwnCarrier(e))
        {
            Transfer(-(e.GetInt64("TotalCost") ?? 0));
            return;
        }
        lock (_gate)
        {
            _cargoOutlay += Math.Max(0, e.GetInt64("TotalCost") ?? 0);
            MarkLocked(LedgerCategory.Trade, e.Timestamp, active);
        }
        Changed?.Invoke();
    }

    private void OnMarketSell(JournalEntry e)
    {
        if (OpenSession() is not { } active) return;
        if (IsOwnCarrier(e))
        {
            Transfer(e.GetInt64("TotalSale") ?? 0);
            return;
        }

        var count = (int)Math.Max(0, e.GetInt64("Count") ?? 0);
        var revenue = e.GetInt64("TotalSale") ?? (e.GetInt64("SellPrice") ?? 0) * count;
        var cost = (e.GetInt64("AvgPricePaid") ?? 0) * count;
        var type = e.GetString("Type");
        var name = e.GetLocalised("Type") ?? type;

        lock (_gate)
        {
            // Units refined this session are mining; whatever else is in the lot was traded.
            var mined = 0;
            if (count > 0 && Normalise(type) is { } key && _refinedUnsold.TryGetValue(key, out var refined))
            {
                mined = Math.Min(count, refined);
                if (refined - mined > 0) _refinedUnsold[key] = refined - mined;
                else _refinedUnsold.Remove(key);
            }

            var minedRevenue = count > 0 ? revenue * mined / count : 0;
            _cargoOutlay -= cost;

            if (mined > 0)
            {
                AddLocked(new LedgerLine(e.Timestamp, LedgerCategory.Mining, minedRevenue, e.Event, name));
                MarkLocked(LedgerCategory.Mining, e.Timestamp, active);
            }
            if (mined < count || count == 0)
            {
                if (revenue - minedRevenue - cost is var profit and not 0)
                    AddLocked(new LedgerLine(e.Timestamp, LedgerCategory.Trade, profit, e.Event, name));
                MarkLocked(LedgerCategory.Trade, e.Timestamp, active);
            }
        }
        Changed?.Invoke();
    }

    /// <summary>Moving money between the commander and their own carrier's bank: not income, not spending.</summary>
    private void OnCarrierBankTransfer(JournalEntry e)
    {
        if (OpenSession() is null) return;
        Transfer((e.GetInt64("Withdraw") ?? 0) - (e.GetInt64("Deposit") ?? 0));
    }

    private void Transfer(long toCommander)
    {
        if (toCommander == 0) return;
        lock (_gate) _ownCarrierTransfers += toCommander;
        Changed?.Invoke();
    }

    private void OnMiningRefined(JournalEntry e)
    {
        if (OpenSession() is not { } active) return;
        lock (_gate)
        {
            if (Normalise(e.GetString("Type")) is { } key)
                _refinedUnsold[key] = _refinedUnsold.GetValueOrDefault(key) + 1;
            MarkLocked(LedgerCategory.Mining, e.Timestamp, active);
        }
    }

    private void OnMissionCompleted(JournalEntry e)
    {
        if (OpenSession() is not { } active) return;
        var name = e.GetString("LocalisedName") ?? e.GetLocalised("Name");
        lock (_gate)
        {
            if (e.GetInt64("Reward") is long reward && reward != 0)
                AddLocked(new LedgerLine(e.Timestamp, LedgerCategory.Missions, reward, e.Event, name));
            // A donation mission costs what it donated.
            if (e.GetInt64("Donated") is long donated && donated > 0)
                AddLocked(new LedgerLine(e.Timestamp, LedgerCategory.Missions, -donated, e.Event, name));
            MarkLocked(LedgerCategory.Missions, e.Timestamp, active);
        }
        Changed?.Invoke();
    }

    private void OnRedeemVoucher(JournalEntry e)
    {
        if (OpenSession() is not { } active) return;
        var type = e.GetString("Type");
        var category = type?.ToLowerInvariant() switch
        {
            "bounty" or "combatbond" or "settlement" or "scannable" => LedgerCategory.Combat,
            "trade" => LedgerCategory.Trade,
            "codex" => LedgerCategory.Exploration,
            _ => LedgerCategory.Other,
        };
        Record(e, category, e.GetInt64("Amount"), type, active);
    }

    private void OnSellExploration(JournalEntry e)
    {
        if (OpenSession() is not { } active) return;
        // TotalEarnings is what was actually paid (after a carrier's cartographics tariff).
        var amount = e.GetInt64("TotalEarnings") is long total && total > 0
            ? total
            : (e.GetInt64("BaseValue") ?? 0) + (e.GetInt64("Bonus") ?? 0);
        Record(e, LedgerCategory.Exploration, amount, null, active);
    }

    private void OnSellOrganicData(JournalEntry e)
    {
        // The tracker has already folded this sale in; what it added is what it paid. The baseline moves
        // even outside a session, so a sale nobody counted is never attributed to the next session.
        var sold = _exobio.Session.SoldValue;
        long delta;
        lock (_gate)
        {
            delta = sold - _exoSoldSeen;
            _exoSoldSeen = sold;
        }
        if (OpenSession() is not { } active) return;
        Record(e, LedgerCategory.Exobiology, delta, null, active);
    }

    private void OnModuleBuy(JournalEntry e)
    {
        if (OpenSession() is not { } active) return;
        lock (_gate)
        {
            if (e.GetInt64("BuyPrice") is long buy && buy != 0)
                AddLocked(new LedgerLine(e.Timestamp, LedgerCategory.Investment, buy, e.Event, e.GetLocalised("BuyItem")));
            // The module it replaced was sold in the same breath.
            if (e.GetInt64("SellPrice") is long sell && sell != 0)
                AddLocked(new LedgerLine(e.Timestamp, LedgerCategory.Other, sell, e.Event, e.GetLocalised("SellItem")));
        }
        Changed?.Invoke();
    }

    private void OnShipyardBuy(JournalEntry e)
    {
        if (OpenSession() is not { } active) return;
        lock (_gate)
        {
            if (e.GetInt64("ShipPrice") is long buy && buy != 0)
                AddLocked(new LedgerLine(e.Timestamp, LedgerCategory.Investment, buy, e.Event, e.GetLocalised("ShipType")));
            if (e.GetInt64("SellPrice") is long sell && sell != 0)
                AddLocked(new LedgerLine(e.Timestamp, LedgerCategory.Other, sell, e.Event, e.GetLocalised("SellOldShip")));
        }
        Changed?.Invoke();
    }

    private void OnEngineerContribution(JournalEntry e)
    {
        // Commodities and materials given to an engineer are not credits.
        if (!string.Equals(e.GetString("Type"), "Credits", StringComparison.OrdinalIgnoreCase)) return;
        if (OpenSession() is not { } active) return;
        Record(e, LedgerCategory.Investment, e.GetInt64("Quantity"), e.GetString("Engineer"), active);
    }

    // --- Plumbing ---

    /// <summary>Subscribe a simple one-field event: <paramref name="amountField"/> credits to <paramref name="category"/>.</summary>
    private void Earn(string eventName, LedgerCategory category, string amountField, string? detailField)
    {
        _bus.Subscribe(eventName, e =>
        {
            if (OpenSession() is not { } active) return;
            Record(e, category, e.GetInt64(amountField), detailField is null ? null : e.GetLocalised(detailField), active);
        });
    }

    private void Mark(string eventName, LedgerCategory category)
        => _bus.Subscribe(eventName, e =>
        {
            if (OpenSession() is not { } active) return;
            lock (_gate) MarkLocked(category, e.Timestamp, active);
        });

    private void Record(JournalEntry e, LedgerCategory category, long? amount, string? detail, TimeSpan active)
    {
        lock (_gate)
        {
            if (amount is long credits && credits != 0)
                AddLocked(new LedgerLine(e.Timestamp, category, credits, e.Event, detail));
            if (category.IsEarning()) MarkLocked(category, e.Timestamp, active);
        }
        Changed?.Invoke();
    }

    /// <summary>The session's active time when a session is open, else null (the event belongs to no session).</summary>
    private TimeSpan? OpenSession() => _session.Current is { HasEnded: false } s ? s.ActiveTime : null;

    private bool IsOwnCarrier(JournalEntry e)
        => _state?.CarrierId is long own && e.GetInt64("MarketID") == own;

    private void AddLocked(LedgerLine line) => _lines.Add(line);

    /// <summary>Time since this activity's previous event counts as spent on it, unless the two are a stretch apart.</summary>
    private void MarkLocked(LedgerCategory category, DateTimeOffset at, TimeSpan active)
    {
        if (_lastActivity.TryGetValue(category, out var last) && at >= last.At && at - last.At <= ActivityLinkGap && active > last.Active)
            _activityTime[category] = _activityTime.GetValueOrDefault(category) + (active - last.Active);
        _lastActivity[category] = (at, active);
    }

    private LedgerSnapshot Build(PlaySessionInfo? session, bool inProgress)
    {
        var categories = _lines
            .GroupBy(l => l.Category)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var time = g.Key.IsEarning() ? _activityTime.GetValueOrDefault(g.Key) : TimeSpan.Zero;
                var total = g.Sum(l => l.Amount);
                return new LedgerCategoryTotal(g.Key, total, g.Count(), time, g.Key.IsEarning() ? Rate(total, time) : null);
            })
            .ToList();
        return new LedgerSnapshot(session, inProgress, categories, _lines.ToList(), _cargoOutlay, _ownCarrierTransfers);
    }

    /// <summary><c>$painite_name;</c> (MiningRefined) and <c>painite</c> (MarketSell) to the same key.</summary>
    internal static string? Normalise(string? symbol)
    {
        if (string.IsNullOrWhiteSpace(symbol)) return null;
        var s = symbol.Trim().ToLowerInvariant();
        if (s.StartsWith('$')) s = s[1..];
        if (s.EndsWith("_name;", StringComparison.Ordinal)) s = s[..^"_name;".Length];
        return s.Length > 0 ? s : null;
    }
}
