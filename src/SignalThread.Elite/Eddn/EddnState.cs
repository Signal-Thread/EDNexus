using System.Text.Json;

namespace SignalThread.Elite.Eddn;

/// <summary>
/// The rolling context EDDN messages need but individual events don't always carry: who is
/// uploading, which game version produced the data, and where the commander currently is. The
/// caller feeds every journal event through <see cref="Observe"/>; the transformer then reads
/// these fields to fill the header and augment messages that are missing location data.
/// </summary>
public sealed class EddnState
{
    /// <summary>Raw commander name, used as the header <c>uploaderID</c> (the relay obfuscates it).</summary>
    public string? CommanderName { get; set; }

    /// <summary>The commander's Frontier id, only used to tell commanders apart. It is never sent.</summary>
    public string? FrontierId { get; set; }

    /// <summary>Game version string, from <c>Fileheader</c> / <c>LoadGame</c>.</summary>
    public string? GameVersion { get; set; }

    /// <summary>Game build string, from <c>Fileheader</c> / <c>LoadGame</c>.</summary>
    public string? GameBuild { get; set; }

    /// <summary>
    /// True when the game version names an alpha or beta client. EDDN forbids sending such data to the
    /// live schemas, so the transformer cites their <c>/test</c> forms instead.
    /// </summary>
    public bool IsBeta =>
        GameVersion is { } v
        && (v.Contains("beta", StringComparison.OrdinalIgnoreCase) || v.Contains("alpha", StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether the current session is Horizons, from <c>LoadGame</c>. Null until known.</summary>
    public bool? Horizons { get; set; }

    /// <summary>Whether the current session is Odyssey, from <c>LoadGame</c>. Null until known.</summary>
    public bool? Odyssey { get; set; }

    /// <summary>Current star system name, tracked from location-bearing events.</summary>
    public string? StarSystem { get; set; }

    /// <summary>Current system address (64-bit id), tracked from location-bearing events.</summary>
    public long? SystemAddress { get; set; }

    /// <summary>Current galactic coordinates <c>[x, y, z]</c>, tracked from location-bearing events.</summary>
    public double[]? StarPos { get; set; }

    /// <summary>
    /// Updates the rolling context from a journal event. Safe to call for every event — it only
    /// reacts to the ones that carry identity, game version, or location. When a different commander
    /// logs in, the previous one's name and location are forgotten, so neither can end up on the new
    /// one's data. Transform what is still held for the previous commander before observing that event
    /// (see <see cref="IsLogin"/>).
    /// </summary>
    public void Observe(JsonElement e)
    {
        if (!e.TryGetProperty("event", out var evEl) || evEl.ValueKind != JsonValueKind.String) return;
        var ev = evEl.GetString();

        switch (ev)
        {
            case "Fileheader":
                GameVersion = Str(e, "gameversion") ?? GameVersion;
                GameBuild = Str(e, "build") ?? GameBuild;
                break;

            case "LoadGame":
                Identify(Str(e, "FID"), Str(e, "Commander"));
                GameVersion = Str(e, "gameversion") ?? GameVersion;
                GameBuild = Str(e, "build") ?? GameBuild;
                if (Bool(e, "Horizons") is bool h) Horizons = h;
                if (Bool(e, "Odyssey") is bool o) Odyssey = o;
                break;

            case "Commander":
                Identify(Str(e, "FID"), Str(e, "Name"));
                break;
        }

        // Advance the location fix only on events that carry coordinates (FSDJump/Location/
        // CarrierJump). Updating the system name/address from a StarPos-less event would leave
        // StarPos pointing at the *previous* system, and the augmentation cross-check would then
        // happily stamp an event with the wrong coordinates. Keep the triple internally consistent.
        if (ReadStarPos(e) is double[] pos)
        {
            StarPos = pos;
            if (Str(e, "StarSystem") is string sys) StarSystem = sys;
            if (Int64(e, "SystemAddress") is long addr) SystemAddress = addr;
        }
    }

    /// <summary>
    /// Whether an event starts a login (<c>Fileheader</c>, <c>Commander</c>, <c>LoadGame</c>), and so may
    /// change whose data follows or the game version it came from. Signals collected before it belong to
    /// what this state held until then.
    /// </summary>
    public static bool IsLogin(string? eventName) => eventName is "Fileheader" or "Commander" or "LoadGame";

    /// <summary>Same id, same commander (even renamed); without two ids to compare, the names decide.</summary>
    private void Identify(string? frontierId, string? name)
    {
        if (string.IsNullOrEmpty(frontierId)) frontierId = null;
        if (string.IsNullOrEmpty(name)) name = null;

        var switched =
            frontierId is not null && FrontierId is not null ? !string.Equals(frontierId, FrontierId, StringComparison.OrdinalIgnoreCase)
            : name is not null && CommanderName is not null && !string.Equals(name, CommanderName, StringComparison.OrdinalIgnoreCase);
        if (switched)
        {
            FrontierId = null;
            CommanderName = null;
            Horizons = null;
            Odyssey = null;
            StarSystem = null;
            SystemAddress = null;
            StarPos = null;
        }

        FrontierId = frontierId ?? FrontierId;
        CommanderName = name ?? CommanderName;
    }

    internal static string? Str(JsonElement e, string prop)
        => e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    internal static long? Int64(JsonElement e, string prop)
        => e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;

    internal static bool? Bool(JsonElement e, string prop)
        => e.TryGetProperty(prop, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;

    internal static double[]? ReadStarPos(JsonElement e)
    {
        if (!e.TryGetProperty("StarPos", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        var pos = new double[3];
        var i = 0;
        foreach (var el in arr.EnumerateArray())
        {
            if (i > 2 || !el.TryGetDouble(out var d)) return null;
            pos[i++] = d;
        }
        return i == 3 ? pos : null;
    }
}
