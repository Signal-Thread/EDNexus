using SignalThread.Elite.Journal;
using EDNexus.Core.Materials;
using EDNexus.Core.State;
using Xunit;

namespace EDNexus.Tests.Materials;

public class OnFootMaterialInventoryTests
{
    private static CommanderState FromShipLocker(string json)
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        Assert.True(JournalEntry.TryParse(json, historical: false, out var entry));
        bus.Publish(entry);
        return state;
    }

    private const string Locker = """
        { "timestamp":"2026-07-01T00:00:00Z", "event":"ShipLocker",
          "Items":[ { "Name":"suitschematic", "Count":3 }, { "Name":"chemicalsample", "Name_Localised":"Chemical Sample", "Count":1 } ],
          "Components":[ { "Name":"graphene", "Count":9 }, { "Name":"aerogel", "Count":12 }, { "Name":"carbonfibreplating", "Count":0 } ],
          "Consumables":[ { "Name":"healthpack", "Name_Localised":"Medkit", "Count":2 } ],
          "Data":[] }
        """;

    [Fact]
    public void Lists_only_held_items_most_held_first()
    {
        var rows = OnFootMaterialInventory.Category(FromShipLocker(Locker), "Components");
        Assert.Equal(new[] { "aerogel", "graphene" }, rows.Select(r => r.Symbol));
        Assert.Equal(12, rows[0].Held);
    }

    [Fact]
    public void Catalogued_items_carry_name_and_source()
    {
        var row = Assert.Single(OnFootMaterialInventory.Category(FromShipLocker(Locker), "Items"), r => r.Symbol == "suitschematic");
        Assert.Equal("Suit Schematic", row.Name);
        Assert.NotNull(row.Source);
    }

    [Fact]
    public void Uncatalogued_items_fall_back_to_the_localised_name()
    {
        var state = FromShipLocker(Locker);
        var sample = Assert.Single(OnFootMaterialInventory.Category(state, "Items"), r => r.Symbol == "chemicalsample");
        Assert.Equal("Chemical Sample", sample.Name);
        Assert.Null(sample.Source);
        Assert.Equal("Medkit", Assert.Single(OnFootMaterialInventory.Category(state, "Consumables")).Name);
    }

    [Fact]
    public void Totals_and_empty_categories()
    {
        var state = FromShipLocker(Locker);
        Assert.Equal(21, OnFootMaterialInventory.Total(state, "Components"));
        Assert.Empty(OnFootMaterialInventory.Category(state, "Data"));
    }

    [Fact]
    public void Ship_materials_never_appear()
    {
        var state = FromShipLocker(Locker);
        state.Materials.Raw["iron"] = 50;
        Assert.DoesNotContain(OnFootMaterialInventory.Categories.SelectMany(c => OnFootMaterialInventory.Category(state, c)),
            r => r.Symbol == "iron");
    }
}
