using System.Collections.Concurrent;
using EDNexus.Core.Engineering;
using EDNexus.Core.State;

namespace EDNexus.Core.RamTah;

/// <summary>
/// The pure rules behind the Ram Tah helper: which missions count as Ram Tah's, how a journal item
/// symbol is normalised, and how many of an item the commander holds. Kept apart from the tracker so
/// they can be tested without a bus. See <c>Data/SOURCES.md</c> for where each rule comes from.
/// </summary>
public static class RamTahRules
{
    private const string EngineerName = "Ram Tah";
    private const string NameKey = "ramtah";

    /// <summary>
    /// Whether a mission is one of Ram Tah's. A mission counts when its symbol, localised name or
    /// issuing faction names Ram Tah, or when it was accepted at (or is handed in at) Ram Tah's base as
    /// the engineering catalogue lists it. The journal has no dedicated flag, so this is best effort.
    /// </summary>
    public static bool IsRamTahMission(
        string? name, string? localisedName, string? faction,
        string? acceptedAtStation, string? acceptedInSystem,
        string? destinationStation, string? destinationSystem)
    {
        if (Key(name).Contains(NameKey, StringComparison.Ordinal)
            || Key(localisedName).Contains(NameKey, StringComparison.Ordinal)
            || Key(faction).Contains(NameKey, StringComparison.Ordinal))
            return true;

        return IsRamTahBase(acceptedAtStation, acceptedInSystem) || IsRamTahBase(destinationStation, destinationSystem);
    }

    /// <summary>
    /// True when <paramref name="station"/> is Ram Tah's base. The system is checked too when it is
    /// known, so a same-named station elsewhere does not match.
    /// </summary>
    public static bool IsRamTahBase(string? station, string? system)
    {
        if (string.IsNullOrWhiteSpace(station)) return false;
        if (EngineeringCatalog.Default.EngineerByName(EngineerName) is not { } engineer) return false;
        if (string.IsNullOrWhiteSpace(engineer.Base)
            || !string.Equals(station.Trim(), engineer.Base, StringComparison.OrdinalIgnoreCase)) return false;
        return string.IsNullOrWhiteSpace(system) || string.IsNullOrWhiteSpace(engineer.System)
               || string.Equals(system.Trim(), engineer.System, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Normalise a journal item symbol: <c>$AncientRelic_Name;</c> becomes <c>ancientrelic</c>. A plain
    /// symbol is lower-cased. Returns an empty string for null or blank input.
    /// </summary>
    public static string NormaliseSymbol(string? symbol)
    {
        if (string.IsNullOrWhiteSpace(symbol)) return "";
        var s = symbol.Trim();
        if (s.StartsWith('$')) s = s[1..];
        if (s.EndsWith(';')) s = s[..^1];
        if (s.EndsWith("_name", StringComparison.OrdinalIgnoreCase)) s = s[..^5];
        return s.Trim().ToLowerInvariant();
    }

    /// <summary>A comparison key: lower-case letters and digits only, so "Ancient Relic" and "ancientrelic" agree.</summary>
    public static string Key(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        Span<char> buffer = text.Length <= 256 ? stackalloc char[text.Length] : new char[text.Length];
        var n = 0;
        foreach (var c in text)
            if (char.IsLetterOrDigit(c)) buffer[n++] = char.ToLowerInvariant(c);
        return new string(buffer[..n]);
    }

    /// <summary>True for the Guardian obelisk data materials, as the engineering catalogue lists them.</summary>
    public static bool IsObeliskData(string? symbol)
    {
        var s = NormaliseSymbol(symbol);
        return s.StartsWith("ancient", StringComparison.Ordinal)
               && EngineeringCatalog.Default.Material(s) is { } m
               && string.Equals(m.Category, "Encoded", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// How many of an item the commander holds and where. Materials and the ship locker are keyed by
    /// symbol; the cargo hold is keyed by display name (or symbol when the game gave no localised name),
    /// so cargo is matched on either. The first inventory holding any wins; counts are not added across
    /// inventories, since one item lives in exactly one of them.
    /// </summary>
    public static (int Held, RamTahItemSource Source) Held(CommanderState state, string? symbol, string? displayName)
    {
        var sym = NormaliseSymbol(symbol);
        var symKey = Key(sym);
        var nameKey = Key(displayName);
        if (symKey.Length == 0 && nameKey.Length == 0) return (0, RamTahItemSource.None);

        if (symKey.Length > 0)
        {
            var materials = Count(symKey, state.Materials.Raw, state.Materials.Manufactured, state.Materials.Encoded);
            if (materials > 0) return (materials, RamTahItemSource.Materials);
        }

        var cargo = 0;
        foreach (var (key, count) in state.Cargo)
        {
            var k = Key(key);
            if (k.Length > 0 && (k == symKey || k == nameKey)) cargo += Math.Max(0, count);
        }
        if (cargo > 0) return (cargo, RamTahItemSource.Cargo);

        if (symKey.Length > 0)
        {
            var locker = Count(symKey, state.OnFoot.Items, state.OnFoot.Components, state.OnFoot.Data, state.OnFoot.Consumables);
            if (locker > 0) return (locker, RamTahItemSource.ShipLocker);
        }

        return (0, RamTahItemSource.None);
    }

    /// <summary>A readable name for a material symbol from the engineering catalogue, or null.</summary>
    public static string? MaterialName(string? symbol)
        => EngineeringCatalog.Default.Material(NormaliseSymbol(symbol))?.Name;

    /// <summary>
    /// The Guardian items held right now: every obelisk data material in the catalogue (held or not, so
    /// the commander sees what they are short of) and any cargo whose name marks it as an ancient artefact.
    /// </summary>
    public static IReadOnlyList<GuardianHolding> Holdings(CommanderState state)
    {
        var list = new List<GuardianHolding>();
        foreach (var m in EngineeringCatalog.Default.Materials)
        {
            if (!IsObeliskData(m.Symbol)) continue;
            var held = Count(Key(m.Symbol), state.Materials.Encoded);
            list.Add(new GuardianHolding(NormaliseSymbol(m.Symbol), m.Name, held, held > 0 ? RamTahItemSource.Materials : RamTahItemSource.None));
        }

        foreach (var (key, count) in state.Cargo)
        {
            if (count <= 0 || !Key(key).StartsWith("ancient", StringComparison.Ordinal)) continue;
            list.Add(new GuardianHolding(Key(key), key, count, RamTahItemSource.Cargo));
        }

        return list.OrderBy(h => h.Source == RamTahItemSource.Cargo).ThenBy(h => h.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static int Count(string symKey, params ConcurrentDictionary<string, int>[] buckets)
    {
        var total = 0;
        foreach (var bucket in buckets)
            foreach (var (key, count) in bucket)
                if (Key(key) == symKey) total += Math.Max(0, count);
        return total;
    }
}
