using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexus.Core.Telemetry;
using OrbitOS.App.Services;
using OrbitOS.App.Telemetry;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;
using StarCitizen.Community.Uex;

namespace OrbitOS.App.ViewModels;

/// <summary>
/// The Trade routes card: a chain of trades from where the player is that ends in a loop to repeat. In space, or at
/// a place with nothing worth carrying, the route starts with a jump to the first pick-up. Every UEX list is
/// downloaded whole and the planning runs here, so location, cargo and balance never leave this PC.
/// </summary>
public sealed partial class StarCitizenViewModel
{
    private IReadOnlyList<string> _tradeLocation = [];
    // What the card filled in itself. A field still holding its auto value follows the game; one the player typed is left alone.
    private string _autoTradeCargo = "", _autoTradeBudget = "";
    private int _tradeSearch;

    [ObservableProperty] private string _tradeStatus = "Plans from where you are until the route loops. Your location, cargo and balance stay on this PC.";
    [ObservableProperty] private bool _tradeBusy;
    /// <summary>Hold size in SCU: the ship's, unless the player typed one.</summary>
    [ObservableProperty] private string _tradeCargo = "";
    /// <summary>aUEC to spend: the balance, unless the player typed an amount.</summary>
    [ObservableProperty] private string _tradeBudget = "";
    /// <summary>The most trades in a route, loop included.</summary>
    [ObservableProperty] private string _tradeMaxLegs = "4";
    [ObservableProperty] private bool _tradeStayInSystem = true;
    [ObservableProperty] private bool _tradeIncludeIllegal;
    /// <summary>The empty trip to the first pick-up; blank when trading starts where the player is.</summary>
    [ObservableProperty] private string _tradeTravel = "";
    /// <summary>Heading over the loop, with what a lap earns; blank without a route.</summary>
    [ObservableProperty] private string _tradeLoopTitle = "";

    /// <summary>Trades made once, on the way into the loop.</summary>
    public ObservableCollection<TradeLegLine> TradeLeadIn { get; } = new();
    /// <summary>Trades to repeat.</summary>
    public ObservableCollection<TradeLegLine> TradeLoop { get; } = new();

    /// <summary>Follow the game into the fields the player has not changed, and note where they are.</summary>
    private void FollowTrade(ScTelemetrySnapshot? snap)
    {
        _tradeLocation = snap?.Actor?.Location is { Hierarchy.Count: > 0 } loc ? loc.Hierarchy.Select(h => h.Name).ToList()
            : _session.Location is { } code ? TradeLocation(code)
            : [];

        // Out of the ship (at a trade terminal, say) the last ship's hold still counts.
        if (_specsFor is not null || _runningDev)
        {
            var cargo = _specs?.CargoScu is > 0 and var scu ? (int)scu : _runningDev ? ScSampleTradeMarket.CargoScu : 0;
            var liveCargo = cargo > 0 ? cargo.ToString(Inv) : "";
            if (TradeCargo == _autoTradeCargo) TradeCargo = liveCargo;
            _autoTradeCargo = liveCargo;
        }

        if (snap?.Actor?.KnownBalance is not > 0) return;
        var liveBudget = snap.Actor.Balance.ToString("N0", Inv);
        if (TradeBudget == _autoTradeBudget) TradeBudget = liveBudget;
        _autoTradeBudget = liveBudget;
    }

    /// <summary>
    /// Where a <c>Game.log</c> location code puts the player, outermost first. Codes such as <c>RR_P3_LEO</c> don't
    /// start with the star system, which the planner needs to stay in it, so it is worked out here when the code tells.
    /// </summary>
    internal static IReadOnlyList<string> TradeLocation(string code)
    {
        var name = ScNames.Location(code);
        if (name.Length == 0) return [];
        var systems = SystemInCode.Matches(code).Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var system = systems.Count switch
        {
            1 => systems[0],
            > 1 => null,   // a jump point names both of its ends
            _ when PyroRestStop.IsMatch(code) => "Pyro",
            _ when StantonRestStop.IsMatch(code) => "Stanton",
            _ => null,
        };
        return system is null ? [name] : [system, name];
    }

    private static readonly Regex SystemInCode = new("Stanton|Pyro|Nyx", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex PyroRestStop = new(@"^RR_P\d", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex StantonRestStop = new("^RR_(HUR|CRU|ARC|MIC)_", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>Fetches UEX's lists (or developer mode's sample market) and plans a route from the player's location.</summary>
    [RelayCommand]
    private async Task FindTradeRoutesAsync()
    {
        if (TradeBusy) return;
        var dev = _runningDev;
        if (!dev && !_settings().UseCommunityData) { TradeStatus = "Online lookups are off in Settings."; return; }
        if (!TryWhole(TradeCargo, out var cargo) || cargo is < 1 or > 100_000) { TradeStatus = "Enter your cargo space in SCU (it fills in by itself once your ship's specs are found)."; return; }
        if (!TryWhole(TradeBudget, out var budget) || budget < 1) { TradeStatus = "Enter how much aUEC you can spend."; return; }
        if (!TryWhole(TradeMaxLegs, out var legs) || legs is < 2 or > UexRoutePlanner.MaxLegs) { TradeStatus = $"Trades must be a whole number from 2 to {UexRoutePlanner.MaxLegs}."; return; }

        _usage?.Count(UsageMetrics.TradeRoute);
        var search = ++_tradeSearch;
        TradeBusy = true;
        ClearTradeRoute();
        TradeStatus = "Fetching prices…";
        try
        {
            var prices = dev ? ScSampleTradeMarket.Prices : await Uex.Value.GetAllCommodityPricesAsync().ConfigureAwait(true);
            var terminals = dev ? ScSampleTradeMarket.Terminals : await Uex.Value.GetTerminalsAsync().ConfigureAwait(true);
            var illegal = new HashSet<int>();
            var legalityKnown = true;
            if (!dev && !TradeIncludeIllegal)
            {
                var commodities = await Uex.Value.GetCommoditiesAsync().ConfigureAwait(true);
                legalityKnown = commodities.Count > 0;
                illegal = commodities.Where(c => c.IsIllegal).Select(c => c.Id).ToHashSet();
            }
            if (search != _tradeSearch) return;
            if (prices.Count == 0 || terminals.Count == 0) { TradeStatus = "UEX did not answer; try again later."; return; }

            TradeStatus = "Planning…";
            var location = _tradeLocation;
            var request = new UexRouteRequest((int)cargo, budget)
            {
                Location = location, MaxLegs = (int)legs, StayInSystem = TradeStayInSystem, ExcludedCommodities = illegal,
            };
            var plan = await Task.Run(() => UexRoutePlanner.Plan(prices, terminals, request)).ConfigureAwait(true);
            if (search != _tradeSearch) return;   // developer mode was switched meanwhile
            if (plan is null) { TradeStatus = "No profitable route fits this cargo and budget."; return; }
            ShowTradeRoute(plan, location.Count > 0);
            if (request.StayInSystem && location.Count > 0 && plan.TravelTo is not null && UexRoutePlanner.FindSystem(terminals, location) is null)
                TradeStatus += " Your star system isn't known, so the first pick-up may be in another one.";
            if (!legalityKnown) TradeStatus += " UEX did not say which goods are illegal, so check before you buy.";
        }
        catch (Exception ex)
        {
            Failures.Report("Trade routes: plan", ex);
            if (search == _tradeSearch) TradeStatus = "Couldn't plan a route: " + ex.Message;
        }
        finally { if (search == _tradeSearch) TradeBusy = false; }
    }

    /// <summary>Puts a planned route on the card.</summary>
    internal void ShowTradeRoute(UexRoutePlan plan, bool locationKnown)
    {
        ClearTradeRoute();
        TradeStatus = plan switch
        {
            { TravelTo: null, Origin: { } o } => $"Starting at {o.PlaceName}, where you are.",
            { Origin: { } o } => $"Nothing worth carrying from {o.PlaceName}, so start with a jump.",
            _ when locationKnown => "You're not at a market, so start with a jump.",
            _ => "Your location isn't known, so this starts at the best pick-up.",
        };
        if (plan.TravelTo is { } to) TradeTravel = $"Jump to {Place(to)}";
        var n = 0;
        foreach (var leg in plan.LeadIn) TradeLeadIn.Add(Line(++n, leg));
        foreach (var leg in plan.Loop) TradeLoop.Add(Line(++n, leg));
        TradeLoopTitle = $"Loop: repeat these {plan.Loop.Count} trips · +{plan.LoopProfit.ToString("N0", Inv)} aUEC a lap";

        static string Place(UexTerminal t) => t.BodyName is { } body && body != t.PlaceName ? $"{t.PlaceName} ({body})" : t.PlaceName;
        static TradeLegLine Line(int number, UexRouteLeg leg) => new(
            $"{number.ToString(Inv)}. {leg.From.PlaceName} → {Place(leg.To)}",
            leg.CommodityName is null ? "Fly back empty: nothing profitable to carry"
                : $"Buy {leg.Scu.ToString("N0", Inv)} SCU {leg.CommodityName} at {leg.BuyPrice.ToString("N0", Inv)}, sell at {leg.SellPrice.ToString("N0", Inv)}",
            leg.CommodityName is null ? "" : $"+{leg.Profit.ToString("N0", Inv)} aUEC");
    }

    /// <summary>Drops the route and abandons a search in progress (developer mode was switched).</summary>
    private void ResetTrade()
    {
        _tradeSearch++;
        TradeBusy = false;
        ClearTradeRoute();
        TradeStatus = "Plans from where you are until the route loops. Your location, cargo and balance stay on this PC.";
        if (TradeCargo == _autoTradeCargo) TradeCargo = "";
        if (TradeBudget == _autoTradeBudget) TradeBudget = "";
        _autoTradeCargo = _autoTradeBudget = "";
    }

    private void ClearTradeRoute()
    {
        TradeLeadIn.Clear();
        TradeLoop.Clear();
        TradeTravel = TradeLoopTitle = "";
    }

    private static bool TryWhole(string text, out long value)
        => long.TryParse(text.Replace(" ", "", StringComparison.Ordinal), NumberStyles.AllowThousands, Inv, out value);
}

/// <summary>One trip on the Trade routes card, ready to show.</summary>
/// <param name="Route">"1. Everus Harbor → Area18 (ArcCorp)".</param>
/// <param name="Trade">What to buy and sell, or that the hold stays empty.</param>
/// <param name="Profit">"+57,600 aUEC", or blank for an empty trip.</param>
public sealed record TradeLegLine(string Route, string Trade, string Profit);
