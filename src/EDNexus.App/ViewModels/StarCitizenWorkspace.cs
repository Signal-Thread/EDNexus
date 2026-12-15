using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace EDNexus.App.ViewModels;

/// <summary>One Star Citizen dashboard card's chrome: whether the current tab shows it, and whether it is collapsed.</summary>
public sealed partial class ScCardViewModel : ObservableObject
{
    private readonly Action<ScCardViewModel> _collapsedChanged;

    /// <summary>Creates a card.</summary>
    public ScCardViewModel(string id, string title, Action<ScCardViewModel> collapsedChanged)
    {
        Id = id;
        Title = title;
        _collapsedChanged = collapsedChanged;
    }

    /// <summary>Stable id, used in tab definitions and the saved collapsed list.</summary>
    public string Id { get; }

    /// <summary>The header text.</summary>
    public string Title { get; }

    /// <summary>True when the selected tab includes this card.</summary>
    [ObservableProperty] private bool _isShown = true;

    /// <summary>True when only the header shows.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CollapseGlyph))] private bool _isCollapsed;

    /// <summary>The collapse button's glyph, the same as the Elite cards'.</summary>
    public string CollapseGlyph => IsCollapsed ? "▸" : "▾";

    [RelayCommand]
    private void ToggleCollapse()
    {
        IsCollapsed = !IsCollapsed;
        _collapsedChanged(this);
    }
}

/// <summary>A Star Citizen workspace tab: a name and the cards it shows.</summary>
public sealed partial class ScWorkspaceTab : ObservableObject
{
    /// <summary>Creates a tab.</summary>
    public ScWorkspaceTab(string id, string name, IReadOnlyList<string> cards, string? activity = null)
    {
        Id = id;
        Name = name;
        Cards = cards;
        Activity = activity;
    }

    /// <summary>Stable id, saved as the selected tab.</summary>
    public string Id { get; }

    /// <summary>The tab label.</summary>
    public string Name { get; }

    /// <summary>Ids of the cards this tab shows, in order. Empty means every card.</summary>
    public IReadOnlyList<string> Cards { get; }

    /// <summary>
    /// For an activity tab, the activity it follows ("ship" or "foot"): while one activity tab is selected the
    /// dashboard switches between them as the player boards or leaves a vehicle, like the Elite mode tabs.
    /// </summary>
    public string? Activity { get; }

    /// <summary>True for the selected tab.</summary>
    [ObservableProperty] private bool _isActive;
}

/// <summary>
/// The Star Citizen dashboard's workspace: fixed tabs (Overview, Flight, On foot, Trading, Session) that pick
/// which cards show, plus each card's collapsed state. The selected tab and the collapsed cards persist through
/// the callbacks. Flight and On foot are activity tabs: while either is selected, the dashboard follows the
/// player in and out of vehicles.
/// </summary>
public sealed partial class ScWorkspace : ObservableObject
{
    /// <summary>Every card, in dashboard order.</summary>
    public static readonly IReadOnlyList<(string Id, string Title)> CardDefinitions =
    [
        ("pilot", "PILOT"), ("vitals", "VITALS"), ("flight", "FLIGHT"), ("combat", "COMBAT"),
        ("specs", "SHIP SPECS"), ("trade", "TRADE"), ("earnings", "EARNINGS"), ("location", "LOCATION"),
        ("contracts", "CONTRACTS"), ("crime", "HEALTH & CRIME"), ("party", "PARTY"), ("timeline", "TIMELINE"),
    ];

    private readonly Action<string> _saveTab;
    private readonly Action<IReadOnlyList<string>> _saveCollapsed;
    private readonly Dictionary<string, ScCardViewModel> _cards = new(StringComparer.Ordinal);

    /// <summary>Creates the workspace from the saved tab id and collapsed card ids.</summary>
    public ScWorkspace(string? savedTab, IEnumerable<string>? savedCollapsed, Action<string> saveTab, Action<IReadOnlyList<string>> saveCollapsed)
    {
        _saveTab = saveTab;
        _saveCollapsed = saveCollapsed;
        Tabs =
        [
            new ScWorkspaceTab("overview", "Overview", []),
            new ScWorkspaceTab("flight", "Flight", ["flight", "combat", "vitals", "location", "specs", "contracts", "timeline"], "ship"),
            new ScWorkspaceTab("foot", "On foot", ["pilot", "vitals", "location", "contracts", "crime", "party", "timeline"], "foot"),
            new ScWorkspaceTab("trading", "Trading", ["trade", "specs", "earnings", "contracts", "location"]),
            new ScWorkspaceTab("session", "Session", ["earnings", "contracts", "crime", "party", "timeline"]),
        ];
        var collapsed = new HashSet<string>(savedCollapsed ?? [], StringComparer.Ordinal);
        foreach (var (id, title) in CardDefinitions)
            _cards[id] = new ScCardViewModel(id, title, _ => _saveCollapsed(_cards.Values.Where(c => c.IsCollapsed).Select(c => c.Id).ToArray()))
            { IsCollapsed = collapsed.Contains(id) };
        Select(Tabs.FirstOrDefault(t => t.Id == savedTab) ?? Tabs[0], save: false);
    }

    /// <summary>The tabs, in strip order.</summary>
    public IReadOnlyList<ScWorkspaceTab> Tabs { get; }

    /// <summary>The selected tab.</summary>
    [ObservableProperty] private ScWorkspaceTab? _activeTab;

    /// <summary>A card by id (see <see cref="CardDefinitions"/>).</summary>
    public ScCardViewModel this[string id] => _cards[id];

    /// <summary>Selects a tab by id (the tab strip's buttons).</summary>
    [RelayCommand]
    private void SelectTab(string id)
    {
        if (Tabs.FirstOrDefault(t => t.Id == id) is { } tab) Select(tab, save: true);
    }

    /// <summary>
    /// Tells the workspace what the player is doing ("ship", "foot", or null when unknown). Switches between the
    /// activity tabs only while one of them is selected, so a tab the player picked by hand stays put.
    /// </summary>
    public void FollowActivity(string? activity)
    {
        if (activity is null || ActiveTab?.Activity is null || ActiveTab.Activity == activity) return;
        if (Tabs.FirstOrDefault(t => t.Activity == activity) is { } tab) Select(tab, save: false);
    }

    private void Select(ScWorkspaceTab tab, bool save)
    {
        foreach (var t in Tabs) t.IsActive = ReferenceEquals(t, tab);
        ActiveTab = tab;
        foreach (var c in _cards.Values) c.IsShown = tab.Cards.Count == 0 || tab.Cards.Contains(c.Id);
        if (save) _saveTab(tab.Id);
    }
}

/// <summary>The workspace and one property per card, for compiled bindings.</summary>
public sealed partial class StarCitizenViewModel
{
    /// <summary>Tabs and card chrome.</summary>
    public ScWorkspace Workspace { get; }

#pragma warning disable CS1591 // one per card; see ScWorkspace.CardDefinitions
    public ScCardViewModel PilotCard => Workspace["pilot"];
    public ScCardViewModel VitalsCard => Workspace["vitals"];
    public ScCardViewModel FlightCard => Workspace["flight"];
    public ScCardViewModel CombatCard => Workspace["combat"];
    public ScCardViewModel SpecsCard => Workspace["specs"];
    public ScCardViewModel TradeCard => Workspace["trade"];
    public ScCardViewModel EarningsCard => Workspace["earnings"];
    public ScCardViewModel LocationCard => Workspace["location"];
    public ScCardViewModel ContractsCard => Workspace["contracts"];
    public ScCardViewModel CrimeCard => Workspace["crime"];
    public ScCardViewModel PartyCard => Workspace["party"];
    public ScCardViewModel TimelineCard => Workspace["timeline"];
#pragma warning restore CS1591
}
