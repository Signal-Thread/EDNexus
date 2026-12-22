using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using EDNexus.Core.Materials;
using EDNexus.Core.State;

namespace EDNexus.App.ViewModels;

/// <summary>
/// On-foot (Odyssey) materials: components, goods, data and consumables in the ship locker and
/// backpack, one category at a time, each with where it is found as its tooltip. The ship-side
/// counterpart is <see cref="MaterialsCardViewModel"/>; the two are kept apart because nothing
/// gathered on foot is used for ship engineering, and vice versa.
/// </summary>
public sealed partial class OnFootMaterialsCardViewModel : CardViewModel
{
    private string _signature = "";
    private int _total;

    public OnFootMaterialsCardViewModel(DashboardContext context)
        : base(context, "onfoot-materials", "ON-FOOT MATERIALS", 452) { }

    public string[] CategoryChoices { get; } = OnFootMaterialInventory.Categories.ToArray();

    [ObservableProperty] private string _selectedCategory = "Components";

    [ObservableProperty] private string _components = "0";
    [ObservableProperty] private string _items = "0";
    [ObservableProperty] private string _data = "0";
    [ObservableProperty] private string _consumables = "0";
    [ObservableProperty] private string _summary = "—";
    [ObservableProperty] private bool _isEmpty = true;

    /// <summary>What is held in the selected category, most-held first.</summary>
    public ObservableCollection<OnFootStockRow> Rows { get; } = new();

    partial void OnSelectedCategoryChanged(string value) => _signature = "";

    /// <inheritdoc />
    protected override string BuildCollapsedSummary()
        => _total == 0
            ? "Locker and backpack empty"
            : JoinSummary($"components {Components}", $"goods {Items}", $"data {Data}", $"consumables {Consumables}");

    public override void Update(CommanderState s)
    {
        Components = OnFootMaterialInventory.Total(s, "Components").ToString("N0");
        Items = OnFootMaterialInventory.Total(s, "Items").ToString("N0");
        Data = OnFootMaterialInventory.Total(s, "Data").ToString("N0");
        Consumables = OnFootMaterialInventory.Total(s, "Consumables").ToString("N0");
        _total = s.OnFoot.TotalCount;
        Summary = $"{s.OnFoot.TotalCount:N0} total in locker and backpack";

        var stocks = OnFootMaterialInventory.Category(s, SelectedCategory);
        IsEmpty = stocks.Count == 0;
        var signature = SelectedCategory + "|" + string.Join("|", stocks.Select(x => $"{x.Symbol}:{x.Held}:{x.Name}"));
        if (signature == _signature) return;
        _signature = signature;

        Rows.Clear();
        foreach (var stock in stocks)
            Rows.Add(new OnFootStockRow(stock.Name, stock.Held.ToString("N0"),
                stock.Source ?? "No source on record for this one yet."));
    }

    public override void Reset()
    {
        _signature = "";
        Rows.Clear();
    }
}

/// <summary>One held on-foot material: its name, count, and where it is found (tooltip).</summary>
public sealed record OnFootStockRow(string Name, string Held, string Source);
