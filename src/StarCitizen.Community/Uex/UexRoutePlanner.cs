using System.Text.RegularExpressions;

namespace StarCitizen.Community.Uex;

/// <summary>What to plan a trade route for: the hold, the money and where the player is.</summary>
/// <param name="CargoScu">Usable hold in SCU.</param>
/// <param name="Budget">aUEC available to buy the first load; profit from earlier legs is added for later ones.</param>
public sealed record UexRouteRequest(int CargoScu, double Budget)
{
    /// <summary>
    /// Where the player is, outermost name first (system, planet, moon, then the local place), as the star map
    /// names them. Empty when unknown.
    /// </summary>
    public IReadOnlyList<string> Location { get; init; } = [];

    /// <summary>The most trades in the route, lead-in and loop together (clamped to 2..<see cref="UexRoutePlanner.MaxLegs"/>).</summary>
    public int MaxLegs { get; init; } = 4;

    /// <summary>Never plan a leg that crosses to another star system.</summary>
    public bool StayInSystem { get; init; } = true;

    /// <summary>Commodity ids to leave out (e.g. illegal goods).</summary>
    public IReadOnlySet<int> ExcludedCommodities { get; init; } = new HashSet<int>();
}

/// <summary>One trip of a planned route: buy at <see cref="From"/>, travel, sell at <see cref="To"/>.</summary>
/// <param name="From">Where the trip starts.</param>
/// <param name="To">Where it ends.</param>
/// <param name="CommodityName">What to carry; null for an empty trip (only ever the one that closes a loop).</param>
/// <param name="Scu">SCU carried; 0 for an empty trip.</param>
/// <param name="BuyPrice">Buy price at <paramref name="From"/>, aUEC/SCU.</param>
/// <param name="SellPrice">Sell price at <paramref name="To"/>, aUEC/SCU.</param>
public sealed record UexRouteLeg(UexTerminal From, UexTerminal To, string? CommodityName, int Scu, double BuyPrice, double SellPrice)
{
    /// <summary>aUEC profit of the trip.</summary>
    public double Profit => Scu * (SellPrice - BuyPrice);
}

/// <summary>
/// A planned route: an optional trip to the first pick-up, trades that lead into a loop, and the loop itself.
/// </summary>
/// <param name="Origin">The market the player is at, or null when they are in space, somewhere without one, or unknown.</param>
/// <param name="TravelTo">Where to go first with an empty hold; null when trading starts at <paramref name="Origin"/>.</param>
/// <param name="LeadIn">Trades made once, on the way into the loop; may be empty.</param>
/// <param name="Loop">Trades to repeat: the last one ends where the first one starts.</param>
public sealed record UexRoutePlan(UexTerminal? Origin, UexTerminal? TravelTo, IReadOnlyList<UexRouteLeg> LeadIn, IReadOnlyList<UexRouteLeg> Loop)
{
    /// <summary>aUEC earned by the lead-in trades.</summary>
    public double LeadInProfit => LeadIn.Sum(l => l.Profit);

    /// <summary>aUEC earned by one lap of the loop, at the prices and stock reported now.</summary>
    public double LoopProfit => Loop.Sum(l => l.Profit);
}

/// <summary>
/// Chains trades from where the player is until they form a loop. Pure and offline: feed it
/// <see cref="UexClient.GetAllCommodityPricesAsync"/> and <see cref="UexClient.GetTerminalsAsync"/>, which are the
/// same downloads for everyone, so the player's location never has to be sent anywhere.
/// </summary>
public static class UexRoutePlanner
{
    /// <summary>The longest route the planner accepts.</summary>
    public const int MaxLegs = 6;

    // Routes are compared by what they earn over this many trips: the lead-in once, then the loop over and over.
    private const int Horizon = 12;
    // Search limits: onward trades tried from each stop, chains kept per length, and starts tried when any will do.
    private const int Branch = 12, Beam = 1500, Starts = 40;

    /// <summary>
    /// The best route for <paramref name="request"/>, or null when nothing profitable fits. It starts at the
    /// player's market when that has something worth carrying, otherwise with a trip to the best first pick-up
    /// (in the player's star system, when that is known and <see cref="UexRouteRequest.StayInSystem"/> is set).
    /// Each leg carries one commodity, limited by the hold, the money so far, and any reported stock and demand.
    /// The search is bounded, so the result is a very good route rather than a proven best one.
    /// </summary>
    public static UexRoutePlan? Plan(IEnumerable<UexCommodityPrice> prices, IEnumerable<UexTerminal> terminals, UexRouteRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(prices);
        ArgumentNullException.ThrowIfNull(terminals);
        ArgumentNullException.ThrowIfNull(request);
        if (request.CargoScu <= 0 || !(request.Budget > 0)) return null;

        var known = terminals.Where(t => t.IsAvailable).DistinctBy(t => t.Id).ToList();
        var market = new Market(prices, known, request);
        var here = FindTerminals(known, request.Location);

        // The best market at this place that has a trade worth making.
        var starts = here.Where(t => market.Best(t.Id, request.Budget).Count > 0).ToList();
        var travel = starts.Count == 0;
        if (travel)
        {
            var system = request.StayInSystem ? FindSystem(known, request.Location) : null;
            starts = known.Where(t => system is null || Same(t.StarSystemName, system))
                .Select(t => (Terminal: t, Trades: market.Best(t.Id, request.Budget)))
                .Where(x => x.Trades.Count > 0)
                .OrderByDescending(x => x.Trades[0].Profit).ThenBy(x => x.Terminal.Id)
                .Take(Starts).Select(x => x.Terminal).ToList();
        }

        var best = Search(market, starts, request, ct);
        if (best is null) return null;
        var (legs, loopStart) = best.Value;
        return new UexRoutePlan(travel ? here.FirstOrDefault() : legs[0].From, travel ? legs[0].From : null, legs[..loopStart], legs[loopStart..]);
    }

    /// <summary>
    /// The terminals at the player's place: the innermost name in <paramref name="location"/> that UEX knows as a
    /// station, city or outpost. Empty in open space, at a place without a market, or when unknown.
    /// </summary>
    public static IReadOnlyList<UexTerminal> FindTerminals(IEnumerable<UexTerminal> terminals, IReadOnlyList<string> location)
    {
        ArgumentNullException.ThrowIfNull(terminals);
        ArgumentNullException.ThrowIfNull(location);
        var all = terminals.ToList();
        // Gateway stations share their name across systems, so a known system narrows the search.
        if (FindSystem(all, location) is { } system) all = all.Where(t => Same(t.StarSystemName, system)).ToList();
        var bodies = all.SelectMany(t => new[] { t.StarSystemName, t.PlanetName, t.MoonName }).Select(Words).Where(w => w.Length > 0).ToHashSet();
        for (var i = location.Count - 1; i >= 0; i--)
        {
            var name = Words(location[i]);
            // "Pyro" the system must not match "Pyro Gateway" the station, nor a planet a station named after it.
            if (name.Length < 3 || bodies.Contains(name)) continue;
            var exact = all.Where(t => Places(t).Any(p => p == name)).ToList();
            if (exact.Count > 0) return exact;
            // "ARC-L1" and "ARC-L1 Wide Forest Station" are the same place; whole words only, so not "ARC-L10".
            var partial = all.Where(t => Places(t).Any(p => StartsWithWords(p, name) || StartsWithWords(name, p))).ToList();
            if (partial.Select(t => Places(t).First()).Distinct().Count() == 1) return partial;
        }
        return [];
    }

    /// <summary>Breadth-first over chains of trades; every return to an earlier stop is a loop to compare.</summary>
    private static (List<UexRouteLeg> Legs, int LoopStart)? Search(Market market, List<UexTerminal> starts, UexRouteRequest request, CancellationToken ct)
    {
        var maxLegs = Math.Clamp(request.MaxLegs, 2, MaxLegs);
        (List<UexRouteLeg> Legs, int LoopStart)? best = null;
        double bestScore = 0;
        var chains = starts.Select(s => new Chain([], s, 0)).ToList();
        for (var length = 1; length <= maxLegs && chains.Count > 0; length++)
        {
            ct.ThrowIfCancellationRequested();
            var next = new List<Chain>();
            foreach (var chain in chains)
            {
                var trades = market.Best(chain.At.Id, request.Budget + chain.Profit);
                // Go back to an earlier stop: with cargo when a trade allows it, empty otherwise.
                for (var i = 0; i < chain.Legs.Count; i++)
                {
                    var stop = chain.Legs[i].From;
                    var leg = trades.FirstOrDefault(t => t.To.Id == stop.Id) ?? new UexRouteLeg(chain.At, stop, null, 0, 0, 0);
                    var loop = chain.Legs.Skip(i).Sum(l => l.Profit) + leg.Profit;
                    var score = chain.Legs.Take(i).Sum(l => l.Profit) + loop / (length - i) * (Horizon - i);
                    if (score <= bestScore) continue;   // shorter chains come first, so a tie keeps the simpler route
                    bestScore = score;
                    best = ([.. chain.Legs, leg], i);
                }
                if (length == maxLegs) continue;        // the last trip must close the loop
                next.AddRange(trades.Where(t => chain.Legs.All(l => l.From.Id != t.To.Id)).Take(Branch)
                    .Select(t => new Chain([.. chain.Legs, t], t.To, chain.Profit + t.Profit)));
            }
            chains = next.OrderByDescending(c => c.Profit).Take(Beam).ToList();
        }
        return best;
    }

    /// <summary>
    /// The star system the player is in, as UEX spells it: the one the first name in <paramref name="location"/>
    /// starts with. Null when unknown, and then <see cref="UexRouteRequest.StayInSystem"/> cannot limit the first pick-up.
    /// </summary>
    public static string? FindSystem(IEnumerable<UexTerminal> terminals, IReadOnlyList<string> location)
    {
        ArgumentNullException.ThrowIfNull(terminals);
        ArgumentNullException.ThrowIfNull(location);
        if (location.Count == 0) return null;
        var name = Words(location[0]);
        return terminals.Select(t => t.StarSystemName).FirstOrDefault(s => Words(s) is { Length: > 0 } w && StartsWithWords(name, w));
    }

    private static IEnumerable<string> Places(UexTerminal t)
        => new[] { t.SpaceStationName, t.CityName, t.OutpostName }.Select(Words).Where(w => w.Length > 0);

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool StartsWithWords(string text, string prefix)
        => text.StartsWith(prefix, StringComparison.Ordinal) && (text.Length == prefix.Length || text[prefix.Length] == ' ');

    /// <summary>
    /// Lower-case words and numbers separated by single spaces, so the game's "Area18" equals UEX's "Area 18":
    /// "ARC-L1 Wide Forest" → "arc l 1 wide forest".
    /// </summary>
    private static string Words(string? name)
        => name is null ? "" : string.Join(' ', WordOrNumber.Matches(name.Replace("'", "", StringComparison.Ordinal).Replace("’", "", StringComparison.Ordinal)).Select(m => m.Value.ToLowerInvariant()));

    private static readonly Regex WordOrNumber = new(@"\p{L}+|\p{Nd}+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private sealed record Chain(List<UexRouteLeg> Legs, UexTerminal At, double Profit);

    /// <summary>Every possible trade, by the terminal it is bought at.</summary>
    private sealed class Market
    {
        private sealed record Offer(string Commodity, UexTerminal To, double Buy, double Sell, int MaxScu);

        private readonly Dictionary<int, UexTerminal> _terminals;
        private readonly Dictionary<int, List<Offer>> _offers = [];
        private readonly Dictionary<int, double> _enough = [];   // the budget above which money no longer limits any offer
        private readonly Dictionary<(int Terminal, double Budget), List<UexRouteLeg>> _best = [];

        public Market(IEnumerable<UexCommodityPrice> prices, List<UexTerminal> terminals, UexRouteRequest request)
        {
            _terminals = terminals.ToDictionary(t => t.Id);
            var rows = prices.Where(p => _terminals.ContainsKey(p.IdTerminal) && !request.ExcludedCommodities.Contains(p.IdCommodity));
            foreach (var group in rows.GroupBy(p => p.IdCommodity))
            {
                var sells = group.Where(p => p.PriceSell > 0).ToList();
                foreach (var buy in group.Where(p => p.PriceBuy > 0))
                {
                    var from = _terminals[buy.IdTerminal];
                    foreach (var sell in sells)
                    {
                        var to = _terminals[sell.IdTerminal];
                        if (to.Id == from.Id || sell.PriceSell <= buy.PriceBuy) continue;
                        if (request.StayInSystem && !Same(from.StarSystemName, to.StarSystemName)) continue;
                        double max = request.CargoScu;
                        if (buy.ScuBuy is > 0 and var stock) max = Math.Min(max, Math.Floor(stock));
                        if (sell.ScuSell is > 0 and var demand) max = Math.Min(max, Math.Floor(demand));
                        if (max < 1) continue;
                        if (!_offers.TryGetValue(from.Id, out var list)) _offers[from.Id] = list = [];
                        list.Add(new Offer(buy.CommodityName, to, buy.PriceBuy, sell.PriceSell, (int)max));
                        _enough[from.Id] = Math.Max(_enough.GetValueOrDefault(from.Id), max * buy.PriceBuy);
                    }
                }
            }
        }

        /// <summary>The most profitable trade to each destination from a terminal with this much money, best first.</summary>
        public List<UexRouteLeg> Best(int terminal, double budget)
        {
            if (!_offers.TryGetValue(terminal, out var offers)) return [];
            var key = (terminal, Math.Min(budget, _enough[terminal]));
            if (_best.TryGetValue(key, out var cached)) return cached;
            var from = _terminals[terminal];
            return _best[key] = offers
                .Select(o => new UexRouteLeg(from, o.To, o.Commodity, (int)Math.Min(o.MaxScu, Math.Floor(budget / o.Buy)), o.Buy, o.Sell))
                .Where(l => l.Scu > 0)
                .GroupBy(l => l.To.Id).Select(g => g.MaxBy(l => l.Profit)!)
                .OrderByDescending(l => l.Profit).ThenBy(l => l.To.Id)
                .ToList();
        }
    }
}
