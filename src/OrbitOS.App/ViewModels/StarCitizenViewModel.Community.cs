using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StarCitizen.Community.Uex;
using StarCitizen.Community.Wiki;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.ViewModels;

/// <summary>
/// The combat card (warning lights, weapons, countermeasures, assists) and the two cards fed by community
/// data: ship specs from the Star Citizen Wiki API (looked up when the ship changes) and trade routes from
/// UEX Corp (only when the player asks; see StarCitizenViewModel.Trade.cs). Both lookups are off when <c>UseCommunityData</c> is off, which is the
/// default. The spec lookup sends only the ship class name; the price lookup sends nothing about the player
/// (whole lists are downloaded and the planning runs here).
/// </summary>
public sealed partial class StarCitizenViewModel
{
    private static readonly Lazy<ScWikiClient> Wiki = new(() => new ScWikiClient(
        options: new ScWikiClientOptions { UserAgent = OrbitOSApp.Identity.UserAgent("Wiki") }));
    private static readonly Lazy<UexClient> Uex = new(() => new UexClient(Environment.GetEnvironmentVariable("UEX_API_TOKEN"),
        options: new UexClientOptions { UserAgent = OrbitOSApp.Identity.UserAgent("Uex") }));

    private string? _specsFor;
    private ScShipSpecs? _specs;
    private string _combatKey = "", _specKey = "";

    // --- combat
    [ObservableProperty] private bool _hasCombat;
    [ObservableProperty] private string _weaponGroup = "—";
    [ObservableProperty] private string _countermeasures = "—";
    [ObservableProperty] private string _assists = "—";
    /// <summary>Warning lights that are lit, when the ship sent no full warning panel.</summary>
    public ObservableCollection<string> CombatLines { get; } = new();

    // --- ship specs
    [ObservableProperty] private string _specsStatus = "Board a ship to see its specs.";
    /// <summary>"Label: value" lines from the Wiki.</summary>
    public ObservableCollection<string> SpecLines { get; } = new();

    private void ShowCombatAndCommunity(ScTelemetrySnapshot? snap)
    {
        var v = snap?.Vehicle;
        FollowActivity(ActivityOf(snap));
        HasCombat = v is not null;
        var lines = new List<string>();
        if (v is not null)
        {
            // Lit warning lights, only when the ship sent no full panel (the Flight card draws that one).
            if (v.Annunciators is null)
                foreach (var (name, w) in v.Warnings.OrderByDescending(kv => kv.Value >= ScWarning.MajorFlashing).ThenBy(kv => kv.Key, StringComparer.Ordinal))
                    lines.Add($"{(w >= ScWarning.MajorFlashing ? "▲" : "△")} {name} {(w is ScWarning.MajorFlashing or ScWarning.MinorFlashing ? "flashing" : "on")}");
            Assists = v.ActiveAssists.Count > 0 ? string.Join(", ", v.ActiveAssists) : "none";
        }
        else Assists = "—";
        if (snap?.Weapons is { } wp)
        {
            WeaponGroup = wp.Preset;
            Countermeasures = $"{Count(wp.Decoys)} decoys · {Count(wp.Noise)} noise";
            // Each weapon is drawn as a tile on the loadout diagram (StarCitizenViewModel.Loadout.cs).
        }
        else { WeaponGroup = "—"; Countermeasures = "—"; }
        SyncLines(CombatLines, lines, ref _combatKey);

        var ship = SpecLookupKey(v?.ClassName, _session.CurrentShip);
        if (ship != _specsFor)
        {
            _specsFor = ship;
            _specs = null;
            SyncLines(SpecLines, [], ref _specKey);
            if (ship is null) SpecsStatus = "Board a ship to see its specs.";
            else if (!_settings().UseCommunityData) SpecsStatus = "Online lookups are off in Settings.";
            else if (_runningDev) SpecsStatus = "Developer mode: no lookups.";
            else LookUpSpecsAsync(ship).Forget("Star Citizen: ship specs");
        }
        FollowTrade(snap);
    }

    /// <summary>
    /// The only thing a spec lookup sends to the Wiki: a ship class name (telemetry's, else the Game.log's
    /// piloted ship class), never the vehicle's display name, which the player may have chosen. Null: no
    /// lookup. Star Citizen Developer Terms: only static identifiers leave the PC (#384).
    /// </summary>
    internal static string? SpecLookupKey(string? telemetryClassName, string? logShipClass) =>
        !string.IsNullOrWhiteSpace(telemetryClassName) ? telemetryClassName.Trim()
        : !string.IsNullOrWhiteSpace(logShipClass) ? logShipClass.Trim()
        : null;

    private static string Count(uint? n) => n?.ToString(CultureInfo.InvariantCulture) ?? "?";

    private async Task LookUpSpecsAsync(string ship)
    {
        SpecsStatus = "Looking up " + ship + "…";
        var specs = await Wiki.Value.GetVehicleAsync(ship).ConfigureAwait(true);
        if (_specsFor != ship) return; // the player changed ships meanwhile
        _specs = specs;
        if (specs is null) { SpecsStatus = "No specs found for " + ship + " (or the Wiki is unreachable)."; return; }
        SpecsStatus = $"{specs.Manufacturer} {specs.Name}".Trim() + (specs.GameVersion is { } gv ? $" · data for {gv}" : "");
        var lines = new List<string>();
        void Add(string label, string? value) { if (!string.IsNullOrWhiteSpace(value)) lines.Add($"{label}: {value}"); }
        string? N(double? d, string unit = "") => d is { } x ? x.ToString("N0", CultureInfo.InvariantCulture) + unit : null;
        Add("Role", specs.Role ?? specs.Focus ?? specs.Career);
        Add("Size", specs.Size);
        Add("Crew", specs.CrewMin is { } cmin ? specs.CrewMax is { } cmax && cmax != cmin ? $"{cmin}–{cmax}" : $"{cmin}" : null);
        Add("Cargo", N(specs.CargoScu, " SCU"));
        Add("SCM / max", specs.ScmSpeed is not null || specs.MaxSpeed is not null ? $"{N(specs.ScmSpeed) ?? "?"} / {N(specs.MaxSpeed) ?? "?"} m/s" : null);
        Add("Shields", N(specs.ShieldHp, " HP"));
        Add("Hull", N(specs.HullHp, " HP"));
        Add("Hydrogen", N(specs.HydrogenFuelCapacity));
        Add("Quantum fuel", N(specs.QuantumFuelCapacity));
        Add("In-game price", N(specs.PriceAuec, " aUEC"));
        SyncLines(SpecLines, lines, ref _specKey);
    }
}
