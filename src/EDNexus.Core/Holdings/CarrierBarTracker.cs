using SignalThread.Elite.Journal;
using EDNexus.Core.State;

namespace EDNexus.Core.Holdings;

/// <summary>One on-foot material the carrier bar has for sale.</summary>
public sealed record BarItem(string Name, int Stock, long Price);

/// <summary>
/// What the commander's own carrier bar has for sale, from <c>FCMaterials</c> — written when the bar
/// is opened, so it is a snapshot as of <see cref="SeenAt"/>, not a live count.
/// </summary>
public sealed class CarrierBarTracker
{
    private sealed record Snapshot(IReadOnlyDictionary<string, BarItem> Stock, DateTimeOffset? SeenAt);

    private readonly CommanderState _state;
    private volatile Snapshot _snapshot = new(new Dictionary<string, BarItem>(), null);

    public CarrierBarTracker(JournalEventBus bus, CommanderState state)
    {
        _state = state;
        bus.Subscribe("FCMaterials", OnBar);
        _ = new CommanderSwitch(bus, () => _snapshot = new(new Dictionary<string, BarItem>(), null));
    }

    /// <summary>On-foot material symbol (e.g. "aerogel") → stock and price, for items in stock only.</summary>
    public IReadOnlyDictionary<string, BarItem> Stock => _snapshot.Stock;

    /// <summary>When the bar was last opened; null if it hasn't been this session.</summary>
    public DateTimeOffset? SeenAt => _snapshot.SeenAt;

    private void OnBar(JournalEntry e)
    {
        if (_state.CarrierId is not { } own || e.GetInt64("MarketID") != own) return;
        // The journal line can defer the list to FCMaterials.json, which arrives as its own event.
        if (!e.Raw.TryGetProperty("Items", out var items) || items.ValueKind != System.Text.Json.JsonValueKind.Array) return;

        var stock = new Dictionary<string, BarItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items.EnumerateArray())
        {
            var symbol = Symbol(item.TryGetProperty("Name", out var n) ? n.GetString() : null);
            var count = item.TryGetProperty("Stock", out var s) && s.TryGetInt32(out var c) ? c : 0;
            if (symbol.Length == 0 || count <= 0) continue;
            var name = item.TryGetProperty("Name_Localised", out var l) ? l.GetString() ?? symbol : symbol;
            var price = item.TryGetProperty("Price", out var p) && p.TryGetInt64(out var v) ? v : 0;
            stock[symbol] = new BarItem(name, count, price);
        }
        _snapshot = new Snapshot(stock, e.Timestamp);
    }

    /// <summary>"$aerogel_name;" → "aerogel", matching the Odyssey catalog's keys.</summary>
    private static string Symbol(string? raw)
    {
        var s = (raw ?? "").Trim().ToLowerInvariant();
        if (s.StartsWith('$')) s = s[1..];
        if (s.EndsWith(';')) s = s[..^1];
        if (s.EndsWith("_name")) s = s[..^5];
        return s;
    }
}
