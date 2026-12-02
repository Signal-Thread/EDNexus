using System.Collections.Concurrent;
using EDNexus.Core.Colonisation;
using EDNexus.Core.Journal;
using EDNexus.Core.State;

namespace EDNexus.Core.Holdings;

/// <summary>
/// The commodities the commander has listed for sale on their own fleet carrier's market, from
/// <c>CarrierTradeOrder</c>: a sale order adds or replaces the listing, a purchase order or a cancel
/// removes it. Lets the Shopping list warn before someone buys what a goal still needs.
/// </summary>
public sealed class CarrierOrdersTracker
{
    private readonly CommanderState _state;
    private readonly ConcurrentDictionary<string, int> _saleOrders = new(StringComparer.OrdinalIgnoreCase);

    public CarrierOrdersTracker(JournalEventBus bus, CommanderState state)
    {
        _state = state;
        bus.Subscribe("CarrierTradeOrder", OnTradeOrder);
        _ = new CommanderSwitch(bus, _saleOrders.Clear);
    }

    /// <summary>Canonical commodity key (see <see cref="CommodityName"/>) → tons offered for sale.</summary>
    public IReadOnlyDictionary<string, int> SaleOrders => _saleOrders;

    private void OnTradeOrder(JournalEntry e)
    {
        if (_state.CarrierId is not { } own || e.GetInt64("CarrierID") != own) return;
        var key = CommodityName.Canonicalize(e.GetString("Commodity"));
        if (key.Length == 0) return;

        var cancelled = e.Raw.TryGetProperty("CancelTrade", out var c) && c.ValueKind == System.Text.Json.JsonValueKind.True;
        if (!cancelled && e.GetInt64("SaleOrder") is { } units and > 0)
            _saleOrders[key] = (int)units;
        else
            _saleOrders.TryRemove(key, out _);
    }
}
