using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StarCitizen.Community.Uex;
using StarCitizen.Community.Wiki;
using StarCitizen.GameLog;
using StarCitizen.Telemetry;

namespace EDNexus.App.ViewModels;

/// <summary>
/// The combat card (warning lights, weapons, countermeasures, assists) and the two cards fed by community
/// data: ship specs from the Star Citizen Wiki API (looked up when the ship changes) and trade routes from
/// UEX Corp (only when the player asks). Both lookups are off when <c>UseCommunityData</c> is off, which is the
/// default. The spec lookup sends only the ship class name; the price lookup sends nothing about the player
/// (every price is downloaded and the cargo/balance filter runs here).
/// </summary>
public sealed partial class StarCitizenViewModel
{
    private static readonly Lazy<ScWikiClient> Wiki = new(() => new ScWikiClient());
    private static readonly Lazy<UexClient> Uex = new(() => new UexClient(Environment.GetEnvironmentVariable("UEX_API_TOKEN")));

    private string? _specsFor;
    private ScShipSpecs? _specs;
    private string _combatKey = "", _specKey = "", _tradeKey = "";
    private long _lastBalance;

    // --- combat
    [ObservableProperty] private bool _hasCombat;
    [ObservableProperty] private string _weaponGroup = "—";
    [ObservableProperty] private string _countermeasures = "—";
    [ObservableProperty] private string _assists = "—";
    /// <summary>Warning lights that are lit, then each weapon's state.</summary>
    public ObservableCollection<string> CombatLines { get; } = new();

    // --- ship specs
    [ObservableProperty] private string _specsStatus = "Board a ship to see its specs.";
    /// <summary>"Label: value" lines from the Wiki.</summary>
    public ObservableCollection<string> SpecLines { get; } = new();

    // --- trade
    [ObservableProperty] private string _tradeStatus = "Uses your ship's cargo and your balance, which stay on this PC. Prices from UEX Corp.";
    [ObservableProperty] private bool _tradeBusy;
    /// <summary>The best buy → sell runs, most profitable first.</summary>
    public ObservableCollection<string> TradeLines { get; } = new();

    private void ShowCombatAndCommunity(ScTelemetrySnapshot? snap)
    {
        var v = snap?.Vehicle;
        FollowActivity(ActivityOf(snap));
        if (snap?.Actor is { } a) _lastBalance = a.Balance;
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
            // Same weapon, same state: one line with a count ("Laser Repeater S3 (Klaus & Werner) ×2: off").
            foreach (var g in wp.Weapons
                         .Select(w => (Label: ScNames.Weapon(w.Name), State: w.Ready ? "ready" : w.Powered ? "powered" : "off"))
                         .GroupBy(w => w)
                         .OrderBy(g => g.Key.Label, StringComparer.OrdinalIgnoreCase))
                lines.Add($"{g.Key.Label}{(g.Count() > 1 ? $" ×{g.Count()}" : "")}: {g.Key.State}");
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

    /// <summary>Asks UEX for current prices and lists the best runs for this ship's cargo and the player's balance.</summary>
    [RelayCommand]
    private async Task FindTradeRoutesAsync()
    {
        if (TradeBusy) return;
        if (!_settings().UseCommunityData) { TradeStatus = "Online lookups are off in Settings."; return; }
        var scu = (int)Math.Max(1, _specs?.CargoScu ?? 0);
        if (_specs?.CargoScu is not > 0) { TradeStatus = "Board a ship with cargo space first (specs needed)."; return; }
        var budget = _lastBalance > 0 ? _lastBalance : 100_000;
        TradeBusy = true;
        TradeStatus = "Fetching prices…";
        try
        {
            var prices = await Uex.Value.GetAllCommodityPricesAsync().ConfigureAwait(true);
            if (prices.Count == 0) { TradeStatus = "UEX did not answer; try again later."; SyncLines(TradeLines, [], ref _tradeKey); return; }
            var routes = UexTradeAdvisor.BestRoutes(prices, scu, budget, top: 5);
            TradeStatus = $"{scu:N0} SCU, budget {budget:N0} aUEC · {prices.Count:N0} prices";
            var lines = routes.Select(r =>
                $"{r.CommodityName}: {r.BuyTerminal.TerminalName} → {r.SellTerminal.TerminalName}, {r.Scu:N0} SCU, +{r.Profit:N0} aUEC").ToList();
            if (lines.Count == 0) lines.Add("No profitable run fits this cargo and budget.");
            SyncLines(TradeLines, lines, ref _tradeKey);
        }
        finally { TradeBusy = false; }
    }
}
