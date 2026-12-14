using System.Collections.Concurrent;
using System.Globalization;
using EDNexus.Core.Odyssey;
using EDNexus.Core.State;

namespace EDNexus.Core.Materials;

/// <summary>
/// The on-foot (Odyssey) counterpart of <see cref="MaterialInventory"/>: what the commander holds in
/// the ship locker and backpack, one game category at a time, joined to the Odyssey catalog for a
/// display name and where each one is found.
/// </summary>
/// <remarks>
/// Pure projection over <see cref="CommanderState.OnFoot"/>. Unlike ship materials there are no
/// grades or caps, and the catalog covers only the engineering-relevant goods, so only what is
/// actually held is listed.
/// </remarks>
public static class OnFootMaterialInventory
{
    /// <summary>The four ship-locker categories, in the order the game presents them.</summary>
    public static readonly IReadOnlyList<string> Categories = new[] { "Components", "Items", "Data", "Consumables" };

    /// <summary>Everything held in <paramref name="category"/>, most-held first, then by name.</summary>
    public static IReadOnlyList<OnFootStock> Category(CommanderState state, string category)
    {
        var catalog = OdysseyCatalog.Default;
        return Bucket(state, category)
            .Where(kv => kv.Value > 0)
            .Select(kv =>
            {
                var info = catalog.Material(kv.Key);
                var name = info?.Name
                    ?? state.OnFoot.Names.GetValueOrDefault(kv.Key)
                    ?? Prettify(kv.Key);
                return new OnFootStock(kv.Key, name, kv.Value, info?.Source);
            })
            .OrderByDescending(s => s.Held)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Total units held in <paramref name="category"/>.</summary>
    public static int Total(CommanderState state, string category) => Bucket(state, category).Values.Sum();

    private static ConcurrentDictionary<string, int> Bucket(CommanderState state, string category)
        => category.ToLowerInvariant() switch
        {
            "components" or "component" => state.OnFoot.Components,
            "items" or "item" or "goods" => state.OnFoot.Items,
            "data" => state.OnFoot.Data,
            "consumables" or "consumable" => state.OnFoot.Consumables,
            _ => throw new ArgumentOutOfRangeException(nameof(category), category, "Unknown on-foot category."),
        };

    /// <summary>Last resort for a symbol neither the catalog nor the journal named: "chemicalsample" → "Chemicalsample".</summary>
    private static string Prettify(string symbol)
        => symbol.Length == 0 ? symbol : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(symbol.Replace('_', ' '));
}

/// <summary>One on-foot material the commander holds.</summary>
/// <param name="Symbol">Raw journal symbol.</param>
/// <param name="Name">Display name: catalog name, else the journal's localised name, else the symbol.</param>
/// <param name="Held">Units held across ship locker and backpack.</param>
/// <param name="Source">Where it is found, when the Odyssey catalog knows; otherwise null.</param>
public sealed record OnFootStock(string Symbol, string Name, int Held, string? Source);
