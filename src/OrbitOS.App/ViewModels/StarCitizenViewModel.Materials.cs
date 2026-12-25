using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using OrbitOS.App.Services;
using OrbitOS.App.Telemetry;
using SignalThread.Orbit.GameLog;

namespace OrbitOS.App.ViewModels;

// The Mining and Salvage cards: what a scanner signature is, where to sell or refine the haul, time spent, and
// refinery notifications. The telemetry only says that the player is mining or salvaging (operator mode); it reports
// no rock, laser, hopper or cargo data, so the rest is a lookup the player drives.
public sealed partial class StarCitizenViewModel
{
    private const int MaxRefineryLines = 5;

    private readonly List<string> _refineryDone = new();
    private string _refineryKey = "";

    /// <summary>Time in mining mode this session; "—" before the first.</summary>
    [ObservableProperty] private string _miningTime = "—";
    /// <summary>Time in salvage mode this session; "—" before the first.</summary>
    [ObservableProperty] private string _salvageTime = "—";

    /// <summary>The scanner signature typed on the Mining card.</summary>
    [ObservableProperty] private string _rockSignature = "";
    [ObservableProperty] private string _rockResult = "";
    /// <summary>The scanner signature typed on the Salvage card.</summary>
    [ObservableProperty] private string _wreckSignature = "";
    [ObservableProperty] private string _wreckResult = "";

    /// <summary>Finished refinery orders from Game.log notifications, newest first.</summary>
    public ObservableCollection<string> RefineryLines { get; } = new();

    /// <summary>Ore prices and refineries.</summary>
    public ScMarketViewModel MiningMarket { get; private set; } = null!;

    /// <summary>Salvage material prices.</summary>
    public ScMarketViewModel SalvageMarket { get; private set; } = null!;

    private void InitMaterials()
    {
        string[] gems = ["Hadanite", "Dolivine", "Aphorite", "Janalite", "Beradom", "Glacosite", "Feynmaline"];
        MiningMarket = Market("mining", [.. ScSignatures.Ores.Select(o => o.Ore), .. gems]);
        // UEX's names. The last three are what structural salvage yields before it is refined.
        SalvageMarket = Market("salvage", ["Recycled Material Composite", "Construction Materials", "Construction Material Salvage",
            "Construction Material Rubble", "Construction Material Pebbles"]);

        ScMarketViewModel Market(string card, IReadOnlyList<string> materials) => new(materials, () => FetchMarketAsync(card),
            () => _runningDev || _settings().UseCommunityData ? null : "Online lookups are off in Settings.", () => Clock());
    }

    private async Task<ScMarketData?> FetchMarketAsync(string card)
    {
        _usage?.Count(UsageMetrics.MarketPrices, ("card", card));
        if (_runningDev) return ScSampleMarket.Create(Clock());
        var uex = Uex.Value;
        var refined = uex.GetAllCommodityPricesAsync();
        var raw = uex.GetAllRawCommodityPricesAsync();
        var yields = uex.GetRefineryYieldsAsync();
        var terminals = uex.GetTerminalsAsync(type: null);
        await Task.WhenAll(refined, raw, yields, terminals).ConfigureAwait(true);
        var data = new ScMarketData(await refined, await raw, await yields, await terminals);
        return data.Refined.Count == 0 && data.Raw.Count == 0 ? null : data;
    }

    partial void OnRockSignatureChanged(string value) => RockResult = Signature(value, ScSignatures.Rocks, "No single ore fits. The cluster may be mixed.");

    partial void OnWreckSignatureChanged(string value) => WreckResult = Signature(value, ScSignatures.Wrecks, "No salvage fits that number.");

    private static string Signature(string text, Func<int, IReadOnlyList<string>> lookup, string none)
        => ScSignatures.Parse(text) is not { } n ? "" : lookup(n) is { Count: > 0 } found ? string.Join(" or ", found) : none;

    /// <summary>
    /// Keep a "refinery order finished" notification for the Mining card. The exact wording is not confirmed from a real
    /// log, so any notification that names a refinery and says "complete" counts, shown as the game wrote it.
    /// </summary>
    private void NoteRefinery(GameLogEvent e)
    {
        if (e is not HudNotification n || !n.Text.Contains("refinery", StringComparison.OrdinalIgnoreCase)
            || !n.Text.Contains("complete", StringComparison.OrdinalIgnoreCase)) return;
        _refineryDone.Insert(0, $"{n.Timestamp.ToLocalTime().ToString("HH:mm", Inv)}  {n.Text.Replace('\n', ' ')}");
        if (_refineryDone.Count > MaxRefineryLines) _refineryDone.RemoveAt(MaxRefineryLines);
        SyncLines(RefineryLines, _refineryDone, ref _refineryKey);
    }

    private string TimeSpent(string activity)
        => _activityLedger.Totals.TryGetValue(activity, out var t) && t.Time > TimeSpan.Zero ? Elapsed(t.Time) : None;
}
