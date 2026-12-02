using EDNexus.Core.Ship;
using Xunit;

namespace EDNexus.Tests.Ship;

public class ModulePowerCatalogTests
{
    // The starter Sidewinder kit and the free hangar entitlements are the stock modules under a
    // "_free" symbol; they draw what the paid module draws.
    [Theory]
    [InlineData("int_powerplant_size2_class1_free", "int_powerplant_size2_class1")]
    [InlineData("int_engine_size2_class1_free", "int_engine_size2_class1")]
    [InlineData("int_shieldgenerator_size2_class1_free", "int_shieldgenerator_size2_class1")]
    [InlineData("int_fighterbay_size5_class1_free", "int_fighterbay_size5_class1")]
    [InlineData("Int_Sensors_Size1_Class1_Free", "int_sensors_size1_class1")]
    public void A_free_variant_draws_what_the_stock_module_draws(string free, string stock)
    {
        var expected = ModulePowerCatalog.Lookup(stock);
        Assert.NotNull(expected);
        Assert.Equal(expected, ModulePowerCatalog.Lookup(free));
    }

    [Fact]
    public void A_free_suffix_on_an_unknown_module_is_still_unknown()
        => Assert.Null(ModulePowerCatalog.Lookup("int_fighterbaymk2_size5_class1_free"));

    // Cargo racks and passenger cabins are unpowered, like every other rack and cabin in the table.
    [Theory]
    [InlineData("int_largecargorack_size6_class1")]
    [InlineData("int_mkii_passengercabin_size2_class1")]
    [InlineData("int_mkii_passengercabin_size3_class2")]
    [InlineData("int_mkii_passengercabin_size6_class2")]
    public void New_racks_and_cabins_draw_nothing(string symbol)
        => Assert.Equal(new ModulePowerCatalog.Power(0, 0), ModulePowerCatalog.Lookup(symbol));
}
