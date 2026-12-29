using System.Text.Json;
using EDNexus.Core.State;
using SignalThread.Elite.Journal;

namespace EDNexus.Core.Ship;

/// <summary>Why the docked ship's ammunition needs a look.</summary>
/// <param name="IsLow">True when the last count is low or empty; false when it was fine but the weapons have been out since.</param>
/// <param name="Detail">What is low, e.g. "missiles 3 of 60, multi-cannons empty". Empty when not <paramref name="IsLow"/>.</param>
/// <param name="CanRestock">Whether the station sells ammunition.</param>
public sealed record AmmoWarning(bool IsLow, string Detail, bool CanRestock);

/// <summary>
/// Warns when the ship docks with little or no ammunition. The game reports the rounds left only in
/// <c>Loadout</c>, which it writes when the game loads, on boarding, when a fighter or SRV docks and in
/// outfitting, but not when the ship docks, and it never reports a shot. So there are two warnings: the last
/// count was low, or it was fine and the weapons have been out since (a kill, or hardpoints deployed).
/// <c>BuyAmmo</c> doesn't say what was bought; it is taken as a full restock until the next <c>Loadout</c>.
/// </summary>
public sealed class AmmoTracker
{
    /// <summary>A module holding this share of a full load or less is low. Restocking is cheap, so it warns early.</summary>
    public const double LowFraction = 0.5;

    // Loads up to this size are given as a count ("3 of 60"), larger ones as a percentage.
    private const int LargestCount = 150;

    private sealed record Stock(string Name, bool IsWeapon, int Left, int? Full)
    {
        public bool IsLow => Left == 0 || (Full is int full && Left <= full * LowFraction);
    }

    private readonly object _gate = new();
    private IReadOnlyList<Stock> _stocks = Array.Empty<Stock>();
    private bool _killed;
    private bool _weaponsOut;
    private bool _docked;
    private bool _canRestock;
    private int _announced;   // this visit: 0 nothing, 1 a check, 2 low
    private volatile AmmoWarning? _warning;

    public AmmoTracker(JournalEventBus bus)
    {
        bus.Subscribe("Loadout", OnLoadout);
        bus.Subscribe("Status", OnStatus);
        bus.Subscribe("Bounty", OnKill);
        bus.Subscribe("FactionKillBond", OnKill);
        bus.Subscribe("PVPKill", OnKill);
        bus.Subscribe("BuyAmmo", OnBuyAmmo);
        bus.Subscribe("ShipyardSwap", Forget);
        bus.Subscribe("Died", Forget);
        bus.Subscribe("LoadGame", OnLoadGame);
        bus.Subscribe("Docked", OnDocked);
        bus.Subscribe("Location", OnLocation);
        bus.Subscribe("CarrierJump", OnLocation);
        bus.Subscribe("Undocked", OnUndocked);
    }

    /// <summary>The warning that holds now; null when not docked or when there is nothing to say.</summary>
    public AmmoWarning? Warning => _warning;

    /// <summary>A warning appeared or got worse during this visit. Never raised for events replayed at startup.</summary>
    public event Action<AmmoWarning>? WarningRaised;

    private void OnLoadout(JournalEntry e)
    {
        if (!e.Raw.TryGetProperty("Modules", out var modules) || modules.ValueKind != JsonValueKind.Array) return;
        var stocks = new List<Stock>();
        foreach (var m in modules.EnumerateArray())
            if (m.ValueKind == JsonValueKind.Object && Read(m) is { } stock) stocks.Add(stock);

        Update(e, () =>
        {
            _stocks = stocks;
            _killed = _weaponsOut = false;
        });
    }

    /// <summary>A hardpoint's ammunition, or null for anything without (cabins also report <c>AmmoInClip</c>).</summary>
    private static Stock? Read(JsonElement m)
    {
        if (Text(m, "Item") is not { } item || !item.StartsWith("hpt_", StringComparison.OrdinalIgnoreCase)) return null;
        var clip = Number(m, "AmmoInClip");
        var hopper = Number(m, "AmmoInHopper");
        if (clip is null && hopper is null) return null;

        var stock = AmmoCatalog.Lookup(item);
        double? fullClip = stock?.Clip, fullHopper = stock?.Hopper;
        if (m.TryGetProperty("Engineering", out var eng) && eng.ValueKind == JsonValueKind.Object
            && eng.TryGetProperty("Modifiers", out var mods) && mods.ValueKind == JsonValueKind.Array)
        {
            foreach (var mod in mods.EnumerateArray())
            {
                if (mod.ValueKind != JsonValueKind.Object) continue;
                if (Text(mod, "Label") == "AmmoClipSize") fullClip = Number(mod, "Value") ?? fullClip;
                else if (Text(mod, "Label") == "AmmoMaximum") fullHopper = Number(mod, "Value") ?? fullHopper;
            }
        }

        var isUtility = Text(m, "Slot")?.StartsWith("Tiny", StringComparison.OrdinalIgnoreCase) == true;
        return new Stock(AmmoCatalog.NameOf(item), !isUtility, (int)((clip ?? 0) + (hopper ?? 0)),
            fullClip + fullHopper is double full and > 0 ? (int)Math.Round(full) : null);
    }

    private static string? Text(JsonElement o, string name)
        => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double? Number(JsonElement o, string name)
        => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : null;

    private void OnStatus(JournalEntry e)
    {
        if (e.GetInt64("Flags") is long flags && ShipStatusFlags.WeaponsOut(flags)) lock (_gate) _weaponsOut = true;
    }

    private void OnKill(JournalEntry e)
    {
        lock (_gate) _killed = true;
    }

    private void OnBuyAmmo(JournalEntry e) => Update(e, () =>
    {
        _stocks = _stocks.Select(s => s with { Left = s.Full ?? Math.Max(1, s.Left) }).ToList();
        _killed = _weaponsOut = false;
        _announced = 0;
    });

    private void Forget(JournalEntry e) => Update(e, ForgetShip);

    private void ForgetShip()
    {
        _stocks = Array.Empty<Stock>();
        _killed = _weaponsOut = false;
        _announced = 0;
    }

    private void OnLoadGame(JournalEntry e) => Update(e, () =>
    {
        ForgetShip();
        _docked = false;
    });

    private void OnDocked(JournalEntry e)
    {
        // A taxi or a friend's ship docking says nothing about the commander's own.
        if (e.GetBool("Taxi") == true || e.GetBool("Multicrew") == true) return;
        Update(e, () => Dock(e));
    }

    private void OnLocation(JournalEntry e)
    {
        if (e.GetBool("Docked") == true) OnDocked(e);
        else OnUndocked(e);
    }

    private void Dock(JournalEntry e)
    {
        _docked = true;
        // No service list: assume it can, so the warning isn't lost.
        _canRestock = !e.Raw.TryGetProperty("StationServices", out var services) || services.ValueKind != JsonValueKind.Array
            || services.EnumerateArray().Any(s => s.ValueKind == JsonValueKind.String && s.GetString() == "rearm");
    }

    private void OnUndocked(JournalEntry e) => Update(e, () =>
    {
        // Deployed hardpoints alone are weak evidence: say it at one station that restocks, not at every one after.
        if (_docked && _canRestock) _weaponsOut = false;
        _docked = false;
        _announced = 0;
    });

    private void Update(JournalEntry e, Action change)
    {
        AmmoWarning? raise = null;
        lock (_gate)
        {
            change();
            var warning = _docked ? Judge() : null;
            _warning = warning;
            var level = warning is null ? 0 : warning.IsLow ? 2 : 1;
            if (level > _announced)
            {
                _announced = level;
                if (!e.IsHistorical) raise = warning;
            }
        }
        if (raise is not null) WarningRaised?.Invoke(raise);
    }

    private AmmoWarning? Judge()
    {
        var low = _stocks.GroupBy(s => s.Name).Where(g => g.Any(s => s.IsLow)).Select(Describe).ToList();
        if (low.Count > 0) return new AmmoWarning(true, string.Join(", ", low), _canRestock);
        return _canRestock && (_killed || _weaponsOut) && _stocks.Any(s => s.IsWeapon)
            ? new AmmoWarning(false, "", true)
            : null;
    }

    private static string Describe(IGrouping<string, Stock> group)
    {
        var left = group.Sum(s => s.Left);
        if (left == 0) return $"{group.Key} empty";
        // An empty launcher of unknown size beside a loaded one: no total to measure against.
        if (group.Any(s => s.Full is null)) return $"{group.Key} low";
        var full = group.Sum(s => s.Full!.Value);
        return full <= LargestCount ? $"{group.Key} {left} of {full}" : $"{group.Key} at {Math.Round(100.0 * left / full):0}%";
    }
}
