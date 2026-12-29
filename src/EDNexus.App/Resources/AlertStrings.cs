using System.Globalization;
using System.Resources;
using EDNexus.Core.Ship;

namespace EDNexus.App.Resources;

/// <summary>
/// Typed access to <c>AlertStrings.resx</c>: the alert chip in the window header. Looked up per call against
/// <see cref="CultureInfo.CurrentUICulture"/>.
/// </summary>
public static class AlertStrings
{
    private static readonly ResourceManager Resources =
        new("EDNexus.App.Resources.AlertStrings", typeof(AlertStrings).Assembly);

    /// <summary>"INTERDICTION": the ship is being interdicted.</summary>
    public static string Interdiction => Get(nameof(Interdiction));

    /// <summary>"OVERHEATING": heat is over 100%.</summary>
    public static string Overheating => Get(nameof(Overheating));

    /// <summary>"FUEL CRITICAL": a tenth of the main tank or less, in flight.</summary>
    public static string FuelCritical => Get(nameof(FuelCritical));

    /// <summary>"FUEL LOW": a quarter of the main tank or less.</summary>
    public static string FuelLow => Get(nameof(FuelLow));

    /// <summary>"AMMO LOW": docked with ammunition low or empty.</summary>
    public static string AmmoLow => Get(nameof(AmmoLow));

    /// <summary>"CHECK AMMO": docked after using the weapons, with no count since.</summary>
    public static string AmmoCheck => Get(nameof(AmmoCheck));

    /// <summary>The Ship card's and the overlay's line: "Ammo low: missiles 3 of 60", or that it needs a check.</summary>
    public static string AmmoLine(AmmoWarning ammo)
    {
        if (!ammo.IsLow) return Get("AmmoCheckLine");
        var line = Get("AmmoLowLine").Replace("{detail}", ammo.Detail, StringComparison.Ordinal);
        return ammo.CanRestock ? line : line + Get("AmmoNoRestock");
    }

    private static string Get(string name) => Resources.GetString(name, CultureInfo.CurrentUICulture) ?? name;
}
