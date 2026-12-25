using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDNexus.App.Resources;
using EDNexus.Core.Dev;
using EDNexus.Core.State;
using EDNexus.Core.Trade;
using Nexus.Core.Telemetry;

namespace EDNexus.App.ViewModels;

// The Trade card's Route mode: plan the most profitable chain of trades from a station.
public sealed partial class TradeCardViewModel
{
    /// <summary>The most hops the planner accepts; Spansh slows down sharply past this.</summary>
    public const int MaxRouteHops = 10;

    private SampleTradeRouter? _sampleRouter;
    private ITradeRouter Router => Context.DevEnabled ? _sampleRouter ??= new SampleTradeRouter(Context.Rng) : Context.Host.TradeRoutes;

    /// <summary>True while the card shows the commodity lookup; false in Route mode.</summary>
    [ObservableProperty] private bool _modeCommodity = true;
    [ObservableProperty] private bool _modeRoute;

    [ObservableProperty] private string _routeSystem = "";
    [ObservableProperty] private string _routeStation = "";
    [ObservableProperty] private string _routeCargo = "";
    [ObservableProperty] private string _routeCapital = "";
    [ObservableProperty] private string _routeHops = "4";
    [ObservableProperty] private string _routeHopDistance = "30";
    [ObservableProperty] private bool _routeLargePad;
    [ObservableProperty] private bool _routePlanetary;
    [ObservableProperty] private bool _routeFleetCarriers;
    [ObservableProperty] private bool _routeUnique;

    [ObservableProperty] private string _routeStatus = "";
    [ObservableProperty] private bool _routeBusy;
    [ObservableProperty] private bool _routeHasResults;
    [ObservableProperty] private string _routeSummary = "";

    public ObservableCollection<TradeRouteLegLine> RouteLegs { get; } = new();

    // The values the card filled in itself. A field still holding its auto value follows live state; once the
    // commander types something else it is theirs and is left alone.
    private string _autoSystem = "", _autoStation = "", _autoCargo = "", _autoCapital = "";
    private long? _autoMarketId;
    private bool _largePadTouched, _settingLargePad;

    partial void OnModeRouteChanged(bool value) => ModeCommodity = !value;
    partial void OnModeCommodityChanged(bool value) => ModeRoute = !value;

    partial void OnRouteLargePadChanged(bool value)
    {
        if (!_settingLargePad) _largePadTouched = true;
    }

    /// <summary>Follow live state into the route fields the commander hasn't overridden.</summary>
    private void UpdateRoute(CommanderState s)
    {
        var start = TradeRouteStart.FromState(s);

        // The start follows the station the commander is docked at. Undocked, it keeps the last one.
        if (start.Station is { } station && start.System is { } system)
        {
            var following = RouteSystem == _autoSystem && RouteStation == _autoStation;   // also true while both are blank
            _autoSystem = system;
            _autoStation = station;
            _autoMarketId = start.MarketId;
            if (following)
            {
                RouteSystem = system;
                RouteStation = station;
            }
        }

        if (start.CargoCapacity > 0) Follow(ref _autoCargo, start.CargoCapacity.ToString(CultureInfo.CurrentCulture), v => RouteCargo = v, RouteCargo);
        if (start.Capital > 0) Follow(ref _autoCapital, start.Capital.ToString("N0", CultureInfo.CurrentCulture), v => RouteCapital = v, RouteCapital);

        if (!_largePadTouched && start.NeedsLargePad is { } large && large != RouteLargePad)
        {
            _settingLargePad = true;
            try { RouteLargePad = large; }
            finally { _settingLargePad = false; }
        }
    }

    private static void Follow(ref string auto, string live, System.Action<string> set, string current)
    {
        if (current.Length == 0 || current == auto) set(live);
        auto = live;
    }

    [RelayCommand]
    private async Task PlotTradeRoute()
    {
        var request = BuildRouteRequest(out var problem);
        if (request is null)
        {
            RouteStatus = problem!;
            return;
        }

        Context.Usage?.Count(Telemetry.UsageMetrics.TradeRoute);
        RouteBusy = true;
        RouteHasResults = false;
        RouteLegs.Clear();
        RouteSummary = "";
        RouteStatus = TradeRouteStrings.Plotting(request.MaxHops, request.Station);
        try
        {
            var router = Router;
            var result = await router.PlotAsync(request, CancellationToken.None);
            if (!result.IsOk)
            {
                RouteStatus = TradeRouteStrings.Failed(result.Error ?? "");
                return;
            }

            var plan = result.Plan!;
            if (plan.Legs.Count == 0)
            {
                RouteStatus = TradeRouteStrings.NoRoute;
                return;
            }

            var now = System.DateTimeOffset.UtcNow;
            for (var i = 0; i < plan.Legs.Count; i++) RouteLegs.Add(TradeRouteLegLine.From(i + 1, plan.Legs[i], now));
            RouteSummary = TradeRouteStrings.Summary(plan.Legs.Count, plan.TotalProfit, plan.TotalDistanceLy, router.SourceName);
            RouteHasResults = true;
            RouteStatus = "";
        }
        catch (System.Exception ex)
        {
            Failures.Report("Trade: plot route", ex);
            RouteStatus = TradeRouteStrings.Failed(ex.Message);
        }
        finally
        {
            RouteBusy = false;
        }
    }

    /// <summary>
    /// The request the fields describe, or null with <paramref name="problem"/> saying what to fix. The market id
    /// is only sent while the start is still the docked station it came from: a typed station is looked up by name.
    /// </summary>
    internal TradeRouteRequest? BuildRouteRequest(out string? problem)
    {
        problem = null;
        var system = RouteSystem.Trim();
        var station = RouteStation.Trim();
        if (system.Length == 0 || station.Length == 0) { problem = TradeRouteStrings.NeedStart; return null; }
        if (!TryParseWhole(RouteCargo, out var cargo) || cargo <= 0 || cargo > int.MaxValue) { problem = TradeRouteStrings.NeedCargo; return null; }
        if (!TryParseWhole(RouteCapital, out var capital) || capital <= 0) { problem = TradeRouteStrings.NeedCapital; return null; }
        if (!TryParseWhole(RouteHops, out var hops) || hops < 1 || hops > MaxRouteHops) { problem = TradeRouteStrings.NeedHops(MaxRouteHops); return null; }
        if (!TryParseNumber(RouteHopDistance, out var hopLy) || hopLy <= 0) { problem = TradeRouteStrings.NeedHopDistance; return null; }

        var marketId = system == _autoSystem && station == _autoStation ? _autoMarketId : null;
        return new TradeRouteRequest(system, station, marketId, (int)cargo, capital, (int)hops, hopLy)
        {
            RequiresLargePad = RouteLargePad,
            AllowPlanetary = RoutePlanetary,
            AllowPlayerOwned = RouteFleetCarriers,
            Unique = RouteUnique,
        };
    }

    [RelayCommand]
    private async Task CopyRouteSystem(string? system)
    {
        if (string.IsNullOrWhiteSpace(system)) return;
        await CopyToClipboardAsync(system);
        RouteStatus = TradeRouteStrings.Copied(system);
    }

    /// <summary>A whole number as typed, with or without group separators ("1,500,000" or "1500000"), in the UI culture or invariant.</summary>
    internal static bool TryParseWhole(string text, out long value)
    {
        var t = text.Trim().Replace(" ", "").Replace(" ", "").Replace(" ", "");
        return long.TryParse(t, NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out value)
            || long.TryParse(t, NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>A decimal number as typed, in the UI culture or invariant; non-finite values are rejected.</summary>
    internal static bool TryParseNumber(string text, out double value)
    {
        var t = text.Trim();
        var ok = double.TryParse(t, NumberStyles.Float, CultureInfo.CurrentCulture, out value)
            || double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        return ok && double.IsFinite(value);
    }
}

/// <summary>One leg on the Trade card's route view, pre-formatted for display.</summary>
public sealed record TradeRouteLegLine(
    int Index,
    string Stations,
    string Systems,
    string ToSystem,
    string Detail,
    string Age,
    IReadOnlyList<TradeRouteCargoLine> Cargo,
    string Profit)
{
    /// <summary>"1." etc., the leg's position in the route.</summary>
    public string Number => Index.ToString(CultureInfo.CurrentCulture) + ".";

    internal static TradeRouteLegLine From(int index, TradeRouteLeg leg, System.DateTimeOffset now) => new(
        index,
        TradeRouteStrings.LegRoute(leg.From.Station, leg.To.Station),
        TradeRouteStrings.LegSystems(leg.From.System, leg.To.System),
        leg.To.System,
        TradeRouteStrings.LegDetail(leg.DistanceLy, leg.To.DistanceToArrivalLs),
        TradeRouteStrings.PriceAge(leg.To.Age(now)),
        leg.Cargo.Select(c => new TradeRouteCargoLine(
            c.Commodity, TradeRouteStrings.CargoTons(c.Tons), TradeRouteStrings.CargoPrices(c.BuyPrice, c.SellPrice),
            TradeRouteStrings.CargoProfit(c.Profit))).ToList(),
        TradeRouteStrings.LegProfit(leg.Profit, leg.CumulativeProfit));
}

/// <summary>One commodity to buy at the start of a leg and sell at its end.</summary>
public sealed record TradeRouteCargoLine(string Commodity, string Tons, string Prices, string Profit);
