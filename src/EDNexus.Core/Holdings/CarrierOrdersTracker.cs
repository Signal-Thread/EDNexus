using System.Collections.Concurrent;
using System.Globalization;
using EDNexus.Core.Carrier;
using EDNexus.Core.Colonisation;
using SignalThread.Elite.Journal;
using EDNexus.Core.State;

namespace EDNexus.Core.Holdings;

/// <summary>
/// The buy and sell orders the commander has set on their own fleet carrier's market, from
/// <c>CarrierTradeOrder</c>. A commodity has at most one order: a sale order replaces any purchase order
/// for it and the other way round, and a cancel removes both. Lets the Shopping list warn before someone
/// buys what a goal still needs, and the Fleet carrier card list the orders.
/// </summary>
/// <remarks>
/// The figures are the ones the commander set. The journal does not log other commanders trading at the
/// carrier, so an order's remaining amount can be lower than shown.
/// </remarks>
public sealed class CarrierOrdersTracker
{
    private readonly CommanderState _state;
    private readonly ConcurrentDictionary<string, int> _saleOrders = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, int> _purchaseOrders = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, CarrierOrder> _orders = new(StringComparer.OrdinalIgnoreCase);

    public CarrierOrdersTracker(JournalEventBus bus, CommanderState state)
    {
        _state = state;
        bus.Subscribe("CarrierTradeOrder", OnTradeOrder);
        _ = new CommanderSwitch(bus, () =>
        {
            _saleOrders.Clear();
            _purchaseOrders.Clear();
            _orders.Clear();
        });
    }

    /// <summary>Canonical commodity key (see <see cref="CommodityName"/>) → tons offered for sale.</summary>
    public IReadOnlyDictionary<string, int> SaleOrders => _saleOrders;

    /// <summary>Canonical commodity key (see <see cref="CommodityName"/>) → tons the carrier wants to buy.</summary>
    public IReadOnlyDictionary<string, int> PurchaseOrders => _purchaseOrders;

    /// <summary>Every open order with its display name and price, purchases first, then by name.</summary>
    public IReadOnlyList<CarrierOrder> Orders => _orders.Values
        .OrderByDescending(o => o.IsPurchase)
        .ThenBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase)
        .ToList();

    /// <summary>
    /// Sale orders offering more than <paramref name="carrierStock"/> (the cargo tally) holds of that
    /// commodity: the order, and the tons the tally has.
    /// </summary>
    public IReadOnlyList<(CarrierOrder Order, int Held)> Oversold(IReadOnlyDictionary<string, int> carrierStock)
        => _orders.Values
            .Where(o => !o.IsPurchase)
            .Select(o => (Order: o, Held: carrierStock.TryGetValue(o.Key, out var held) ? held : 0))
            .Where(x => x.Order.Units > x.Held)
            .OrderBy(x => x.Order.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    private void OnTradeOrder(JournalEntry e)
    {
        if (_state.CarrierId is not { } own || e.GetInt64("CarrierID") != own) return;
        if (OwnCarrier.IsSquadron(e)) return;
        var key = CommodityName.Canonicalize(e.GetString("Commodity"));
        if (key.Length == 0) return;

        var cancelled = e.GetBool("CancelTrade") == true;
        var sale = cancelled ? null : e.GetInt64("SaleOrder");
        var purchase = cancelled ? null : e.GetInt64("PurchaseOrder");

        _saleOrders.TryRemove(key, out _);
        _purchaseOrders.TryRemove(key, out _);
        _orders.TryRemove(key, out _);

        var isPurchase = purchase is > 0;
        if (!isPurchase && sale is not > 0) return;   // a cancel, or an order of nothing

        var units = (int)Math.Min(int.MaxValue, isPurchase ? purchase!.Value : sale!.Value);
        if (isPurchase) _purchaseOrders[key] = units;
        else _saleOrders[key] = units;
        _orders[key] = new CarrierOrder(
            key,
            DisplayName(e),
            units,
            e.GetInt64("Price"),
            isPurchase,
            e.GetBool("BlackMarket") == true);
    }

    /// <summary><c>Commodity_Localised</c> when given (the game omits it when it matches), else the symbol capitalised.</summary>
    private static string DisplayName(JournalEntry e)
    {
        if (e.GetString("Commodity_Localised") is { Length: > 0 } localised) return localised;
        var symbol = e.GetString("Commodity") ?? "";
        return symbol.Length == 0 ? symbol : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(symbol.ToLowerInvariant());
    }
}
