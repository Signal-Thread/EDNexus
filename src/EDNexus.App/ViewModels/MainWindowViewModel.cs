using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDNexus.App.Services.Modes;
using EDNexus.App.Views;
using EDNexus.Core;
using EDNexus.Core.Dev;
using EDNexus.Core.Overlay;
using EDNexus.Core.Overlay.Widgets;
using EDNexus.Core.Settings;
using EDNexus.Core.Voice;
using Nexus.UI.Dashboard;
using Nexus.Core.Radio;
using Nexus.Core.Dashboard;


namespace EDNexus.App.ViewModels;

/// <summary>
/// Dashboard shell. Owns the engine host, the refresh timer, and the collection of self-contained
/// <see cref="CardViewModel"/>s; each card pulls its own slice from the state snapshot every tick.
/// The engine mutates state on a background thread, so rather than binding to it directly we pull a
/// snapshot onto the UI thread a few times a second — simple, and it coalesces event bursts into
/// steady updates.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly Bootstrap _boot;
    private readonly DeveloperMode _dev = new();
    private readonly Random _rng = new();
    private readonly DashboardContext _context;

    // The radio lives as long as the app, not the engine host: it isn't journal-driven, and the host
    // is rebuilt on "reset to live" / leaving developer mode, which must not stop the music.
    private readonly Telemetry.RadioUsageTracker _radioUsage;
    private readonly RadioPlayerService _radioService;
    private readonly RadioPlayerSelector _radio;

    private EngineHost _host;
    private DispatcherTimer? _timer;

    // Engine lifecycle. Starting a host replays the latest journal, which on a multi-MB file takes
    // long enough to freeze the window, so it runs off the UI thread; until it finishes the cards
    // are not refreshed (they would be reading state mid-replay). _transition serialises host
    // rebuilds, and _hostFailed marks an engine that could not be (re)built so the tick stops
    // reading the disposed one.
    private bool _loading;
    private bool _hostFailed;
    private Task _transition = Task.CompletedTask;
    private int _disposed;

    public MainWindowViewModel(Bootstrap boot)
    {
        _boot = boot;
        _showOrbitOSNotice = boot.Settings.ShouldShowOrbitOSNotice();
        // The delayed volume save runs on the UI thread, where the rest of the app edits the same
        // settings object, so the two never serialize and mutate it at once.
        _radioService = new RadioPlayerService(_boot.Settings, _boot.Store,
            postSave: save => Dispatcher.UIThread.Post(save), identity: EDNexus.Core.EDNexusApp.Identity);
        _radio = new RadioPlayerSelector(_radioService, () => _boot.Dev.Enabled);
        // Stream events arrive off the UI thread, independent of the 250 ms refresh tick.
        _radio.Changed += () => Dispatcher.UIThread.Post(RefreshRadio);
        // Usage statistics follow the real player only; the developer-mode one is simulated.
        _radioUsage = new Telemetry.RadioUsageTracker(_boot.Usage);
        _radioService.Changed += () => _radioUsage.Observe(_radioService.Snapshot);
        _host = BuildHost();
        // Reads `_host` at event time, so a host swapped in by ResetToLive() is the one updated.
        _boot.DiscordSettingsChanged += OnDiscordSettingsChanged;
        _context = new DashboardContext(
            () => _host,
            () => _boot.Dev.Enabled,
            _rng,
            () => _boot.Settings.Engineering,
            goals => _boot.ApplyEngineeringGoals(goals),
            onFootMode => _boot.ApplyEngineeringOnFootMode(onFootMode),
            (kind, id, grade) => _boot.ApplyOnFootPin(kind, id, grade),
            () => _boot.Settings.Route,
            route => _boot.ApplySavedRoute(route),
            () => _boot.Settings.Mining,
            prices => _boot.LearnCommodityPrices(prices),
            now => _boot.EnsureMiningSessionDate(now),
            (when, credits) => _boot.RecordMiningRefined(when, credits),
            (unit, price) => _boot.RecordMiningSpot(unit, price),
            _radio,
            () => _boot.Settings.Colonisation.SharedProjectLookup,
            () => _boot.Settings.Shopping,
            shopping => _boot.ApplyShoppingSettings(shopping),
            () => _boot.Settings.Goals,
            goals => _boot.ApplyGoals(goals));
        _context.Usage = _boot.Usage;
        _allCards = CreateCards(_context);
        _isCompact = boot.Settings.Dashboard.Compact;

        Cards = new ObservableCollection<CardViewModel>();
        _context.FindToBuy = FindToBuy;
        _context.PlotRouteTo = PlotRouteTo;
        _context.GetCarrierSettings = () => _boot.Settings.Carrier;
        _context.SaveCarrierSettings = carrier => _boot.ApplyCarrierSettings(carrier);

        ApplySavedLayout();
        // Kept from the first run on, or the next start would take this for an existing install's untouched layout.
        if (_boot.Store.IsNewInstall) SaveLayout();
        foreach (var card in _allCards) card.LayoutChanged += _ => SaveLayout();
        PopOuts = new PopOuts(_allCards, _boot.Settings.Dashboard, _boot.ApplyWorkspaces);
        PopOuts.Changed += RefreshSlot;

        DevMode = _boot.Dev.Enabled;
        UpdateJournalStatus();
        RefreshPrivacyStatus();

        // Listen for background updater notifications so the UI can show a bottom update bar.
        Nexus.UI.Services.AutoUpdateService.UpdateDownloaded += path =>
        {
            // Marshal to the UI thread
            Dispatcher.UIThread.Post(() =>
            {
                UpdatePath = path;
                UpdateAvailable = true;
                System.Diagnostics.Trace.TraceInformation($"UI: UpdateDownloaded event received path={path}");
            });
        };
    }

    /// <summary>Every card the dashboard has, in the shipped order. A new card is registered here.</summary>
    internal static List<CardViewModel> CreateCards(DashboardContext context) => new()
    {
        // First by default: it took over the Location card, which used to lead the dashboard.
        new ExplorationCardViewModel(context),
        new ExplorationSessionCardViewModel(context),
        new RegionSurveyCardViewModel(context),
        new ShipCardViewModel(context),
        new MaterialsCardViewModel(context),
        new OnFootMaterialsCardViewModel(context),
        new EngineeringCardViewModel(context),
        new EngineersCardViewModel(context),
        new CargoCardViewModel(context),
        new RouteCardViewModel(context),
        new TradeCardViewModel(context),
        new ServicesCardViewModel(context),
        new ColonisationCardViewModel(context),
        new ShoppingListCardViewModel(context),
        new MarketCardViewModel(context),
        new CarrierCardViewModel(context),
        new MiningCardViewModel(context),
        new GroundTargetsCardViewModel(context),
        new MissionsCardViewModel(context),
        new RamTahCardViewModel(context),
        new SiteSurveysCardViewModel(context),
        new SessionCardViewModel(context),
        new GoalsCardViewModel(context),
        new CommunityGoalsCardViewModel(context),
        new RanksCardViewModel(context),
        new BountiesCardViewModel(context),
        new StatsCardViewModel(context),
        new PowerplayCardViewModel(context),
        new FactionsCardViewModel(context),
        new GalnetCardViewModel(context),
        new RadioCardViewModel(context),
    };

    /// <summary>
    /// The cards on the active workspace, in display order. This is what the dashboard binds to;
    /// hidden cards stay in it (and in the settings list) so they can be shown again.
    /// </summary>
    public ObservableCollection<CardViewModel> Cards { get; }

    // Every card the app has, created once. Switching workspace only changes which of these are in
    // Cards, so a card keeps its live state (and keeps updating) while off-screen.
    private readonly List<CardViewModel> _allCards;
    private WorkspaceSession _session = null!; // set by ApplySavedLayout() in the constructor

    /// <summary>The workspaces (pages), in tab order. Never empty. Read-only: change them through this view model.</summary>
    public IReadOnlyList<Workspace> Workspaces => _session.Workspaces;

    /// <summary>The workspace currently shown.</summary>
    public Workspace ActiveWorkspace => _session.Active;

    /// <summary>Raised after the workspace list or the active workspace changes.</summary>
    public event Action? WorkspacesChanged;

    /// <summary>The tab strip: tabs, selection, and tab management. Bound by the main window.</summary>
    public WorkspaceTabs WorkspaceTabs { get; private set; } = null!; // set by ApplySavedLayout()

    /// <summary>Which cards are in their own windows. The main window opens and closes the windows to match.</summary>
    public PopOuts PopOuts { get; }

    // The dashboard picks a card's template when the card is put in its list, so put it there again.
    private void RefreshSlot(DashboardCard card)
    {
        var index = Cards.IndexOf((CardViewModel)card);
        if (index >= 0) Cards[index] = Cards[index];
    }

    /// <summary>
    /// True while the commander is dragging a card or renaming a tab; an automatic mode switch waits
    /// until it ends. Set by the view.
    /// </summary>
    public bool IsInteracting
    {
        get => _isInteracting;
        set
        {
            if (_isInteracting == value) return;
            _isInteracting = value;
            if (!value) InteractionEnded?.Invoke();
        }
    }
    private bool _isInteracting;

    /// <summary>Raised when <see cref="IsInteracting"/> goes back to false.</summary>
    public event Action? InteractionEnded;

    /// <summary>
    /// Show another workspace as the commander's own choice. Re-applies that page's arrangement to the
    /// existing card view models; nothing is recreated, so card state survives the switch. Unknown ids
    /// are ignored. Must be called on the UI thread (it rebuilds <see cref="Cards"/>).
    /// </summary>
    public void SelectWorkspace(string? id) => SelectWorkspace(id, remember: true);

    /// <summary>
    /// Show another workspace. <paramref name="remember"/> false is an automatic switch (activity
    /// modes): the page is shown but the app still opens on the commander's last choice.
    /// </summary>
    public void SelectWorkspace(string? id, bool remember)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (id is not null) WorkspaceTabs.Select(id, remember);
    }

    /// <summary>
    /// Apply the activity-mode settings: when modes are on, every enabled mode gets a tab (existing tabs
    /// are kept as they are), and the switcher re-decides against the current detector state.
    /// </summary>
    public void ApplyModeSettings()
    {
        WorkspaceTabs.ApplyModes(_boot.Settings.Modes);
        _modeSwitcher?.OnActiveModesChanged(_host.Modes.ActiveModes);
    }

    /// <summary>Tab strip: show a tab (click).</summary>
    [RelayCommand]
    private void SelectTab(string? id) => SelectWorkspace(id);

    /// <summary>Tab strip: Ctrl+1..9.</summary>
    [RelayCommand]
    private void SelectTabByIndex(string? oneBased)
    {
        if (!int.TryParse(oneBased, out var n)) return;
        WorkspaceTabs.SelectByIndex(n);
    }

    /// <summary>Tab strip: the "+" button.</summary>
    [RelayCommand]
    private void AddTab() => WorkspaceTabs.Add();

    /// <summary>Tab menu: move left.</summary>
    [RelayCommand]
    private void MoveTabLeft(string? id) { if (id is not null) WorkspaceTabs.MoveLeft(id); }

    /// <summary>Tab menu: move right.</summary>
    [RelayCommand]
    private void MoveTabRight(string? id) { if (id is not null) WorkspaceTabs.MoveRight(id); }

    /// <summary>
    /// Delete a tab (the view confirms first). Deleting a mode tab turns that mode off, so its next
    /// trigger has nowhere to go until the commander turns it back on.
    /// </summary>
    public bool DeleteTab(string id)
    {
        var mode = _session.Find(id)?.ModeId;
        if (!WorkspaceTabs.Delete(id)) return false;
        _modeSwitcher?.OnTabDeleted();
        if (mode is not null && _boot.Settings.Modes.IsModeOn(mode))
        {
            _boot.Settings.Modes.DisabledModes.Add(mode);
            _boot.SaveModeSettings();
        }
        return true;
    }

    // The Region Survey card hands its next system to the Route plotter, which, like the Trade card for
    // "Find to buy", may be on another page (or none): bring it on screen first.
    private void PlotRouteTo(string from, string to)
    {
        var route = _allCards.OfType<RouteCardViewModel>().FirstOrDefault();
        if (route is null) return;
        BringOnScreen(route);
        if (from.Length > 0) route.RouteFrom = from;
        route.RouteTo = to;
    }

    private void BringOnScreen(CardViewModel card)
    {
        if (card.IsPoppedOut)
        {
            PopOuts.Activate(card);
            return;
        }
        if (Cards.Contains(card)) return;
        if (_session.FindContaining(card.Id) is { } home) SelectWorkspace(home.Id);
        else
        {
            // On no page at all: put it on this one rather than lose the request.
            WorkspaceLayout.SetMembership(_session.Active, new CardDefaults(card.Id, card.DefaultWidth), true);
            Rearrange(_session.Active.Cards);
        }
    }

    // "Find to buy" drives the Trade card, which may be on another page (or none). Bring it on screen
    // first, otherwise the search would run on a card nobody can see.
    private void FindToBuy(string commodity)
    {
        var trade = _allCards.OfType<TradeCardViewModel>().FirstOrDefault();
        if (trade is null) return;

        BringOnScreen(trade);
        trade.BeginBuySearch(commodity);
    }

    /// <summary>
    /// The live Twitch stream-card publisher of the current host, for the settings dialog's preview
    /// and publish-status line. Read through the field rather than cached, since
    /// <see cref="ResetToLive"/> replaces the host.
    /// </summary>
    public EDNexus.Core.Twitch.TwitchStreamCardService? TwitchCard => _host.TwitchCard;

    /// <summary>The live Inara reporter, for the settings dialog's rate-limit warning (read through the field, as for <see cref="TwitchCard"/>).</summary>
    public EDNexus.Core.Reporting.InaraBridge? Inara => _host.Inara;

    /// <summary>
    /// <see cref="EDNexus.Core.Twitch.TwitchStreamCardService.PublishCompleted"/> from whichever
    /// engine is current. Subscribe here rather than on <see cref="TwitchCard"/>: leaving developer
    /// mode rebuilds the engine, and a subscription to the old card would go quiet.
    /// </summary>
    public event Action<EDNexus.Core.Twitch.StreamStatePublishResult>? TwitchPublishCompleted;

    /// <summary><see cref="EDNexus.Core.Twitch.TwitchStreamCardService.ReauthRequired"/> from whichever engine is current.</summary>
    public event Action? TwitchReauthRequired;

    // --- Dashboard layout: order, visibility, width and collapse, persisted per card. ---

    /// <summary>Compact density is on. The card host takes its "compact" style class from this.</summary>
    [ObservableProperty] private bool _isCompact;

    partial void OnIsCompactChanged(bool value)
    {
        WorkspaceTabs.CompactWidths = value;
        _boot.ApplyCompactDensity(value);
    }

    // The cards on the active page: what reset and import operate on. Secondary cards collapse on the Main page
    // only: on any other the commander, or the activity, asked for exactly these cards.
    private IEnumerable<CardDefaults> CardDefaults() => Cards.Select(c => new CardDefaults(c.Id,
        IsCompact ? DashboardCard.NarrowWidth : c.DefaultWidth,
        _session.ActiveId == Workspace.DefaultId && EliteDashboard.SecondaryCards.Contains(c.Id)));

    // Someone who already uses the app but never changed the layout keeps every card open.
    private IEnumerable<CardDefaults> AllCardDefaults()
        => _allCards.Select(c => new CardDefaults(c.Id, c.DefaultWidth,
            _boot.Store.IsNewInstall && EliteDashboard.SecondaryCards.Contains(c.Id)));

    /// <summary>
    /// Resolve the saved workspaces (migrating a pre-workspace layout into a single default one) and
    /// show the active one. Tolerant by design: a saved entry for a card that no longer exists is
    /// dropped, and a card added since the layout was saved keeps its defaults and lands at the end
    /// of the first workspace rather than vanishing.
    /// </summary>
    private void ApplySavedLayout()
    {
        _session = new WorkspaceSession(AllCardDefaults(), _boot.Settings.Dashboard, EliteDashboard.RetiredCards);
        Rearrange(_session.Active.Cards);
        WorkspaceTabs = new WorkspaceTabs(_session,
            _allCards.Select(c => new WorkspaceCard(c.Id, c.Title, c.DefaultWidth)).ToList(),
            CurrentLayout, Rearrange, SaveLayout, EliteWorkspaceModes.Instance) { CompactWidths = IsCompact };
        WorkspaceTabs.Changed += () => WorkspacesChanged?.Invoke();

        _modeSwitcher = new ModeSwitcher(new ModeSwitchTarget(this), () => _boot.Settings.Modes);
        WorkspaceTabs.UserSelected += id => _modeSwitcher.OnUserSelected(id);
        InteractionEnded += () => _modeSwitcher.OnInteractionEnded();
        WorkspaceTabs.ApplyModes(_boot.Settings.Modes);
    }

    private ModeSwitcher? _modeSwitcher;

    /// <summary>The tabs as the mode switcher drives them.</summary>
    private sealed class ModeSwitchTarget(MainWindowViewModel vm) : IModeSwitchTarget
    {
        public string ActiveWorkspaceId => vm._session.ActiveId;
        public string? FindModeTab(string modeId) => vm.WorkspaceTabs.FindModeTab(modeId);
        public bool Exists(string workspaceId) => vm.WorkspaceTabs.Exists(workspaceId);
        public bool IsInteracting => vm.IsInteracting;
        public void AutoSelect(string workspaceId) => vm.WorkspaceTabs.Select(workspaceId, remember: false);
    }

    /// <summary>Put <see cref="Cards"/> into the given order and push each card's settings onto it.</summary>
    private void Rearrange(IReadOnlyList<CardLayout> layout)
    {
        var byId = _allCards.ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);

        var ordered = new List<CardViewModel>();
        foreach (var entry in layout.OrderBy(c => c.Order))
        {
            if (!byId.TryGetValue(entry.Id, out var card)) continue;
            card.ApplyLayout(entry.Visible, entry.Width, entry.Collapsed, entry.Column);
            ordered.Add(card);
        }

        // Rebuild in place so the bound ItemsControl re-renders in the new order.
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
            Collapsed = c.LayoutCollapsed,
            Column = c.Column,
        }).ToList();

    /// <summary>Snapshot the current arrangement and persist it.</summary>
    private void SaveLayout()
    {
        _session.WriteTo(_boot.Settings.Dashboard, CurrentLayout());
        _boot.ApplyWorkspaces();
    }

    /// <summary>Move a card one place earlier in the flow.</summary>
    [RelayCommand]
    private void MoveCardUp(string? id) => MoveCard(id, -1);

    /// <summary>Move a card one place later in the flow.</summary>
    [RelayCommand]
    private void MoveCardDown(string? id) => MoveCard(id, +1);

    private void MoveCard(string? id, int delta)
    {
        if (string.IsNullOrEmpty(id)) return;

        Rearrange(DashboardLayout.Move(CurrentLayout(), id, delta));
        SaveLayout();
    }

    /// <summary>
    /// Drop a card into a column, above <paramref name="beforeId"/> or at the bottom of that column
    /// when it is null. <paramref name="renderedColumns"/> is where every visible card currently
    /// sits on screen: the cards still on automatic placement are fixed there first, so arranging
    /// one card does not shuffle the ones the commander has already looked at. UI thread only.
    /// </summary>
    public void PlaceCard(string id, int column, string? beforeId, IReadOnlyDictionary<string, int> renderedColumns)
    {
        if (string.IsNullOrEmpty(id)) return;

        var pinned = DashboardLayout.Pin(CurrentLayout(), renderedColumns);
        Rearrange(DashboardLayout.MoveTo(pinned, id, column, beforeId));
        SaveLayout();
    }

    /// <summary>
    /// Restore the shipped order, widths and visibility. Popped-out cards come back to the dashboard and their
    /// windows' places are forgotten, so this is also the way out when a window cannot be found.
    /// </summary>
    [RelayCommand]
    private void ResetLayout()
    {
        PopOuts.Reset();
        Rearrange(DashboardLayout.Defaults(CardDefaults()));
        SaveLayout();
    }

    /// <summary>The current arrangement as portable JSON, for sharing between machines.</summary>
    public string ExportLayoutJson() => EliteDashboard.LayoutFile.Write(CurrentLayout());

    /// <summary>
    /// Apply an exported arrangement. Returns false when the file isn't an EDNexus layout, leaving
    /// the dashboard untouched — a bad import should be a no-op, not a wrecked dashboard.
    /// </summary>
    public bool ImportLayoutJson(string? json)
    {
        if (EliteDashboard.LayoutFile.TryRead(json) is not { } imported) return false;

        // Merge rather than replace, so a layout from a different build still lands sensibly:
        // cards it doesn't mention keep their defaults, and ones this build lacks are dropped.
        Rearrange(DashboardLayout.Merge(CardDefaults(), imported, EliteDashboard.RetiredCards));
        SaveLayout();
        return true;
    }

    /// <summary>Create a fresh engine host and wire crash reporting and voice callouts to its bus.</summary>
    private EngineHost BuildHost()
    {
        // Passing settings wires the EDDN/Inara reporters (still gated on their per-service opt-in).
        // While developer mode is on, reporting is paused so fabricated events never reach EDDN/Inara.
        var host = new EngineHost(
            settings: _boot.Settings,
            reportingSuppressed: () => _boot.Dev.Enabled,
            twitchCleanup: _boot.TwitchCleanup);
        _boot.Crash.Attach(host.Bus, host.State); // report journal handler errors; redact the CMDR name
        // Activity modes: the detector raises off the UI thread; only the current host's changes count.
        host.Modes.ActiveModesChanged += () => Dispatcher.UIThread.Post(() =>
        {
            if (ReferenceEquals(_host, host)) _modeSwitcher?.OnActiveModesChanged(host.Modes.ActiveModes);
        });
        host.WatcherError += ex => _boot.Crash.Capture(ex, "journal-watcher"); // throttled per fault; a dead watcher is not silent

        // The stream card talks to a network service and can fail in several distinct ways. Without
        // this the only feedback is a label in the settings dialog, so a commander whose card never
        // appears has nothing to send us and nothing to read.
        if (host.TwitchCard is { } twitchCard)
        {
            twitchCard.PublishCompleted += result =>
            {
                if (result.IsSuccess) Trace.TraceInformation("Twitch: stream card published.");
                else Trace.TraceWarning($"Twitch: stream card publish failed ({result.Status}) — {result.Error}");
                UpdateTwitchWarning(result);
                TwitchPublishCompleted?.Invoke(result);
            };
            twitchCard.ReauthRequired += () =>
            {
                Trace.TraceWarning("Twitch: the backend rejected this machine's token; publishing stopped until re-login.");
                TwitchReauthRequired?.Invoke();
            };
        }
        host.CarrierShareFaulted += OnCarrierShareFaulted;
        host.VoiceCallouts.CalloutRaised += OnVoiceCalloutRaised;

        // The dev-mode radio simulation listens on this host's bus, where the 🎲 publishes.
        _radio.AttachSimulation(host.Bus);

        // One plugin runtime per engine (a bridge is bound to one bus). Built here, before the engine
        // starts publishing, but nothing is loaded until the journal replay has finished (see
        // StartHostAsync). Never throws: a plugin problem must not stop the engine being built.
        _boot.Plugins.Attach(host.Bus, host.State);
        return host;
    }

    /// <summary>Speak a callout through the configured voice, unless voice is off or this kind is silenced.</summary>
    private void OnVoiceCalloutRaised(VoiceCallout callout)
    {
        var voice = _boot.Settings.Voice;
        if (!voice.Enabled) return;
        if (voice.DisabledCallouts.Contains(callout.Kind.ToString())) return;
        _boot.Voice.Speak(callout.Text);
    }

    public void Start()
    {
        if (_boot.Settings.Overlay.Enabled) _boot.Overlay.Show();
        _radioService.RestoreAsync().Forget("Radio: restore"); // resumes the last station off the UI thread
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) =>
        {
            Refresh();
            CloseIfGameExited();
        };
        _timer.Start();

        // Warm the engine from the journal in the background; the window is already up and shows
        // "Loading journal…" until the replay is done.
        _transition = StartHostAsync(_host);
        Refresh();
    }

    /// <summary>Idempotent: the app's shutdown path reaches this from more than one event.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        _timer?.Stop();
        _boot.DiscordSettingsChanged -= OnDiscordSettingsChanged;
        _boot.Overlay.Hide();
        try
        {
            _radioUsage.Flush();     // the listen in progress, before crash reporting flushes on exit
            _radioService.Dispose(); // also flushes a debounced volume save
        }
        finally
        {
            // Plugins go before the engine they read from. Bounded: a plugin stuck in a handler
            // must not hold up closing, and the process is ending anyway.
            if (!_boot.Plugins.ShutdownForExit(TimeSpan.FromSeconds(3)))
                Trace.TraceWarning("Plugins: still shutting down at exit; abandoning them.");

            // App exit only (a host rebuild goes through RebuildHost): the card must not stay public
            // after the app has gone. Bounded, so an unreachable EBS cannot hold up closing; whatever
            // does not finish is in the cleanup queue and is retried on the next launch.
            try { _host.TakeTwitchCardOffAirForExit(TimeSpan.FromSeconds(2)); }
            catch (Exception ex) { Trace.TraceWarning($"Twitch: could not take the card off the air on exit: {ex.Message}"); }
            try
            {
                _host.Dispose();
            }
            catch (ObjectDisposedException)
            {
                // A rebuild that failed part-way already tore this engine down.
            }
        }
    }

    /// <summary>
    /// Replay the journal on a worker thread and flip the loading flag when it is done. The engine's
    /// own watcher already runs off the UI thread, so this only moves the initial warm-up there too.
    /// </summary>
    private async Task StartHostAsync(EngineHost host)
    {
        _loading = true;
        UpdateJournalStatus();
        try
        {
            await Task.Run(host.Start);
        }
        catch (Exception ex)
        {
            // A journal the replay can't get through must not take the app down with it: carry on
            // with whatever state was built, and say so.
            Trace.TraceError($"Engine start failed: {ex}");
            _boot.Crash.Capture(ex);
        }
        finally
        {
            _loading = false;
        }

        UpdateJournalStatus();
        Refresh();

        // Plugins load last and off the UI thread, on every engine start, so nothing a plugin does can
        // delay the dashboard. The task never faults; a failing plugin is contained and traced.
        // (PluginService also refuses once the app is exiting; this just skips the call.)
        if (_disposed == 0)
            _boot.Plugins.StartAsync().Forget("Plugins: start");
    }

    private void UpdateJournalStatus()
        => JournalStatus = _hostFailed ? "✕ The engine failed to restart — restart EDNexus"
            : _loading ? "⏳ Loading journal…"
            : _host.JournalFound ? $"● Watching  {_host.JournalDirectory}"
            : "✕ Journal folder not found — set EDNEXUS_JOURNAL_DIR";

    /// <summary>True while the cards must not read the engine: it is replaying, being rebuilt, or gone.</summary>
    private bool EngineUnavailable => _loading || _hostFailed || _disposed != 0;

    /// <summary>Push saved Discord Rich Presence settings onto the live engine (connect/disconnect, privacy).</summary>
    private void OnDiscordSettingsChanged(DiscordSettings settings) => _host.ApplyDiscordSettings(settings);

    [ObservableProperty] private string _journalStatus = "";

    /// <summary>
    /// A warning, shown on the main window, that the stream card is failing for a reason the commander
    /// cannot fix (Twitch refusing the backend's credentials). Empty when there is nothing to say. The
    /// Settings window's status line is only seen with Settings open; this is seen while playing.
    /// </summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasTwitchWarning))] private string _twitchWarning = "";

    public bool HasTwitchWarning => TwitchWarning.Length > 0;

    /// <summary>Raises or clears <see cref="TwitchWarning"/> from a publish result; runs on the UI thread, since results arrive on the publisher's.</summary>
    private void UpdateTwitchWarning(EDNexus.Core.Twitch.StreamStatePublishResult result)
    {
        if (EDNexus.Core.Twitch.StreamCardWarning.For(result) is { } warning)
            Dispatcher.UIThread.Post(() => TwitchWarning = warning);
        else if (EDNexus.Core.Twitch.StreamCardWarning.Clears(result))
            Dispatcher.UIThread.Post(() => TwitchWarning = "");
    }

    /// <summary>
    /// The releases page OrbitOS, the Star Citizen app, ships from (one tag releases both apps, ADR 0001).
    /// </summary>
    public const string OrbitOSReleasesUrl = "https://github.com/" + Nexus.Core.AppIdentity.DefaultRepository + "/releases/latest";

    /// <summary>
    /// A one-time notice for commanders who had Star Citizen mode on: it moved to its own app, OrbitOS.
    /// Shown until dismissed (see <see cref="AppSettings.ShouldShowOrbitOSNotice"/>).
    /// </summary>
    [ObservableProperty] private bool _showOrbitOSNotice;

    /// <summary>Hides the OrbitOS notice for good.</summary>
    [RelayCommand]
    private void DismissOrbitOSNotice()
    {
        ShowOrbitOSNotice = false;
        _boot.DismissOrbitOSNotice();
    }

    /// <summary>Opens the releases page where OrbitOS can be downloaded.</summary>
    [RelayCommand]
    private void OpenOrbitOSReleases()
    {
        try { Process.Start(new ProcessStartInfo(OrbitOSReleasesUrl) { UseShellExecute = true })?.Dispose(); }
        catch { /* no browser registered: nothing useful to do */ }
    }

    /// <summary>
    /// An error, shown in red on the main window, that Raven Colonial carrier sharing stopped itself
    /// (its API key was refused, or a second tool is reporting the same carrier). Empty when there is
    /// nothing to say. It stays until the commander dismisses it or switches sharing back on, because
    /// the setting is already off and nothing else would ever tell them.
    /// </summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasCarrierShareError))] private string _carrierShareError = "";

    public bool HasCarrierShareError => CarrierShareError.Length > 0;

    /// <summary>Clears <see cref="CarrierShareError"/>; also called when the commander switches sharing back on.</summary>
    [RelayCommand]
    public void DismissCarrierShareError() => CarrierShareError = "";

    /// <summary>Same as <see cref="DismissCarrierShareError"/>, named for the Settings window's call.</summary>
    public void ClearCarrierShareError() => DismissCarrierShareError();

    /// <summary>
    /// Carrier sharing stopped itself: persist that it is off and put the reason in front of the commander.
    /// Called on the sharing worker's thread; the engine has already switched it off in memory, which is
    /// what stops the sending. The save is posted to the UI thread because that is where every other edit
    /// of the shared settings happens, so serialising them cannot race a change.
    /// </summary>
    private void OnCarrierShareFaulted(EDNexus.Core.Colonisation.CarrierShareFault fault)
        => Dispatcher.UIThread.Post(() =>
        {
            try { _boot.ApplyShareCarrierCargo(false, _boot.Settings.Colonisation.RavenApiKey); }
            catch (Exception ex) { Trace.TraceError("Settings: could not save that carrier sharing was switched off: " + ex.Message); }
            CarrierShareError = fault.Message;
        });

    [ObservableProperty] private string _privacyStatus = "";
    [ObservableProperty] private string _commanderName = "—";
    [ObservableProperty] private string _balance = "0 cr";
    [ObservableProperty] private string _lastUpdated = "—";
    [ObservableProperty] private bool _devMode;

    // Update bar: set when a background updater has downloaded a new build.
    [ObservableProperty] private bool _updateAvailable;
    [ObservableProperty] private string _updatePath = "";

    // --- Radio: a compact title-bar transport (play/pause, next, previous). Stations and their
    // stream URLs live in RadioStationCatalog; the streaming happens in the app-lifetime
    // RadioPlayerService. Controls act on _radio.Active, the same player the Space Radio card
    // drives (the simulation while developer mode is on). ---

    [ObservableProperty] private string _radioStationName = "Radio off";
    [ObservableProperty] private string _radioPlayPauseGlyph = "▶";
    [ObservableProperty] private string _radioTooltip = "Play the radio";

    /// <summary>The song/artist on air, shown under the station name; empty when there is none.</summary>
    [ObservableProperty] private string _radioNowPlaying = "";
    [ObservableProperty] private bool _radioHasNowPlaying;

    /// <summary>True while the transport drives the developer-mode simulation (shows a SIM marker).</summary>
    [ObservableProperty] private bool _radioIsSimulated;

    /// <summary>Tooltip on the SIM marker.</summary>
    public string RadioSimTooltip => RadioDisplay.SimulationTooltip;

    /// <summary>Mirror the active player's snapshot onto the bindable properties above.</summary>
    private void RefreshRadio()
    {
        // Same wording as the Space Radio card: both come from RadioDisplay. The glyph shows what
        // clicking will do (see RadioPlayerService.ToggleActionFor).
        var s = _radio.Active.Snapshot;
        var d = RadioDisplay.From(s);
        RadioIsSimulated = _radio.IsSimulated;
        RadioStationName = s.Station?.Name ?? "No station tuned";
        RadioPlayPauseGlyph = d.PlayPauseGlyph;
        RadioTooltip = d.PlayPauseTooltip;
        RadioNowPlaying = d.NowPlaying ?? "";
        RadioHasNowPlaying = d.NowPlaying is not null;
    }

    /// <summary>
    /// Turn the radio feature on or off from Settings. Turning it off stops playback and clears the
    /// resume-on-launch intent (see <see cref="RadioPlayerService.SetEnabledAsync"/>). Always the
    /// real player, because this is a saved preference, not developer-mode state. The dialog only
    /// calls it when the commander actually changed the checkbox.
    /// </summary>
    public void ApplyRadioEnabled(bool enabled) => _radioService.SetEnabledAsync(enabled).Forget("Radio: enable/disable");

    [RelayCommand]
    private Task RadioPlayPause() => _radio.Active.TogglePlayPauseAsync();

    [RelayCommand]
    private Task RadioNext() => _radio.Active.NextStationAsync();

    [RelayCommand]
    private Task RadioPrevious() => _radio.Active.PreviousStationAsync();

    [RelayCommand]
    private async Task OpenSettings()
    {
        var owner = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        var dialog = new SettingsWindow(_boot, this);
        if (owner is not null) await dialog.ShowDialog(owner);
        else dialog.Show();
        RefreshPrivacyStatus();
        DevMode = _boot.Dev.Enabled; // reflect a dev-mode toggle made in the settings dialog
    }

    /// <summary>
    /// Switch developer mode (runtime-only, never persisted). Called by the settings dialog on Save.
    /// </summary>
    public void SetDeveloperMode(bool enabled)
    {
        var wasDev = _boot.Dev.Enabled;

        // While developer mode is on the radio UI drives a simulation and can't reach the real
        // player, so silence a real stream on the way in (keeping its resume-on-launch intent and
        // writing nothing) and restart it on the way out, but only if entering is what stopped it.
        if (!wasDev && enabled) _radioService.SuspendForDeveloperModeAsync().Forget("Radio: suspend for developer mode");

        if (wasDev && !enabled)
        {
            // Leaving developer mode has to discard the fabricated state as well as the banner: those
            // events went through the real bus into the real CommanderState, so without a rebuild the
            // cards keep showing invented systems and cargo that no longer have a dev-mode label on
            // them. The flag flips only once the fabricated engine is gone, so it never gets a moment
            // unsuppressed in which to report to EDDN/Inara or Discord. The teardown and the journal
            // replay run off the UI thread, so the rest of this finishes when they do.
            LeaveDeveloperModeAsync().Forget("Developer mode: leave");
            return;
        }

        _boot.Dev.Enabled = enabled;

        // Entering developer mode suppresses Discord presence; clear the real one right away
        // rather than leaving it up until the first fabricated event arrives.
        if (!wasDev && _boot.Dev.Enabled && !_hostFailed) _host.RefreshDiscordPresence();

        DevMode = _boot.Dev.Enabled;
        RefreshRadio(); // the transport switches between the real player and the simulation
    }

    private async Task LeaveDeveloperModeAsync()
    {
        await RebuildHostAsync(beforeRebuild: () => _boot.Dev.Enabled = false);
        DevMode = _boot.Dev.Enabled;
        if (!DevMode) _radioService.ResumeAfterDeveloperModeAsync().Forget("Radio: resume after developer mode");
        RefreshRadio();
    }

    [RelayCommand]
    private void OpenUpdateFolder()
    {
        if (string.IsNullOrEmpty(UpdatePath)) return;
        try
        {
            var dir = Path.GetDirectoryName(UpdatePath) ?? Path.GetTempPath();
            var psi = new ProcessStartInfo
            {
                FileName = dir,
                UseShellExecute = true
            };
            Process.Start(psi);
        }
        catch { }
    }

    [RelayCommand]
    private async Task InstallUpdate()
    {
        if (string.IsNullOrEmpty(UpdatePath)) return;

        // Only a download the updater verified against its published checksum is ever offered.
        var verifiedSha = Nexus.UI.Services.AutoUpdateService.LastVerifiedSha256;
        var installerPath = UpdatePath;
        if (string.IsNullOrEmpty(verifiedSha))
        {
            Trace.TraceWarning("Update: no verified checksum for the downloaded installer; not installing");
            return;
        }

        var owner = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        var dlg = new EDNexus.App.Views.ConfirmInstallWindow();
        dlg.SetDetails(installerPath, verifiedSha);
        if (owner is null)
        {
            // No owner (rare in tests). Show non-modal confirmation and abort install — safer than auto-running.
            dlg.Show();
            return;
        }

        var result = await dlg.ShowDialog<bool>(owner);
        if (!result) return;

        // Re-hash right before running it, so a file swapped on disk since the check (or while the dialog
        // was open) is refused rather than launched elevated.
        if (!await Task.Run(() => Nexus.Core.Updates.UpdateChecker.HashMatches(installerPath, verifiedSha)))
        {
            Trace.TraceWarning($"Update: {installerPath} failed re-verification; not installing");
            UpdateAvailable = false;
            UpdatePath = "";
            return;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = installerPath,
                UseShellExecute = true
            };
            Process.Start(psi)?.Dispose();
        }
        catch (Exception ex)
        {
            // Launch failed (e.g. UAC declined) — stay open so the user isn't left with nothing running.
            Trace.TraceWarning($"Update: failed to launch installer {installerPath}: {ex.Message}");
            return;
        }

        // The installer can't replace EDNexus's files while this process holds them open, so exit
        // once it's launched. Shutdown raises ShutdownRequested, which disposes the engine.
        Trace.TraceInformation($"Update: launched installer {installerPath}; shutting down so it can complete");
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }

    private void RefreshPrivacyStatus()
        => PrivacyStatus = _boot.Crash.IsActive ? "crash reporting on" : "crash reporting off";

    // --- Developer mode: fabricate random-but-valid state through the real event pipeline. ---

    /// <summary>Reshuffle a single card by publishing its sample events onto the live bus.</summary>
    [RelayCommand]
    private void RandomizeCard(string cardKey)
    {
        if (EngineUnavailable) return;
        _dev.Randomize(_host.Bus, _rng, cardKey);
        Refresh();
    }

    /// <summary>Reshuffle every card at once.</summary>
    [RelayCommand]
    private void RandomizeAll()
    {
        if (EngineUnavailable) return;
        _dev.Randomize(_host.Bus, _rng);
        // The voice sample always ends on an almost empty tank, which would turn every card's frame red every time.
        _dev.Randomize(_host.Bus, _rng, "ship");
        Refresh();
    }

    /// <summary>Discard fabricated state and re-warm from the real journal by rebuilding the engine.</summary>
    [RelayCommand]
    private void ResetToLive()
    {
        if (_loading) return;   // already replaying (or rebuilding); a second click would only queue another
        RebuildHostAsync(beforeRebuild: null).Forget("Engine: reset to live");
    }

    /// <summary>
    /// The longest an engine rebuild waits for the plugins to detach. A well-behaved plugin takes
    /// milliseconds; one stuck in <c>Shutdown</c> costs the host's shutdown timeout and one stuck in
    /// a handler its unload timeout (5 s each by default), so this covers a single such plugin with
    /// room to spare while still bounding the "Loading journal…" state if several are.
    /// </summary>
    private static readonly TimeSpan PluginDetachTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Replace the engine host. Disposing the old one waits on its watcher and flushes its reporters
    /// (seconds, in the worst case) and starting the new one replays the journal, so both run off the
    /// UI thread; the cards sit out the swap rather than reading a disposed engine. Rebuilds are
    /// serialised so a second one never overlaps the first.
    /// </summary>
    /// <param name="beforeRebuild">
    /// Runs after the old engine is disposed and before the new one is built — the only point at which
    /// developer mode can be switched off without the fabricated engine briefly running unsuppressed.
    /// </param>
    private Task RebuildHostAsync(Action? beforeRebuild)
        => _transition = RebuildAfterAsync(_transition, beforeRebuild);

    private async Task RebuildAfterAsync(Task previous, Action? beforeRebuild)
    {
        try { await previous; }
        catch { /* its failure was already reported; this rebuild starts from whatever it left */ }

        _loading = true;
        UpdateJournalStatus();

        var old = _host;
        try
        {
            // Plugins first: their bridge reads the engine that is about to be disposed.
            // Bounded: a plugin that will not stop must not hold the rebuild forever. If the wait
            // expires the old engine is disposed anyway (logged); see PluginService.Detach(TimeSpan).
            await Task.Run(() =>
            {
                _boot.Plugins.Detach(PluginDetachTimeout);
                old.Dispose();
            });
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Engine: disposing the previous host failed: {ex.Message}");
        }

        // The window closed while the old engine was being torn down: Dispose has already run, so a
        // new engine (and its plugin runtime) built now would never be disposed.
        if (_disposed != 0) return;

        EngineHost host;
        try
        {
            beforeRebuild?.Invoke();
            host = BuildHost();
        }
        catch (Exception ex)
        {
            // The old engine is gone and there is no new one. Leave the dashboard on its last
            // contents, stop the tick reading the disposed host, and say so.
            Trace.TraceError($"Engine: rebuild failed: {ex}");
            _boot.Crash.Capture(ex);
            _hostFailed = true;
            _loading = false;
            UpdateJournalStatus();
            return;
        }

        _host = host;
        _hostFailed = false;
        _modeSwitcher?.OnActiveModesChanged(host.Modes.ActiveModes);   // the old engine's modes are gone
        foreach (var card in _allCards)
        {
            card.Reset();
            card.ClearFault();
        }

        await StartHostAsync(host);
    }

    /// <summary>
    /// Honour "close EDNexus when you quit Elite". Shutting down takes the usual exit path, which
    /// takes the stream card off the air and flushes the reporters.
    /// </summary>
    private void CloseIfGameExited()
    {
        if (EngineUnavailable || !_host.GameExit.ExitDue) return;

        _timer?.Stop();
        Trace.TraceInformation("Elite Dangerous was quit; closing EDNexus as chosen in Settings");
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }

    private void Refresh()
    {
        RefreshRadio();

        // Mid-replay the state is half-built, and after a failed rebuild the host is disposed.
        if (EngineUnavailable) return;

        var s = _host.State;
        CommanderName = s.Name ?? "—";
        Balance = s.Balance.ToString("N0") + " cr";
        LastUpdated = s.LastUpdated == default ? "—" : s.LastUpdated.LocalDateTime.ToString("HH:mm:ss");

        // One card throwing on an odd state must not take the dashboard down on every 250 ms tick.
        // Every card, not just the ones on the active workspace: this is what keeps their state live
        // across a workspace switch (hidden cards were always updated too).
        foreach (var card in _allCards) card.TryUpdate(s, OnCardUpdateFailed);
        ShowAlerts(DashboardAlerts.Read(s));

        // Carrier jump lock-in and cooldown-over callouts are timed, not logged, so they run on this clock.
        _host.VoiceCallouts.Tick(DateTimeOffset.UtcNow);

        if (_boot.Settings.Overlay.Enabled)
        {
            var content = OverlayContentBuilder.Build(
                s, _host.Exobiology.CurrentBody, _host.Colonisation.ActiveSite, _boot.Settings.Route,
                _host.Exobiology.ActiveScan, _host.CarrierCargo.Stock,
                creditsPerHour: _boot.Settings.Overlay.ShowCreditsPerHour ? _host.Ledger.InProgressNetPerHour : null,
                carrierRoute: _host.CarrierRoute);
            _boot.Overlay.Update(content);
            var sampling = _host.SampleSites.Guide(_host.Exobiology.ActiveScan, s.Position);
            var target = _host.GroundTargets.Active is { } active ? _host.GroundTargets.Fix(active) : null;
            _boot.Overlay.UpdateWidgets(OverlayWidgetBuilder.Build(s, OverlayWidgetBuilder.TargetMarkers(target), sampling));
        }
    }

    /// <summary>The most urgent alert that holds right now, for the chip in the header; empty for none.</summary>
    [ObservableProperty] private string _alertText = "";

    /// <summary>Whether <see cref="AlertText"/> is a critical one, which turns every card's frame red.</summary>
    [ObservableProperty] private bool _isAlertCritical;

    private void ShowAlerts(IReadOnlyList<DashboardAlert> alerts)
    {
        IsAlertCritical = CardAlerts.Apply(_allCards, [.. alerts.Select(a => ((string?)a.CardId, a.Critical))]) == CardAlert.Critical;
        AlertText = alerts.Count > 0 ? alerts[0].Text : "";
    }

    private void OnCardUpdateFailed(CardViewModel card, Exception ex, int failures, bool paused)
    {
        Trace.TraceError($"Card '{card.Id}' update failed ({failures}x{(paused ? ", paused" : "")}): {ex}");
        if (failures == 1) _boot.Crash.Capture(ex);   // one report per streak, not one per tick
    }

    /// <summary>
    /// Developer-mode helper: fabricates a low-fuel status, a completed exobiology scan, and a
    /// colonisation delivery that fully covers a shopping-list item — the three moments that drive a
    /// voice callout — through the real bus, so overlay/voice can be exercised without flying anywhere.
    /// </summary>
    [RelayCommand]
    private void SimulateOverlayVoice()
    {
        if (EngineUnavailable) return;
        _dev.Randomize(_host.Bus, _rng, "overlay-voice");
        Refresh();
    }

    /// <summary>
    /// Developer-mode helper: a sampling run on foot (Log, a walk, Sample, a short walk) so the sampling
    /// guide, the radar widget and the compass sample markers can be exercised without the game.
    /// </summary>
    [RelayCommand]
    private void SimulateExobioSampling()
    {
        if (EngineUnavailable) return;
        _dev.Randomize(_host.Bus, _rng, EDNexus.Core.Dev.ExobioSamplingSampleSource.Key);
        Refresh();
    }
}
