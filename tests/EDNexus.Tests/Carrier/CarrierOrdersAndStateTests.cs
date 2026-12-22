using System.Collections.Generic;
using System.Linq;
using EDNexus.Core.Colonisation;
using EDNexus.Core.Holdings;
using SignalThread.Elite.Journal;
using EDNexus.Core.State;
using Xunit;

namespace EDNexus.Tests.Carrier;

public class CarrierPurchaseOrderTests
{
    private const long Own = 3700000001;

    private static void Publish(JournalEventBus bus, string json)
    {
        Assert.True(JournalEntry.TryParse(json, historical: false, out var e), "sample JSON failed to parse");
        bus.Publish(e);
    }

    private static (JournalEventBus Bus, CarrierOrdersTracker Orders) Setup()
    {
        var bus = new JournalEventBus();
        return (bus, new CarrierOrdersTracker(bus, new CommanderState { CarrierId = Own }));
    }

    [Fact]
    public void A_purchase_order_is_tracked_with_its_price()
    {
        var (bus, orders) = Setup();
        Publish(bus, $$"""{ "timestamp":"2026-11-11T23:55:22Z", "event":"CarrierTradeOrder", "CarrierID":{{Own}}, "CarrierType":"FleetCarrier", "BlackMarket":false, "Commodity":"tritium", "PurchaseOrder":6500, "Price":64606 }""");

        Assert.Equal(6500, orders.PurchaseOrders["tritium"]);
        Assert.Empty(orders.SaleOrders);
        var order = Assert.Single(orders.Orders);
        Assert.True(order.IsPurchase);
        Assert.Equal("Tritium", order.Name);
        Assert.Equal(64606, order.Price);
    }

    [Fact]
    public void A_sale_order_replaces_a_purchase_order_and_a_cancel_removes_it()
    {
        var (bus, orders) = Setup();
        Publish(bus, $$"""{ "timestamp":"2026-12-02T09:00:00Z", "event":"CarrierTradeOrder", "CarrierID":{{Own}}, "Commodity":"liquidoxygen", "Commodity_Localised":"Liquid oxygen", "PurchaseOrder":300, "Price":1400 }""");
        Publish(bus, $$"""{ "timestamp":"2026-12-02T09:01:00Z", "event":"CarrierTradeOrder", "CarrierID":{{Own}}, "Commodity":"liquidoxygen", "Commodity_Localised":"Liquid oxygen", "SaleOrder":1637, "Price":1447 }""");

        Assert.Empty(orders.PurchaseOrders);
        Assert.Equal(1637, orders.SaleOrders["liquidoxygen"]);
        Assert.Equal("Liquid oxygen", Assert.Single(orders.Orders).Name);

        Publish(bus, $$"""{ "timestamp":"2026-12-02T09:02:00Z", "event":"CarrierTradeOrder", "CarrierID":{{Own}}, "Commodity":"liquidoxygen", "CancelTrade":true }""");
        Assert.Empty(orders.Orders);
        Assert.Empty(orders.SaleOrders);
    }

    [Fact]
    public void A_sale_order_larger_than_the_cargo_tally_is_flagged()
    {
        var (bus, orders) = Setup();
        Publish(bus, $$"""{ "timestamp":"2026-12-02T09:00:00Z", "event":"CarrierTradeOrder", "CarrierID":{{Own}}, "Commodity":"steel", "SaleOrder":906, "Price":4179 }""");
        Publish(bus, $$"""{ "timestamp":"2026-12-02T09:00:01Z", "event":"CarrierTradeOrder", "CarrierID":{{Own}}, "Commodity":"copper", "SaleOrder":166, "Price":631 }""");
        Publish(bus, $$"""{ "timestamp":"2026-12-02T09:00:02Z", "event":"CarrierTradeOrder", "CarrierID":{{Own}}, "Commodity":"gold", "PurchaseOrder":500, "Price":9000 }""");

        var oversold = orders.Oversold(new Dictionary<string, int> { ["steel"] = 500, ["copper"] = 166 });

        var (order, held) = Assert.Single(oversold);
        Assert.Equal("steel", order.Key);
        Assert.Equal(500, held);
    }

    [Fact]
    public void Squadron_carrier_orders_are_ignored()
    {
        var (bus, orders) = Setup();
        Publish(bus, $$"""{ "timestamp":"2026-12-02T09:00:00Z", "event":"CarrierTradeOrder", "CarrierID":{{Own}}, "CarrierType":"SquadronCarrier", "Commodity":"gold", "PurchaseOrder":500, "Price":9000 }""");

        Assert.Empty(orders.Orders);
    }
}

public class CarrierIdentityStateTests
{
    private const long Own = 3700005632;

    private static (JournalEventBus Bus, CommanderState State) New()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        Publish(bus, $$"""{ "timestamp":"2026-12-06T00:00:00Z", "event":"CarrierStats", "CarrierID":{{Own}}, "CarrierType":"FleetCarrier", "Callsign":"K7Q-B3L", "Name":"NOMAD", "FuelLevel":400 }""");
        return (bus, state);
    }

    private static void Publish(JournalEventBus bus, string json)
    {
        Assert.True(JournalEntry.TryParse(json, historical: false, out var e), "sample JSON failed to parse");
        bus.Publish(e);
    }

    [Fact]
    public void A_name_change_updates_the_carrier_name()
    {
        var (bus, state) = New();
        Publish(bus, $$"""{ "timestamp":"2026-12-06T01:00:00Z", "event":"CarrierNameChange", "CarrierID":{{Own}}, "CarrierType":"FleetCarrier", "Callsign":"K7Q-B3L", "Name":"DEEP HORIZON" }""");

        Assert.Equal("DEEP HORIZON", state.CarrierName);
    }

    [Fact]
    public void Another_carriers_name_change_is_ignored()
    {
        var (bus, state) = New();
        Publish(bus, """{ "timestamp":"2026-12-06T01:00:00Z", "event":"CarrierNameChange", "CarrierID":3700009999, "Callsign":"SQD-1AA", "Name":"NOT MINE" }""");

        Assert.Equal("NOMAD", state.CarrierName);
        Assert.Equal("K7Q-B3L", state.CarrierCallsign);
    }

    [Fact]
    public void A_squadron_carriers_stats_change_nothing()
    {
        var (bus, state) = New();
        Publish(bus, """{ "timestamp":"2026-12-06T01:00:00Z", "event":"CarrierStats", "CarrierID":3700009999, "CarrierType":"SquadronCarrier", "Callsign":"SQD-1AA", "Name":"SQUAD", "FuelLevel":5 }""");

        Assert.Equal("NOMAD", state.CarrierName);
        Assert.Equal(400, state.CarrierFuel);
    }

    [Fact]
    public void Donating_tritium_sets_the_reserve_to_the_new_total()
    {
        var (bus, state) = New();
        Publish(bus, $$"""{ "timestamp":"2026-12-06T01:00:00Z", "event":"CarrierDepositFuel", "CarrierID":{{Own}}, "Amount":600, "Total":1000 }""");

        Assert.Equal(1000, state.CarrierFuel);
    }

    [Fact]
    public void The_carriers_system_follows_CarrierLocation()
    {
        var (bus, state) = New();
        Publish(bus, $$"""{ "timestamp":"2026-12-06T00:45:10Z", "event":"CarrierLocation", "CarrierType":"FleetCarrier", "CarrierID":{{Own}}, "StarSystem":"Swoilz CB-Z b6-5", "SystemAddress":11669560108601, "BodyID":0 }""");

        Assert.Equal("Swoilz CB-Z b6-5", state.CarrierSystem);
    }

    [Fact]
    public void Tritium_in_ship_cargo_canonicalises_to_the_carrier_key()
        => Assert.Equal(EDNexus.Core.Carrier.CarrierTritiumPlan.TritiumKey, CommodityName.Canonicalize("Tritium"));
}
