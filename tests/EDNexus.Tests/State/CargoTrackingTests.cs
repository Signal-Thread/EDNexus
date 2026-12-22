using SignalThread.Elite.Journal;
using EDNexus.Core.State;
using Xunit;

namespace EDNexus.Tests.State;

/// <summary>The cargo hold, and its stolen part, as rebuilt from each <c>Cargo</c> event that lists it.</summary>
public class CargoTrackingTests
{
    private static (JournalEventBus Bus, CommanderState State) Tracked()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        return (bus, state);
    }

    private static void Publish(JournalEventBus bus, string json)
    {
        Assert.True(JournalEntry.TryParse(json, historical: false, out var entry), json);
        bus.Publish(entry);
    }

    [Fact]
    public void Stolen_tons_are_kept_per_commodity()
    {
        var (bus, state) = Tracked();
        Publish(bus, """
            { "timestamp":"2026-12-13T20:00:00Z", "event":"Cargo", "Vessel":"Ship", "Count":30, "Inventory":[
              { "Name":"gold", "Name_Localised":"Gold", "Count":20, "Stolen":5 },
              { "Name":"silver", "Count":10, "Stolen":0 } ] }
            """);

        Assert.Equal(20, state.Cargo["Gold"]);
        Assert.Equal(10, state.Cargo["silver"]);
        Assert.Equal(5, state.CargoStolen["Gold"]);
        Assert.False(state.CargoStolen.ContainsKey("silver"));
    }

    [Fact]
    public void A_commodity_listed_twice_is_added_up()
    {
        var (bus, state) = Tracked();
        // Mission cargo is listed apart from the rest of the same commodity.
        Publish(bus, """
            { "timestamp":"2026-12-13T20:00:00Z", "event":"Cargo", "Vessel":"Ship", "Count":12, "Inventory":[
              { "Name":"gold", "Name_Localised":"Gold", "Count":8, "Stolen":2 },
              { "Name":"gold", "Name_Localised":"Gold", "MissionID":123, "Count":4, "Stolen":1 } ] }
            """);

        Assert.Equal(12, state.Cargo["Gold"]);
        Assert.Equal(3, state.CargoStolen["Gold"]);
    }

    [Fact]
    public void Selling_the_stolen_goods_clears_them()
    {
        var (bus, state) = Tracked();
        Publish(bus, """{ "timestamp":"2026-12-13T20:00:00Z", "event":"Cargo", "Vessel":"Ship", "Count":5, "Inventory":[ { "Name":"gold", "Count":5, "Stolen":5 } ] }""");
        Publish(bus, """{ "timestamp":"2026-12-13T20:05:00Z", "event":"Cargo", "Vessel":"Ship", "Count":0, "Inventory":[] }""");

        Assert.Empty(state.Cargo);
        Assert.Empty(state.CargoStolen);
    }

    [Fact]
    public void A_cargo_event_without_inventory_keeps_the_hold()
    {
        var (bus, state) = Tracked();
        Publish(bus, """{ "timestamp":"2026-12-13T20:00:00Z", "event":"Cargo", "Vessel":"Ship", "Count":5, "Inventory":[ { "Name":"gold", "Count":5, "Stolen":5 } ] }""");
        Publish(bus, """{ "timestamp":"2026-12-13T20:01:00Z", "event":"Cargo", "Vessel":"Ship", "Count":5 }""");

        Assert.Equal(5, state.CargoStolen["gold"]);
    }
}
