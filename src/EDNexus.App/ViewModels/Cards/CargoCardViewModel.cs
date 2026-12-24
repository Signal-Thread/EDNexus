using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDNexus.Core.Dev;
using EDNexus.Core.Ship;
using EDNexus.Core.State;
using EDNexus.Core.Stations;
using Nexus.Core.Telemetry;

namespace EDNexus.App.ViewModels;

/// <summary>
/// The cargo hold: a summary line and the per-commodity breakdown. Stolen tons are marked, and while any
/// are aboard the card offers to find the nearest black market, the only place that buys them.
/// </summary>
/// <remarks>
/// Black market prices are not shown: the game writes no black market listing to the journal or its
/// sidecar files, and no public source (Spansh, EDDN) collects one. Where a black market is, is known.
/// </remarks>
public sealed partial class CargoCardViewModel : CardViewModel
{
    private readonly IStationServiceFinder? _finder;
    private SampleStationServiceFinder? _sampleFinder;
    private string _signature = "";
    private string? _system;
    private bool? _needsLargePad;
    private int _request;

    public CargoCardViewModel(DashboardContext context) : this(context, null) { }

    /// <summary>Create the card with a fixed station finder in place of the engine's (tests).</summary>
    internal CargoCardViewModel(DashboardContext context, IStationServiceFinder? finder)
        : base(context, "cargo", "CARGO HOLD", 452) => _finder = finder;

    private IStationServiceFinder Finder => _finder
        ?? (Context.DevEnabled ? _sampleFinder ??= new SampleStationServiceFinder(Context.Rng) : Context.Host.StationServices);

    [ObservableProperty] private string _cargoSummary = "—";

    /// <summary>True while any stolen cargo is aboard, so the black market row shows.</summary>
    [ObservableProperty] private bool _hasStolen;

    /// <summary>The stolen tonnage, worded for the black market row.</summary>
    [ObservableProperty] private string _stolenSummary = "";

    [ObservableProperty] private bool _busy;

    /// <summary>The answer, or why there is none. Empty before the first lookup.</summary>
    [ObservableProperty] private string _blackMarketStatus = "";

    /// <summary>The nearest black market found, or null.</summary>
    [ObservableProperty] private ServiceResultLine? _blackMarket;

    public ObservableCollection<CargoLine> Cargo { get; } = new();

    /// <inheritdoc />
    protected override string BuildCollapsedSummary()
        => Cargo.Count == 0 ? "Hold empty" : CargoSummary;

    public override void Update(CommanderState s)
    {
        var stolenTons = s.CargoStolen.Values.Sum();
        CargoSummary = stolenTons > 0
            ? $"{s.CargoTons:0} t · {s.Cargo.Count} commodities · {stolenTons} t stolen"
            : $"{s.CargoTons:0} t · {s.Cargo.Count} commodities";

        // A lookup made from one system says nothing about the next.
        if (_system is not null && !string.Equals(_system, s.StarSystem, StringComparison.OrdinalIgnoreCase))
            ClearBlackMarket();
        _system = s.StarSystem;
        _needsLargePad = ShipCatalog.NeedsLargePad(s.Ship);

        // Rebuild the list only when the hold actually changes, so steady-state ticks don't churn it.
        var signature = string.Join("|", s.Cargo.OrderBy(k => k.Key)
            .Select(k => $"{k.Key}:{k.Value}:{s.CargoStolen.GetValueOrDefault(k.Key)}"));
        if (signature == _signature) return;
        _signature = signature;

        Cargo.Clear();
        foreach (var kv in s.Cargo.OrderByDescending(k => k.Value))
            Cargo.Add(new CargoLine(kv.Key, kv.Value, Math.Min(s.CargoStolen.GetValueOrDefault(kv.Key), kv.Value)));

        HasStolen = stolenTons > 0;
        StolenSummary = HasStolen ? $"{stolenTons} t stolen · sells only at a black market" : "";
        if (!HasStolen) ClearBlackMarket();
    }

    public override void Reset()
    {
        _signature = "";
        _system = null;
        Cargo.Clear();
        HasStolen = false;
        StolenSummary = "";
        ClearBlackMarket();
    }

    private void ClearBlackMarket()
    {
        _request++;
        Busy = false;
        BlackMarket = null;
        BlackMarketStatus = "";
    }

    /// <summary>Ask for the nearest black market to the current system, with a large pad if the ship needs one.</summary>
    [RelayCommand]
    private async Task FindBlackMarket()
    {
        if (string.IsNullOrWhiteSpace(_system))
        {
            BlackMarketStatus = "Current system not known yet.";
            return;
        }

        var reference = _system;
        var largePad = _needsLargePad == true;
        var finder = Finder;
        var request = ++_request;
        Busy = true;
        BlackMarket = null;
        BlackMarketStatus = $"Nearest black market to {reference} …";
        Context.Usage?.Count(Telemetry.UsageMetrics.ServicesSearch, ("service", "black-market"), ("from", "cargo"));

        try
        {
            var found = await finder.FindAsync(
                new StationServiceQuery(StationServices.ById("black-market")!, reference, RequireLargePad: largePad, MaxResults: 1),
                CancellationToken.None);
            if (request != _request) return;

            if (!found.IsOk)
                BlackMarketStatus = $"Black market lookup failed ({found.Error}). Try again in a moment.";
            else if (found.Stations.Count == 0)
                BlackMarketStatus = largePad
                    ? $"No black market with a large pad found near {reference}."
                    : $"No black market found near {reference}.";
            else
            {
                BlackMarket = new ServiceResultLine(found.Stations[0], DateTimeOffset.UtcNow);
                BlackMarketStatus = largePad ? $"via {finder.SourceName} · large pad" : $"via {finder.SourceName}";
            }
        }
        catch (Exception ex)
        {
            Failures.Report("Cargo: black market lookup", ex);
            if (request == _request) BlackMarketStatus = "Black market lookup failed: " + ex.Message;
        }
        finally
        {
            if (request == _request) Busy = false;
        }
    }

    [RelayCommand]
    private async Task CopySystem(string? system)
    {
        if (string.IsNullOrWhiteSpace(system)) return;
        await CopyToClipboardAsync(system);
        BlackMarketStatus = $"Copied “{system}”.";
    }
}

/// <summary>One commodity in the hold, and how many of its tons are stolen.</summary>
public sealed record CargoLine(string Name, int Count, int Stolen = 0)
{
    public bool HasStolen => Stolen > 0;

    /// <summary>"stolen", or "12 stolen" when only part of the stack is.</summary>
    public string StolenLabel => Stolen >= Count ? "stolen" : $"{Stolen} stolen";
}
