using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OrbitOS.App.Resources;
using OrbitOS.App.Settings;
using Nexus.UI.Dashboard;
using Nexus.Core.Dashboard;

namespace OrbitOS.App.ViewModels;

// The dashboard layout: collapsible cards, masonry columns, drag-and-drop and workspace tabs (shared with
// EDNexus through Nexus.UI), saved in OrbitOSSettings.Dashboard.
public sealed partial class StarCitizenViewModel
{
    /// <summary>Default workspace ids. Stable: they are persisted.</summary>
    internal const string OverviewTab = "sc-overview", FlightTab = "sc-flight", FootTab = "sc-foot", TradeTab = "sc-trade",
        SessionTab = "sc-session";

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
            new ScPilotCard(this), new ScVitalsCard(this), new ScFlightCard(this), new ScShipStatusCard(this), new ScCombatCard(this),
            new ScEarningsCard(this), new ScLocationCard(this), new ScContractsCard(this), new ScTradeCard(this),
            new ScSpecsCard(this), new ScHealthCard(this), new ScPartyCard(this), new ScTimelineCard(this),
            new ScPerformanceCard(this),
            new ScMiningCard(this), new ScSalvageCard(this),
            new ScActionPadCard(this),
        ];
        foreach (var card in _allCards)
        {
            card.LayoutChanged += _ => SaveLayout();
            card.RefreshApplicable();
        }
        PropertyChanged += OnApplicabilityInputChanged;

        var saved = _settings().Dashboard;
        var hasSaved = saved is not null && (saved.Workspaces.Count > 0 || saved.Cards.Count > 0);
        var offered = _settings().OfferedDefaultTabs;
        if (hasSaved)
        {
            AddNewDefaultTabs(saved!, offered);
            AddNewDefaultCards(saved!, _settings().OfferedDefaultCards);
        }
        foreach (var (_, card) in LaterDefaultCards)
            if (!_settings().OfferedDefaultCards.Contains(card, StringComparer.Ordinal)) _settings().OfferedDefaultCards.Add(card);
        foreach (var tab in DefaultDashboard().Workspaces)
            if (!offered.Contains(tab.Id, StringComparer.Ordinal)) offered.Add(tab.Id);
        // Not saved here: the added tabs and cards and the Offered lists go to disk with the next layout save. Until then a
        // restart simply adds them again, and startup never rewrites the settings file behind another writer.
        LoadLayout(hasSaved ? saved! : DefaultDashboard());
    }

    /// <summary>Show <paramref name="dashboard"/>: a fresh layout session and tab strip over it.</summary>
    private void LoadLayout(DashboardSettings dashboard)
    {
        _layoutSession = new WorkspaceSession(CardDefaultsList(), dashboard);
        Rearrange(_layoutSession.Active.Cards);
        WorkspaceTabs = new WorkspaceTabs(_layoutSession,
            _allCards.Select(c => new WorkspaceCard(c.Id, c.Title, c.DefaultWidth)).ToList(),
            CurrentLayout, Rearrange, SaveLayout);
        OnPropertyChanged(nameof(WorkspaceTabs));
    }

    /// <summary>
    /// Tab menu "Reset cards": a built-in tab gets its default cards back; a tab the player made keeps its cards
    /// but they go back to their default order and sizes. False when there is no such tab.
    /// </summary>
    public bool ResetTabCards(string id)
    {
        var builtIn = DefaultDashboard().Workspaces.FirstOrDefault(w => string.Equals(w.Id, id, StringComparison.Ordinal));
        List<CardDefaults> defaults;
        if (builtIn is not null)
        {
            var widths = _allCards.ToDictionary(c => c.Id, c => c.DefaultWidth, StringComparer.OrdinalIgnoreCase);
            defaults = builtIn.Cards.Where(c => widths.ContainsKey(c.Id)).Select(c => new CardDefaults(c.Id, widths[c.Id])).ToList();
        }
        else if (_layoutSession.Find(id) is { } own)
            // The player's own tab: the same cards, in the dashboard's default card order.
            defaults = _allCards.Where(c => own.Cards.Any(m => string.Equals(m.Id, c.Id, StringComparison.OrdinalIgnoreCase)))
                .Select(c => new CardDefaults(c.Id, c.DefaultWidth)).ToList();
        else return false;
        return WorkspaceTabs.ResetCards(id, defaults);
    }

    /// <summary>
    /// "Reset tabs and cards": throw away the player's tabs and arrangement and start again from the built-in tabs.
    /// </summary>
    public void ResetAllTabs()
    {
        LoadLayout(DefaultDashboard());
        SaveLayout();
    }

    private IEnumerable<CardDefaults> CardDefaultsList() => _allCards.Select(c => new CardDefaults(c.Id, c.DefaultWidth));

    /// <summary>
    /// The tabs a new install starts with: everything on Overview, plus Flight, Combat, On foot, Trading, Session, Mining
    /// and Salvage holding the cards for that kind of play. The player can rename, rearrange or delete them.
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
                    "sc.pilot", "sc.vitals", "sc.flight", "sc.status", "sc.combat", "sc.earnings", "sc.location",
                    "sc.contracts", "sc.trade", "sc.specs", "sc.health", "sc.party", "sc.timeline", "sc.performance",
                    "sc.mining", "sc.salvage", "sc.actions"),
                Tab(FlightTab, StarCitizenStrings.TabFlight,
                    "sc.flight", "sc.combat", "sc.vitals", "sc.location", "sc.specs", "sc.contracts", "sc.timeline", "sc.actions"),
                Tab(CombatTab, StarCitizenStrings.TabCombat,
                    "sc.status", "sc.combat", "sc.flight", "sc.vitals", "sc.timeline"),
                Tab(FootTab, StarCitizenStrings.TabFoot,
                    "sc.pilot", "sc.vitals", "sc.location", "sc.contracts", "sc.health", "sc.party", "sc.timeline"),
                Tab(TradeTab, StarCitizenStrings.TabTrade,
                    "sc.trade", "sc.specs", "sc.earnings", "sc.contracts", "sc.location"),
                Tab(SessionTab, StarCitizenStrings.TabSession,
                    "sc.performance", "sc.earnings", "sc.contracts", "sc.health", "sc.party", "sc.timeline"),
                Tab(MiningTab, StarCitizenStrings.TabMining,
                    "sc.mining", "sc.flight", "sc.location", "sc.earnings", "sc.contracts", "sc.vitals", "sc.timeline"),
                Tab(SalvageTab, StarCitizenStrings.TabSalvage,
                    "sc.salvage", "sc.flight", "sc.location", "sc.earnings", "sc.contracts", "sc.vitals", "sc.timeline"),
            ],
        };
    }

    /// <summary>
    /// Add to a saved layout each built-in tab it lacks and has not been given before (<paramref name="offered"/>),
    /// next to the built-in tab that precedes it by default, so a layout from an older version or imported from
    /// EDNexus gains tabs such as Combat. Tabs the player deleted after being given them are not brought back, and
    /// a layout that kept none of the built-in tabs is not touched.
    /// </summary>
    /// <returns>True when a tab was added.</returns>
    internal static bool AddNewDefaultTabs(DashboardSettings saved, IReadOnlyCollection<string> offered)
    {
        var defaults = DefaultDashboard().Workspaces;
        // A layout with none of the built-in tabs left is the player's own design: leave it alone.
        // Null entries are skipped here and dropped later by WorkspaceLayout.Resolve.
        if (!saved.Workspaces.Any(w => w is not null && defaults.Any(d => string.Equals(d.Id, w.Id, StringComparison.Ordinal))))
            return false;
        var added = false;
        for (var i = 0; i < defaults.Count; i++)
        {
            var tab = defaults[i];
            if (offered.Contains(tab.Id) || saved.Workspaces.Any(w => w is not null && string.Equals(w.Id, tab.Id, StringComparison.Ordinal)))
                continue;
            // After the nearest earlier built-in tab the layout still has; at the front when there is none.
            var at = 0;
            for (var j = i - 1; j >= 0; j--)
            {
                var prev = saved.Workspaces.FindIndex(w => w is not null && string.Equals(w.Id, defaults[j].Id, StringComparison.Ordinal));
                if (prev >= 0) { at = prev + 1; break; }
            }
            saved.Workspaces.Insert(at, tab);
            added = true;
        }
        return added;
    }

    /// <summary>Cards added to a built-in tab after that tab first shipped.</summary>
    private static readonly (string TabId, string CardId)[] LaterDefaultCards =
        [(MiningTab, "sc.mining"), (SalvageTab, "sc.salvage")];

    /// <summary>
    /// Put each card in <see cref="LaterDefaultCards"/> at the top of its tab in a saved layout, once: a card already
    /// in <paramref name="offered"/> was given before, so one the player removed stays removed.
    /// </summary>
    internal static void AddNewDefaultCards(DashboardSettings saved, IReadOnlyCollection<string> offered)
    {
        foreach (var (tabId, cardId) in LaterDefaultCards)
        {
            if (offered.Contains(cardId)) continue;
            var tab = saved.Workspaces.FirstOrDefault(w => w is not null && string.Equals(w.Id, tabId, StringComparison.Ordinal));
            if (tab?.Cards is not { } cards || cards.Any(c => c is not null && string.Equals(c.Id, cardId, StringComparison.OrdinalIgnoreCase))) continue;
            var first = cards.Where(c => c is not null).Select(c => c.Order).DefaultIfEmpty(1).Min();
            cards.Insert(0, new CardLayout { Id = cardId, Order = first - 1 });
        }
    }

    private void OnApplicabilityInputChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(HasCombat) or nameof(HasShip))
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

    /// <summary>Ctrl+1..9.</summary>
    public void SelectTabByIndex(int oneBased) => WorkspaceTabs.SelectByIndex(oneBased);

    /// <summary>Tab strip: the "+" button.</summary>
    [RelayCommand]
    private void AddTab() => WorkspaceTabs.Add();
}
