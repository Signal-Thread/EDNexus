using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using EDNexus.App.ViewModels;
using EDNexus.Core.Settings;
using EDNexus.Core.Twitch;
using System.Diagnostics;
using System.IO;
using Nexus.Core.Backup;
using Nexus.Core.Dashboard;
using Nexus.Core.Settings;
using Nexus.UI.Services;
using Nexus.UI.Views;

namespace EDNexus.App.Views;

public partial class SettingsWindow : Window
{
    private readonly Bootstrap? _boot;

    // The live dashboard, so the layout controls drive the real cards rather than a copy. Null when
    // the window is opened without one (the designer, and the pre-layout call sites).
    private readonly ViewModels.MainWindowViewModel? _dashboard;

    // What the radio toggle showed when the dialog opened, so Save only touches the player when the
    // commander actually changed it.
    private bool _radioEnabledAtOpen;

    // The crash-reporting answer the dialog opened with. Null means the commander has not been asked
    // yet (or dismissed the prompt), which a Save must not turn into a "no".
    private bool? _crashConsentAtOpen;
    private bool? _usageConsentAtOpen;

    // Set by "Test voice", which applies the voice and volume live; a dialog closed without saving puts
    // the saved ones back.
    private bool _voiceTested;

    // Guards against a second click while Save is still awaiting the EBS.
    private bool _saving;

    // Leaves room for the title bar and a little breathing space around the edges, so the capped
    // dialog still reads as a window rather than filling the display corner to corner.
    private const double ScreenMargin = 80;

    // Parameterless ctor for the XAML previewer / designer.
    public SettingsWindow()
    {
        InitializeComponent();
        FitToScreen();
    }

    /// <summary>
    /// Shows a warning under the Inara key while Inara is refusing our updates for exceeding its limit,
    /// and keeps it current while the dialog is open.
    /// </summary>
    private void WatchInaraRateLimit(EDNexus.Core.Reporting.InaraBridge? inara)
    {
        if (inara is null) return;

        void Refresh()
        {
            var limited = inara.RateLimitedAt is not null;
            InaraRateLimitNote.IsVisible = limited;
            if (limited)
                InaraRateLimitNote.Text = "⚠ Inara recently rejected an update for exceeding its request limit. "
                                          + EDNexus.Core.Reporting.InaraBridge.RateLimitAdvice;
        }

        void OnChanged() => Avalonia.Threading.Dispatcher.UIThread.Post(Refresh);
        inara.RateLimitChanged += OnChanged;
        Closed += (_, _) => inara.RateLimitChanged -= OnChanged;
        Refresh();
    }

    /// <summary>
    /// Binds the plugin manager to the live plugin service; its actions apply at once, not on Save.
    /// Stops listening for plugin status changes when the dialog closes.
    /// </summary>
    private void WatchPlugins(EDNexus.App.Services.Plugins.PluginService plugins)
    {
        var manager = new ViewModels.PluginsViewModel(plugins, action => Dispatcher.UIThread.Post(action), OpenFolder);
        PluginsSection.DataContext = manager;
        PluginsSection.IsVisible = true;
        Closed += (_, _) => manager.Dispose();
        manager.RefreshAsync().Forget("Plugins: list for Settings");
    }

    /// <summary>The folder the backup would use with what is typed now (blank: OneDrive default), or null.</summary>
    private string? KeybindBackupFolder()
        => Nexus.Core.Backup.OneDrivePaths.BackupFolder(KeybindBackupFolderBox.Text, EDNexus.Core.EDNexusApp.Identity);

    private void ShowKeybindBackupStatus()
    {
        if (_boot is null) return;
        var monitor = _boot.KeybindBackup;
        if (monitor.LastRun is not { } when)
        {
            KeybindBackupStatus.Text = KeybindBackupFolder() is null
                ? "No OneDrive folder was found on this PC. Choose a folder to back up to."
                : "";
            return;
        }
        if (monitor.LastFolder is null)
        {
            KeybindBackupStatus.Text = "No OneDrive folder was found on this PC. Choose a folder to back up to.";
            return;
        }
        var lines = monitor.LastResults.Select(r => r.Outcome switch
        {
            Nexus.Core.Backup.KeybindBackupOutcome.NothingFound => $"{r.Game}: no keybind files found.",
            Nexus.Core.Backup.KeybindBackupOutcome.Unchanged => $"{r.Game}: up to date ({r.FileCount} files).",
            Nexus.Core.Backup.KeybindBackupOutcome.Saved => $"{r.Game}: saved {r.FileCount} files to {System.IO.Path.GetFileName(r.SnapshotFolder)}.",
            _ => $"{r.Game}: failed ({r.Error}).",
        });
        KeybindBackupStatus.Text = $"Last checked {when:t}. " + string.Join(" ", lines);
    }

    private async void OnBackUpKeybindsNow(object? sender, RoutedEventArgs e)
    {
        if (_boot is null) return;
        // Back up to what is typed now, so the button works before Save; Save then keeps it.
        var saved = _boot.Settings.KeybindBackup.Folder;
        _boot.Settings.KeybindBackup.Folder = string.IsNullOrWhiteSpace(KeybindBackupFolderBox.Text) ? null : KeybindBackupFolderBox.Text.Trim();
        KeybindBackupStatus.Text = "Backing up…";
        try
        {
            await _boot.KeybindBackup.RunAsync();
        }
        catch (Exception ex)
        {
            KeybindBackupStatus.Text = $"Backup failed: {ex.Message}";
            return;
        }
        finally
        {
            _boot.Settings.KeybindBackup.Folder = saved;
        }
        ShowKeybindBackupStatus();
    }

    private async void OnBrowseKeybindBackupFolder(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Back keybinds up to",
            AllowMultiple = false,
        });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
            KeybindBackupFolderBox.Text = path;
    }

    private void OnOpenKeybindBackupFolder(object? sender, RoutedEventArgs e)
    {
        var folder = KeybindBackupFolder();
        if (folder is null)
        {
            KeybindBackupStatus.Text = "No OneDrive folder was found on this PC. Choose a folder to back up to.";
            return;
        }
        try
        {
            System.IO.Directory.CreateDirectory(folder);
            OpenFolder(folder);
        }
        catch (Exception ex)
        {
            KeybindBackupStatus.Text = $"Could not open {folder}: {ex.Message}";
        }
    }

    // Same as "Open logs": hand the folder to the OS (Explorer, Finder, or xdg-open on Linux).
    private static void OpenFolder(string folder)
        => Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true })?.Dispose();

    public SettingsWindow(Bootstrap boot,ViewModels.MainWindowViewModel? dashboard = null) : this()
    {
        _boot = boot;
        _dashboard = dashboard;
        DashboardSection.IsVisible = dashboard is not null;
        ModesSection.IsVisible = dashboard is not null;
        LoadModes();
        if (dashboard is not null) CardList.ItemsSource = dashboard.Cards;
        _crashConsentAtOpen = boot.Settings.CrashReportingEnabled;
        CrashToggle.IsChecked = boot.Settings.CrashReportingEnabled == true;
        _usageConsentAtOpen = boot.Settings.UsageStatsEnabled;
        UsageToggle.IsChecked = boot.Settings.UsageStatsEnabled == true;
        boot.Usage.Count(EDNexus.App.Telemetry.UsageMetrics.SettingsOpened);
        EddnToggle.IsChecked = boot.Settings.Reporting.Eddn.Enabled;
        InaraToggle.IsChecked = boot.Settings.Reporting.Inara.Enabled;
        InaraApiKey.Text = boot.Settings.Reporting.Inara.ApiKey;
        WatchInaraRateLimit(dashboard?.Inara);
        AutoDownloadToggle.IsChecked = boot.Settings.AutoDownloadUpdates;
        CloseWithGameToggle.IsChecked = boot.Settings.CloseWhenGameExits;
        GameStarCitizenRadio.IsChecked = boot.Settings.StarCitizen.Enabled;
        GameEliteRadio.IsChecked = !boot.Settings.StarCitizen.Enabled;
        DetectStarCitizenToggle.IsChecked = boot.Settings.StarCitizen.DetectTelemetry;
        SpeakStarCitizenAlertsToggle.IsChecked = boot.Settings.StarCitizen.SpeakAlerts;
        StarCitizenCommunityDataToggle.IsChecked = boot.Settings.StarCitizen.UseCommunityData;
        StarCitizenShieldAdviceToggle.IsChecked = boot.Settings.StarCitizen.ShieldAdvice;
        StarCitizenGameActionsToggle.IsChecked = boot.Settings.StarCitizen.GameActionsEnabled;
        KeybindBackupToggle.IsChecked = boot.Settings.KeybindBackup.Enabled;
        KeybindBackupFolderBox.Text = boot.Settings.KeybindBackup.Folder;
        KeybindBackupFolderBox.PlaceholderText = Nexus.Core.Backup.OneDrivePaths.BackupFolder(null, EDNexus.Core.EDNexusApp.Identity)
            ?? "OneDrive not found: choose a folder";
        ShowKeybindBackupStatus();
        ReadScPassphraseToggle.IsChecked = boot.Settings.StarCitizen.ReadPassphraseFromGame;
        ScPassphraseBox.Text = boot.Settings.StarCitizen.TelemetryPassphrase;
        foreach (var (activity, toggle) in ScFollowToggles())
            toggle.IsChecked = !boot.Settings.StarCitizen.TabFollowOff.Contains(activity, StringComparer.Ordinal);
        ScFollowDelayBox.Value = boot.Settings.StarCitizen.TabFollowDelaySeconds;
        MiningThresholdBox.Text = boot.Settings.Mining.MinValueThreshold > 0
            ? boot.Settings.Mining.MinValueThreshold.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : "";

        SystemBodyLookupToggle.IsChecked = boot.Settings.Exploration.LookupSystemBodies;
        EliteBgsToggle.IsChecked = boot.Settings.EliteBgs.Enabled;
        RavenLookupToggle.IsChecked = boot.Settings.Colonisation.SharedProjectLookup;
        ShareDeliveriesToggle.IsChecked = boot.Settings.Colonisation.ShareDeliveries;
        ShareDeliveriesToggle.IsEnabled = RavenLookupToggle.IsChecked == true;
        ShareCarrierToggle.IsChecked = boot.Settings.Colonisation.ShareCarrierCargo;
        RavenApiKeyBox.Text = boot.Settings.Colonisation.RavenApiKey;
        MiningSpotAnnounceToggle.IsChecked = boot.Settings.Mining.AnnounceKnownSpots;
        if (boot.Settings.Mining.KnownSpots.Count > 0)
            MiningSpotsSummary.Text += $" {boot.Settings.Mining.KnownSpots.Count:N0} spots recorded so far.";

        OverlayToggle.IsChecked = boot.Settings.Overlay.Enabled;
        OverlayGameOnlyToggle.IsChecked = boot.Settings.Overlay.OnlyWhenGameFocused;
        OverlayCreditsPerHourToggle.IsChecked = boot.Settings.Overlay.ShowCreditsPerHour;
        BuildOverlayWidgetRows(boot);
        // Arranging needs the overlay window, which only Windows has.
        ArrangeWidgetsButton.IsEnabled = ResetWidgetPositionsButton.IsEnabled = boot.Overlay.IsSupported;

        VoiceToggle.IsChecked = boot.Settings.Voice.Enabled;
        VoiceNameCombo.ItemsSource = boot.Voice.AvailableVoices;
        VoiceNameCombo.SelectedItem = boot.Settings.Voice.VoiceName;
        VoiceVolumeSlider.Value = boot.Settings.Voice.Volume;
        FuelLowToggle.IsChecked = !boot.Settings.Voice.DisabledCallouts.Contains(nameof(EDNexus.Core.Voice.VoiceCalloutKind.FuelLow));
        ScanCompleteToggle.IsChecked = !boot.Settings.Voice.DisabledCallouts.Contains(nameof(EDNexus.Core.Voice.VoiceCalloutKind.ScanComplete));
        ShoppingListToggle.IsChecked = !boot.Settings.Voice.DisabledCallouts.Contains(nameof(EDNexus.Core.Voice.VoiceCalloutKind.ShoppingListItemAcquired));
        CarrierJumpLockedToggle.IsChecked = !boot.Settings.Voice.DisabledCallouts.Contains(nameof(EDNexus.Core.Voice.VoiceCalloutKind.CarrierJumpLocked));
        CarrierCooldownToggle.IsChecked = !boot.Settings.Voice.DisabledCallouts.Contains(nameof(EDNexus.Core.Voice.VoiceCalloutKind.CarrierCooldownOver));
        CarrierLowBalanceToggle.IsChecked = !boot.Settings.Voice.DisabledCallouts.Contains(nameof(EDNexus.Core.Voice.VoiceCalloutKind.CarrierLowBalance));
        ScannedWithStolenCargoToggle.IsChecked = !boot.Settings.Voice.DisabledCallouts.Contains(nameof(EDNexus.Core.Voice.VoiceCalloutKind.ScannedWithStolenCargo));

        _radioEnabledAtOpen = boot.Settings.Radio.RadioEnabled;
        RadioToggle.IsChecked = _radioEnabledAtOpen;

        LoadTwitch(boot.Settings.Twitch);

        DiscordToggle.IsChecked = boot.Settings.Discord.Enabled;
        DiscordShowSystemToggle.IsChecked = boot.Settings.Discord.ShowSystem;
        DiscordShowCommanderToggle.IsChecked = boot.Settings.Discord.ShowCommander;
        DiscordShowEarningsToggle.IsChecked = boot.Settings.Discord.ShowSessionEarnings;
        DiscordStarCitizenToggle.IsChecked = boot.Settings.StarCitizen.DiscordPresence;
        UpdateDiscordPrivacyEnabled();

        WatchPlugins(boot.Plugins);

        // The whole section disappears when the dev tools are compiled out / disabled.
        DevSection.IsVisible = boot.Dev.Available;
        DevModeToggle.IsChecked = boot.Dev.Enabled;

        UpdateStatus();
        UpdateVersionAndUpdateLine();
    }

    /// <summary>
    /// The window auto-sizes to its content, which grows every time a section is added and had
    /// started running off the bottom of shorter (or scaled) displays. Cap both dimensions to the
    /// screen's working area — the body <see cref="ScrollViewer"/> takes over from there, and the
    /// masonry panel just packs into fewer columns when the width has to come down.
    /// </summary>
    private void FitToScreen()
    {
        try
        {
            // Before Show() there is no owner and no placement yet, so fall back to the primary
            // screen; OnOpened re-runs this once we know which display we actually landed on.
            var screen = (Owner is WindowBase owner ? Screens.ScreenFromWindow(owner) : null)
                         ?? Screens.ScreenFromWindow(this)
                         ?? Screens.Primary;
            if (screen is null) return;

            // WorkingArea is in physical pixels; window sizes are in device-independent units.
            var usable = screen.WorkingArea.Size.ToSize(screen.Scaling);

            MaxHeight = Math.Max(MinHeight, usable.Height - ScreenMargin);
            MaxWidth = Math.Max(MinWidth, usable.Width - ScreenMargin);

            // The default width buys a second column of settings; on a small display take what
            // fits instead, rather than opening wider than the desktop.
            Width = Math.Min(Width, MaxWidth);
        }
        catch (ObjectDisposedException)
        {
            // The platform window went away mid-query; the uncapped default is harmless here.
        }
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        FitToScreen();
    }

    private void UpdateStatus()
    {
        if (_boot is null) return;
        StatusLine.Text = "Crash reports: " + Describe(_boot.Settings.CrashReportingEnabled, _boot.Crash.IsActive)
                          + "  Usage statistics: " + Describe(_boot.Settings.UsageStatsEnabled, _boot.Crash.IsUsageActive);

        static string Describe(bool? chosen, bool active) => chosen switch
        {
            true when active => "active.",
            true => "enabled, but no DSN is configured in this build, so nothing will be sent.",
            _ => "off.",
        };
    }

    private void UpdateVersionAndUpdateLine()
    {
        try
        {
            var ver = System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(Program).Assembly.Location).ProductVersion;
            VersionLine.Text = ver ?? "(unknown)";
        }
        catch
        {
            VersionLine.Text = "(unknown)";
        }

        try
        {
            // If the updater has already downloaded an update, show the path; otherwise indicate not available.
            var updatePath = Nexus.UI.Services.AutoUpdateService.LastDownloadedPath;
            if (!string.IsNullOrEmpty(updatePath))
            {
                UpdateLine.Text = "Downloaded and verified: " + Path.GetFileName(updatePath);
            }
            else
            {
                UpdateLine.Text = Nexus.UI.Services.AutoUpdateService.LastMessage ?? "No update downloaded.";
            }
        }
        catch
        {
            UpdateLine.Text = "(unknown)";
        }
    }

    private async void OnSave(object? sender, RoutedEventArgs e)
    {
        if (_boot is null)
        {
            Close();
            return;
        }

        if (_saving) return;

        // Everything that can be wrong is checked before anything is applied, so a bad value cannot
        // leave the dialog half-saved.
        if (!CreditsInput.TryParse(MiningThresholdBox.Text, out var threshold))
        {
            ShowSaveError("Minimum mining value must be a whole number of credits (for example 50000), or blank to turn the highlight off.", MiningThresholdBox);
            return;
        }

        // Sharing carrier cargo cannot be on without a key to send it with, and a key that could not go in
        // a header is certainly not one: say so here rather than save an opt-in that can never send.
        if (ShareCarrierToggle.IsChecked == true && !ColonisationSettings.IsPlausibleRavenApiKey(RavenApiKeyBox.Text))
        {
            ShowSaveError(string.IsNullOrWhiteSpace(RavenApiKeyBox.Text)
                ? "Enter your Raven Colonial API key to share your fleet carrier's cargo, or untick the option."
                : "That does not look like a Raven Colonial API key (it has spaces or unusual characters). Paste it again.",
                RavenApiKeyBox);
            return;
        }

        if (TwitchOAuthOptions.ValidateEbsBaseUrl(TwitchEbsBox.Text) is { } ebsError)
        {
            ShowSaveError(ebsError, TwitchEbsBox);
            return;
        }

        _saving = true;
        SaveButton.IsEnabled = false;
        HideSaveError();
        try
        {
            await ApplyAsync(threshold);
            Close();
        }
        catch (Exception ex)
        {
            // An async void handler that throws takes the UI thread down with it.
            System.Diagnostics.Trace.TraceError($"Settings: save failed: {ex}");
            ShowSaveError($"Could not save every setting: {ex.Message}", null);
        }
        finally
        {
            _saving = false;
            SaveButton.IsEnabled = true;
        }
    }

    private void ShowSaveError(string message, Control? offender)
    {
        SaveErrorLine.Text = message;
        SaveErrorLine.IsVisible = true;
        offender?.BringIntoView();
        offender?.Focus();
    }

    private void HideSaveError() => SaveErrorLine.IsVisible = false;

    private async Task ApplyAsync(int miningThreshold)
    {
        if (_boot is not null)
        {
            // Left as it was while the commander has never answered and has not opted in now: an
            // unanswered prompt is not a refusal.
            if (_crashConsentAtOpen is not null || CrashToggle.IsChecked == true)
                _boot.ApplyCrashReportingChoice(CrashToggle.IsChecked == true);
            if (_usageConsentAtOpen is not null || UsageToggle.IsChecked == true)
                _boot.ApplyUsageStatsChoice(UsageToggle.IsChecked == true);
            // Captured after the consent choices, so opting out in this save sends nothing from it.
            var featuresBefore = EDNexus.App.Telemetry.FeatureStates.Capture(_boot.Settings);
            _boot.ApplyReportingChoice(
                EddnToggle.IsChecked == true,
                InaraToggle.IsChecked == true,
                InaraApiKey.Text ?? string.Empty);
            _boot.ApplyAutoDownloadChoice(AutoDownloadToggle.IsChecked == true);
            _boot.ApplyCloseWhenGameExits(CloseWithGameToggle.IsChecked == true);
            _boot.ApplyStarCitizenDetection(DetectStarCitizenToggle.IsChecked == true);
            _boot.ApplyStarCitizenSpeakAlerts(SpeakStarCitizenAlertsToggle.IsChecked == true);
            _boot.ApplyStarCitizenTabFollow(ScFollowToggles().Where(t => t.Toggle.IsChecked != true).Select(t => t.Activity),
                (int)(ScFollowDelayBox.Value ?? 0));
            _boot.ApplyStarCitizenCommunityData(StarCitizenCommunityDataToggle.IsChecked == true);
            _boot.ApplyStarCitizenShieldAdvice(StarCitizenShieldAdviceToggle.IsChecked == true);
            _boot.ApplyStarCitizenGameActions(StarCitizenGameActionsToggle.IsChecked == true);
            _boot.ApplyStarCitizenPassphrase(ReadScPassphraseToggle.IsChecked == true, ScPassphraseBox.Text);
            _boot.ApplyStarCitizenMode(GameStarCitizenRadio.IsChecked == true);
            _boot.ApplyKeybindBackup(KeybindBackupToggle.IsChecked == true, KeybindBackupFolderBox.Text);
            _boot.ApplySystemBodyLookup(SystemBodyLookupToggle.IsChecked == true);
            _boot.ApplyEliteBgsLookup(EliteBgsToggle.IsChecked == true);
            _boot.ApplySharedProjectLookup(RavenLookupToggle.IsChecked == true);
            // An opt-in to send data is never kept alive behind a disabled checkbox.
            _boot.ApplyShareDeliveries(RavenLookupToggle.IsChecked == true && ShareDeliveriesToggle.IsChecked == true);
            var shareCarrier = ShareCarrierToggle.IsChecked == true;
            _boot.ApplyShareCarrierCargo(shareCarrier, RavenApiKeyBox.Text ?? string.Empty);
            // Switching it back on is the commander acting on the error, so the red bar has done its job.
            if (shareCarrier) _dashboard?.ClearCarrierShareError();
            _boot.ApplyMiningThreshold(miningThreshold);
            _boot.ApplyMiningSpotAnnouncements(MiningSpotAnnounceToggle.IsChecked == true);
            _boot.ApplyOverlayOnlyWhenGameFocused(OverlayGameOnlyToggle.IsChecked == true);
            _boot.ApplyOverlayCreditsPerHour(OverlayCreditsPerHourToggle.IsChecked == true);
            _boot.ApplyOverlayChoice(OverlayToggle.IsChecked == true);
            foreach (var row in _widgetRows)
                _boot.ApplyOverlayWidget(row.Id, row.Enabled.IsChecked == true, row.Scale.Value);
            _boot.ApplyVoiceChoice(
                VoiceToggle.IsChecked == true,
                VoiceNameCombo.SelectedItem as string,
                (int)VoiceVolumeSlider.Value,
                DisabledCalloutNames());
            // The radio player owns its own persistence; the dashboard routes this to the real player.
            var radioEnabled = RadioToggle.IsChecked == true;
            if (radioEnabled != _radioEnabledAtOpen) _dashboard?.ApplyRadioEnabled(radioEnabled);
            var takeOffAir = _boot.ApplyTwitchChoice(
                TwitchCardToggle.IsChecked == true,
                TwitchSectionsFromToggles(),
                TwitchEbsBox.Text);
            // Stopping publishes is not enough: the EBS would keep serving the last card to every
            // viewer who opens the stream. The clear is already queued for retry; sending it here
            // as well orders it after any publish in flight, and a success saves the retry.
            // Awaited because leaving developer mode below rebuilds the host, disposing this
            // service and its HTTP client mid-request.
            if (takeOffAir is { } off && _dashboard?.TwitchCard is { } card)
            {
                // Best-effort: the clear is already queued for retry, so a failure here must not skip
                // the remaining settings or keep the dialog open.
                try { _boot.TwitchCleanup.Complete(off, await card.TakeOffAirAsync(off.Endpoint, off.Token)); }
                catch (Exception ex) { System.Diagnostics.Trace.TraceWarning($"Twitch: could not clear the card directly; it stays queued: {ex.Message}"); }
            }
            // Switching the card on (or changing which sections show) changes what viewers should
            // see without touching the commander picture, so the publisher has nothing to react to —
            // and with the game closed no journal event is coming to nudge it. Ask directly.
            _dashboard?.TwitchCard?.RequestPublish();
            // Saved first: ApplyDiscordChoice's event is what applies it to the live SC presence.
            // An opt-in to send data is never kept alive behind a disabled checkbox.
            _boot.ApplyStarCitizenDiscordPresence(DiscordToggle.IsChecked == true && DiscordStarCitizenToggle.IsChecked == true);
            _boot.ApplyDiscordChoice(
                DiscordToggle.IsChecked == true,
                DiscordShowSystemToggle.IsChecked == true,
                DiscordShowCommanderToggle.IsChecked == true,
                DiscordShowEarningsToggle.IsChecked == true);
            // Runtime-only; not persisted. The dashboard owns the switch so leaving dev mode can tear
            // down the fabricated engine before reporting is un-suppressed.
            if (_dashboard is not null) _dashboard.SetDeveloperMode(DevModeToggle.IsChecked == true);
            else _boot.Dev.Enabled = DevModeToggle.IsChecked == true;
            _boot.Usage.ReportChanges(featuresBefore, EDNexus.App.Telemetry.FeatureStates.Capture(_boot.Settings));
            UpdateStatus();
            UpdateVersionAndUpdateLine();
            System.Diagnostics.Trace.TraceInformation("Settings: saved by user");
        }
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();

    /// <summary>Which callout kinds the checkboxes have turned off, as <c>VoiceCalloutKind</c> names.</summary>
    private IEnumerable<string> DisabledCalloutNames()
    {
        if (FuelLowToggle.IsChecked != true) yield return nameof(EDNexus.Core.Voice.VoiceCalloutKind.FuelLow);
        if (ScanCompleteToggle.IsChecked != true) yield return nameof(EDNexus.Core.Voice.VoiceCalloutKind.ScanComplete);
        if (ShoppingListToggle.IsChecked != true) yield return nameof(EDNexus.Core.Voice.VoiceCalloutKind.ShoppingListItemAcquired);
        if (CarrierJumpLockedToggle.IsChecked != true) yield return nameof(EDNexus.Core.Voice.VoiceCalloutKind.CarrierJumpLocked);
        if (CarrierCooldownToggle.IsChecked != true) yield return nameof(EDNexus.Core.Voice.VoiceCalloutKind.CarrierCooldownOver);
        if (CarrierLowBalanceToggle.IsChecked != true) yield return nameof(EDNexus.Core.Voice.VoiceCalloutKind.CarrierLowBalance);
        if (ScannedWithStolenCargoToggle.IsChecked != true) yield return nameof(EDNexus.Core.Voice.VoiceCalloutKind.ScannedWithStolenCargo);
    }

    /// <summary>Speak a short sample line through the currently selected voice/volume, without saving.</summary>
    private void OnTestVoice(object? sender, RoutedEventArgs e)
    {
        if (_boot is null) return;
        _voiceTested = true;
        _boot.Voice.SetVoice(VoiceNameCombo.SelectedItem as string);
        _boot.Voice.SetVolume((int)VoiceVolumeSlider.Value);
        _boot.Voice.Speak("EDNexus voice callouts are working.");
    }

    /// <summary>Fabricate the three callout-triggering events through the real bus, via developer mode.</summary>
    private void OnSimulateOverlayVoice(object? sender, RoutedEventArgs e)
        => _dashboard?.SimulateOverlayVoiceCommand.Execute(null);

    private void OnSimulateExobioSampling(object? sender, RoutedEventArgs e)
        => _dashboard?.SimulateExobioSamplingCommand.Execute(null);

    private void OnDiscordToggleChanged(object? sender, RoutedEventArgs e) => UpdateDiscordPrivacyEnabled();

    /// <summary>
    /// The privacy toggles only mean something while presence itself is on; their values are kept either way. The
    /// Star Citizen opt-in is the exception: it is saved as off with presence off, so it is shown cleared too rather
    /// than ticked behind a disabled checkbox, and must be ticked again deliberately.
    /// </summary>
    private void UpdateDiscordPrivacyEnabled()
    {
        var enabled = DiscordToggle.IsChecked == true;
        DiscordShowSystemToggle.IsEnabled = enabled;
        DiscordShowCommanderToggle.IsEnabled = enabled;
        DiscordShowEarningsToggle.IsEnabled = enabled;
        DiscordStarCitizenToggle.IsEnabled = enabled;
        if (!enabled) DiscordStarCitizenToggle.IsChecked = false;
    }

    // Sharing deliveries talks to the same service as the lookup, so it only makes sense with the lookup on.
    private void OnRavenLookupChanged(object? sender, RoutedEventArgs e)
        => ShareDeliveriesToggle.IsEnabled = RavenLookupToggle.IsChecked == true;

    private void OnRevealApiKeyChanged(object? sender, RoutedEventArgs e)
        => InaraApiKey.RevealPassword = RevealApiKey.IsChecked == true;

    private void OnRevealRavenKeyChanged(object? sender, RoutedEventArgs e)
        => RavenApiKeyBox.RevealPassword = RevealRavenKey.IsChecked == true;

    /// <summary>Where a commander generates their personal Inara API key (Inara → Profile → API keys).</summary>
    private const string InaraApiKeysUrl = "https://inara.cz/settings-api/";

    private void OnOpenInaraApiKeys(object? sender, RoutedEventArgs e)
    {
        // UseShellExecute hands the URL to the OS's registered default http(s) handler, so it opens in
        // whatever browser the commander chose — not a hardcoded one.
        try { Process.Start(new ProcessStartInfo(InaraApiKeysUrl) { UseShellExecute = true })?.Dispose(); }
        catch { /* Best-effort: no browser registered must not crash the settings dialog. */ }
    }

    private void OnOpenLogs(object? sender, RoutedEventArgs e)
    {
        try
        {
            var dir = EDNexus.Core.EDNexusApp.Identity.LocalDataPath("logs");
            Directory.CreateDirectory(dir);
            var psi = new ProcessStartInfo
            {
                FileName = dir,
                UseShellExecute = true
            };
            Process.Start(psi);
        }
        catch
        {
            // Best-effort; failure to open explorer must not crash the settings dialog.
        }
    }

    /// <summary>EDNexus's licence catalogue, embedded from Assets/third-party-licenses.json.</summary>
    private static readonly Uri LicenseCatalog = new("avares://EDNexus.App/Assets/third-party-licenses.json");

    private void OnOpenSource(object? sender, RoutedEventArgs e) => new OpenSourceWindow(
        ThirdPartyLicenseCatalog.LoadEmbedded(LicenseCatalog),
        "EDNexus is built on the open-source libraries and community data services below. Thank you to everyone who maintains them. Elite Dangerous is a trademark of Frontier Developments plc; EDNexus is not affiliated with or endorsed by Frontier.",
        EDNexus.App.Resources.StarCitizenStrings.AboutNotice).ShowDialog(this);

    private async void OnCheckNow(object? sender, RoutedEventArgs e)
    {
        try
        {
            CheckNowButton.IsEnabled = false;
            UpdateLine.Text = "Checking for updates...";
            System.Diagnostics.Trace.TraceInformation("Settings: user initiated update check");
            var res = await Nexus.UI.Services.AutoUpdateService.CheckForUpdatesAsync();
            System.Diagnostics.Trace.TraceInformation($"Settings: update check result Found={res.Found}, Message={res.Message}, Verified={res.Verified}");
            // The message is self-describing: "Update v1 downloaded and verified", "Already up to date",
            // "Update v1 could not be verified ... It was not installed.", "Update v1 is available: update through Flatpak".
            UpdateLine.Text = res.Message;
        }
        catch (Exception ex)
        {
            UpdateLine.Text = $"Check failed: {ex.Message}";
            System.Diagnostics.Trace.TraceWarning($"Settings: update check failed: {ex}");
        }
        finally
        {
            CheckNowButton.IsEnabled = true;
        }
    }

    // --- Twitch stream card ---

    /// <summary>
    /// Cancels an in-flight sign-in when the dialog closes, so the loopback listener and the browser
    /// wait do not outlive the window that started them.
    /// </summary>
    private CancellationTokenSource? _twitchLogin;

    // True while a sign-in is waiting on the browser, so the button is not re-enabled under it.
    private bool _twitchLoginRunning;

    private const string TwitchEbsPendingHint =
        "Save to switch to the new backend address, then sign in. Sign-in always goes to the saved address.";

    private void LoadTwitch(TwitchSettings twitch)
    {
        TwitchCardToggle.IsChecked = twitch.StreamCardEnabled;

        var card = twitch.Card;
        TwitchCommanderToggle.IsChecked = card.Commander;
        TwitchCreditsToggle.IsChecked = card.Credits;
        TwitchShipToggle.IsChecked = card.Ship;
        TwitchLocationToggle.IsChecked = card.Location;
        TwitchCarrierToggle.IsChecked = card.Carrier;
        TwitchExobioToggle.IsChecked = card.Exobiology;
        TwitchMiningToggle.IsChecked = card.Mining;
        TwitchMissionsToggle.IsChecked = card.Missions;
        TwitchCargoToggle.IsChecked = card.Cargo;
        TwitchSessionToggle.IsChecked = card.SessionEarnings;

        // Blank rather than the literal default, so the placeholder does the explaining and saving an
        // untouched box doesn't pin the commander to today's hosted URL.
        TwitchEbsBox.Text = string.Equals(twitch.EbsBaseUrl, new TwitchSettings().EbsBaseUrl, StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : twitch.EbsBaseUrl;

        UpdateTwitchAccountLine();
        UpdateTwitchPreview();

        TwitchEbsBox.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty) UpdateTwitchLoginEnabled();
        };

        if (_dashboard is not null)
        {
            // Publishing happens on a background pump; hop to the UI thread to report it. Through
            // the dashboard, so the status line keeps reporting after an engine rebuild.
            _dashboard.TwitchPublishCompleted += OnTwitchPublishCompleted;
            _dashboard.TwitchReauthRequired += OnTwitchReauthRequired;
        }
    }

    /// <summary>Reflects the live section toggles into the record the mapper reads.</summary>
    private TwitchCardSections TwitchSectionsFromToggles() => new()
    {
        Commander = TwitchCommanderToggle.IsChecked == true,
        Credits = TwitchCreditsToggle.IsChecked == true,
        Ship = TwitchShipToggle.IsChecked == true,
        Location = TwitchLocationToggle.IsChecked == true,
        Carrier = TwitchCarrierToggle.IsChecked == true,
        Exobiology = TwitchExobioToggle.IsChecked == true,
        Mining = TwitchMiningToggle.IsChecked == true,
        Missions = TwitchMissionsToggle.IsChecked == true,
        Cargo = TwitchCargoToggle.IsChecked == true,
        SessionEarnings = TwitchSessionToggle.IsChecked == true,
    };

    /// <summary>The EBS box as it will be saved: blank means the hosted default, as in <c>ApplyTwitchChoice</c>.</summary>
    private string TwitchEbsAsTyped()
    {
        var trimmed = (TwitchEbsBox.Text ?? string.Empty).Trim().TrimEnd('/');
        return trimmed.Length > 0 ? trimmed : new TwitchSettings().EbsBaseUrl;
    }

    /// <summary>True while the box holds an address other than the saved one.</summary>
    private bool TwitchEbsEditPending =>
        _boot is not null
        && !string.Equals(TwitchEbsAsTyped(), _boot.Settings.Twitch.EbsBaseUrl.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Sign-in uses the saved backend, not whatever is half-typed in the box (Save is what switches
    /// it, and signs the commander out). Rather than sign in somewhere other than the box says, hold
    /// the button until the new address has been saved.
    /// </summary>
    private void UpdateTwitchLoginEnabled()
    {
        var pending = TwitchEbsEditPending;
        TwitchLoginButton.IsEnabled = !_twitchLoginRunning && !pending;

        if (pending && !_twitchLoginRunning)
            ShowTwitchAuthStatus(TwitchEbsPendingHint);
        else if (TwitchAuthLine.Text == TwitchEbsPendingHint)
            TwitchAuthLine.IsVisible = false;
    }

    private void UpdateTwitchAccountLine()
    {
        if (_boot is null) return;

        var session = _boot.Twitch.State;
        TwitchAccountLine.Text = session.LoggedIn
            ? $"Signed in as {session.Username ?? "(unknown)"}."
            : "Not signed in.";
        TwitchLoginButton.Content = session.LoggedIn ? "Sign in again" : "Sign in with Twitch";
        TwitchLogoutButton.IsVisible = session.LoggedIn;

        // The card cannot publish without a session, so say so rather than letting the toggle look
        // like it is doing something.
        TwitchCardToggle.IsEnabled = session.LoggedIn;
        if (!session.LoggedIn && TwitchCardToggle.IsChecked == true) TwitchCardToggle.IsChecked = false;
    }

    /// <summary>
    /// Renders the snapshot that would go out right now, straight from the publisher's own mapper, so
    /// the preview cannot drift from what viewers actually get.
    /// </summary>
    private void UpdateTwitchPreview()
    {
        if (_dashboard?.TwitchCard is not { } card)
        {
            TwitchPreview.Text = "No engine is running, so there is nothing to preview yet.";
            return;
        }

        // Previewing the *saved* visibility would be misleading while the commander is still ticking
        // boxes, so map against what the toggles say right now.
        TwitchPreview.Text = DescribeSnapshot(card.Preview(TwitchSectionsFromToggles().ToVisibility()));
    }

    private static string DescribeSnapshot(StreamCardSnapshot snapshot)
    {
        var lines = new List<string> { snapshot.Headline };
        if (!string.IsNullOrWhiteSpace(snapshot.Subline)) lines.Add(snapshot.Subline!);

        var shown = new List<string>();
        if (snapshot.Commander is not null) shown.Add(snapshot.Commander.Credits is null ? "commander" : "commander + credits");
        if (snapshot.Ship is not null) shown.Add("ship");
        if (snapshot.Location is not null) shown.Add("location");
        if (snapshot.Carrier is not null) shown.Add("fleet carrier");
        if (snapshot.Exobiology is not null) shown.Add("exobiology");
        if (snapshot.Mining is not null) shown.Add("mining");
        if (snapshot.Missions is not null) shown.Add("missions");
        if (snapshot.Cargo is not null) shown.Add($"cargo ({snapshot.Cargo.Count})");

        lines.Add("");
        lines.Add(shown.Count > 0
            ? "Sections: " + string.Join(", ", shown)
            : "Sections: none — viewers would see only the line above.");
        return string.Join(Environment.NewLine, lines);
    }

    private void OnTwitchRefreshPreview(object? sender, RoutedEventArgs e) => UpdateTwitchPreview();

    /// <summary>A section toggle only changes the preview; it is persisted on Save like everything else.</summary>
    private void OnTwitchSectionToggled(object? sender, RoutedEventArgs e) => UpdateTwitchPreview();

    private void OnTwitchCardToggled(object? sender, RoutedEventArgs e) => UpdateTwitchPreview();

    private async void OnTwitchLogin(object? sender, RoutedEventArgs e)
    {
        if (_boot is null) return;

        if (TwitchEbsEditPending)
        {
            UpdateTwitchLoginEnabled();
            return;
        }

        _twitchLogin?.Cancel();
        _twitchLogin = new CancellationTokenSource();

        _twitchLoginRunning = true;
        TwitchLoginButton.IsEnabled = false;
        ShowTwitchAuthStatus("Waiting for you to approve EDNexus in your browser…");
        try
        {
            var result = await _boot.Twitch.LoginAsync(_twitchLogin.Token);
            _boot.Usage.Count(EDNexus.App.Telemetry.UsageMetrics.TwitchSignIn, ("result", result.Status switch
            {
                TwitchAuthStatus.Success => "success",
                TwitchAuthStatus.Denied => "denied",
                TwitchAuthStatus.Timeout => "timeout",
                TwitchAuthStatus.Cancelled => "cancelled",
                _ => "failed",
            }));
            ShowTwitchAuthStatus(result.Status switch
            {
                TwitchAuthStatus.Success => $"Signed in as {result.Username}.",
                TwitchAuthStatus.Denied => "Sign-in was declined on Twitch.",
                TwitchAuthStatus.Timeout => "Sign-in timed out — the browser page was never completed.",
                TwitchAuthStatus.Cancelled => "Sign-in cancelled.",
                _ => $"Sign-in failed: {result.Error}",
            });

            // A successful sign-in is the one moment where turning the card on is what the commander
            // came here to do — but it is still their call, so only the toggle is unlocked.
            UpdateTwitchAccountLine();
            UpdateTwitchPreview();
            // If the card was already switched on, the new token is what was missing: publish now
            // rather than waiting for the next journal event.
            if (result.IsSuccess) _dashboard?.TwitchCard?.RequestPublish();
        }
        catch (Exception ex)
        {
            ShowTwitchAuthStatus($"Sign-in failed: {ex.Message}");
        }
        finally
        {
            _twitchLoginRunning = false;
            UpdateTwitchLoginEnabled();
        }
    }

    private async void OnTwitchLogout(object? sender, RoutedEventArgs e)
    {
        if (_boot is null) return;

        TwitchLogoutButton.IsEnabled = false;
        try
        {
            await _boot.Twitch.LogoutAsync();
            _boot.Usage.Count(EDNexus.App.Telemetry.UsageMetrics.TwitchSignOut);
            // Signing out must also stop publishing, or the card would keep going on the next login.
            // Only that: the rest of the dialog is still unsaved and stays the commander's to save
            // or discard.
            TwitchCardToggle.IsChecked = false;
            _boot.DisableTwitchCard();
            ShowTwitchAuthStatus("Signed out.");
            UpdateTwitchAccountLine();
            UpdateTwitchPreview();
        }
        finally
        {
            TwitchLogoutButton.IsEnabled = true;
        }
    }

    private void ShowTwitchAuthStatus(string message)
    {
        TwitchAuthLine.Text = message;
        TwitchAuthLine.IsVisible = true;
    }

    private void OnTwitchPublishCompleted(StreamStatePublishResult result) =>
        Dispatcher.UIThread.Post(() =>
        {
            TwitchPublishStatus.Text = result.Status switch
            {
                StreamStatePublishStatus.Published => $"Last published at {DateTime.Now:HH:mm:ss}.",
                StreamStatePublishStatus.Unauthorized => "The backend rejected this machine's credential — sign in again.",
                StreamStatePublishStatus.TooLarge => "The last card was too large for Twitch — try hiding a section.",
                StreamStatePublishStatus.RateLimited => "Publishing is being rate-limited; updates are slowing down.",
                StreamStatePublishStatus.BackendRejectedByTwitch =>
                    "Twitch is rejecting the backend's credentials, so viewers are not getting live updates. It is a backend problem, not your sign-in.",
                StreamStatePublishStatus.Cleared => "Card taken off the air.",
                StreamStatePublishStatus.ClearedNotDelivered =>
                    "Card taken off the air; viewers already watching will be told on the next retry.",
                _ => $"Could not publish: {result.Error}",
            };
        });

    private void OnTwitchReauthRequired() =>
        Dispatcher.UIThread.Post(() =>
        {
            ShowTwitchAuthStatus("Your Twitch authorization is no longer valid — sign in again to resume.");
            UpdateTwitchAccountLine();
        });

    protected override void OnClosed(EventArgs e)
    {
        // Arrange mode makes the widgets draggable (not click-through); never leave it on over the game.
        if (ArrangeWidgetsButton.IsChecked == true) _boot?.Overlay.SetArrangeMode(false);

        // "Test voice" applied the unsaved choice live. After a Save the saved settings are that choice;
        // after Close they are what the commander had, which is what should be speaking.
        if (_voiceTested && _boot is not null)
        {
            _boot.Voice.SetVoice(_boot.Settings.Voice.VoiceName);
            _boot.Voice.SetVolume(_boot.Settings.Voice.Volume);
        }

        _twitchLogin?.Cancel();
        _twitchLogin?.Dispose();
        if (_dashboard is not null)
        {
            _dashboard.TwitchPublishCompleted -= OnTwitchPublishCompleted;
            _dashboard.TwitchReauthRequired -= OnTwitchReauthRequired;
        }
        base.OnClosed(e);
    }

    // --- Overlay widgets ---

    private sealed record WidgetRow(string Id, CheckBox Enabled, Slider Scale);

    private readonly List<WidgetRow> _widgetRows = [];

    /// <summary>One row per drawable widget: an on/off box and a size slider, from the saved choices.</summary>
    private void BuildOverlayWidgetRows(Bootstrap boot)
    {
        foreach (var d in EDNexus.Core.Overlay.Widgets.OverlayWidgetCatalog.All)
        {
            boot.Settings.Overlay.Widgets.TryGetValue(d.Id, out var saved);
            saved ??= new OverlayWidgetSettings();

            var enabled = new CheckBox { Content = d.DisplayName, IsChecked = saved.Enabled };
            var scaleLabel = new TextBlock { FontSize = 12, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Width = 44 };
            var scale = new Slider
            {
                Minimum = OverlayWidgetSettings.MinScale,
                Maximum = OverlayWidgetSettings.MaxScale,
                Value = saved.Scale,
                TickFrequency = 0.25,
                IsSnapToTickEnabled = true,
                Width = 180,
            };
            void ShowScale() => scaleLabel.Text = $"{scale.Value:0.##}×";
            ShowScale();
            scale.ValueChanged += (_, _) => ShowScale();

            var description = new TextBlock { Text = d.Description, FontSize = 12, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
            var sizeRow = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8 };
            sizeRow.Children.Add(new TextBlock { Text = "Size", FontSize = 12, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
            sizeRow.Children.Add(scale);
            sizeRow.Children.Add(scaleLabel);

            // Theme brushes, never literals (AGENTS.md rule 8).
            if (this.TryFindResource("Ink", out var ink) && ink is Avalonia.Media.IBrush inkBrush)
            {
                enabled.Foreground = inkBrush;
                scaleLabel.Foreground = inkBrush;
                ((TextBlock)sizeRow.Children[0]).Foreground = inkBrush;
            }
            if (this.TryFindResource("InkDim", out var dim) && dim is Avalonia.Media.IBrush dimBrush)
                description.Foreground = dimBrush;

            var block = new StackPanel { Spacing = 4 };
            block.Children.Add(enabled);
            block.Children.Add(description);
            block.Children.Add(sizeRow);
            OverlayWidgetsPanel.Children.Add(block);
            _widgetRows.Add(new WidgetRow(d.Id, enabled, scale));
        }
    }

    private void OnArrangeWidgetsChanged(object? sender, RoutedEventArgs e)
    {
        if (_boot is null) return;
        var on = ArrangeWidgetsButton.IsChecked == true;
        ArrangeWidgetsButton.Content = on ? "Done arranging" : "Arrange widgets";
        _boot.Overlay.SetArrangeMode(on, (id, x, y) => _boot.SaveOverlayWidgetPosition(id, x, y));
    }

    private void OnResetWidgetPositions(object? sender, RoutedEventArgs e) => _boot?.ResetOverlayWidgetPositions();

    // --- Dashboard layout ---

    private void OnMoveCardUp(object? sender, RoutedEventArgs e) => MoveCard(sender, up: true);

    private void OnMoveCardDown(object? sender, RoutedEventArgs e) => MoveCard(sender, up: false);

    /// <summary>
    /// The row's card id rides on the button's Tag, because the reorder commands live on the
    /// dashboard rather than the card being moved.
    /// </summary>
    private void MoveCard(object? sender, bool up)
    {
        if (_dashboard is null || sender is not Control { Tag: string id }) return;

        if (up) _dashboard.MoveCardUpCommand.Execute(id);
        else _dashboard.MoveCardDownCommand.Execute(id);

        RebindCardList();
    }

    private void OnResetLayout(object? sender, RoutedEventArgs e)
    {
        if (_dashboard is null) return;
        _dashboard.ResetLayoutCommand.Execute(null);
        RebindCardList();
        ShowLayoutStatus("Layout reset to defaults.");
    }

    /// <summary>
    /// Write the arrangement to a file the commander chooses. Only the layout travels — the Inara
    /// key and install id stay in local app data, which is why settings themselves are not synced.
    /// </summary>
    private async void OnExportLayout(object? sender, RoutedEventArgs e)
    {
        if (_dashboard is null) return;

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export dashboard layout",
            SuggestedFileName = EliteDashboard.LayoutFile.DefaultFileName,
            DefaultExtension = "json",
            FileTypeChoices = new[] { LayoutFileType },
        });
        if (file is null) return;   // cancelled

        try
        {
            await using var stream = await file.OpenWriteAsync();
            await using var writer = new StreamWriter(stream);
            await writer.WriteAsync(_dashboard.ExportLayoutJson());
            ShowLayoutStatus($"Layout exported to {file.Name}.");
        }
        catch (Exception ex)
        {
            ShowLayoutStatus($"Export failed: {ex.Message}");
        }
    }

    private async void OnImportLayout(object? sender, RoutedEventArgs e)
    {
        if (_dashboard is null) return;

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import dashboard layout",
            AllowMultiple = false,
            FileTypeFilter = new[] { LayoutFileType },
        });
        if (files.Count == 0) return;   // cancelled

        try
        {
            await using var stream = await files[0].OpenReadAsync();
            using var reader = new StreamReader(stream);
            var json = await reader.ReadToEndAsync();

            if (_dashboard.ImportLayoutJson(json))
            {
                RebindCardList();
                ShowLayoutStatus($"Layout imported from {files[0].Name}.");
            }
            else
            {
                ShowLayoutStatus("That file is not an EDNexus dashboard layout — nothing changed.");
            }
        }
        catch (Exception ex)
        {
            ShowLayoutStatus($"Import failed: {ex.Message}");
        }
    }

    private static FilePickerFileType LayoutFileType => new("EDNexus dashboard layout")
    {
        Patterns = new[] { "*.json" },
    };

    /// <summary>The dashboard rebuilds its collection to reorder, so rebind to show the new order.</summary>
    private void RebindCardList()
    {
        if (_dashboard is null) return;
        CardList.ItemsSource = null;
        CardList.ItemsSource = _dashboard.Cards;
    }

    private void ShowLayoutStatus(string message)
    {
        LayoutStatus.Text = message;
        LayoutStatus.IsVisible = true;
    }

    // --- Activity modes ---

    private bool _loadingModes;

    private void LoadModes()
    {
        if (_boot is null || _dashboard is null) return;
        _loadingModes = true;
        var m = _boot.Settings.Modes;
        ModesToggle.IsChecked = m.Enabled;
        ModesAutoSwitchToggle.IsChecked = m.AutoSwitch;
        ModeList.Children.Clear();
        foreach (var mode in EDNexus.Core.Modes.ModeCatalog.All)
        {
            var box = new CheckBox
            {
                Content = EDNexus.App.Resources.WorkspaceStrings.ModeName(mode.Id),
                Tag = mode.Id,
                IsChecked = m.IsModeOn(mode.Id),
                Foreground = (Avalonia.Media.IBrush)this.FindResource("Ink")!,
            };
            ToolTip.SetTip(box, EDNexus.App.Resources.WorkspaceStrings.ModeHint(mode.Id));
            box.IsCheckedChanged += OnModesChanged;
            ModeList.Children.Add(box);
        }
        UpdateModesEnabled();
        _loadingModes = false;
    }

    private void UpdateModesEnabled()
    {
        var on = ModesToggle.IsChecked == true;
        ModesAutoSwitchToggle.IsEnabled = on;
        ModeList.IsEnabled = on;
        ResetModesButton.IsEnabled = on;
    }

    private void OnModesChanged(object? sender, RoutedEventArgs e)
    {
        if (_loadingModes || _boot is null || _dashboard is null) return;
        var m = _boot.Settings.Modes;
        m.Enabled = ModesToggle.IsChecked == true;
        m.AutoSwitch = ModesAutoSwitchToggle.IsChecked == true;
        m.DisabledModes = ModeList.Children.OfType<CheckBox>()
            .Where(b => b.IsChecked != true).Select(b => (string)b.Tag!).ToList();
        _boot.SaveModeSettings();
        _dashboard.ApplyModeSettings();
        UpdateModesEnabled();
    }

    private async void OnResetAllModes(object? sender, RoutedEventArgs e)
    {
        if (_boot is null || _dashboard is null) return;
        if (!await Dialogs.ConfirmAsync(this, EDNexus.App.Resources.WorkspaceStrings.ConfirmResetAll)) return;
        _dashboard.WorkspaceTabs.ResetAllModeTabs(_boot.Settings.Modes);
        ModesStatus.Text = EDNexus.App.Resources.WorkspaceStrings.SettingsResetDone;
        ModesStatus.IsVisible = true;
    }

    /// <summary>The Star Citizen tab-follow checkboxes, by activity id.</summary>
    private (string Activity, CheckBox Toggle)[] ScFollowToggles() =>
    [
        (ViewModels.StarCitizenViewModel.ShipActivity, ScFollowShipToggle),
        (ViewModels.StarCitizenViewModel.FootActivity, ScFollowFootToggle),
        (ViewModels.StarCitizenViewModel.CombatActivity, ScFollowCombatToggle),
        (ViewModels.StarCitizenViewModel.MiningActivity, ScFollowMiningToggle),
        (ViewModels.StarCitizenViewModel.SalvageActivity, ScFollowSalvageToggle),
        (ViewModels.StarCitizenViewModel.ScanActivity, ScFollowScanToggle),
    ];
}
