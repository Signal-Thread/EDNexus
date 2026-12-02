using System.Collections.Concurrent;
using System.Text.Json;
using EDNexus.Core.Journal;

namespace EDNexus.Core.Holdings;

/// <summary>
/// What the commander carries on foot, from the <c>Backpack</c> snapshot and <c>BackpackChange</c>
/// deltas. <c>CommanderState.OnFoot</c> keeps the combined total; this lets the Shopping list say how
/// much of it is on the person rather than in the ship locker.
/// </summary>
public sealed class BackpackTracker
{
    private readonly ConcurrentDictionary<string, int> _counts = new(StringComparer.OrdinalIgnoreCase);

    public BackpackTracker(JournalEventBus bus)
    {
        bus.Subscribe("Backpack", OnBackpack);
        bus.Subscribe("BackpackChange", OnChange);
    }

    /// <summary>How many of an on-foot material symbol are in the backpack.</summary>
    public int Count(string symbol) => _counts.TryGetValue(symbol, out var n) ? n : 0;

    private void OnBackpack(JournalEntry e)
    {
        string[] categories = { "Items", "Components", "Consumables", "Data" };
        // Like ShipLocker, the line can omit the arrays and defer to Backpack.json.
        if (!categories.Any(c => e.Raw.TryGetProperty(c, out var a) && a.ValueKind == JsonValueKind.Array)) return;

        _counts.Clear();
        foreach (var category in categories)
            if (e.Raw.TryGetProperty(category, out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var item in arr.EnumerateArray()) Add(item, +1);
    }

    private void OnChange(JournalEntry e)
    {
        if (e.Raw.TryGetProperty("Added", out var added) && added.ValueKind == JsonValueKind.Array)
            foreach (var item in added.EnumerateArray()) Add(item, +1);
        if (e.Raw.TryGetProperty("Removed", out var removed) && removed.ValueKind == JsonValueKind.Array)
            foreach (var item in removed.EnumerateArray()) Add(item, -1);
    }

    private void Add(JsonElement item, int sign)
    {
        var name = item.TryGetProperty("Name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
        var count = item.TryGetProperty("Count", out var c) && c.TryGetInt32(out var v) ? v : 0;
        if (string.IsNullOrEmpty(name) || count == 0) return;
        _counts.AddOrUpdate(name, Math.Max(0, sign * count), (_, old) => Math.Max(0, old + sign * count));
    }
}
