using System.Globalization;
using System.Text.RegularExpressions;

namespace EDNexus.Core.Survey;

/// <summary>
/// A boxel of the game's procedural star naming: <c>Sector AB-C d11</c> is the boxel holding
/// <c>Sector AB-C d11-0</c>, <c>Sector AB-C d11-1</c> and so on. The mass-code letter (a to h) sets the
/// boxel's edge length, doubling from 10 ly for <c>a</c> to 1,280 ly for <c>h</c>.
/// </summary>
/// <remarks>
/// <para>When the boxel number is 0 the game leaves it out of system names: the systems of
/// <c>Sector AB-C d0</c> are named <c>Sector AB-C d1</c>, <c>Sector AB-C d2</c>... So a name with no
/// hyphen means different things depending on what it names. <see cref="TryParseSystem"/> reads it as a
/// system (boxel 0, the number being the system's index); <see cref="TryParseBoxel"/> reads it as a boxel
/// identifier (the number being the boxel). The card fills the field from the current system through
/// <see cref="TryParseSystem"/> and <see cref="Id"/>, which always writes the boxel number, so the two agree.</para>
/// <para>Hand-named systems (Sol, HIP 12837) have no boxel.</para>
/// </remarks>
/// <param name="Sector">The sector name, e.g. <c>Synuefe</c> or <c>Col 285 Sector</c>.</param>
/// <param name="Letters">The three-letter cube code, upper case, e.g. <c>XR-H</c>.</param>
/// <param name="MassCode">The mass-code letter, lower case, <c>a</c> to <c>h</c>.</param>
/// <param name="Number">The boxel number (0 when system names omit it).</param>
public sealed partial record BoxelName(string Sector, string Letters, char MassCode, int Number)
{
    /// <summary>The boxel's identifier, e.g. <c>Synuefe XR-H d11</c> (always with its number, even 0).</summary>
    public string Id => $"{Sector} {Letters} {MassCode}{Number.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>Edge length of the boxel cube in light years (10 for mass code a, doubling per letter).</summary>
    public int EdgeLy => 10 << (MassCode - 'a');

    /// <summary>
    /// The name prefix every system in this boxel starts with. For boxel 0 it is shared with other boxels
    /// of the same cube code, so names must still be checked with <see cref="Contains"/>.
    /// </summary>
    public string NamePrefix => Number == 0
        ? $"{Sector} {Letters} {MassCode}"
        : $"{Sector} {Letters} {MassCode}{Number.ToString(CultureInfo.InvariantCulture)}-";

    /// <summary>True when <paramref name="systemName"/> is a system in this boxel.</summary>
    public bool Contains(string? systemName)
        => TryParseSystem(systemName, out var b) && Equals(b);

    /// <summary>The boxel of a procedurally named system (no hyphen means boxel 0).</summary>
    public static bool TryParseSystem(string? systemName, out BoxelName boxel)
    {
        boxel = null!;
        if (Match(systemName) is not { } m) return false;
        var number = m.Groups["index"].Success ? Int(m.Groups["n"].Value) : 0;
        if (number is null) return false;
        boxel = Build(m, number.Value);
        return true;
    }

    /// <summary>
    /// A boxel from what a commander typed: a system name with a hyphen (<c>Sector AB-C d11-102</c>) or a
    /// boxel identifier (<c>Sector AB-C d11</c>, where the number is the boxel's).
    /// </summary>
    public static bool TryParseBoxel(string? text, out BoxelName boxel)
    {
        boxel = null!;
        if (Match(text) is not { } m) return false;
        if (Int(m.Groups["n"].Value) is not { } number) return false;
        boxel = Build(m, number);
        return true;
    }

    /// <summary>Equality ignores case, as the game's names do.</summary>
    public bool Equals(BoxelName? other)
        => other is not null &&
           string.Equals(Sector, other.Sector, StringComparison.OrdinalIgnoreCase) &&
           string.Equals(Letters, other.Letters, StringComparison.OrdinalIgnoreCase) &&
           MassCode == other.MassCode && Number == other.Number;

    /// <inheritdoc />
    public override int GetHashCode()
        => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(Sector), StringComparer.OrdinalIgnoreCase.GetHashCode(Letters), MassCode, Number);

    private static Match? Match(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = Pattern().Match(text.Trim());
        return m.Success ? m : null;
    }

    private static BoxelName Build(Match m, int number) => new(
        m.Groups["sector"].Value.Trim(),
        m.Groups["letters"].Value.ToUpperInvariant(),
        char.ToLowerInvariant(m.Groups["mass"].Value[0]),
        number);

    private static int? Int(string s)
        => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : null;

    // "<sector> <L><L>-<L> <mass><n>[-<index>]". The sector may hold spaces and digits ("Col 285 Sector").
    [GeneratedRegex(@"^(?<sector>.+?)\s+(?<letters>[A-Za-z]{2}-[A-Za-z])\s+(?<mass>[a-hA-H])(?<n>\d{1,7})(?:-(?<index>\d{1,7}))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
