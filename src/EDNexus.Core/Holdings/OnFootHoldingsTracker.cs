using System.Text.Json;
using EDNexus.Core.State;
using SignalThread.Elite.Journal;

namespace EDNexus.Core.Holdings;

/// <summary>
/// On-foot materials split by where they are: the ship locker (<c>ShipLocker</c> snapshots) and the
/// backpack (<c>Backpack</c> snapshots plus <c>BackpackChange</c> deltas). Kept apart because
/// <c>CommanderState.OnFoot</c> mixes them in an order-dependent way; this only feeds the Shopping
/// list's "where" line and never changes held counts.
/// </summary>
public sealed class OnFootHoldingsTracker
{
    private static readonly string[] Categories = { "Items", "Components", "Consumables", "Data" };

    private readonly object _gate = new();
    private IReadOnlyDictionary<string, int> _locker = Empty();
    private IReadOnlyDictionary<string, int> _backpack = Empty();

    public OnFootHoldingsTracker(JournalEventBus bus)
    {
        bus.Subscribe("ShipLocker", e => Snapshot(e, ref _locker));
        bus.Subscribe("Backpack", e => Snapshot(e, ref _backpack));
        bus.Subscribe("BackpackChange", OnChange);
        _ = new CommanderSwitch(bus, () => { lock (_gate) { _locker = Empty(); _backpack = Empty(); } });
    }

    /// <summary>How many of an on-foot material symbol are in the ship locker.</summary>
    public int Locker(string symbol) => _locker.TryGetValue(symbol, out var n) ? n : 0;

    /// <summary>How many of an on-foot material symbol are in the backpack.</summary>
    public int Backpack(string symbol) => _backpack.TryGetValue(symbol, out var n) ? n : 0;

    private void Snapshot(JournalEntry e, ref IReadOnlyDictionary<string, int> target)
    {
        // The journal line can omit the arrays and defer to ShipLocker.json / Backpack.json.
        if (!Categories.Any(c => e.Raw.TryGetProperty(c, out var a) && a.ValueKind == JsonValueKind.Array)) return;

        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var category in Categories)
            if (e.Raw.TryGetProperty(category, out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var item in arr.EnumerateArray()) Add(counts, item, +1);
        lock (_gate) target = counts;
    }

    private void OnChange(JournalEntry e)
    {
        lock (_gate)
        {
            var counts = new Dictionary<string, int>(_backpack, StringComparer.OrdinalIgnoreCase);
            if (e.Raw.TryGetProperty("Added", out var added) && added.ValueKind == JsonValueKind.Array)
                foreach (var item in added.EnumerateArray()) Add(counts, item, +1);
            if (e.Raw.TryGetProperty("Removed", out var removed) && removed.ValueKind == JsonValueKind.Array)
                foreach (var item in removed.EnumerateArray()) Add(counts, item, -1);
            _backpack = counts;
        }
    }

    private static void Add(Dictionary<string, int> counts, JsonElement item, int sign)
    {
        var name = item.TryGetProperty("Name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
        var count = item.TryGetProperty("Count", out var c) && c.TryGetInt32(out var v) ? v : 0;
        if (string.IsNullOrEmpty(name) || count == 0) return;
        counts[name] = Math.Max(0, (counts.TryGetValue(name, out var old) ? old : 0) + sign * count);
    }

    private static IReadOnlyDictionary<string, int> Empty() => new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
}
