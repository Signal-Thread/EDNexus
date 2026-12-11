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

    // --- Worked examples. ---
    // The Elite Dangerous Wiki's "Scan Values" table (Explorer page, revision 172743) lists, for every
    // planet class at its median mass, the payout for: FSS only; FSS + first discovery; FSS + efficient
    // DSS; and FSS + efficient DSS + first discovered + first mapped. It was made for 3.3, before the
    // Odyssey mapping uplift, so the mapped columns are checked with the uplift off. The wiki rounds
    // independently, so a 1 cr difference is allowed.

    public static TheoryData<string, bool, double, long, long, long, long> WikiScanValues() => new()
    {
        { "Ammonia world", false, 0.43914, 143_463, 373_004, 597_762, 1_724_965 },
        { "Earthlike body", false, 0.498039, 270_290, 702_753, 1_126_206, 3_249_900 },
        { "Water world", false, 0.780638, 99_747, 259_343, 415_613, 1_199_337 },
        { "Water world", true, 0.453011, 268_616, 698_400, 1_119_231, 3_229_773 },
        { "High metal content body", false, 0.344919, 14_070, 36_581, 58_624, 169_171 },
        { "High metal content body", true, 0.466929, 163_948, 426_264, 683_116, 1_971_272 },
        { "Icy body", false, 0.01854, 500, 1_300, 1_569, 4_527 },
        { "Metal rich body", false, 0.323933, 31_632, 82_244, 131_802, 380_341 },
        { "Rocky body", false, 0.003359, 500, 1_300, 1_476, 4_260 },
        { "Rocky body", true, 0.142312, 129_504, 336_711, 539_601, 1_557_130 },
        { "Rocky ice body", false, 0.180686, 500, 1_300, 1_752, 5_057 },
        { "Sudarsky class I gas giant", false, 69.551636, 3_845, 9_997, 16_021, 46_233 },
        { "Sudarsky class II gas giant", false, 476.240875, 28_405, 73_853, 118_354, 341_536 },
        { "Sudarsky class III gas giant", false, 1148.921509, 995, 2_587, 4_145, 11_963 },
        { "Sudarsky class IV gas giant", false, 2615.635376, 1_119, 2_910, 4_663, 13_457 },
        { "Sudarsky class V gas giant", false, 925.575806, 966, 2_510, 4_023, 11_609 },
        { "Gas giant with ammonia based life", false, 170.455071, 774, 2_014, 3_227, 9_312 },
        { "Gas giant with water based life", false, 477.001832, 883, 2_295, 3_679, 10_616 },
        { "Helium rich gas giant", false, 550.141846, 900, 2_339, 3_749, 10_818 },
        { "Water giant", false, 47.163769, 667, 1_734, 2_779, 8_019 },
    };

    [Theory]
    [MemberData(nameof(WikiScanValues))]
    public void Matches_the_published_worked_examples_for_every_planet_class(
        string planetClass, bool terraformable, double mass, long fss, long firstDiscovery, long mapped, long firstAll)
    {
        AssertNear(fss, CartographyValue.PlanetScan(planetClass, terraformable, mass, firstDiscovery: false));
        AssertNear(firstDiscovery, CartographyValue.PlanetScan(planetClass, terraformable, mass, firstDiscovery: true));
        AssertNear(mapped, CartographyValue.PlanetMapped(planetClass, terraformable, mass,
            firstDiscovery: false, firstMapped: false, efficient: true, odysseyUplift: false));
        AssertNear(firstAll, CartographyValue.PlanetMapped(planetClass, terraformable, mass,
            firstDiscovery: true, firstMapped: true, efficient: true, odysseyUplift: false));
    }

    // The Odyssey uplift adds 30% of the mapped value, or 555 cr when that is more, before the 500 cr
    // floor and the first-discovery multiplier. Expected values worked by hand from the wiki rows above.

    [Fact]
    public void The_Odyssey_uplift_adds_thirty_percent_to_a_valuable_map()
        => AssertNear(1_464_068, CartographyValue.PlanetMapped(   // 1,126,206 x 1.3
            "Earthlike body", false, 0.498039, firstDiscovery: false, firstMapped: false, efficient: true));

    [Fact]
    public void The_Odyssey_uplift_adds_at_least_555_cr()
        => AssertNear(2_124, CartographyValue.PlanetMapped(   // 1,568.6 + 555
            "Icy body", false, 0.01854, firstDiscovery: false, firstMapped: false, efficient: true));

    [Fact]
    public void First_discovery_multiplies_the_uplifted_value()
        => AssertNear(4_224_870, CartographyValue.PlanetMapped(   // (999,943 x 1.25) x 1.3 x 2.6
            "Earthlike body", false, 0.498039, firstDiscovery: true, firstMapped: true, efficient: true));

    [Fact]
    public void Missing_the_efficiency_target_loses_the_quarter_bonus()
    {
        var efficient = CartographyValue.PlanetMapped("Earthlike body", false, 0.498039, false, false, efficient: true, odysseyUplift: false);
        var wasteful = CartographyValue.PlanetMapped("Earthlike body", false, 0.498039, false, false, efficient: false, odysseyUplift: false);
        AssertNear(efficient, (long)Math.Round(wasteful * 1.25));
    }

    [Theory]
    [InlineData(false, false, 3.3333333333)]   // already mapped by someone
    [InlineData(false, true, 8.0956)]          // first to map a body someone else discovered
    [InlineData(true, true, 3.699622554)]      // discovered and mapped first (x2.6 on top)
    public void Mapping_multipliers_follow_the_discovery_flags(bool firstDiscovery, bool firstMapped, double multiplier)
    {
        var scan = CartographyValue.PlanetScan("Earthlike body", false, 1, false);
        var mapped = CartographyValue.PlanetMapped("Earthlike body", false, 1, firstDiscovery, firstMapped, efficient: false, odysseyUplift: false);
        var ratio = mapped / (scan * multiplier * (firstDiscovery ? 2.6 : 1));
        Assert.InRange(ratio, 0.99999, 1.00001);   // scan is rounded to whole credits
    }

    private static void AssertNear(long expected, long actual)
        => Assert.True(Math.Abs(expected - actual) <= 1, $"expected {expected:N0} ±1, got {actual:N0}");
}
