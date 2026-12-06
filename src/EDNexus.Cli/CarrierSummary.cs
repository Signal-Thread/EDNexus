using EDNexus.Core.Carrier;
using EDNexus.Core.Colonisation;
using EDNexus.Core.Holdings;
using EDNexus.Core.Routes;
using EDNexus.Core.Settings;
using EDNexus.Core.State;

namespace EDNexus.Cli;

/// <summary>
/// The <c>--once</c> harness's fleet-carrier section: what the Fleet carrier card shows, as text. Printed
/// only once the commander's own carrier is known, like the card.
/// </summary>
internal static class CarrierSummary
{
    /// <summary>
    /// The fleet-carrier route the app saved, read without side effects; null when there is none or the
    /// settings cannot be read.
    /// </summary>
    public static RoutePlan? SavedRoute()
    {
        try { return CarrierRouteProgress.FromSaved(new SettingsStore().Peek().Route); }
        catch { return null; }
    }

    /// <summary>The low-balance threshold the app saved (its default when unread).</summary>
    public static double LowBalanceWeeks()
    {
        try { return new SettingsStore().Peek().Carrier.LowBalanceWeeks; }
        catch { return CarrierSettings.DefaultLowBalanceWeeks; }
    }

    public static void Print(
        TextWriter o,
        CommanderState s,
        CarrierFinanceTracker finance,
        CarrierOrdersTracker orders,
        CarrierCargoTracker cargo,
        CarrierRouteProgress route,
        double lowBalanceWeeks,
        DateTimeOffset now)
    {
        o.WriteLine("\nFleet carrier:");
        if (s.CarrierId is null)
        {
            o.WriteLine("  (no CarrierStats for your own carrier in this journal)");
            return;
        }

        o.WriteLine($"  Carrier   : {CarrierText.Format(CarrierText.NameAndCallsign, s.CarrierName ?? "?", s.CarrierCallsign ?? "?")}");
        o.WriteLine($"  Location  : {CarrierText.LocationLine(s, now)}");
        o.WriteLine($"  Jump      : {CarrierJumpStatus.Describe(s, now, finance.Upkeep)}");
        o.WriteLine($"  Fuel      : {CarrierText.Format(CarrierText.FuelAndRange, s.CarrierFuel, s.CarrierJumpRange)}");
        if (finance.Docking is { } dock)
            o.WriteLine($"  Access    : {CarrierText.Format(CarrierText.Docking, CarrierText.DockingAccessName(dock.Access), dock.AllowNotorious ? CarrierText.NotoriousAllowed : CarrierText.NotoriousRefused)}");

        if (finance.Finance is { } f)
        {
            o.WriteLine($"  Balance   : {CarrierText.Format(CarrierText.Balance, f.CarrierBalance)}  (as of {f.AsOf.ToLocalTime():yyyy-MM-dd HH:mm})");
            if (f.ReserveBalance is { } reserve && f.AvailableBalance is { } available)
                o.WriteLine($"  Reserve   : {CarrierText.Format(CarrierText.ReserveAndAvailable, reserve, f.ReservePercent ?? 0, available)}");
            if (f.TaxRates.Count > 0)
                o.WriteLine($"  Tariffs   : {string.Join(", ", f.TaxRates.OrderBy(t => t.Key).Select(t => CarrierText.Format(CarrierText.TaxRate, CarrierText.TaxName(t.Key), t.Value)))}");
        }
        else o.WriteLine($"  Balance   : {CarrierText.FinanceUnknown}");

        if (finance.WeeklyUpkeep is { } upkeep)
        {
            o.WriteLine(finance.WeeksCovered is { } weeks
                ? $"  Upkeep    : {CarrierText.Format(CarrierText.Upkeep, upkeep, weeks)}"
                : $"  Upkeep    : {CarrierText.Format(CarrierText.UpkeepNoBalance, upkeep)}");
            o.WriteLine($"              {CarrierText.Format(CarrierText.JumpMaintenance, finance.Upkeep.PerJumpMaintenance)}");
            if (finance.WeeksCovered is { } w && w < lowBalanceWeeks)
                o.WriteLine($"  WARNING   : {CarrierText.Format(CarrierText.LowBalanceWarning, w, lowBalanceWeeks)}");
            if (finance.UncostedServices.Count > 0)
                o.WriteLine($"              {CarrierText.Format(CarrierText.UncostedServices, string.Join(", ", finance.UncostedServices.Select(CarrierText.ServiceName)))}");
        }
        if (finance.Decommission is { } d)
            o.WriteLine($"  WARNING   : {(d.ScrapTime is { } at ? CarrierText.Format(CarrierText.Decommissioning, at.ToLocalTime(), d.Refund ?? 0) : CarrierText.DecommissioningNoTime)}");

        var services = finance.Services.Where(x => x.State != CarrierServiceState.NotInstalled).ToList();
        if (services.Count > 0)
        {
            o.WriteLine("  Services  :");
            foreach (var svc in services)
            {
                var state = finance.Upkeep.IsCore(svc.Role) ? CarrierText.ServiceCore
                    : svc.State == CarrierServiceState.Active ? CarrierText.ServiceActive : CarrierText.ServicePaused;
                var cost = finance.Upkeep.IsCore(svc.Role) ? ""
                    : finance.Upkeep.WeeklyCost(svc) is { } c ? CarrierText.Format(CarrierText.ServiceCost, c) : CarrierText.ServiceCostUnknown;
                o.WriteLine($"    {CarrierText.ServiceName(svc.Role),-24} {state,-10} {cost,-16} {svc.CrewName}");
            }
        }

        var plan = CarrierTritiumPlan.From(s.CarrierFuel, cargo.Stock, s.Cargo, route.TritiumStillNeeded);
        o.WriteLine($"  Tritium   : {CarrierText.Format(CarrierText.TritiumOnHand, plan.Reserve, plan.CarrierCargo, plan.ShipCargo, plan.OnHand)}");
        if (plan.Needed is { } need)
        {
            o.WriteLine($"              {CarrierText.Format(CarrierText.TwoParts, CarrierText.Format(CarrierText.TritiumNeeded, need), plan.Shortfall is > 0 and var shortBy ? CarrierText.Format(CarrierText.TritiumShort, shortBy) : CarrierText.TritiumCovered)}");
        }
        else o.WriteLine($"              {CarrierText.TritiumNoRoute}");

        if (route.Plan is { } p)
        {
            o.WriteLine($"  Route     : {p.From} → {p.To}");
            if (route.NextWaypoint is { } next)
            {
                o.WriteLine($"              {CarrierText.Format(CarrierText.RouteProgress, route.NextIndex, p.WaypointCount, route.JumpsLeft)}");
                o.WriteLine($"              next waypoint: {next.System}");
                o.WriteLine($"              {CarrierText.Format(CarrierText.RouteMaintenance, route.JumpsLeft, route.JumpsLeft * finance.Upkeep.PerJumpMaintenance)}");
            }
            else o.WriteLine($"              {CarrierText.RouteDone}");
        }
        else o.WriteLine($"  Route     : {CarrierText.RouteNone}");

        var all = orders.Orders;
        o.WriteLine($"  Orders    : {(all.Count == 0 ? CarrierText.NoOrders : CarrierText.OrdersMayBeStale)}");
        foreach (var order in all)
        {
            var amount = order.Price is { } price
                ? CarrierText.Format(CarrierText.OrderLine, order.Units, price)
                : CarrierText.Format(CarrierText.OrderLineNoPrice, order.Units);
            o.WriteLine($"    {(order.IsPurchase ? CarrierText.OrderBuy : CarrierText.OrderSell),-4} {order.Name,-28} {amount}");
        }
        foreach (var (order, held) in orders.Oversold(cargo.Stock))
            o.WriteLine($"  WARNING   : {CarrierText.Format(CarrierText.OversoldWarning, order.Name, order.Units, held)}");
    }
}
