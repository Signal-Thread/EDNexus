using System.Text;
using System.Text.Json;

namespace EDNexus.Core.Ship;

/// <summary>
/// The on-disk form of one ship in <see cref="FleetLoadoutData"/>. Deliberately tolerant: every field
/// may be missing or hand-edited, and the cache drops a record it cannot use instead of throwing.
/// </summary>
public sealed class FleetShipRecord
{
    /// <summary>The game's per-commander ship id (<c>ShipID</c>).</summary>
    public long ShipId { get; set; }

    /// <summary>Journal ship symbol, lower-cased (e.g. <c>anaconda</c>).</summary>
    public string? ShipType { get; set; }

    /// <summary>The journal's <c>ShipType_Localised</c>, when it supplied one.</summary>
    public string? ShipTypeLocalised { get; set; }

    /// <summary>The commander's name for the ship; null when unnamed.</summary>
    public string? Name { get; set; }

    /// <summary>The ship's ident (e.g. <c>DE-19L</c>).</summary>
    public string? Ident { get; set; }

    /// <summary>Where the ship is stored, when known.</summary>
    public string? StarSystem { get; set; }

    /// <summary>The station it is stored at, when known.</summary>
    public string? StationName { get; set; }

    /// <summary>True when <c>StoredShips</c> last listed it as in transit.</summary>
    public bool InTransit { get; set; }

    /// <summary>When a shipyard transfer to <see cref="StationName"/> completes, if one was ordered.</summary>
    public DateTimeOffset? TransferArrives { get; set; }

    /// <summary>Journal time of the newest event that described the ship (name, place, type).</summary>
    public DateTimeOffset Updated { get; set; }

    /// <summary>Journal time of the cached <see cref="LoadoutJson"/>.</summary>
    public DateTimeOffset? LoadoutSeen { get; set; }

    /// <summary>The latest <c>Loadout</c> event for this ship, verbatim; null until it has been flown.</summary>
    public string? LoadoutJson { get; set; }
}

/// <summary>A ship that was sold (or vanished from <c>StoredShips</c>), and when.</summary>
public sealed class FleetRemovedRecord
{
    /// <summary>The ship id that went.</summary>
    public long ShipId { get; set; }

    /// <summary>Journal time of the removal; older events about the ship are ignored.</summary>
    public DateTimeOffset At { get; set; }
}

/// <summary>Everything remembered about one commander's fleet.</summary>
public sealed class FleetLoadoutData
{
    /// <summary>File format version.</summary>
    public int Version { get; set; } = 1;

    /// <summary>The ship the commander was last flying, if known.</summary>
    public long? CurrentShipId { get; set; }

    /// <summary>Journal time <see cref="CurrentShipId"/> was established.</summary>
    public DateTimeOffset CurrentSince { get; set; }

    /// <summary>Every ship known, with its cached loadout where one has been seen.</summary>
    public List<FleetShipRecord?>? Ships { get; set; }

    /// <summary>Ships sold or otherwise gone, so replaying older history cannot bring them back.</summary>
    public List<FleetRemovedRecord?>? Removed { get; set; }
}

/// <summary>
/// Loads and saves <see cref="FleetLoadoutData"/> as one JSON file per commander
/// (<c>fleet.&lt;commander&gt;.json</c>) in a folder; the app uses the one that holds
/// <c>settings.json</c>. Never throws: a missing or unreadable file reads as empty, and a file that
/// cannot be parsed is moved aside rather than overwritten.
/// </summary>
public sealed class FleetLoadoutStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private readonly string _directory;
    private readonly object _gate = new();

    /// <param name="directory">The folder the per-commander files live in.</param>
    public FleetLoadoutStore(string directory) => _directory = directory;

    /// <summary>Where <paramref name="commander"/>'s fleet lives (the file may not exist yet).</summary>
    public string PathFor(string commander)
    {
        var sb = new StringBuilder();
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        foreach (var ch in commander.Trim().ToLowerInvariant())
            sb.Append(Array.IndexOf(invalid, ch) >= 0 || char.IsWhiteSpace(ch) ? '_' : ch);
        return System.IO.Path.Combine(_directory, $"fleet.{sb}.json");
    }

    /// <summary>The saved fleet for <paramref name="commander"/>; empty when none or unreadable.</summary>
    public FleetLoadoutData Load(string commander)
    {
        if (string.IsNullOrWhiteSpace(commander)) return new();
        var path = PathFor(commander);
        lock (_gate)
        {
            try
            {
                if (!File.Exists(path)) return new();
                var parsed = JsonSerializer.Deserialize<FleetLoadoutData>(File.ReadAllText(path));
                if (parsed is not null) return parsed;
                Quarantine(path);
            }
            catch (JsonException)
            {
                Quarantine(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Locked right now; leave it alone and start empty (the history sweep refills it).
            }
            return new();
        }
    }

    /// <summary>Writes the data atomically (temp file, then swap). Returns false instead of throwing.</summary>
    public bool TrySave(string commander, FleetLoadoutData data)
    {
        if (string.IsNullOrWhiteSpace(commander)) return false;
        var path = PathFor(commander);
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(_directory);
                var tmp = path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(data, Options));
                File.Move(tmp, path, overwrite: true);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    private static void Quarantine(string path)
    {
        try { File.Move(path, $"{path}.corrupt-{DateTime.UtcNow:yyyyMMddTHHmmssfff}"); }
        catch { }
    }
}
