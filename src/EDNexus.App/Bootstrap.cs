using System.Globalization;
using System.Runtime.ExceptionServices;
using EDNexus.App.Services;
using EDNexus.App.Services.Plugins;
using EDNexus.App.Telemetry;
using Nexus.UI.Telemetry;
using EDNexus.Core.Mining;
using EDNexus.Core.Settings;
using EDNexus.Core.Twitch;
using IOverlay = EDNexus.Core.Overlay.IOverlay;
using VoiceService = Nexus.Core.Voice.VoiceService;
using Nexus.Core.Dashboard;
using Nexus.Core.Settings;
using Nexus.Core.Telemetry;

namespace EDNexus.App;

/// <summary>Process-wide services created in <c>Program.Main</c> and read by the Avalonia app.</summary>
public sealed class Bootstrap
{
    public SettingsStore Store { get; }
    public AppSettings Settings { get; }
    public CrashReporting Crash { get; }

    /// <summary>Opt-in anonymous usage statistics; every call is a no-op without consent or in developer mode.</summary>
    public UsageStats Usage { get; }

    /// <summary>Runtime developer-tools state (not persisted; off every launch).</summary>
    public DeveloperOptions Dev { get; } = new();

    /// <summary>The in-game HUD overlay — the Windows implementation, or a no-op elsewhere.</summary>
    public IOverlay Overlay { get; } = Services.Overlay.OverlayFactory.Create();

    /// <summary>Spoken callouts — Windows SAPI, or a no-op elsewhere.</summary>
    public VoiceService Voice { get; }

    /// <summary>
    /// The desktop side of the Twitch login flow. Standalone — it talks only to the EBS, and only
    /// when the commander presses Log in. Rebuilt whenever the configured EBS changes, since the
    /// endpoints it calls are derived from that base URL.
    /// </summary>
    public TwitchAuthService Twitch { get; private set; }

    /// <summary>
    /// Retries card clears and sign-outs the EBS has not acknowledged. Owned here rather than by the
    /// engine host so that neither a host rebuild nor an app restart drops one.
    /// </summary>
    public EbsCleanupQueue TwitchCleanup { get; }

    /// <summary>
    /// The plugin system: the commander's persisted plugin choices, and the runtime (host, bridge,
    /// supervisor) built for each engine host. Process-wide, like the stores it owns; the engine
    /// host's owner attaches and detaches the per-engine runtime. Nothing loads until the owner
    /// calls <see cref="PluginService.StartAsync"/>, and no plugin runs without a persisted grant.
    /// </summary>
    public PluginService Plugins { get; }

    /// <summary>Backs the games' keybinds up to OneDrive (or the folder set in Settings) while that is on.</summary>
    public Nexus.UI.Services.KeybindBackupMonitor KeybindBackup { get; }

    // Set when the UI dispatcher starts shutting down (it then may not run posted work).
    private volatile bool _uiShuttingDown;

    public Bootstrap(SettingsStore store, AppSettings settings, CrashReporting crash)
        : this(store, settings, crash, Nexus.UI.Services.Voice.VoiceFactory.Create(EDNexus.Core.EDNexusApp.Identity)) { }

    /// <summary>Test seam: <paramref name="voice"/> speaks the callouts.</summary>
    internal Bootstrap(SettingsStore store, AppSettings settings, CrashReporting crash, VoiceService voice)
    {
        Voice = voice;
        Store = store;
        Settings = settings;
        Crash = crash;
        Usage = new UsageStats(() => crash.IsUsageActive && !Dev.Enabled);
        // Settings are saved on the UI thread, where the rest of the app edits them, until the UI loop
        // starts shutting down: a save posted after that may never run, so it is made on the spot.
        var dispatcher = Avalonia.Threading.Dispatcher.UIThread;
        dispatcher.ShutdownStarted += (_, _) => _uiShuttingDown = true;
        Plugins = new PluginService(
            settings,
            save => store.TrySave(save),
            post => dispatcher.Post(post),
            isSimulated: () => Dev.Enabled,
            onError: ex => Failures.Report("Plugins: host", ex),
            canPostToUi: () => !_uiShuttingDown);
        TwitchCleanup = new EbsCleanupQueue(settings, store);
        TwitchCleanup.Start();
        Twitch = BuildTwitchAuth();
        KeybindBackup = new Nexus.UI.Services.KeybindBackupMonitor(settings, EDNexus.Core.EDNexusApp.Identity,
            Services.AppKeybindSources.For(), ex => Failures.Report("Keybind backup: run", ex));
        KeybindBackup.Start();

        // The overlay's visibility rule must be in force before it is first shown.
        Overlay.Configure(Settings.Overlay);
        Overlay.ConfigureWidgets(Settings.Overlay.Widgets);

        // Apply the saved voice choice up front so the very first callout already uses it.
        Voice.Configure(Settings.Voice);

        ReportLaunch();
    }

    // Non-null only while ApplyTogether runs its callback: what to do once the settings are written.
    // UI thread only, like every Apply* method, so nothing here is synchronised.
    private List<Action>? _afterWrite;

    /// <summary>
    /// Writes the settings, then runs <paramref name="effects"/>, which must read the settings when they run
    /// rather than capture a choice. Inside <see cref="ApplyTogether"/> both wait for its one write.
    /// </summary>
    private void Persist(params ReadOnlySpan<Action> effects)
    {
        if (_afterWrite is { } later)
        {
            foreach (var effect in effects)
                if (!later.Contains(effect)) later.Add(effect);   // several choices can need the same restart
            return;
        }

        Store.Save(Settings);
        foreach (var effect in effects) effect();
    }

    /// <summary>
    /// Runs <paramref name="apply"/>, which calls several <c>Apply*</c> methods, and writes the settings once
    /// for all of them. The write is made even if <paramref name="apply"/> throws (rethrown at the end), so an
    /// opt-out already made reaches the disk. If the write fails, sharing that <paramref name="apply"/> newly
    /// switched on is switched off again; everything else holds in memory. What the choices set off outside the
    /// settings runs last, and sees what holds by then. UI thread only; calls cannot be nested.
    /// </summary>
    /// <remarks>
    /// Only this class's own saves are folded. <see cref="TwitchCleanup"/> and the radio player write the
    /// settings themselves, so call what reaches them last, when the document is otherwise complete.
    /// </remarks>
    /// <param name="faults">Gets each exception thrown by something run after the write; they stop nothing.</param>
    internal SettingsSaveResult ApplyTogether(Action apply, ICollection<Exception> faults)
    {
        if (_afterWrite is not null) throw new InvalidOperationException($"{nameof(ApplyTogether)} cannot be nested.");

        var before = new SharingBefore(Settings);
        List<Action> effects = _afterWrite = [];
        ExceptionDispatchInfo? thrown = null;
        try { apply(); }
        catch (Exception ex) { thrown = ExceptionDispatchInfo.Capture(ex); }
        finally { _afterWrite = null; }

        var result = Store.SaveWithResult(Settings);
        if (!result.Saved) before.TurnOffNew(Settings);

        foreach (var effect in effects)
        {
            try { effect(); }
            catch (Exception ex)
            {
                Failures.Report("Settings: put into effect", ex);
                faults.Add(ex);
            }
        }

        thrown?.Throw();
        return result;
    }

    private void RestartReporting() => Crash.Restart(Settings);

    /// <summary>A no-op without usage-statistics consent.</summary>
    private void ReportLaunch() => Usage.ReportLaunch(FeatureStates.Capture(Settings));

    private void ConfigureOverlay() => Overlay.Configure(Settings.Overlay);

    private void ConfigureOverlayWidgets() => Overlay.ConfigureWidgets(Settings.Overlay.Widgets);

    private void ShowOrHideOverlay()
    {
        if (Settings.Overlay.Enabled) Overlay.Show();
        else Overlay.Hide();
    }

    private void ConfigureVoice() => Voice.Configure(Settings.Voice);

    /// <summary>Persist the crash-report consent choice and restart reporting to match.</summary>
    public void ApplyCrashReportingChoice(bool enabled)
    {
        if (Settings.CrashReportingEnabled == enabled) return;
        Settings.CrashReportingEnabled = enabled;
        Persist(RestartReporting);
    }

    /// <summary>
    /// Persist the usage-statistics consent choice and restart reporting to match. Opting in also sends
    /// the current feature states, as a launch would, so they are known without waiting for a restart.
    /// </summary>
    public void ApplyUsageStatsChoice(bool enabled)
    {
        if (Settings.UsageStatsEnabled == enabled) return;
        Settings.UsageStatsEnabled = enabled;
        Persist(RestartReporting, ReportLaunch);
    }

    /// <summary>
    /// Persist the EDDN/Inara opt-in choices. The reporters read these flags live, so no restart is
    /// needed for the change to take effect.
    /// </summary>
    public void ApplyReportingChoice(bool eddnEnabled, bool inaraEnabled, string inaraApiKey)
    {
        Settings.Reporting.Eddn.Enabled = eddnEnabled;
        Settings.Reporting.Inara.Enabled = inaraEnabled;
        Settings.Reporting.Inara.ApiKey = inaraApiKey.Trim();
        Persist();
    }

    /// <summary>Persist the user's auto-update preference.</summary>
    public void ApplyAutoDownloadChoice(bool enabled)
    {
        Settings.AutoDownloadUpdates = enabled;
        Persist();
        System.Diagnostics.Trace.TraceInformation($"Settings: AutoDownloadUpdates set to {enabled}");
    }

    /// <summary>Persist <see cref="AppSettings.Modes"/> after the caller changed it.</summary>
    public void SaveModeSettings() => Persist();

    /// <summary>
    /// Persist the keybind backup choice and folder (blank: the default folder in OneDrive). Turning it on, or
    /// moving it, backs up at once rather than waiting for the next check.
    /// </summary>
    public void ApplyKeybindBackup(bool enabled, string? folder)
    {
        var cfg = Settings.KeybindBackup;
        folder = NormalizeFolder(folder);
        var changed = cfg.Enabled != enabled || !string.Equals(cfg.Folder, folder, StringComparison.Ordinal);
        cfg.Enabled = enabled;
        cfg.Folder = folder;
        if (changed && enabled) Persist(BackUpKeybindsAfterChange);
        else Persist();
    }

    private static string? NormalizeFolder(string? folder) => string.IsNullOrWhiteSpace(folder) ? null : folder.Trim();

    private void BackUpKeybindsAfterChange()
    {
        RunAsync().Forget("Keybind backup: after settings change");

        async Task RunAsync()
        {
            // Saving the folder just tried by hand: two monitors must not write to it at once.
            await _keybindsElsewhere.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await KeybindBackup.RunAsync().ConfigureAwait(false);
        }
    }

    // The last backup made to a folder that was not the saved one.
    private Task _keybindsElsewhere = Task.CompletedTask;

    /// <summary>
    /// Back the keybinds up now to <paramref name="folder"/> as typed (blank: the default folder in OneDrive),
    /// whether or not it has been saved. The settings are not touched, so a Save meanwhile is not undone.
    /// </summary>
    /// <returns>The monitor that ran, for its results.</returns>
    internal async Task<Nexus.UI.Services.KeybindBackupMonitor> BackUpKeybindsToAsync(string? folder)
    {
        var saved = Settings.KeybindBackup;
        folder = NormalizeFolder(folder);
        if (string.Equals(folder, NormalizeFolder(saved.Folder), StringComparison.Ordinal))
        {
            await KeybindBackup.RunAsync();
            return KeybindBackup;
        }

        // Never started, so it runs this once and has no timer.
        var once = new Nexus.UI.Services.KeybindBackupMonitor(
            new AppSettings { KeybindBackup = new KeybindBackupSettings { Folder = folder, KeepSnapshots = saved.KeepSnapshots } },
            EDNexus.Core.EDNexusApp.Identity, Services.AppKeybindSources.For(), ex => Failures.Report("Keybind backup: run", ex));
        await RunElsewhereAsync(() => once.RunAsync());
        return once;
    }

    /// <summary>Runs one after another: each run has its own monitor, and two must not write to one folder at once. UI thread.</summary>
    internal Task RunElsewhereAsync(Func<Task> backUp)
    {
        return _keybindsElsewhere = RunAsync(_keybindsElsewhere);

        async Task RunAsync(Task previous)
        {
            await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
            await backUp();
        }
    }

    /// <summary>Persist that the commander dismissed the "Star Citizen moved to OrbitOS" notice.</summary>
    public void DismissOrbitOSNotice()
    {
        if (Settings.OrbitOSNoticeDismissed) return;
        Settings.OrbitOSNoticeDismissed = true;
        Persist();
    }

    /// <summary>Persist whether EDNexus closes when the commander quits the game.</summary>
    public void ApplyCloseWhenGameExits(bool enabled)
    {
        Settings.CloseWhenGameExits = enabled;
        Persist();
    }

    /// <summary>
    /// Persist the ship engineering goals list. The old single pin has been carried into it by now, so
    /// it is cleared rather than migrated again.
    /// </summary>
    public void ApplyEngineeringGoals(IReadOnlyList<EngineeringGoal> goals)
    {
        Settings.Engineering.Goals = goals.ToList();
        Settings.Engineering.PinnedBlueprintId = null;
        Persist();
    }

    /// <summary>Persist the Ship / On-foot toggle for the Engineering card.</summary>
    public void ApplyEngineeringOnFootMode(bool onFootMode)
    {
        Settings.Engineering.OnFootMode = onFootMode;
        Persist();
    }

    /// <summary>Persist the dashboard arrangement (card order, visibility, width, collapse state).</summary>
    public void ApplyDashboardLayout(IEnumerable<CardLayout> layout)
    {
        Settings.Dashboard.Cards = layout.ToList();
        Persist();
    }

    /// <summary>Persist the dashboard density (compact or comfortable).</summary>
    public void ApplyCompactDensity(bool compact)
    {
        Settings.Dashboard.Compact = compact;
        Persist();
    }

    /// <summary>
    /// Persist the workspaces and which one is active. The session has already been synced with the
    /// on-screen arrangement (see <see cref="WorkspaceSession.WriteTo"/>).
    /// </summary>
    public void ApplyWorkspaces()
    {
        Persist();
    }

    /// <summary>Persist the pinned Odyssey suit/weapon upgrade (null id clears the pin).</summary>
    public void ApplyOnFootPin(string? kind, string? id, int grade)
    {
        Settings.Engineering.PinnedOnFootKind = kind;
        Settings.Engineering.PinnedOnFootId = id;
        Settings.Engineering.PinnedOnFootGrade = grade;
        Persist();
    }

    /// <summary>Persist the route plotter's last plotted route (or an empty one, to clear it).</summary>
    public void ApplySavedRoute(RouteSettings route)
    {
        Settings.Route = route;
        Persist();
    }

    /// <summary>Persist the Fleet carrier card's settings (the low-balance warning threshold).</summary>
    public void ApplyCarrierSettings(CarrierSettings carrier)
    {
        Settings.Carrier = carrier;
        Persist();
    }

    /// <summary>Persist the shopping list's manual lines and link toggles.</summary>
    public void ApplyShoppingSettings(ShoppingListSettings shopping)
    {
        Settings.Shopping = shopping;
        Persist();
    }

    /// <summary>
    /// Persist the Goals card's goals. Developer mode drives the card with fabricated goals and is
    /// documented as never persisted, so nothing is stored (or kept) while it is on.
    /// </summary>
    public void ApplyGoals(EDNexus.Core.Goals.GoalsSettings goals)
    {
        if (Dev.Enabled) return;

        Settings.Goals = goals;
        Persist();
    }

    /// <summary>Persist the mining card's "worth mining" credit threshold.</summary>
    public void ApplyMiningThreshold(int credits)
    {
        Settings.Mining.MinValueThreshold = Math.Max(0, credits);
        Persist();
    }

    /// <summary>
    /// Fold newly observed galactic-average prices into the learned price book. A commodity's average
    /// price is a fixed constant, so once learned it is written once and never touched again — this
    /// only ever adds unseen commodities or corrects one this build's table had wrong.
    /// </summary>
    public void LearnCommodityPrices(IEnumerable<(string Symbol, int MeanPrice)> prices)
    {
        // Developer mode feeds fabricated markets (invented MeanPrice values) through the real bus, and
        // is documented as never persisted — so nothing observed while it is on may reach the settings file.
        if (Dev.Enabled) return;

        var changed = false;
        foreach (var (symbol, mean) in prices)
        {
            if (mean <= 0 || string.IsNullOrEmpty(symbol)) continue;
            if (Settings.Mining.KnownPrices.TryGetValue(symbol, out var existing) && existing == mean) continue;
            Settings.Mining.KnownPrices[symbol] = mean;
            changed = true;
        }
        if (changed) Persist();
    }

    /// <summary>
    /// Roll the mining day over to <paramref name="now"/>'s local date if it has changed, freezing
    /// whatever totals stood as "last session" first. Idempotent — a no-op once already on today's
    /// date — so it is safe to call on every dashboard tick as well as every refined unit.
    /// </summary>
    public void EnsureMiningSessionDate(DateTimeOffset now)
    {
        var today = now.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var mining = Settings.Mining;
        if (mining.SessionDate == today) return;

        if (mining.SessionDate is not null)
        {
            mining.LastSessionDate = mining.SessionDate;
            mining.LastSessionValue = mining.SessionValue;
            mining.LastSessionUnits = mining.SessionUnits;
        }
        mining.SessionDate = today;
        mining.SessionValue = 0;
        mining.SessionUnits = 0;
        Persist();
    }

    /// <summary>
    /// Record one refined unit against today's running mining total (rolling the day over first if
    /// needed). <paramref name="credits"/> is 0 when the commodity's price isn't known yet — the unit
    /// still counts toward tonnage refined, just not toward the credit total.
    /// </summary>
    public void RecordMiningRefined(DateTimeOffset when, long credits)
    {
        if (Dev.Enabled) return;   // fabricated refining must not count toward the real daily total
        EnsureMiningSessionDate(when);
        Settings.Mining.SessionValue += Math.Max(0, credits);
        Settings.Mining.SessionUnits += 1;
        Persist();
    }

    /// <summary>
    /// Record a unit refined from an SRV into the known planetary mining spots. The list is swapped for
    /// a new one rather than edited, since the engine reads it from the journal thread on arrival.
    /// </summary>
    public void RecordMiningSpot(RefinedUnit unit, int averagePrice)
    {
        if (Dev.Enabled) return;   // a fabricated spot would be announced as real once developer mode is off
        Settings.Mining.KnownSpots = MiningSpotBook.Record(Settings.Mining.KnownSpots, unit, averagePrice);
        Persist();
    }

    /// <summary>Persist whether arriving in a system looks its bodies up on Spansh for the Exploration card.</summary>
    public void ApplySystemBodyLookup(bool enabled)
    {
        Settings.Exploration.LookupSystemBodies = enabled;
        Persist();
    }

    /// <summary>Persist whether arriving or docking looks the system's factions up on EliteBGS for the Factions card.</summary>
    public void ApplyEliteBgsLookup(bool enabled)
    {
        Settings.EliteBgs.Enabled = enabled;
        Persist();
    }

    /// <summary>Persist whether docking at a construction site looks up a shared project on Raven Colonial.</summary>
    public void ApplySharedProjectLookup(bool enabled)
    {
        Settings.Colonisation.SharedProjectLookup = enabled;
        Persist();
    }

    /// <summary>
    /// Persist whether the commander's own colonisation deliveries are reported to the shared Raven
    /// Colonial project. Off by default; it sends the commander name and what was delivered.
    /// </summary>
    public void ApplyShareDeliveries(bool enabled)
    {
        Settings.Colonisation.ShareDeliveries = enabled;
        Persist();
    }

    /// <summary>
    /// Persist whether the cargo in the commander's own fleet carrier is reported to Raven Colonial, and
    /// the API key it is reported with. Off by default; it sends the carrier's market id and the
    /// commodities and tons that moved, under the commander's key.
    /// </summary>
    public void ApplyShareCarrierCargo(bool enabled, string apiKey)
    {
        Settings.Colonisation.RavenApiKey = apiKey.Trim();
        Settings.Colonisation.ShareCarrierCargo = enabled;
        Persist();
    }

    /// <summary>Persist the Mining option that announces known spots on arriving in a system.</summary>
    public void ApplyMiningSpotAnnouncements(bool enabled)
    {
        Settings.Mining.AnnounceKnownSpots = enabled;
        Persist();
    }

    /// <summary>Persist how close, in metres, counts as reaching a ground target (read live on every position).</summary>
    public void ApplyGroundTargetRadius(int metres)
    {
        Settings.GroundTargets.ArrivalRadiusMetres = metres;
        Persist();
    }

    /// <summary>
    /// Persist when the overlay is on screen (only while Elite Dangerous or EDNexus is in front; always, or for
    /// <paramref name="showSeconds"/> at a time) and how solid its background is, and apply it to the live windows.
    /// </summary>
    public void ApplyOverlayDisplay(bool onlyWhenGameFocused, bool alwaysVisible, int showSeconds, double backgroundOpacity)
    {
        Settings.Overlay.OnlyWhenGameFocused = onlyWhenGameFocused;
        Settings.Overlay.AlwaysVisible = alwaysVisible;
        Settings.Overlay.ShowSeconds = showSeconds;
        Settings.Overlay.BackgroundOpacity = backgroundOpacity;
        Persist(ConfigureOverlay);
    }

    /// <summary>Persist whether the overlay shows this session's credits per hour (read live on every refresh).</summary>
    public void ApplyOverlayCreditsPerHour(bool enabled)
    {
        Settings.Overlay.ShowCreditsPerHour = enabled;
        Persist();
    }

    /// <summary>Persist one overlay widget's on/off state and scale, and apply them to the live widget.</summary>
    public void ApplyOverlayWidget(string id, bool enabled, double scale)
    {
        var widget = Settings.Overlay.Widget(id);
        widget.Enabled = enabled;
        widget.Scale = scale;
        Persist(ConfigureOverlayWidgets);
    }

    /// <summary>Persist where the commander dragged the text panel or a widget to (arrange mode).</summary>
    public void SaveOverlayPosition(string id, int x, int y)
    {
        if (id == IOverlay.PanelId)
        {
            Settings.Overlay.X = x;
            Settings.Overlay.Y = y;
            Persist();
            return;
        }

        var widget = Settings.Overlay.Widget(id);
        widget.X = x;
        widget.Y = y;
        Persist();
    }

    /// <summary>Forget the text panel's and every widget's saved position, so each goes back to its default place.</summary>
    public void ResetOverlayPositions()
    {
        Settings.Overlay.X = null;
        Settings.Overlay.Y = null;
        foreach (var w in Settings.Overlay.Widgets.Values)
        {
            w.X = null;
            w.Y = null;
        }

        Persist(ConfigureOverlay, ConfigureOverlayWidgets);
    }

    /// <summary>Persist the overlay's on/off state and show/hide the live window to match.</summary>
    public void ApplyOverlayChoice(bool enabled)
    {
        Settings.Overlay.Enabled = enabled;
        Persist(ShowOrHideOverlay);
    }

    /// <summary>
    /// Raised after the Discord Rich Presence settings are saved, so whoever owns the live engine can
    /// re-apply them (connect/disconnect, privacy) without a restart.
    /// </summary>
    public event Action<DiscordSettings>? DiscordSettingsChanged;

    /// <summary>Persist the Discord Rich Presence choices and apply them to the live integration.</summary>
    /// <param name="showSessionEarnings">The session credits-per-hour opt-in; left as it is when null.</param>
    public void ApplyDiscordChoice(bool enabled, bool showSystem, bool showCommander, bool? showSessionEarnings = null)
    {
        var discord = Settings.Discord;
        discord.Enabled = enabled;
        discord.ShowSystem = showSystem;
        discord.ShowCommander = showCommander;
        if (showSessionEarnings is bool earnings) discord.ShowSessionEarnings = earnings;
        Persist(RaiseDiscordSettingsChanged);
    }

    private void RaiseDiscordSettingsChanged() => DiscordSettingsChanged?.Invoke(Settings.Discord);

    /// <summary>
    /// Persist the voice-callout choices and apply the engine, voice and volume live, so a change here doesn't
    /// need a restart to take effect.
    /// </summary>
    public void ApplyVoiceChoice(bool enabled, Nexus.Core.Settings.VoiceSettings choice, IEnumerable<string> disabledCallouts)
    {
        Settings.Voice.Enabled = enabled;
        Settings.Voice.CopyVoiceFrom(choice);
        Settings.Voice.DisabledCallouts = disabledCallouts.ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Off stops what is being said or waiting to be, so that does not wait for the disk.
        if (!enabled) ConfigureVoice();
        Persist(ConfigureVoice);
    }

    /// <summary>
    /// Persist the Twitch stream-card choices. The engine's publisher reads all of these live, so a
    /// change takes effect on its next publish rather than the next launch.
    /// </summary>
    /// <param name="enabled">Whether to publish to viewers at all.</param>
    /// <param name="sections">Which sections the broadcaster agrees to show.</param>
    /// <param name="ebsBaseUrl">
    /// The EBS to publish to and log in against. Blank restores the shipped default rather than
    /// leaving the app with no endpoint at all.
    /// </param>
    /// <param name="cardWasOn">
    /// Whether the card was on before this Save, for a caller that has already switched it off in the settings.
    /// </param>
    /// <returns>
    /// The clear for a card that was on the air and no longer should be (switched off, or moved to a
    /// different EBS), otherwise null. It is already queued for retry; the caller should also send it
    /// straight away through
    /// <see cref="EDNexus.Core.Twitch.TwitchStreamCardService.TakeOffAirAsync"/>, which orders it after
    /// any publish in flight, and report the result to <see cref="EbsCleanupQueue.Complete"/>.
    /// </returns>
    public PendingEbsCleanup? ApplyTwitchChoice(bool enabled, TwitchCardSections sections, string? ebsBaseUrl, bool? cardWasOn = null)
    {
        var trimmed = (ebsBaseUrl ?? string.Empty).Trim().TrimEnd('/');
        var previousBaseUrl = Settings.Twitch.EbsBaseUrl;
        // The dialog refuses an insecure address before it gets here; this is the backstop for any
        // other caller. Keeping the current EBS is safer than storing one the token cannot be sent to.
        if (TwitchOAuthOptions.ValidateEbsBaseUrl(trimmed) is not null) trimmed = previousBaseUrl;
        var wasOnAir = (cardWasOn ?? Settings.Twitch.StreamCardEnabled) && !string.IsNullOrWhiteSpace(Settings.Twitch.Token);
        var previousToken = Settings.Twitch.Token;

        Settings.Twitch.StreamCardEnabled = enabled;
        Settings.Twitch.Card = sections;
        Settings.Twitch.EbsBaseUrl = trimmed.Length > 0 ? trimmed : new TwitchSettings().EbsBaseUrl;

        var ebsChanged = !string.Equals(previousBaseUrl, Settings.Twitch.EbsBaseUrl, StringComparison.OrdinalIgnoreCase);
        if (ebsChanged)
        {
            // A token minted by one EBS means nothing to another, so pointing at a different instance
            // ends the session rather than leaving the UI claiming to be signed in while every publish
            // comes back 401. Cleared locally only — the old EBS may not even be reachable. Before any
            // write below, so no file ever pairs the old token with the new address.
            Settings.Twitch.Token = null;
            Settings.Twitch.ChannelId = null;
            Settings.Twitch.Username = null;
        }

        // Queued, and so persisted, before anything is sent: if the clear fails or the app closes
        // first, the card would otherwise stay public with nothing left that knows to take it down.
        var takeOffAir = wasOnAir && (!enabled || ebsChanged)
            ? TwitchCleanup.Enqueue(
                EbsCleanupKind.ClearCard,
                new TwitchOAuthOptions { EbsBaseUrl = previousBaseUrl }.UpdateStateEndpoint,
                previousToken!)
            : null;
        Persist();

        // The auth service derives its endpoints from the base URL at construction, so a changed
        // EBS needs a new one — otherwise the next sign-in would still go to the old instance.
        if (ebsChanged) Twitch = BuildTwitchAuth();

        return takeOffAir;
    }

    /// <summary>
    /// Switch the stream card off after signing out, leaving every other Twitch choice as last saved.
    /// Unlike <see cref="ApplyTwitchChoice"/> it takes nothing from the dialog, so edits the
    /// commander has not saved (section toggles, a half-typed EBS URL) are not saved behind their
    /// back. Nothing is queued to take the card down: the sign-out's revoke already clears it.
    /// </summary>
    public void DisableTwitchCard()
    {
        if (!Settings.Twitch.StreamCardEnabled) return;
        Settings.Twitch.StreamCardEnabled = false;
        Persist();
        Usage.Count(UsageMetrics.FeatureToggled, ("feature", "twitch_stream_card"), ("enabled", false));
    }

    private TwitchAuthService BuildTwitchAuth() =>
        new(Settings, Store, new TwitchOAuthOptions { EbsBaseUrl = Settings.Twitch.EbsBaseUrl }, cleanup: TwitchCleanup);
}
