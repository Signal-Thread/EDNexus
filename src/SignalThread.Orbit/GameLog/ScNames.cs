using System.Text.RegularExpressions;

namespace SignalThread.Orbit.GameLog;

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

    private static readonly Dictionary<string, string> WeaponMakers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AMRS"] = "Amon & Reese", ["APAR"] = "Apocalypse Arms", ["BEHR"] = "Behring", ["ESPR"] = "Esperia",
        ["GATS"] = "Gallenson", ["HRST"] = "Hurston", ["JOKR"] = "Joker", ["KBAR"] = "Knightbridge",
        ["KLWE"] = "Klaus & Werner", ["KRIG"] = "Kruger", ["MXOX"] = "MaxOx", ["NOVP"] = "Nova Pyrotechnica",
        ["PRAR"] = "Preacher", ["TALN"] = "Talon", ["VNCL"] = "Vanduul", ["BANU"] = "Banu",
    };

    private static readonly Regex CamelBreak = new(@"(?<=[a-z])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex SizeToken = new(@"^S\d{1,2}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// A weapon entity such as <c>KLWE_LaserRepeater_S3_1007071511588</c> → <c>Laser Repeater S3 (Klaus &amp; Werner)</c>.
    /// Unknown makers keep their code; a name without underscores is returned as is.
    /// </summary>
    public static string Weapon(string? entity)
    {
        if (string.IsNullOrWhiteSpace(entity)) return "";
        var parts = TrailingId.Replace(entity.Trim(), "").Split('_', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return parts.Length == 1 ? Words(parts[0]) : "";
        var maker = parts[0].Length == 4 && parts[0].All(char.IsUpper)
            ? WeaponMakers.TryGetValue(parts[0], out var m) ? m : parts[0]
            : null;
        var rest = maker is null ? parts : parts[1..];
        var name = string.Join(' ', rest.Where(p => !SizeToken.IsMatch(p)).Select(Words));
        var size = rest.FirstOrDefault(p => SizeToken.IsMatch(p));
        var label = size is null ? name : $"{name} {size.ToUpperInvariant()}";
        return maker is null ? label : $"{label} ({maker})";
    }

    /// <summary>
    /// A seat entity such as <c>DRAK_Cutlass_Seat_Pilot_1007071511551</c> → <c>Pilot seat</c>
    /// (<c>CoPilot</c> → co-pilot, <c>Turret_Top</c> → top turret). A name without underscores is returned as is.
    /// </summary>
    public static string Seat(string? entity)
    {
        if (string.IsNullOrWhiteSpace(entity)) return "";
        var trimmed = TrailingId.Replace(entity.Trim(), "");
        if (!trimmed.Contains('_')) return trimmed;
        var parts = trimmed.Split('_', StringSplitOptions.RemoveEmptyEntries);
        var at = Array.FindIndex(parts, p => p.Equals("Seat", StringComparison.OrdinalIgnoreCase));
        var role = (at >= 0 ? parts[(at + 1)..] : parts.Skip(parts.Length > 2 ? 2 : 0).ToArray())
            .Where(p => !p.All(char.IsDigit))
            .Select(p => p.Equals("CoPilot", StringComparison.OrdinalIgnoreCase) ? "co-pilot" : Words(p).ToLowerInvariant())
            .ToList();
        if (role.Count == 0) return "Seat";
        // "Turret Top" reads better as "top turret".
        if (role.Count == 2 && role[0] == "turret") role.Reverse();
        var text = string.Join(' ', role);
        if (!text.Contains("turret", StringComparison.Ordinal)) text += " seat";
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static string Words(string token) => CamelBreak.Replace(token, " ");

    /// <summary>A shard id like <c>pub_euw1b_12660092_100</c> → its region code (<c>euw1b</c>), or the id itself.</summary>
    public static string ShardRegion(string? shard)
    {
        if (string.IsNullOrWhiteSpace(shard)) return "";
        var parts = shard.Split('_');
        return parts.Length >= 2 ? parts[1] : shard;
    }
}
