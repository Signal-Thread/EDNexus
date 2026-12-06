namespace EDNexus.Core.Session;

/// <summary>What a ledger line was for. The first seven are earning activities; the last three are outgoings.</summary>
public enum LedgerCategory
{
    /// <summary>Commodity trading, counted as profit (sale less what the goods cost), plus trade dividends.</summary>
    Trade,

    /// <summary>Selling goods refined this session.</summary>
    Mining,

    /// <summary>Mission rewards, less donations.</summary>
    Missions,

    /// <summary>Bounty, combat bond, settlement and scannable vouchers.</summary>
    Combat,

    /// <summary>Cartographic data and codex vouchers.</summary>
    Exploration,

    /// <summary>Vista Genomics sales, as <see cref="Exobio.ExobiologyTracker"/> tallies them.</summary>
    Exobiology,

    /// <summary>Search and rescue, community goals, Powerplay salary, and selling ships, modules, kit and drones.</summary>
    Other,

    /// <summary>Fuel, repairs, ammunition, restocks, limpets, transfers, taxis and NPC crew wages.</summary>
    RunningCosts,

    /// <summary>Rebuys, fines and bounties paid.</summary>
    Losses,

    /// <summary>Ships, modules, suits, weapons, data and engineer credit contributions: kept apart from the rate.</summary>
    Investment,
}

/// <summary>Helpers over <see cref="LedgerCategory"/>.</summary>
public static class LedgerCategories
{
    /// <summary>The earning activities, in display order.</summary>
    public static readonly IReadOnlyList<LedgerCategory> Earning =
    [
        LedgerCategory.Trade, LedgerCategory.Mining, LedgerCategory.Missions, LedgerCategory.Combat,
        LedgerCategory.Exploration, LedgerCategory.Exobiology, LedgerCategory.Other,
    ];

    /// <summary>The outgoings counted against the net, in display order.</summary>
    public static readonly IReadOnlyList<LedgerCategory> Spending = [LedgerCategory.RunningCosts, LedgerCategory.Losses];

    /// <summary>True for an earning activity.</summary>
    public static bool IsEarning(this LedgerCategory c) => c <= LedgerCategory.Other;

    /// <summary>The category's localized display name.</summary>
    public static string DisplayName(this LedgerCategory c) => SessionStrings.Category(c);
}

/// <summary>One credit movement with its cause.</summary>
/// <param name="At">Journal time.</param>
/// <param name="Category">What it was for.</param>
/// <param name="Amount">
/// Credits. Positive is money in for an earning category (a trade sold at a loss, or a donation, is
/// negative) and money out for <see cref="LedgerCategory.RunningCosts"/>, <see cref="LedgerCategory.Losses"/>
/// and <see cref="LedgerCategory.Investment"/> (a trade-in is negative there).
/// </param>
/// <param name="Event">The journal event it came from.</param>
/// <param name="Detail">What it was, as the journal names it (a commodity, a module), when it says.</param>
public sealed record LedgerLine(DateTimeOffset At, LedgerCategory Category, long Amount, string Event, string? Detail = null);

/// <summary>One activity's (or outgoing's) totals.</summary>
/// <param name="Category">The category.</param>
/// <param name="Total">Sum of its lines (see <see cref="LedgerLine.Amount"/> for the sign).</param>
/// <param name="Lines">How many lines.</param>
/// <param name="ActiveTime">Active time spent between this activity's own events (zero for outgoings).</param>
/// <param name="PerHour">
/// <see cref="Total"/> ÷ <see cref="ActiveTime"/>, or null when too little time has been spent on it
/// (under <see cref="SessionLedger.MinimumRateTime"/>) for a rate to mean anything.
/// </param>
public sealed record LedgerCategoryTotal(LedgerCategory Category, long Total, int Lines, TimeSpan ActiveTime, double? PerHour);

/// <summary>Everything the ledger knows about one session, frozen at the moment it was taken.</summary>
/// <param name="Session">The session it belongs to, or null before the first <c>LoadGame</c>.</param>
/// <param name="InProgress">True while the session is open and the game is writing to the journal.</param>
/// <param name="Categories">Every category with at least one line, earnings first.</param>
/// <param name="Lines">Every line, oldest first.</param>
/// <param name="CargoOutlay">
/// What was paid for cargo at markets less the cost of the cargo sold: not part of the net (trade counts
/// profit when goods are sold), but it explains why the balance moved more than the net while goods
/// bought this session are still in the hold, in a depot, or in a carrier's tank.
/// </param>
/// <param name="OwnCarrierTransfers">
/// Credits that moved between the commander and their own carrier: its market's payments for cargo sold to
/// it, less what was paid it for cargo bought from it, plus bank withdrawals less deposits. Not income or
/// spending (the money stays the commander's), so not in the net; kept to explain the balance.
/// </param>
public sealed record LedgerSnapshot(
    PlaySessionInfo? Session,
    bool InProgress,
    IReadOnlyList<LedgerCategoryTotal> Categories,
    IReadOnlyList<LedgerLine> Lines,
    long CargoOutlay,
    long OwnCarrierTransfers = 0)
{
    /// <summary>The empty ledger, before any session.</summary>
    public static readonly LedgerSnapshot Empty = new(null, false, [], [], 0);

    /// <summary>
    /// What the personal balance should have moved by, from everything the ledger saw: the net, less
    /// investment and unsold cargo, plus transfers from the commander's own carrier.
    /// </summary>
    public long ExpectedBalanceChange => Net - Invested - CargoOutlay + OwnCarrierTransfers;

    /// <summary>Total of the earning categories.</summary>
    public long Earned => Categories.Where(c => c.Category.IsEarning()).Sum(c => c.Total);

    /// <summary>Running costs plus losses.</summary>
    public long Spent => Categories.Where(c => c.Category is LedgerCategory.RunningCosts or LedgerCategory.Losses).Sum(c => c.Total);

    /// <summary>Ships, modules and other purchases kept apart from the rate.</summary>
    public long Invested => Categories.Where(c => c.Category == LedgerCategory.Investment).Sum(c => c.Total);

    /// <summary>Earned less spent. Investment is deliberately left out: buying a ship is not a bad hour.</summary>
    public long Net => Earned - Spent;

    /// <summary>Time with journal activity this session.</summary>
    public TimeSpan ActiveTime => Session?.ActiveTime ?? TimeSpan.Zero;

    /// <summary>
    /// <see cref="Net"/> per active hour, or null with less than <see cref="SessionLedger.MinimumRateTime"/>
    /// of activity behind it.
    /// </summary>
    public double? NetPerHour => SessionLedger.Rate(Net, ActiveTime);

    /// <summary>The earning activity that brought in the most, or null when nothing has.</summary>
    public LedgerCategoryTotal? TopActivity => Categories
        .Where(c => c.Category.IsEarning() && c.Total > 0)
        .OrderByDescending(c => c.Total)
        .FirstOrDefault();

    /// <summary>The single largest earning line, or null when nothing has paid.</summary>
    public LedgerLine? BiggestPayout => Lines
        .Where(l => l.Category.IsEarning() && l.Amount > 0)
        .OrderByDescending(l => l.Amount)
        .FirstOrDefault();

    /// <summary>The totals for one category, or null when it has no lines.</summary>
    public LedgerCategoryTotal? For(LedgerCategory category) => Categories.FirstOrDefault(c => c.Category == category);

    /// <summary>True once anything has been recorded.</summary>
    public bool HasLines => Lines.Count > 0;
}

/// <summary>A finished session's ledger, raised by <see cref="SessionLedger.SessionSummarised"/>.</summary>
/// <param name="Ledger">The ledger as it stood when the session ended.</param>
/// <param name="IsLive">False when the end was found while replaying history: no popup for those.</param>
public sealed record SessionSummary(LedgerSnapshot Ledger, bool IsLive);
