using System.Collections.Generic;
using System.Linq;
using EDNexus.Core.Holdings;
using EDNexus.Core.ShoppingList;
using EDNexus.Core.State;
using Xunit;

namespace EDNexus.Tests.ShoppingList;

public class ShoppingListHoldingsTests
{
    private static ShoppingHoldings Holdings(
        Dictionary<string, int>? carrier = null, Dictionary<string, int>? forSale = null,
        Dictionary<string, BarItem>? bar = null, Dictionary<string, int>? backpack = null)
        => new(carrier ?? new(), forSale ?? new(), bar ?? new(), s => backpack is not null && backpack.TryGetValue(s, out var n) ? n : 0);

    private static ShoppingRow Row(ShoppingEntry entry, CommanderState state, ShoppingHoldings holdings)
        => Assert.Single(ShoppingListService.Build(new[] { entry }, state, holdings: holdings));

    [Fact]
    public void A_commodity_shows_what_is_on_the_carrier()
    {
        var row = Row(new ShoppingEntry(ShoppingItemKind.Commodity, "Kamitra Cigars", "Kamitra Cigars", 50),
            new CommanderState(), Holdings(carrier: new() { ["kamitracigars"] = 30 }));

        Assert.Equal("carrier 30", row.Where);
        Assert.False(row.ListedForSale);
    }

    [Fact]
    public void A_commodity_listed_for_sale_on_the_carrier_is_flagged()
    {
        var row = Row(new ShoppingEntry(ShoppingItemKind.Commodity, "kamitracigars", "Kamitra Cigars", 50),
            new CommanderState(), Holdings(carrier: new() { ["kamitracigars"] = 30 }, forSale: new() { ["kamitracigars"] = 30 }));

        Assert.True(row.ListedForSale);
        Assert.Contains("listed for sale", row.Where);
    }

    [Fact]
    public void An_on_foot_material_splits_locker_and_backpack_and_shows_the_bar()
    {
        var state = new CommanderState();
        state.OnFoot.Components["aerogel"] = 5;   // the combined total the state keeps
        var row = Row(new ShoppingEntry(ShoppingItemKind.Component, "aerogel", "Aerogel", 20), state,
            Holdings(backpack: new() { ["aerogel"] = 2 }, bar: new() { ["aerogel"] = new BarItem("Aerogel", 12, 500) }));

        Assert.Equal(5, row.Held);
        Assert.Equal("locker 3 · backpack 2 · carrier bar 12 at 500 cr", row.Where);
    }

    [Fact]
    public void Ship_materials_have_no_location_split()
    {
        var state = new CommanderState();
        state.Materials.Raw["iron"] = 10;
        var row = Row(new ShoppingEntry(ShoppingItemKind.Raw, "iron", "Iron", 20), state, Holdings());

        Assert.Equal("", row.Where);
    }

    [Fact]
    public void Without_holdings_rows_build_as_before()
    {
        var row = Assert.Single(ShoppingListService.Build(
            new[] { new ShoppingEntry(ShoppingItemKind.Commodity, "gold", "Gold", 5) }, new CommanderState()));
        Assert.Equal("", row.Where);
    }
}
