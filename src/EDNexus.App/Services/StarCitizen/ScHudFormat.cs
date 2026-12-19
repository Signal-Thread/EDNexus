using System.Globalization;

namespace EDNexus.App.Services.StarCitizen;

/// <summary>
/// Distances and countdowns in the units the in-game HUD uses, following the official field catalog's
/// "distance" and "duration" summarize rules.
/// </summary>
public static class ScHudFormat
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>
    /// Metres as the HUD shows them: "n m" below 1 km, then "n.n km", "n.nn Mm", "n.nn Gm". The unit is picked on
    /// the unrounded value and an exact tie rounds up. Negative counts as zero.
    /// </summary>
    public static string Distance(double metres)
    {
        if (double.IsNaN(metres) || metres < 0) metres = 0;
        if (metres < 1e3) return Round(metres, 0) + " m";
        if (metres < 1e6) return Round(metres / 1e3, 1) + " km";
        if (metres < 1e9) return Round(metres / 1e6, 2) + " Mm";
        return Round(metres / 1e9, 2) + " Gm";
    }

    /// <summary>Seconds, rounded up, as "m:ss", or "h:mm:ss" from an hour. Negative counts as zero.</summary>
    public static string Duration(double seconds)
    {
        if (double.IsNaN(seconds) || seconds < 0) seconds = 0;
        var total = (long)Math.Ceiling(Math.Min(seconds, 359_999_999));
        var h = total / 3600;
        var m = total / 60 % 60;
        var s = total % 60;
        return h > 0
            ? $"{h.ToString(Inv)}:{m.ToString("00", Inv)}:{s.ToString("00", Inv)}"
            : $"{m.ToString(Inv)}:{s.ToString("00", Inv)}";
    }

    private static string Round(double value, int digits)
    {
        var rounded = Math.Round((decimal)value, digits, MidpointRounding.AwayFromZero);
        return rounded.ToString("F" + digits.ToString(Inv), Inv);
    }
}
