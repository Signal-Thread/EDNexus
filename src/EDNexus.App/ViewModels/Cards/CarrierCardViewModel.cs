using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDNexus.Core.Carrier;
using EDNexus.Core.Settings;
using EDNexus.Core.State;

namespace EDNexus.App.ViewModels;

/// <summary>
/// Fleet carrier: everything EDNexus knows about the commander's own carrier in one place — identity,
/// location and jump cycle, fuel, the carrier bank and what the services cost each week, tritium against
/// the plotted carrier route, buy and sell orders, and a walk through that route one waypoint at a time.
/// Shown only once a <c>CarrierStats</c> for the commander's own carrier has been seen (squadron carriers
/// never count). Every sentence comes from <see cref="CarrierText"/>.
/// </summary>
public sealed partial class CarrierCardViewModel : CardViewModel
{
    private string _servicesSignature = "";
    private string _ordersSignature = "";
    private bool _loadingThreshold;

    public CarrierCardViewModel(DashboardContext context) : base(context, "carrier", "FLEET CARRIER", 452)
    {
        _loadingThreshold = true;
        LowBalanceWeeksText = (Context.GetCarrierSettings?.Invoke().LowBalanceWeeks ?? CarrierSettings.DefaultLowBalanceWeeks)
            .ToString("0.#", CultureInfo.CurrentCulture);
        _loadingThreshold = false;
    }

    [ObservableProperty] private string _nameLine = "";
    [ObservableProperty] private string _locationLine = "";
    [ObservableProperty] private string _jumpLine = "";
    [ObservableProperty] private string _fuelLine = "";
    [ObservableProperty] private string _dockingLine = "";

    [ObservableProperty] private bool _hasFinance;
    [ObservableProperty] private string _balanceText = "";
    [ObservableProperty] private string _reserveText = "";
    [ObservableProperty] private string _upkeepText = "";
    [ObservableProperty] private string _maintenanceText = "";
    [ObservableProperty] private string _taxText = "";
    [ObservableProperty] private string _uncostedText = "";
    [ObservableProperty] private string _lowBalanceText = "";
    [ObservableProperty] private bool _showLowBalance;
    [ObservableProperty] private string _decommissionText = "";
    [ObservableProperty] private bool _showDecommission;
    [ObservableProperty] private string _lowBalanceWeeksText = "";

    [ObservableProperty] private string _tritiumOnHandText = "";
    [ObservableProperty] private string _tritiumNeedText = "";
    [ObservableProperty] private bool _tritiumShort;

    [ObservableProperty] private bool _hasRoute;
    [ObservableProperty] private bool _hasNextWaypoint;
    [ObservableProperty] private string _nextWaypoint = "";
    [ObservableProperty] private string _routeProgressText = "";
    [ObservableProperty] private string _routeStatus = "";

    [ObservableProperty] private string _ordersNote = "";

    /// <summary>Installed services (core ones included) with their state and weekly cost.</summary>
    public ObservableCollection<CarrierServiceLine> Services { get; } = new();

    /// <summary>Open buy and sell orders.</summary>
    public ObservableCollection<CarrierOrderLine> Orders { get; } = new();

    /// <summary>Sale orders bigger than the cargo tally, as warning sentences.</summary>
    public ObservableCollection<string> OrderWarnings { get; } = new();

    /// <summary>Static notes, exposed so the view holds no sentences of its own.</summary>
    public string FinanceUnknownText => CarrierText.FinanceUnknown;
    public string NoRouteText => CarrierText.RouteNone;

    /// <inheritdoc />
    protected override string BuildCollapsedSummary()
        => NameLine.Length == 0
            ? CarrierText.NoCarrier
            : JoinSummary(ShowDecommission ? DecommissionText : null, NameLine, JumpLine.Length > 0 ? JumpLine : LocationLine, LowBalanceText);

    public override void Update(CommanderState s)
    {
        var host = Context.Host;
        // The Route card hands over its fleet-carrier plan; setting the same one again keeps the position.
        host.CarrierRoute.SetRoute(Context.CarrierRoutePlan);

        IsApplicable = s.CarrierId is not null;
        if (!IsApplicable) return;

        var now = DateTimeOffset.UtcNow;
        var finance = host.CarrierFinance;

        NameLine = CarrierText.Format(CarrierText.NameAndCallsign, s.CarrierName ?? "—", s.CarrierCallsign ?? "—");
        LocationLine = CarrierText.LocationLine(s, now);
        JumpLine = CarrierJumpStatus.Describe(s, now, finance.Upkeep) ?? "";
        FuelLine = CarrierText.Format(CarrierText.FuelAndRange, s.CarrierFuel, s.CarrierJumpRange);
        DockingLine = finance.Docking is { } dock
            ? CarrierText.Format(CarrierText.Docking, CarrierText.DockingAccessName(dock.Access),
                dock.AllowNotorious ? CarrierText.NotoriousAllowed : CarrierText.NotoriousRefused)
            : "";

        UpdateFinance(finance);
        UpdateServices(finance);
        UpdateTritium(s, host);
        UpdateRoute(host.CarrierRoute, finance.Upkeep);
        UpdateOrders(host);
    }

    private void UpdateFinance(CarrierFinanceTracker finance)
    {
        var f = finance.Finance;
        HasFinance = f is not null;
        BalanceText = f is null ? "" : CarrierText.Format(CarrierText.Balance, f.CarrierBalance);
        ReserveText = f is { ReserveBalance: { } reserve, AvailableBalance: { } available }
            ? CarrierText.Format(CarrierText.ReserveAndAvailable, reserve, f.ReservePercent ?? 0, available)
            : "";
        TaxText = f is null || f.TaxRates.Count == 0
            ? ""
            : string.Join("   ", f.TaxRates.OrderBy(t => CarrierText.TaxName(t.Key), StringComparer.CurrentCulture)
                .Select(t => CarrierText.Format(CarrierText.TaxRate, CarrierText.TaxName(t.Key), t.Value)));

        var weeks = finance.WeeksCovered;
        UpkeepText = finance.WeeklyUpkeep is not { } upkeep ? ""
            : weeks is { } w ? CarrierText.Format(CarrierText.Upkeep, upkeep, w)
            : CarrierText.Format(CarrierText.UpkeepNoBalance, upkeep);
        MaintenanceText = finance.WeeklyUpkeep is null ? "" : CarrierText.Format(CarrierText.JumpMaintenance, finance.Upkeep.PerJumpMaintenance);
        UncostedText = finance.UncostedServices is { Count: > 0 } unknown
            ? CarrierText.Format(CarrierText.UncostedServices, string.Join(", ", unknown.Select(CarrierText.ServiceName)))
            : "";

        var threshold = Threshold();
        ShowLowBalance = weeks is { } covered && covered < threshold;
        LowBalanceText = ShowLowBalance ? CarrierText.Format(CarrierText.LowBalanceWarning, weeks, threshold) : "";

        var d = finance.Decommission;
        ShowDecommission = d is not null;
        DecommissionText = d is null ? ""
            : d.ScrapTime is { } at ? CarrierText.Format(CarrierText.Decommissioning, at.ToLocalTime(), d.Refund ?? 0)
            : CarrierText.DecommissioningNoTime;
    }

    private void UpdateServices(CarrierFinanceTracker finance)
    {
        var installed = finance.Services.Where(x => x.State != CarrierServiceState.NotInstalled).ToList();
        var signature = string.Join("|", installed.Select(x => $"{x.Role}:{x.State}:{x.CrewName}"));
        if (signature == _servicesSignature) return;
        _servicesSignature = signature;

        Services.Clear();
        foreach (var svc in installed.OrderBy(x => !finance.Upkeep.IsCore(x.Role)).ThenBy(x => CarrierText.ServiceName(x.Role), StringComparer.CurrentCulture))
        {
            var core = finance.Upkeep.IsCore(svc.Role);
            var state = core ? CarrierText.ServiceCore
                : svc.State == CarrierServiceState.Active ? CarrierText.ServiceActive : CarrierText.ServicePaused;
            var cost = core ? ""
                : finance.Upkeep.WeeklyCost(svc) is { } c ? CarrierText.Format(CarrierText.ServiceCost, c) : CarrierText.ServiceCostUnknown;
            Services.Add(new CarrierServiceLine(CarrierText.ServiceName(svc.Role), state, cost, svc.CrewName ?? "",
                svc.State == CarrierServiceState.Paused));
        }
    }

    private void UpdateTritium(CommanderState s, Core.EngineHost host)
    {
        var plan = CarrierTritiumPlan.From(s.CarrierFuel, host.CarrierCargo.Stock, s.Cargo, host.CarrierRoute.TritiumStillNeeded);
        TritiumOnHandText = CarrierText.Format(CarrierText.TritiumOnHand, plan.Reserve, plan.CarrierCargo, plan.ShipCargo, plan.OnHand);
        TritiumShort = plan.Shortfall is > 0;
        TritiumNeedText = plan.Needed is not { } need ? CarrierText.TritiumNoRoute
            : CarrierText.Format(CarrierText.TwoParts,
                CarrierText.Format(CarrierText.TritiumNeeded, need),
                plan.Shortfall is > 0 and var shortBy ? CarrierText.Format(CarrierText.TritiumShort, shortBy) : CarrierText.TritiumCovered);
    }

    private void UpdateRoute(CarrierRouteProgress route, CarrierUpkeepTable table)
    {
        HasRoute = route.Plan is not null;
        var next = route.NextWaypoint;
        HasNextWaypoint = next is not null;
        NextWaypoint = next?.System ?? "";
        RouteProgressText = route.Plan is not { } p ? ""
            : next is null ? CarrierText.RouteDone
            : CarrierText.Format(CarrierText.TwoParts,
                CarrierText.Format(CarrierText.RouteProgress, route.NextIndex, p.WaypointCount, route.JumpsLeft),
                CarrierText.Format(CarrierText.RouteMaintenance, route.JumpsLeft, route.JumpsLeft * table.PerJumpMaintenance));
    }

    private void UpdateOrders(Core.EngineHost host)
    {
        var orders = host.CarrierOrders.Orders;
        var oversold = host.CarrierOrders.Oversold(host.CarrierCargo.Stock);
        OrdersNote = orders.Count == 0 ? CarrierText.NoOrders : CarrierText.OrdersMayBeStale;

        var signature = string.Join("|", orders.Select(o => $"{o.Key}:{o.IsPurchase}:{o.Units}:{o.Price}"))
            + "#" + string.Join("|", oversold.Select(x => $"{x.Order.Key}:{x.Held}"));
        if (signature == _ordersSignature) return;
        _ordersSignature = signature;

        Orders.Clear();
        foreach (var o in orders)
        {
            var amount = o.Price is { } price
                ? CarrierText.Format(CarrierText.OrderLine, o.Units, price)
                : CarrierText.Format(CarrierText.OrderLineNoPrice, o.Units);
            Orders.Add(new CarrierOrderLine(o.IsPurchase ? CarrierText.OrderBuy : CarrierText.OrderSell, o.Name, amount, o.IsPurchase));
        }

        OrderWarnings.Clear();
        foreach (var (order, held) in oversold)
            OrderWarnings.Add(CarrierText.Format(CarrierText.OversoldWarning, order.Name, order.Units, held));
    }

    private double Threshold()
        => double.TryParse(LowBalanceWeeksText, NumberStyles.Float, CultureInfo.CurrentCulture, out var w) && w > 0
            ? w
            : Context.GetCarrierSettings?.Invoke().LowBalanceWeeks ?? CarrierSettings.DefaultLowBalanceWeeks;

    /// <summary>Persist a valid threshold as it is typed (1 to 52 weeks); anything else is left unsaved.</summary>
    partial void OnLowBalanceWeeksTextChanged(string value)
    {
        if (_loadingThreshold || Context.GetCarrierSettings is null || Context.SaveCarrierSettings is null) return;
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out var weeks) || weeks <= 0 || weeks > 52) return;
        var settings = Context.GetCarrierSettings();
        settings.LowBalanceWeeks = weeks;
        Context.SaveCarrierSettings(settings);
    }

    /// <summary>Look tritium up on the Trade card (the Spansh station and market search).</summary>
    [RelayCommand]
    private void FindTritium() => Context.FindToBuy?.Invoke("Tritium");

    [RelayCommand]
    private async Task CopyNextWaypoint()
    {
        if (NextWaypoint.Length == 0) return;
        await CopyToClipboardAsync(NextWaypoint);
        RouteStatus = CarrierText.Format(CarrierText.Copied, NextWaypoint);
    }

    [RelayCommand]
    private void NextWaypointStep() => Context.Host.CarrierRoute.Step(+1);

    [RelayCommand]
    private void PreviousWaypointStep() => Context.Host.CarrierRoute.Step(-1);

    public override void Reset()
    {
        _servicesSignature = "";
        _ordersSignature = "";
        Services.Clear();
        Orders.Clear();
        OrderWarnings.Clear();
        RouteStatus = "";
    }
}

/// <summary>One installed carrier service on the card: its name, state, weekly cost and officer.</summary>
public sealed record CarrierServiceLine(string Name, string State, string Cost, string Crew, bool IsPaused);

/// <summary>One open order on the card: side label, commodity, amount and price.</summary>
public sealed record CarrierOrderLine(string Side, string Name, string Amount, bool IsPurchase);
