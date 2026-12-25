namespace SignalThread.Elite.EliteBgs;

/// <summary>
/// Turns influence values as a source reported them into 0..1 fractions (0.4231 = 42.31%). The game's
/// journal and, as far as we know, EliteBGS report fractions, but EliteBGS's v5 shapes are unverified
/// (Signal-Thread/EDNexus#247), so a reply in percent must not be read as "every faction at 100%".
/// </summary>
/// <remarks>
/// A single value is ambiguous below 1 (0.8 could be 80% or 0.8%), so the decision is made over the
/// whole set of factions in one system, whose influences sum to 1 (or 100): if any value in the set is
/// above 1, the set is percent and every value is divided by 100. Values that are negative, not finite,
/// or above 100% after scaling are dropped (null) rather than clamped, so a garbled figure never shows
/// as a confident one.
/// </remarks>
public static class InfluenceScale
{
    /// <summary>Normalise one system's influences together (see the type remarks).</summary>
    public static double?[] NormaliseSet(IReadOnlyList<double?> raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        var percent = raw.Any(v => v is { } x && double.IsFinite(x) && x > 1.0);
        var result = new double?[raw.Count];
        for (var i = 0; i < raw.Count; i++)
            result[i] = Scale(raw[i], percent);
        return result;
    }

    /// <summary>
    /// Normalise a lone value (one faction's standing in one system, with no siblings to compare):
    /// above 1 is taken as percent, 1 or below as a fraction.
    /// </summary>
    public static double? NormaliseSingle(double? raw)
        => raw is { } x && double.IsFinite(x) ? Scale(raw, x > 1.0) : null;

    private static double? Scale(double? raw, bool percent)
    {
        if (raw is not { } v || !double.IsFinite(v) || v < 0) return null;
        var f = percent ? v / 100.0 : v;
        // A hair over 1 is rounding (influences are published to a few decimals); far over is garbage.
        if (f > 1.0005) return null;
        return Math.Min(f, 1.0);
    }
}
