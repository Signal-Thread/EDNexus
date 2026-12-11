namespace EDNexus.Core.Exploration;

/// <summary>
/// Estimates what Universal Cartographics pays for a body's scan and surface map, using the community
/// formula published by MattG ("Exploration value formulae", Frontier forums, updated for Odyssey).
/// The constants are facts about the game; the code is written from the published description.
/// Sources, the formula in words and its known uncertainties are in <c>Exploration/SOURCES.md</c>.
/// </summary>
/// <remarks>
/// Accepts both the journal's planet-class spelling ("High metal content body", "Earthlike body",
/// "Sudarsky class I gas giant") and Spansh/EDSM's ("High metal content world", "Earth-like world",
/// "Class I gas giant"), so journal and API bodies price the same.
/// </remarks>
public static class CartographyValue
{
    private const double Q = 0.56591828;
    private const double MinimumValue = 500;
    private const double FirstDiscoveryMultiplier = 2.6;

    private const double FirstDiscoveredAndMapped = 3.699622554;
    private const double FirstMappedOnly = 8.0956;
    private const double AlreadyMapped = 3.3333333333;
    private const double EfficiencyBonus = 1.25;

    /// <summary>What the detailed (FSS) scan of a planet pays.</summary>
    public static long PlanetScan(string planetClass, bool terraformable, double massEm, bool firstDiscovery)
        => Finish(Base(planetClass, terraformable, massEm), firstDiscovery);

    /// <summary>What a planet pays once its surface is mapped (DSS), scan value included.</summary>
    /// <param name="firstMapped">No other commander has mapped it.</param>
    /// <param name="efficient">Mapped within the efficiency target's probe count.</param>
    /// <param name="odysseyUplift">
    /// Apply the mapping uplift added with Odyssey (on by default: it is what the live game pays).
    /// Off reproduces the pre-Odyssey (3.3) figures the published worked examples were made with.
    /// </param>
    public static long PlanetMapped(
        string planetClass, bool terraformable, double massEm, bool firstDiscovery, bool firstMapped, bool efficient,
        bool odysseyUplift = true)
    {
        var multiplier = firstDiscovery && firstMapped ? FirstDiscoveredAndMapped
            : firstMapped ? FirstMappedOnly
            : AlreadyMapped;
        if (efficient) multiplier *= EfficiencyBonus;

        var value = Base(planetClass, terraformable, massEm) * multiplier;
        if (odysseyUplift) value += Math.Max(value * 0.3, 555);
        return Finish(value, firstDiscovery);
    }

    /// <summary>What scanning a star pays.</summary>
    /// <param name="starType">Journal <c>StarType</c>, e.g. "G", "DA", "N", "H".</param>
    public static long Star(string starType, double solarMasses, bool firstDiscovery)
    {
        var t = starType.Trim();
        double k = t.StartsWith('D') ? 14_057
            : t is "N" or "H" or "SupermassiveBlackHole" ? 22_628
            : 1_200;
        return Finish(k + solarMasses * k / 66.25, firstDiscovery);
    }

    /// <summary>
    /// Whether a terraform state counts as terraformable for valuation: the journal's "Terraformable"
    /// and "Terraforming", and Spansh's "Candidate for terraforming". A finished terraform does not.
    /// </summary>
    public static bool IsTerraformable(string? terraformState)
    {
        if (string.IsNullOrWhiteSpace(terraformState)) return false;
        var s = terraformState.Trim().ToLowerInvariant();
        return s is "terraformable" or "terraforming" || s.StartsWith("candidate");
    }

    private static double Base(string planetClass, bool terraformable, double massEm)
    {
        var k = Kind(planetClass) switch
        {
            PlanetKind.MetalRich => 21_790,
            PlanetKind.Ammonia => 96_932,
            PlanetKind.GasGiantI => 1_656,
            PlanetKind.HighMetal => terraformable ? 9_654 + 100_677 : 9_654,
            PlanetKind.GasGiantII => 9_654,
            PlanetKind.Water => terraformable ? 64_831 + 116_295 : 64_831,
            PlanetKind.EarthLike => 64_831 + 116_295,
            _ => terraformable ? 300 + 93_328 : 300,
        };
        return k + k * Q * Math.Pow(Math.Max(massEm, 0), 0.2);
    }

    private static long Finish(double value, bool firstDiscovery)
    {
        value = Math.Max(MinimumValue, value);
        if (firstDiscovery) value *= FirstDiscoveryMultiplier;
        return (long)Math.Round(value);
    }

    private enum PlanetKind { Other, MetalRich, HighMetal, Ammonia, GasGiantI, GasGiantII, Water, EarthLike }

    private static PlanetKind Kind(string planetClass)
    {
        var p = planetClass.ToLowerInvariant().Replace('-', ' ');
        if (p.Contains("metal rich")) return PlanetKind.MetalRich;
        if (p.Contains("high metal")) return PlanetKind.HighMetal;
        if (p.Contains("ammonia world")) return PlanetKind.Ammonia;
        if (p.Contains("earthlike") || p.Contains("earth like")) return PlanetKind.EarthLike;
        if (p.Contains("water world")) return PlanetKind.Water;
        if (p.Contains("class i gas giant")) return PlanetKind.GasGiantI;
        if (p.Contains("class ii gas giant")) return PlanetKind.GasGiantII;
        return PlanetKind.Other;
    }
}
