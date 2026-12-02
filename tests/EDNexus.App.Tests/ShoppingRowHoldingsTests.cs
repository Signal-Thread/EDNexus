using EDNexus.App.ViewModels;
using EDNexus.Core.ShoppingList;

namespace EDNexus.App.Tests;

public sealed class ShoppingRowHoldingsTests
{
    [Fact]
    public void A_row_carries_where_it_is_held_and_the_for_sale_flag()
    {
        var row = new ShoppingRow(ShoppingItemKind.Commodity, "kamitracigar", "Kamitra Cigars", 50, 0,
            new[] { ShoppingItemSource.Engineering }, "")
        { Where = "carrier 30 · 30 listed for sale on your carrier", ListedForSale = true };

        var vm = new ShoppingRowViewModel(row);

        Assert.True(vm.HasWhere);
        Assert.True(vm.ListedForSale);
        Assert.Equal(row.Where, vm.Where);
    }

    [Fact]
    public void A_row_held_nowhere_else_shows_nothing_extra()
    {
        var vm = new ShoppingRowViewModel(new ShoppingRow(ShoppingItemKind.Raw, "iron", "Iron", 5, 1, new[] { ShoppingItemSource.Manual }, ""));
        Assert.False(vm.HasWhere);
        Assert.False(vm.ListedForSale);
    }
}
