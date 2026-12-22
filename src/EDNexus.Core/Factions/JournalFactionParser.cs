using System.Text.Json;
using SignalThread.Elite.Journal;
using SignalThread.Elite.EliteBgs;

namespace EDNexus.Core.Factions;

/// <summary>
/// Reads the factions an arrival event (<c>FSDJump</c>, <c>Location</c>, <c>CarrierJump</c>) lists for a
/// populated system: <c>Factions[]</c> with influence and states, <c>SystemFaction</c> (an object since
/// game 3.3, a bare string before), and <c>Conflicts[]</c>. Every field is optional; malformed entries
/// are skipped and nothing here throws.
/// </summary>
public static class JournalFactionParser
{
    /// <summary>
    /// The factions report in <paramref name="e"/>, or null when the event names no system. An event
    /// with no <c>Factions</c> (an unpopulated system) gives a report with an empty list.
    /// </summary>
    public static FactionReport? Parse(JournalEntry e)
    {
        if (e.GetString("StarSystem") is not { Length: > 0 } system) return null;
        var raw = e.Raw;

        string? controlling = null;
        if (raw.TryGetProperty("SystemFaction", out var sf))
        {
            controlling = sf.ValueKind switch
            {
                JsonValueKind.Object => Str(sf, "Name"),
                JsonValueKind.String => sf.GetString() is { Length: > 0 } s ? s : null,
                _ => null,
            };
        }

        var names = new List<string>();
        var influences = new List<double?>();
        var rest = new List<(string? Gov, string? Alleg, string? Happy, List<FactionStateEntry> A, List<FactionStateEntry> P, List<FactionStateEntry> R, double? Rep)>();
        foreach (var f in Array(raw, "Factions"))
        {
            if (Str(f, "Name") is not { } name) continue;
            names.Add(name);
            influences.Add(Num(f, "Influence"));
            var active = States(f, "ActiveStates");
            // Older journals carry only the single FactionState; use it when there is no ActiveStates list.
            if (active.Count == 0 && FactionStateEntry.Canonical(Str(f, "FactionState")) is { } legacy)
                active.Add(new FactionStateEntry(legacy));
            rest.Add((
                Str(f, "Government_Localised") ?? Str(f, "Government"),
                Str(f, "Allegiance_Localised") ?? Str(f, "Allegiance"),
                Happiness(f),
                active,
                States(f, "PendingStates"),
                States(f, "RecoveringStates"),
                Num(f, "MyReputation")));
        }

        var scaled = InfluenceScale.NormaliseSet(influences);
        var factions = new List<FactionStanding>(names.Count);
        for (var i = 0; i < names.Count; i++)
        {
            var r = rest[i];
            factions.Add(new FactionStanding(
                names[i], scaled[i], null, r.Gov, r.Alleg, r.Happy,
                r.A.AsReadOnly(), r.P.AsReadOnly(), r.R.AsReadOnly(),
                IsControlling: controlling is not null && string.Equals(names[i], controlling, StringComparison.OrdinalIgnoreCase),
                r.Rep, FactionDataSource.Journal));
        }

        var conflicts = new List<FactionConflictInfo>();
        foreach (var c in Array(raw, "Conflicts"))
        {
            if (FactionStateEntry.Canonical(Str(c, "WarType")) is not { } type) continue;
            if (!c.TryGetProperty("Faction1", out var f1) || Str(f1, "Name") is not { } n1) continue;
            if (!c.TryGetProperty("Faction2", out var f2) || Str(f2, "Name") is not { } n2) continue;
            conflicts.Add(new FactionConflictInfo(type, Str(c, "Status"), n1, Int(f1, "WonDays"), n2, Int(f2, "WonDays")));
        }

        return new FactionReport(
            system, e.GetInt64("SystemAddress"), e.Timestamp == default ? null : e.Timestamp, controlling,
            factions.AsReadOnly(), conflicts.AsReadOnly());
    }

    private static string? Happiness(JsonElement f)
    {
        if (Str(f, "Happiness_Localised") is { } localised) return localised;
        // The raw value is a "$Faction_HappinessBand2;" symbol: not something to show a commander.
        return Str(f, "Happiness") is { } raw && !raw.StartsWith('$') ? raw : null;
    }

    private static List<FactionStateEntry> States(JsonElement e, string prop)
    {
        var list = new List<FactionStateEntry>();
        foreach (var s in Array(e, prop))
        {
            var key = s.ValueKind switch
            {
                JsonValueKind.Object => FactionStateEntry.Canonical(Str(s, "State")),
                JsonValueKind.String => FactionStateEntry.Canonical(s.GetString()),
                _ => null,
            };
            if (key is not null && list.All(x => x.Key != key))
                list.Add(new FactionStateEntry(key, s.ValueKind == JsonValueKind.Object ? Int(s, "Trend") : null));
        }
        return list;
    }

    private static IEnumerable<JsonElement> Array(JsonElement e, string prop)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray()
            : Enumerable.Empty<JsonElement>();

    private static string? Str(JsonElement e, string prop)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String
           && v.GetString() is { Length: > 0 } s ? s : null;

    private static double? Num(JsonElement e, string prop)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number
           && v.TryGetDouble(out var d) ? d : null;

    private static int? Int(JsonElement e, string prop)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number
           && v.TryGetInt32(out var i) ? i : null;
}
