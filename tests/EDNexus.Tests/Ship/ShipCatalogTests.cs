using EDNexus.Core.Ship;
using Xunit;

namespace EDNexus.Tests.Ship;

public class ShipCatalogTests
{
    // The journal writes the ship as an internal symbol: Loadout and ShipyardSwap in lower case,
    // LoadGame in its original casing. Only some events add a Ship_Localised.
    [Theory]
    [InlineData("mediumsmuggler01", "Copperhead")]
    [InlineData("MediumSmuggler01", "Copperhead")]
    [InlineData("anacondamkii", "Anaconda Mk II")]
    [InlineData("mediumtransport01", "Lynx Highliner")]
    [InlineData("smallcombat01_nx", "Kestrel Mk II")]
    [InlineData("explorer_nx", "Caspian Explorer")]
    [InlineData("lakonminer", "Type-11 Prospector")]
    [InlineData("panthermkii", "Panther Clipper Mk II")]
    [InlineData("corsair", "Corsair")]
    [InlineData("cobramkv", "Cobra Mk V")]
    [InlineData("mandalay", "Mandalay")]
    [InlineData("type8", "Type-8 Transporter")]
    [InlineData("python_nx", "Python Mk II")]
    [InlineData("krait_mkii", "Krait Mk II")]
    [InlineData("Krait_MkII", "Krait Mk II")]
    [InlineData("federation_corvette", "Federal Corvette")]
    [InlineData("FerDeLance", "Fer-de-Lance")]
    [InlineData("type9_military", "Type-10 Defender")]
    public void Journal_symbols_resolve_to_the_in_game_name(string symbol, string expected)
        => Assert.Equal(expected, ShipCatalog.DisplayName(symbol));

    [Fact]
    public void An_unknown_symbol_passes_through_so_a_brand_new_ship_still_shows_something()
        => Assert.Equal("brandnewship01", ShipCatalog.DisplayName("brandnewship01"));

    // LoadGame names a suit or SRV in Ship when the session starts off the ship; the fleet cache tells
    // the cases apart with IsKnownShip, so a missing row would treat a Copperhead as a suit.
    [Fact]
    public void The_copperhead_is_known_as_a_ship()
        => Assert.True(ShipCatalog.IsKnownShip("MediumSmuggler01"));

    [Fact]
    public void An_already_localised_name_passes_through_unchanged()
        => Assert.Equal("Krait Phantom", ShipCatalog.DisplayName("Krait Phantom"));

    [Fact]
    public void A_missing_ship_stays_missing()
    {
        Assert.Null(ShipCatalog.DisplayName(null));
        Assert.Equal("", ShipCatalog.DisplayName(""));
    }
}
