using EDNexus.Core.Exploration;
using Xunit;

namespace EDNexus.Tests.Exploration;

/// <summary>
/// Pins the community cartography formula (MattG, "Exploration value formulae", Frontier forums).
/// Expected values were worked out by hand from the published constants, not from this code.
/// </summary>
public class CartographyValueTests
{
    [Fact]
    public void A_small_rocky_body_pays_the_500_credit_floor()
        => Assert.Equal(500, CartographyValue.PlanetScan("Rocky body", terraformable: false, massEm: 1, firstDiscovery: false));

    [Fact]
    public void A_terraformable_high_metal_world_first_discovered_carries_the_terraform_bonus()
        => Assert.Equal(449_200, CartographyValue.PlanetScan("High metal content body", terraformable: true, massEm: 1, firstDiscovery: true));

    [Fact]
    public void Mapping_it_first_and_efficiently_multiplies_the_value()
        => Assert.Equal(2_700_541, CartographyValue.PlanetMapped(
            "High metal content body", terraformable: true, massEm: 1, firstDiscovery: true, firstMapped: true, efficient: true));

    [Fact]
    public void An_earthlike_world_is_always_valued_as_terraformable()
        => Assert.Equal(1_229_057, CartographyValue.PlanetMapped(
            "Earthlike body", terraformable: false, massEm: 1, firstDiscovery: false, firstMapped: false, efficient: false));

    [Fact]
    public void Being_first_to_map_an_already_discovered_body_uses_the_higher_multiplier()
        => Assert.Equal(4_139, CartographyValue.PlanetMapped(
            "Icy body", terraformable: false, massEm: 0.05, firstDiscovery: false, firstMapped: true, efficient: false));

    [Fact]
    public void A_terraformable_water_world_uses_the_water_world_bonus()
        => Assert.Equal(270_360, CartographyValue.PlanetScan("Water world", terraformable: true, massEm: 0.5, firstDiscovery: false));

    [Theory]
    [InlineData("High metal content world", "High metal content body")]
    [InlineData("Earth-like world", "Earthlike body")]
    [InlineData("Class I gas giant", "Sudarsky class I gas giant")]
    [InlineData("Class II gas giant", "Sudarsky class II gas giant")]
    [InlineData("Metal-rich body", "Metal rich body")]
    [InlineData("Ammonia world", "Ammonia world")]
    public void Spansh_and_journal_spellings_price_the_same(string spansh, string journal)
        => Assert.Equal(
            CartographyValue.PlanetScan(journal, false, 3, false),
            CartographyValue.PlanetScan(spansh, false, 3, false));

    [Theory]
    [InlineData("G", 1.0, false, 1_218)]
    [InlineData("G", 1.0, true, 3_167)]
    [InlineData("DA", 0.6, false, 14_184)]
    [InlineData("N", 1.4, false, 23_106)]
    [InlineData("H", 1.4, false, 23_106)]
    public void Stars_are_priced_by_class_and_mass(string starType, double mass, bool first, long expected)
        => Assert.Equal(expected, CartographyValue.Star(starType, mass, first));

    [Theory]
    [InlineData("Terraformable", true)]
    [InlineData("Terraforming", true)]
    [InlineData("Candidate for terraforming", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("Not terraformable", false)]
    [InlineData("Terraformed", false)]
    public void Terraform_state_is_read_from_journal_and_Spansh_wording(string? state, bool expected)
        => Assert.Equal(expected, CartographyValue.IsTerraformable(state));
}
