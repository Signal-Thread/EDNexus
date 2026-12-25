using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Nexus.Core.Backup;
using Nexus.Core.Telemetry;
using Nexus.UI.Services;
using Nexus.UI.Views;
using OrbitOS.App.Resources;
using OrbitOS.App.Telemetry;
using OrbitOS.App.ViewModels;

namespace OrbitOS.App.Views;

/// <summary>
/// OrbitOS's settings dialog: the Star Citizen page moved out of EDNexus's Settings, plus the shared sections
/// (online lookups, Discord, overlay and voice, keybind backup, updates). Everything is saved on Save through
/// <see cref="Bootstrap"/>'s Apply* methods; Close discards.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly Bootstrap? _boot;
    private readonly MainWindowViewModel? _main;

    /// <summary>For the XAML previewer only.</summary>
    public SettingsWindow() => InitializeComponent();

    /// <param name="boot">The live settings and services.</param>
    /// <param name="main">The main window, told about a developer-mode change.</param>
    public SettingsWindow(Bootstrap boot, MainWindowViewModel main) : this()
    {
        _boot = boot;
        _main = main;
        var s = boot.Settings;

        ReadScPassphraseToggle.IsChecked = s.ReadPassphraseFromGame;
        ScPassphraseBox.Text = s.TelemetryPassphrase;
        ShieldAdviceToggle.IsChecked = s.ShieldAdvice;
        GameActionsToggle.IsChecked = s.GameActionsEnabled;
        SpeakAlertsToggle.IsChecked = s.SpeakAlerts;
        foreach (var (activity, toggle) in FollowToggles())
            toggle.IsChecked = !s.TabFollowOff.Contains(activity, StringComparer.Ordinal);
        FollowDelayBox.Value = s.TabFollowDelaySeconds;

        CommunityDataToggle.IsChecked = s.UseCommunityData;
        CrashToggle.IsChecked = s.CrashReportingEnabled == true;
        UsageToggle.IsChecked = s.UsageStatsEnabled == true;
        SentryStatus.Text = (s.CrashReportingEnabled == true || s.UsageStatsEnabled == true) && !boot.Crash.IsSdkActive
            ? "This build has no Sentry project configured, so nothing is sent."
            : "";
        SentryStatus.IsVisible = SentryStatus.Text.Length > 0;
        boot.Usage.Count(UsageMetrics.SettingsOpened);

        DiscordToggle.IsChecked = s.Discord.Enabled;
        DiscordLocationToggle.IsChecked = s.Discord.ShowLocation;
        DiscordHandleToggle.IsChecked = s.Discord.ShowHandle;
        UpdateDiscordPrivacyEnabled();

        OverlayToggle.IsChecked = s.Overlay.Enabled;
        OverlayGameOnlyToggle.IsChecked = s.Overlay.OnlyWhenGameFocused;
        OverlayAlwaysToggle.IsChecked = s.Overlay.AlwaysVisible;
        OverlaySecondsSlider.Value = s.Overlay.ShowSeconds;
        OverlayOpacitySlider.Value = s.Overlay.BackgroundOpacity * 100;
        MoveOverlayButton.IsEnabled = ResetOverlayPositionButton.IsEnabled = boot.Overlay.IsSupported;
        OverlayNetworkToggle.IsChecked = s.OverlayShowsNetwork;
        VoiceToggle.IsChecked = s.Voice.Enabled;
        VoiceNameCombo.ItemsSource = boot.Voice.AvailableVoices;
        VoiceNameCombo.SelectedItem = s.Voice.VoiceName;
        VoiceVolumeSlider.Value = s.Voice.Volume;

        KeybindBackupToggle.IsChecked = s.KeybindBackup.Enabled;
        KeybindBackupFolderBox.Text = s.KeybindBackup.Folder;
        KeybindBackupFolderBox.PlaceholderText = OneDrivePaths.BackupFolder(null, OrbitOSApp.Identity)
            ?? "OneDrive not found: choose a folder";
        ShowKeybindBackupStatus();

        AutoDownloadToggle.IsChecked = s.AutoDownloadUpdates;
        VersionLine.Text = "v" + MainWindowViewModel.AppVersion();
        UpdateLine.Text = AutoUpdateService.LastDownloadedPath is { } p ? "Downloaded: " + System.IO.Path.GetFileName(p) : "—";

        DevSection.IsVisible = Bootstrap.DeveloperToolsAvailable;
        SampleDataToggle.IsChecked = boot.SampleData;

        // SizeToContent grows the window past the bottom of the screen, so the body never scrolled.
        WindowFit.FitToScreen(this);
    }

    /// <inheritdoc />
    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        WindowFit.FitToScreen(this);
    }

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        if (_boot is null) return;
        // Left unanswered while the player has never answered and has not opted in now: that is not a refusal.
        if (_boot.Settings.CrashReportingEnabled is not null || CrashToggle.IsChecked == true)
            _boot.ApplyCrashReportingChoice(CrashToggle.IsChecked == true);
        if (_boot.Settings.UsageStatsEnabled is not null || UsageToggle.IsChecked == true)
            _boot.ApplyUsageStatsChoice(UsageToggle.IsChecked == true);
        // Captured after the consent choices, so opting out in this save sends nothing from it.
        var featuresBefore = FeatureStates.Capture(_boot.Settings);
        _boot.ApplyGameSettings(
            readPassphraseFromGame: ReadScPassphraseToggle.IsChecked == true,
            pastedPassphrase: ScPassphraseBox.Text,
            communityData: CommunityDataToggle.IsChecked == true,
            shieldAdvice: ShieldAdviceToggle.IsChecked == true,
            gameActions: GameActionsToggle.IsChecked == true,
            speakAlerts: SpeakAlertsToggle.IsChecked == true,
            tabFollowOff: FollowToggles().Where(t => t.Toggle.IsChecked != true).Select(t => t.Activity),
            tabFollowDelaySeconds: (int)(FollowDelayBox.Value ?? 0));
        // An opt-in to send data is never kept alive behind a disabled checkbox: the privacy choices only
        // matter while Discord is on, and are saved as they are shown.
        _boot.ApplyDiscordChoice(DiscordToggle.IsChecked == true, DiscordLocationToggle.IsChecked == true,
            DiscordHandleToggle.IsChecked == true);
        _boot.ApplyOverlayChoice(OverlayToggle.IsChecked == true, OverlayGameOnlyToggle.IsChecked == true,
            OverlayAlwaysToggle.IsChecked == true, (int)Math.Round(OverlaySecondsSlider.Value),
            OverlayOpacitySlider.Value / 100, OverlayNetworkToggle.IsChecked == true);
        _boot.ApplyVoiceChoice(VoiceToggle.IsChecked == true, VoiceNameCombo.SelectedItem as string, (int)VoiceVolumeSlider.Value);
        _boot.ApplyKeybindBackup(KeybindBackupToggle.IsChecked == true, KeybindBackupFolderBox.Text);
        _boot.ApplyAutoDownloadChoice(AutoDownloadToggle.IsChecked == true);
        _boot.Usage.ReportChanges(featuresBefore, FeatureStates.Capture(_boot.Settings));
        if (Bootstrap.DeveloperToolsAvailable) _main?.SetSampleData(SampleDataToggle.IsChecked == true);
        Close();
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();

    /// <summary>The tab-follow checkboxes, by activity id.</summary>
    private (string Activity, CheckBox Toggle)[] FollowToggles() =>
    [
        (StarCitizenViewModel.ShipActivity, FollowShipToggle),
        (StarCitizenViewModel.FootActivity, FollowFootToggle),
        (StarCitizenViewModel.CombatActivity, FollowCombatToggle),
        (StarCitizenViewModel.MiningActivity, FollowMiningToggle),
        (StarCitizenViewModel.SalvageActivity, FollowSalvageToggle),
        (StarCitizenViewModel.ScanActivity, FollowScanToggle),
    ];

    private void OnDiscordToggleChanged(object? sender, RoutedEventArgs e) => UpdateDiscordPrivacyEnabled();

    private void UpdateDiscordPrivacyEnabled()
    {
        var enabled = DiscordToggle.IsChecked == true;
        DiscordLocationToggle.IsEnabled = enabled;
        DiscordHandleToggle.IsEnabled = enabled;
    }

    /// <summary>The display time only matters for a panel that goes away.</summary>
    private void OnOverlayAlwaysChanged(object? sender, RoutedEventArgs e)
        => OverlaySecondsRow.IsEnabled = OverlayAlwaysToggle.IsChecked != true;

    private void OnMoveOverlayChanged(object? sender, RoutedEventArgs e)
    {
        if (_boot is null) return;
        var on = MoveOverlayButton.IsChecked == true;
        MoveOverlayButton.Content = on ? "Done moving" : "Move overlay";
        _boot.Overlay.SetArrangeMode(on, (x, y) => _boot.SaveOverlayPosition(x, y));
    }

    private void OnResetOverlayPosition(object? sender, RoutedEventArgs e) => _boot?.SaveOverlayPosition(null, null);

    /// <inheritdoc />
    protected override void OnClosed(EventArgs e)
    {
        // While it can be dragged the overlay is not click-through; never leave it so over the game.
        if (MoveOverlayButton.IsChecked == true) _boot?.Overlay.SetArrangeMode(false);
        base.OnClosed(e);
    }

    private void OnTestVoice(object? sender, RoutedEventArgs e)
    {
        if (_boot is null) return;
        _boot.Voice.SetVoice(VoiceNameCombo.SelectedItem as string);
        _boot.Voice.SetVolume((int)VoiceVolumeSlider.Value);
        _boot.Voice.Speak("OrbitOS voice callouts are working.");
        // Put the saved choice back: Close must not keep what was only tried.
        _boot.Voice.SetVoice(_boot.Settings.Voice.VoiceName);
        _boot.Voice.SetVolume(_boot.Settings.Voice.Volume);
    }

    private void ShowKeybindBackupStatus()
    {
        if (_boot is null) return;
        var monitor = _boot.KeybindBackup;
        if (monitor.LastRun is not { } when || monitor.LastFolder is null)
        {
            KeybindBackupStatus.Text = OneDrivePaths.BackupFolder(KeybindBackupFolderBox.Text, OrbitOSApp.Identity) is null
                ? "No OneDrive folder was found on this PC. Choose a folder to back up to."
                : "";
            return;
        }
        var lines = monitor.LastResults.Select(r => r.Outcome switch
        {
            KeybindBackupOutcome.NothingFound => $"{r.Game}: no keybind files found.",
            KeybindBackupOutcome.Unchanged => $"{r.Game}: up to date ({r.FileCount} files).",
            KeybindBackupOutcome.Saved => $"{r.Game}: saved {r.FileCount} files to {System.IO.Path.GetFileName(r.SnapshotFolder)}.",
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
            Failures.Report("Keybind backup", ex);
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

    private async void OnResetAllTabs(object? sender, RoutedEventArgs e)
    {
        if (_main is null) return;
        if (await Dialogs.ConfirmAsync(this, WorkspaceStrings.ConfirmResetAll)) _main.StarCitizen.ResetAllTabs();
    }

    private async void OnCheckNow(object? sender, RoutedEventArgs e)
    {
        try
        {
            CheckNowButton.IsEnabled = false;
            UpdateLine.Text = "Checking for updates...";
            var res = await AutoUpdateService.CheckForUpdatesAsync();
            Trace.TraceInformation($"Settings: update check result Found={res.Found}, Message={res.Message}, Verified={res.Verified}");
            UpdateLine.Text = res.Message;
        }
        catch (Exception ex)
        {
            UpdateLine.Text = $"Check failed: {ex.Message}";
            Failures.Report("Update: check", ex);
        }
        finally
        {
            CheckNowButton.IsEnabled = true;
        }
    }

    private void OnOpenPrivacyPolicy(object? sender, RoutedEventArgs e) => AppWindows.OpenPrivacyPolicy();

    private void OnSendFeedback(object? sender, RoutedEventArgs e) => FeedbackPrompt.Create().ShowDialog(this);

    private void OnOpenLogs(object? sender, RoutedEventArgs e) => AppLog.OpenFolder(OrbitOSApp.Identity);
}
