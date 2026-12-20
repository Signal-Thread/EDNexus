using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using StarCitizen.GameLog;
using StarCitizen.Telemetry;

namespace EDNexus.App.ViewModels;

/// <summary>One weapon as a tile on the Combat card's loadout diagram.</summary>
/// <param name="Label">Short name without the maker, e.g. "Laser Repeater".</param>
/// <param name="Size">Size badge, e.g. "S3"; "" when the name carries none.</param>
/// <param name="IsReady">Ready to fire: drawn green.</param>
/// <param name="IsPowered">Powered but not ready (safety, cooling...): drawn amber.</param>
/// <param name="IsOff">No power: drawn dim.</param>
/// <param name="InGroup">Part of the active weapon group: solid outline; otherwise faded.</param>
/// <param name="Tip">Tooltip and accessible name: full name and state.</param>
public sealed record ScHardpoint(string Label, string Size, bool IsReady, bool IsPowered, bool IsOff, bool InGroup, string Tip)
{
    /// <summary>One detail line: "S3 Laser Repeater (Klaus &amp; Werner) · ready · in group".</summary>
    public string Detail => Tip.Replace(": ", " · ", StringComparison.Ordinal).Replace(", ", " · ", StringComparison.Ordinal)
        .Replace("in the active group", "in group", StringComparison.Ordinal).Replace("not in the active group", "not in group", StringComparison.Ordinal);
}

// The Combat card's loadout diagram: every gun and missile rack the telemetry reports as a tile coloured by its
// state, and the countermeasure counts as pips. The telemetry has no ammunition or missile counts, only each
// weapon's power / ready / group state and the decoy and noise charges.
public sealed partial class StarCitizenViewModel
{
    /// <summary>Most pips drawn for one countermeasure; the number beside them is always exact.</summary>
    internal const int MaxPips = 24;

    private static readonly Regex SizeBadge = new(@"\s+(S\d{1,2})\b", RegexOptions.CultureInvariant);
    private static readonly Regex Maker = new(@"\s*\([^)]*\)\s*$", RegexOptions.CultureInvariant);
    private string _gunsKey = "", _missilesKey = "", _decoyKey = "", _noiseKey = "";

    /// <summary>Guns (everything that is not a missile, torpedo or rocket rack), in the order the game lists them.</summary>
    public ObservableCollection<ScHardpoint> Guns { get; } = new();
    /// <summary>Missile, torpedo and rocket racks, when the telemetry lists them among the weapons.</summary>
    public ObservableCollection<ScHardpoint> Missiles { get; } = new();
    /// <summary>One entry per decoy charge left, capped at <see cref="MaxPips"/>.</summary>
    public ObservableCollection<int> DecoyPips { get; } = new();
    /// <summary>One entry per noise charge left, capped at <see cref="MaxPips"/>.</summary>
    public ObservableCollection<int> NoisePips { get; } = new();

    /// <summary>"Stock loadout: 4 guns · 8 missiles" from the wiki; "" without specs.</summary>
    [ObservableProperty] private string _stockLoadout = "";
    [ObservableProperty] private bool _hasLoadout;
    [ObservableProperty] private bool _hasGuns;
    [ObservableProperty] private bool _hasMissiles;
    [ObservableProperty] private bool _hasCountermeasureCounts;
    [ObservableProperty] private string _decoyCount = "—";
    [ObservableProperty] private string _noiseCount = "—";
    [ObservableProperty] private bool _decoysLow;
    [ObservableProperty] private bool _noiseLow;

    /// <summary>Per refresh: fill the loadout diagram from the latest snapshot.</summary>
    private void ShowLoadout(ScTelemetrySnapshot? snap)
    {
        var w = snap?.Weapons;
        var tiles = w?.Items.Select(Hardpoint).ToList() ?? [];
        var guns = tiles.Where(t => !t.Missile).Select(t => t.Tile).ToList();
        var missiles = tiles.Where(t => t.Missile).Select(t => t.Tile).ToList();
        Sync(Guns, guns, ref _gunsKey);
        Sync(Missiles, missiles, ref _missilesKey);
        HasGuns = guns.Count > 0;
        HasMissiles = missiles.Count > 0;

        var low = _alerts.Thresholds.Countermeasures;
        DecoyCount = w?.Decoys is { } d ? d.ToString(Inv) : "—";
        NoiseCount = w?.Noise is { } n ? n.ToString(Inv) : "—";
        DecoysLow = w?.Decoys is { } dl && dl <= low;
        NoiseLow = w?.Noise is { } nl && nl <= low;
        Sync(DecoyPips, Pips(w?.Decoys), ref _decoyKey);
        Sync(NoisePips, Pips(w?.Noise), ref _noiseKey);
        HasCountermeasureCounts = w?.Decoys is not null || w?.Noise is not null;
        HasLoadout = HasGuns || HasMissiles || HasCountermeasureCounts;

        var specs = snap?.Vehicle is { } v && string.Equals(_specsFor, SpecLookupKey(v.ClassName, null), StringComparison.Ordinal) ? _specs : null;
        var stock = new List<string>(2);
        if (specs?.GunCount is > 0 and var g) stock.Add($"{g.ToString(Inv)} gun{(g == 1 ? "" : "s")}");
        if (specs?.MissileCount is > 0 and var m) stock.Add($"{m.ToString(Inv)} missile{(m == 1 ? "" : "s")}");
        StockLoadout = stock.Count > 0 ? "Stock loadout: " + string.Join(" · ", stock) : "";
    }

    /// <summary>A weapon as a tile, and whether it is a missile, torpedo or rocket rack.</summary>
    internal static (ScHardpoint Tile, bool Missile) Hardpoint(ScWeapon w)
    {
        var full = ScNames.Weapon(w.Name);
        if (full.Length == 0) full = w.Name;
        var shortName = Maker.Replace(full, "");
        var size = SizeBadge.Match(shortName) is { Success: true } m ? m.Groups[1].Value : "";
        var label = size.Length > 0 ? SizeBadge.Replace(shortName, "").Trim() : shortName.Trim();
        var state = w.Ready ? "ready" : w.Powered ? "powered, not ready" : "off";
        var group = w.InPreset ? "in the active group" : "not in the active group";
        var tile = new ScHardpoint(label, size, w.Ready, w.Powered && !w.Ready, !w.Powered, w.InPreset, $"{full}: {state}, {group}");
        return (tile, IsMissile(w.Name) || IsMissile(full));
    }

    private static bool IsMissile(string name) =>
        name.Contains("missile", StringComparison.OrdinalIgnoreCase)
        || name.Contains("torpedo", StringComparison.OrdinalIgnoreCase)
        || name.Contains("rocket", StringComparison.OrdinalIgnoreCase);

    private static List<int> Pips(uint? count) =>
        count is { } c ? Enumerable.Range(0, (int)Math.Min(c, MaxPips)).ToList() : [];
}
