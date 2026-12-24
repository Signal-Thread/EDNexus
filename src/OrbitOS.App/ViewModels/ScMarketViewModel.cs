using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OrbitOS.App.Services;

namespace OrbitOS.App.ViewModels;

/// <summary>
/// The price part of the Mining and Salvage cards: pick a material and see where to sell or refine it. Prices are
/// downloaded only when the player presses the button, and always all of them, so the material and the load never
/// leave the PC; changing either afterwards ranks the same download again.
/// </summary>
public sealed partial class ScMarketViewModel : ObservableObject
{
    private const string Intro = "Prices come from UEX Corp when you press Get prices. What you pick stays on this PC.";

    private readonly Func<Task<ScMarketData?>> _fetch;
    private readonly Func<string?> _blocked;
    private readonly Func<DateTimeOffset> _clock;
    private ScMarketData? _data;

    /// <summary>Creates the price lookup.</summary>
    /// <param name="materials">What can be picked; the first one is picked to start with.</param>
    /// <param name="fetch">Downloads the prices; null when the service did not answer.</param>
    /// <param name="blocked">Why a download is not allowed right now, or null.</param>
    /// <param name="clock">The clock, for the age of old reports.</param>
    public ScMarketViewModel(IReadOnlyList<string> materials, Func<Task<ScMarketData?>> fetch, Func<string?> blocked, Func<DateTimeOffset> clock)
    {
        Materials = materials;
        _material = materials[0];
        (_fetch, _blocked, _clock) = (fetch, blocked, clock);
    }

    /// <summary>What can be picked.</summary>
    public IReadOnlyList<string> Materials { get; }

    [ObservableProperty] private string _material;
    /// <summary>The load to value, in SCU, as typed.</summary>
    [ObservableProperty] private string _load = "";
    [ObservableProperty] private string _status = Intro;
    [ObservableProperty] private bool _busy;

    /// <summary>The price lists for the picked material.</summary>
    public ObservableCollection<ScMarketSection> Sections { get; } = new();

    /// <summary>The best sale in one line, for the collapsed card; null before prices are loaded.</summary>
    public string? Best => Sections.FirstOrDefault() is { Rows: [var row, ..] } && _data is not null
        ? $"{Material} {row.Value} at {row.Place}" : null;

    partial void OnMaterialChanged(string value) => Show();

    partial void OnLoadChanged(string value) => Show();

    [RelayCommand]
    private async Task GetPricesAsync()
    {
        if (Busy) return;
        if (_blocked() is { } why) { Status = why; return; }
        Busy = true;
        Status = "Fetching prices…";
        try
        {
            if (await _fetch().ConfigureAwait(true) is { } data)
            {
                _data = data;
                Show();
            }
            else Status = "UEX did not answer; try again later.";
        }
        finally { Busy = false; }
    }

    /// <summary>Forget the prices (developer mode was switched).</summary>
    internal void Clear()
    {
        _data = null;
        Sections.Clear();
        Status = Intro;
    }

    private void Show()
    {
        if (_data is not { } data) return;
        Sections.Clear();
        foreach (var s in ScMaterialMarket.Sections(data, Material, ScSignatures.Parse(Load), _clock())) Sections.Add(s);
        Status = Sections.Count > 0
            ? "Best places in each star system, reported by players."
            : $"UEX has no prices for {Material} right now.";
    }
}
