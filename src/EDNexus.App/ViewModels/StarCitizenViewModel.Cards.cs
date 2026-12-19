using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDNexus.App.Resources;
using EDNexus.Core.Settings;

namespace EDNexus.App.ViewModels;

// EXPERIMENTAL Star Citizen dashboard layout: the same collapsible cards, masonry columns, drag-and-drop and
// workspace tabs as the Elite dashboard, with their own saved layout (StarCitizenSettings.Dashboard) so
// switching games never disturbs the Elite arrangement.
public sealed partial class StarCitizenViewModel
{
    /// <summary>Default workspace ids. Stable: they are persisted.</summary>
    internal const string OverviewTab = "sc-overview", FlightTab = "sc-flight", FootTab = "sc-foot", TradeTab = "sc-trade",
        SessionTab = "sc-session";

    /// <summary>The activity tabs: while one is shown, the dashboard follows the player in and out of vehicles.</summary>
    private static readonly (string Activity, string TabId)[] ActivityTabs = [("ship", FlightTab), ("foot", FootTab)];

    private List<ScCardViewModel> _allCards = null!;
    private WorkspaceSession _layoutSession = null!;
    private Action? _saveSettings;

    /// <summary>The cards on the tab being shown, in display order.</summary>
    public ObservableCollection<ScCardViewModel> Cards { get; } = new();

    /// <summary>Every card the dashboard has, whichever tab it is on.</summary>
    public IReadOnlyList<ScCardViewModel> AllCards => _allCards;

    /// <summary>The Star Citizen workspace tab strip.</summary>
    public WorkspaceTabs WorkspaceTabs { get; private set; } = null!;

    /// <summary>Build the cards and restore the saved Star Citizen layout. Called once from the constructor.</summary>
    private void InitCards(Action? saveSettings)
    {
        _saveSettings = saveSettings;
        _allCards =
        [
            new ScPilotCard(this), new ScVitalsCard(this), new ScFlightCard(this), new ScCombatCard(this),
            new ScEarningsCard(this), new ScLocationCard(this), new ScContractsCard(this), new ScTradeCard(this),
            new ScSpecsCard(this), new ScHealthCard(this), new ScPartyCard(this), new ScTimelineCard(this),
            new ScPerformanceCard(this),
        ];
        foreach (var card in _allCards)
        {
            card.LayoutChanged += _ => SaveLayout();
            card.RefreshApplicable();
        }
        PropertyChanged += OnApplicabilityInputChanged;

        var saved = _settings().Dashboard;
        var hasSaved = saved is not null && (saved.Workspaces.Count > 0 || saved.Cards.Count > 0);
        _layoutSession = new WorkspaceSession(CardDefaultsList(), hasSaved ? saved : DefaultDashboard());
        Rearrange(_layoutSession.Active.Cards);
        WorkspaceTabs = new WorkspaceTabs(_layoutSession,
            _allCards.Select(c => new WorkspaceCard(c.Id, c.Title, c.DefaultWidth)).ToList(),
            CurrentLayout, Rearrange, SaveLayout);
    }

    private IEnumerable<CardDefaults> CardDefaultsList() => _allCards.Select(c => new CardDefaults(c.Id, c.DefaultWidth));

    /// <summary>
    /// The tabs a new install starts with: everything on Overview, plus Flight, On foot, Trading and Session
    /// holding the cards for that kind of play. The commander can rename, rearrange or delete them like Elite tabs.
    /// </summary>
    internal static DashboardSettings DefaultDashboard()
    {
        static Workspace Tab(string id, string name, params string[] cards) => new()
        {
            Id = id,
            Name = name,
            Cards = cards.Select((c, i) => new CardLayout { Id = c, Order = i }).ToList(),
        };

        return new DashboardSettings
        {
            ActiveWorkspaceId = OverviewTab,
            Workspaces =
            [
                Tab(OverviewTab, StarCitizenStrings.TabOverview,
                    "sc.pilot", "sc.vitals", "sc.flight", "sc.combat", "sc.earnings", "sc.location",
                    "sc.contracts", "sc.trade", "sc.specs", "sc.health", "sc.party", "sc.timeline", "sc.performance"),
                Tab(FlightTab, StarCitizenStrings.TabFlight,
                    "sc.flight", "sc.combat", "sc.vitals", "sc.location", "sc.specs", "sc.contracts", "sc.timeline"),
                Tab(FootTab, StarCitizenStrings.TabFoot,
                    "sc.pilot", "sc.vitals", "sc.location", "sc.contracts", "sc.health", "sc.party", "sc.timeline"),
                Tab(TradeTab, StarCitizenStrings.TabTrade,
                    "sc.trade", "sc.specs", "sc.earnings", "sc.contracts", "sc.location"),
                Tab(SessionTab, StarCitizenStrings.TabSession,
                    "sc.performance", "sc.earnings", "sc.contracts", "sc.health", "sc.party", "sc.timeline"),
            ],
        };
    }

    private void OnApplicabilityInputChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(HasCombat))
            foreach (var card in _allCards) card.RefreshApplicable();
    }

    /// <summary>Put <see cref="Cards"/> into the given order and push each card's saved settings onto it.</summary>
    private void Rearrange(IReadOnlyList<CardLayout> layout)
    {
        var byId = _allCards.ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);
        var ordered = new List<ScCardViewModel>();
        foreach (var entry in layout.OrderBy(c => c.Order))
        {
            if (!byId.TryGetValue(entry.Id, out var card)) continue;
            card.ApplyLayout(entry.Visible, entry.Width, entry.Collapsed, entry.Column);
            ordered.Add(card);
        }

        Cards.Clear();
        foreach (var card in ordered) Cards.Add(card);
    }

    /// <summary>The arrangement as it currently stands on screen.</summary>
    private IReadOnlyList<CardLayout> CurrentLayout()
        => Cards.Select((c, i) => new CardLayout
        {
            Id = c.Id,
            Order = i,
            Visible = c.IsVisible,
            Width = c.Width,
            Collapsed = c.IsCollapsed,
            Column = c.Column,
        }).ToList();

    /// <summary>Snapshot the arrangement into the settings and persist them.</summary>
    private void SaveLayout()
    {
        _layoutSession.WriteTo(_settings().Dashboard ??= new DashboardSettings(), CurrentLayout());
        _saveSettings?.Invoke();
    }

    /// <summary>
    /// Drop a card into a column, above <paramref name="beforeId"/> or at the bottom of that column when it
    /// is null. <paramref name="renderedColumns"/> is where every visible card is drawn right now, so the
    /// cards still packed automatically stay put. UI thread only.
    /// </summary>
    public void PlaceCard(string id, int column, string? beforeId, IReadOnlyDictionary<string, int> renderedColumns)
    {
        if (string.IsNullOrEmpty(id)) return;
        var pinned = DashboardLayout.Pin(CurrentLayout(), renderedColumns);
        Rearrange(DashboardLayout.MoveTo(pinned, id, column, beforeId));
        SaveLayout();
    }

    /// <summary>Tab strip: show a tab.</summary>
    [RelayCommand]
    private void SelectTab(string? id)
    {
        if (id is not null) WorkspaceTabs.Select(id, remember: true);
    }

    /// <summary>
    /// Tells the dashboard what the player is doing ("ship", "foot", or null when unknown). While the Flight or
    /// On foot tab is shown it switches to the other as the player boards or leaves a vehicle, like the Elite
    /// activity modes; a tab picked by hand stays put, and the switch is not remembered as the startup tab.
    /// </summary>
    public void FollowActivity(string? activity)
    {
        if (activity is null) return;
        var active = WorkspaceTabs.ActiveId;
        if (!ActivityTabs.Any(a => string.Equals(a.TabId, active, StringComparison.OrdinalIgnoreCase))) return;
        var target = ActivityTabs.FirstOrDefault(a => a.Activity == activity).TabId;
        if (target is null || string.Equals(target, active, StringComparison.OrdinalIgnoreCase) || !WorkspaceTabs.Exists(target)) return;
        WorkspaceTabs.Select(target, remember: false);
    }

    /// <summary>Ctrl+1..9 while in Star Citizen mode.</summary>
    public void SelectTabByIndex(int oneBased) => WorkspaceTabs.SelectByIndex(oneBased);

    /// <summary>Tab strip: the "+" button.</summary>
    [RelayCommand]
    private void AddTab() => WorkspaceTabs.Add();
}
