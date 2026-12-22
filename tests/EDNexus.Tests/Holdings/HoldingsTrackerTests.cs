using System.Linq;
using EDNexus.Core.Holdings;
using SignalThread.Elite.Journal;
using EDNexus.Core.State;
using Xunit;

namespace EDNexus.Tests.Holdings;

public class HoldingsTrackerTests
{
    private const long OwnCarrier = 3700000001;

    private static void Publish(JournalEventBus bus, string json)
    {
        Assert.True(JournalEntry.TryParse(json, historical: false, out var e), "sample JSON failed to parse");
        bus.Publish(e);
    }

    private static (JournalEventBus Bus, CommanderState State) Setup()
    {
        var state = new CommanderState { CarrierId = OwnCarrier };
        return (new JournalEventBus(), state);
    }

    // --- Carrier sell orders ---

    [Fact]
    public void A_sell_order_on_the_own_carrier_is_tracked_until_cancelled()
    {
        var (bus, state) = Setup();
        var orders = new CarrierOrdersTracker(bus, state);

        Publish(bus, $$"""{ "timestamp":"2026-12-02T09:00:00Z", "event":"CarrierTradeOrder", "CarrierID":{{OwnCarrier}}, "BlackMarket":false, "Commodity":"kamitracigars", "Commodity_Localised":"Kamitra Cigars", "SaleOrder":50, "Price":3000 }""");
        Assert.Equal(50, orders.SaleOrders["kamitracigars"]);

        Publish(bus, $$"""{ "timestamp":"2026-12-02T09:05:00Z", "event":"CarrierTradeOrder", "CarrierID":{{OwnCarrier}}, "BlackMarket":false, "Commodity":"kamitracigars", "CancelTrade":true }""");
        Assert.False(orders.SaleOrders.ContainsKey("kamitracigars"));
    }

    [Fact]
    public void A_buy_order_replaces_a_sell_order_for_the_same_commodity()
    {
        var (bus, state) = Setup();
        var orders = new CarrierOrdersTracker(bus, state);
        Publish(bus, $$"""{ "timestamp":"2026-12-02T09:00:00Z", "event":"CarrierTradeOrder", "CarrierID":{{OwnCarrier}}, "Commodity":"gold", "SaleOrder":10, "Price":9000 }""");
        Publish(bus, $$"""{ "timestamp":"2026-12-02T09:01:00Z", "event":"CarrierTradeOrder", "CarrierID":{{OwnCarrier}}, "Commodity":"gold", "PurchaseOrder":200, "Price":8000 }""");

        Assert.False(orders.SaleOrders.ContainsKey("gold"));
    }

    [Fact]
    public void Orders_on_another_carrier_are_ignored()
    {
        var (bus, state) = Setup();
        var orders = new CarrierOrdersTracker(bus, state);
        Publish(bus, """{ "timestamp":"2026-12-02T09:00:00Z", "event":"CarrierTradeOrder", "CarrierID":3700000099, "Commodity":"gold", "SaleOrder":10, "Price":9000 }""");

        Assert.Empty(orders.SaleOrders);
    }

    // --- Carrier bar ---

    [Fact]
    public void The_own_carrier_bar_stock_is_kept_by_material_symbol()
    {
        var (bus, state) = Setup();
        var bar = new CarrierBarTracker(bus, state);

        Publish(bus, $$"""
        { "timestamp":"2026-12-02T09:00:00Z", "event":"FCMaterials", "MarketID":{{OwnCarrier}}, "CarrierName":"NIGHT HERON", "CarrierID":"K7Q-B3L", "Items":[
          { "id":128961524, "Name":"$aerogel_name;", "Name_Localised":"Aerogel", "Price":500, "Stock":12, "Demand":0 },
          { "id":128972278, "Name":"$healthmonitor_name;", "Name_Localised":"Health Monitor", "Price":3000, "Stock":0, "Demand":5 } ] }
        """);

        var aerogel = bar.Stock["aerogel"];
        Assert.Equal(12, aerogel.Stock);
        Assert.Equal(500, aerogel.Price);
        Assert.False(bar.Stock.ContainsKey("healthmonitor"));   // wanted by the bar, not for sale
        Assert.NotNull(bar.SeenAt);
    }

    [Fact]
    public void Another_carriers_bar_is_ignored()
    {
        var (bus, state) = Setup();
        var bar = new CarrierBarTracker(bus, state);
        Publish(bus, """{ "timestamp":"2026-12-02T09:00:00Z", "event":"FCMaterials", "MarketID":3700000099, "Items":[ { "Name":"$aerogel_name;", "Price":500, "Stock":12, "Demand":0 } ] }""");

        Assert.Empty(bar.Stock);
    }

    // --- Ship locker and backpack ---

    [Fact]
    public void Locker_and_backpack_are_kept_apart_whatever_order_replay_sends_them()
    {
        var bus = new JournalEventBus();
        var onFoot = new OnFootHoldingsTracker(bus);

        // Startup replay sends Backpack.json, then ShipLocker.json last.
        Publish(bus, """{ "timestamp":"2026-12-02T09:00:00Z", "event":"Backpack", "Items":[ { "Name":"healthmonitor", "OwnerID":0, "Count":2 } ], "Components":[ { "Name":"aerogel", "OwnerID":0, "Count":2 } ], "Consumables":[], "Data":[] }""");
        Publish(bus, """{ "timestamp":"2026-12-02T09:00:01Z", "event":"ShipLocker", "Items":[], "Components":[ { "Name":"aerogel", "OwnerID":0, "Count":3 } ], "Consumables":[], "Data":[] }""");

        Assert.Equal(3, onFoot.Locker("aerogel"));
        Assert.Equal(2, onFoot.Backpack("aerogel"));
        Assert.Equal(0, onFoot.Locker("healthmonitor"));
        Assert.Equal(2, onFoot.Backpack("healthmonitor"));
    }

    [Fact]
    public void Backpack_changes_move_only_the_backpack()
    {
        var bus = new JournalEventBus();
        var onFoot = new OnFootHoldingsTracker(bus);
        Publish(bus, """{ "timestamp":"2026-12-02T09:00:00Z", "event":"ShipLocker", "Components":[ { "Name":"aerogel", "Count":3 } ] }""");

        Publish(bus, """{ "timestamp":"2026-12-02T09:01:00Z", "event":"BackpackChange", "Added":[ { "Name":"aerogel", "OwnerID":0, "Count":2, "Type":"Component" } ] }""");
        Publish(bus, """{ "timestamp":"2026-12-02T09:02:00Z", "event":"BackpackChange", "Removed":[ { "Name":"aerogel", "OwnerID":0, "Count":1, "Type":"Component" } ] }""");

        Assert.Equal(3, onFoot.Locker("aerogel"));
        Assert.Equal(1, onFoot.Backpack("aerogel"));
    }

    [Fact]
    public void A_snapshot_line_without_arrays_keeps_what_it_had()
    {
        var bus = new JournalEventBus();
        var onFoot = new OnFootHoldingsTracker(bus);
        Publish(bus, """{ "timestamp":"2026-12-02T09:00:00Z", "event":"Backpack", "Items":[ { "Name":"healthmonitor", "Count":2 } ] }""");
        Publish(bus, """{ "timestamp":"2026-12-02T09:01:00Z", "event":"Backpack" }""");

        Assert.Equal(2, onFoot.Backpack("healthmonitor"));
    }

    // --- Switching commander ---

    [Fact]
    public void Switching_commander_clears_carrier_and_on_foot_holdings()
    {
        var (bus, state) = Setup();
        var orders = new CarrierOrdersTracker(bus, state);
        var bar = new CarrierBarTracker(bus, state);
        var onFoot = new OnFootHoldingsTracker(bus);

        Publish(bus, """{ "timestamp":"2026-12-02T08:59:00Z", "event":"Commander", "FID":"F1", "Name":"Alpha" }""");
        Publish(bus, $$"""{ "timestamp":"2026-12-02T09:00:00Z", "event":"CarrierTradeOrder", "CarrierID":{{OwnCarrier}}, "Commodity":"gold", "SaleOrder":10, "Price":9000 }""");
        Publish(bus, $$"""{ "timestamp":"2026-12-02T09:00:00Z", "event":"FCMaterials", "MarketID":{{OwnCarrier}}, "Items":[ { "Name":"$aerogel_name;", "Price":500, "Stock":12, "Demand":0 } ] }""");
        Publish(bus, """{ "timestamp":"2026-12-02T09:00:00Z", "event":"Backpack", "Items":[ { "Name":"healthmonitor", "Count":2 } ] }""");

        Publish(bus, """{ "timestamp":"2026-12-02T10:00:00Z", "event":"Commander", "FID":"F2", "Name":"Bravo" }""");

        Assert.Empty(orders.SaleOrders);
        Assert.Empty(bar.Stock);
        Assert.Null(bar.SeenAt);
        Assert.Equal(0, onFoot.Backpack("healthmonitor"));
    }

    [Fact]
    public void Logging_back_in_as_the_same_commander_keeps_holdings()
    {
        var bus = new JournalEventBus();
        var onFoot = new OnFootHoldingsTracker(bus);
        Publish(bus, """{ "timestamp":"2026-12-02T08:59:00Z", "event":"Commander", "Name":"Alpha" }""");
        Publish(bus, """{ "timestamp":"2026-12-02T09:00:00Z", "event":"Backpack", "Items":[ { "Name":"healthmonitor", "Count":2 } ] }""");
        Publish(bus, """{ "timestamp":"2026-12-02T10:00:00Z", "event":"LoadGame", "Commander":"Alpha" }""");

        Assert.Equal(2, onFoot.Backpack("healthmonitor"));
    }
}
