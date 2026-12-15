using System.Text.RegularExpressions;

namespace StarCitizen.GameLog;

/// <summary>
/// Best-effort display names for the internal codes Game.log uses. These are heuristics, not a data set:
/// an unknown code comes back tidied (underscores to spaces), never null.
/// </summary>
public static class ScNames
{
    private static readonly Dictionary<string, string> Manufacturers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AEGS"] = "Aegis", ["ANVL"] = "Anvil", ["ARGO"] = "Argo", ["BANU"] = "Banu", ["CNOU"] = "C.O.",
        ["CRUS"] = "Crusader", ["DRAK"] = "Drake", ["ESPR"] = "Esperia", ["GAMA"] = "Gatac", ["GRIN"] = "Greycat",
        ["KRIG"] = "Kruger", ["MISC"] = "MISC", ["MRAI"] = "Mirai", ["ORIG"] = "Origin", ["RSI"] = "RSI",
        ["TMBL"] = "Tumbril", ["VNCL"] = "Vanduul", ["XIAN"] = "Aopoa", ["XNAA"] = "Aopoa",
    };

    private static readonly Regex TrailingId = new(@"_\d{6,}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary><c>DRAK_Cutlass_Black</c> (optionally with a trailing entity id) → <c>Drake Cutlass Black</c>.</summary>
    public static string Ship(string? cls)
    {
        if (string.IsNullOrWhiteSpace(cls)) return "";
        var c = TrailingId.Replace(cls.Trim(), "");
        if (c.StartsWith("@vehicle_Name", StringComparison.OrdinalIgnoreCase)) c = c["@vehicle_Name".Length..];
        var parts = c.Split('_', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return c;
        if (Manufacturers.TryGetValue(parts[0], out var maker)) parts[0] = maker;
        return string.Join(' ', parts);
    }

    /// <summary>
    /// Location codes such as <c>RR_P3_LEO</c> or <c>Outpost_OLP_Pyro2_Ashgrove</c> → something readable.
    /// Underscores become spaces and any trailing entity id is dropped; codes are not expanded (no data set yet).
    /// </summary>
    public static string Location(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return "";
        var c = TrailingId.Replace(code.Trim(), "");
        return string.Join(' ', c.Split('_', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>A shard id like <c>pub_euw1b_12660092_100</c> → its region code (<c>euw1b</c>), or the id itself.</summary>
    public static string ShardRegion(string? shard)
    {
        if (string.IsNullOrWhiteSpace(shard)) return "";
        var parts = shard.Split('_');
        return parts.Length >= 2 ? parts[1] : shard;
    }
}
