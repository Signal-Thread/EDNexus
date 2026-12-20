using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexus.UI.Services;
using Nexus.UI.Views;
using StarCitizen.Telemetry;
using VerseNexus.App.Views;

namespace VerseNexus.App.ViewModels;

/// <summary>
/// VerseNexus's main window: the Star Citizen dashboard (<see cref="StarCitizen"/>), driven by a 250 ms UI tick,
/// plus the overlay HUD, Discord presence and spoken alerts around it (the other partials), and the update bar.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(250);

    private readonly Bootstrap _boot;
    private DispatcherTimer? _timer;
    private int _disposed;

    /// <summary>Builds the dashboard; nothing runs until <see cref="Start"/>.</summary>
    public MainWindowViewModel(Bootstrap boot)
    {
        _boot = boot;
        StarCitizen = new StarCitizenViewModel(() => _boot.Settings, () => _boot.SampleData, SpeakStarCitizenAlert, _boot.Save);
    }

    /// <summary>The Star Citizen dashboard.</summary>
    public StarCitizenViewModel StarCitizen { get; }

    /// <summary>The app's version, for the footer.</summary>
    public string VersionText { get; } = "v" + AppVersion();

    /// <summary>The version the release build stamped (<c>-p:Version=</c>), without build metadata.</summary>
    internal static string AppVersion()
    {
        var info = typeof(MainWindowViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return info?.Split('+')[0] ?? typeof(MainWindowViewModel).Assembly.GetName().Version?.ToString(3) ?? "?";
    }

    /// <summary>The verified installer the update bar offers.</summary>
    private string? _updatePath;

    /// <summary>Set once an update has been downloaded and verified: shows the install bar.</summary>
    [ObservableProperty] private bool _updateAvailable;

    /// <summary>Starts the feeds, the overlay, Discord and the tick. Call once, after the window is created.</summary>
    public void Start()
    {
        StartDiscord();
        StarCitizen.Start();
        StartOverlay();
        AutoUpdateService.UpdateDownloaded += OnUpdateDownloaded;
        if (AutoUpdateService.LastDownloadedPath is { } ready) OnUpdateDownloaded(ready);
        _timer = new DispatcherTimer { Interval = TickInterval };
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
    }

    /// <summary>Per tick (UI thread): the dashboard, then what reads it (Discord, overlay).</summary>
    private void Refresh()
    {
        try { StarCitizen.Refresh(); }
        catch (Exception ex) { Trace.TraceWarning("Dashboard refresh failed: " + ex.Message); }
        RefreshDiscord();
        UpdateOverlay();
    }

    /// <summary>
    /// Speaks a Star Citizen alert through the voice callouts, when voice callouts are on, Star Citizen alerts are
    /// on, and this alert kind is not silenced ("Sc" + kind in the disabled list); also flashes it on the overlay.
    /// </summary>
    private void SpeakStarCitizenAlert(ScAlert alert)
    {
        ShowStarCitizenAlert(alert.Text);
        var voice = _boot.Settings.Voice;
        if (!voice.Enabled || !_boot.Settings.SpeakAlerts) return;
        if (voice.DisabledCallouts.Contains("Sc" + alert.Kind)) return;
        _boot.Voice.Speak(alert.Text);
    }

    /// <summary>Tab strip: Ctrl+1..9.</summary>
    [RelayCommand]
    private void SelectTabByIndex(string? oneBased)
    {
        if (int.TryParse(oneBased, out var n)) StarCitizen.SelectTabByIndex(n);
    }

    /// <summary>The header's settings button: the dialog saves through <see cref="Bootstrap"/> as it closes.</summary>
    [RelayCommand]
    private async Task OpenSettings()
    {
        if (MainWindow() is not { } owner) return;
        await new SettingsWindow(_boot, this).ShowDialog(owner);
    }

    /// <summary>The header's About button.</summary>
    [RelayCommand]
    private async Task OpenAbout()
    {
        if (MainWindow() is not { } owner) return;
        await new AboutWindow().ShowDialog(owner);
    }

    /// <summary>
    /// Developer mode on or off (never saved): the dashboard's feeds restart on the sample feed or the game.
    /// Called by the settings dialog.
    /// </summary>
    public void SetSampleData(bool enabled)
    {
        if (_boot.SampleData == enabled) return;
        _boot.SampleData = enabled;
        StarCitizen.Stop();
        StarCitizen.Start();
    }

    private static Avalonia.Controls.Window? MainWindow()
        => (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;

    private void OnUpdateDownloaded(string path) => Dispatcher.UIThread.Post(() =>
    {
        _updatePath = path;
        UpdateAvailable = true;
    });

    /// <summary>
    /// The update bar's Install button: confirm, re-check the installer against the checksum it was verified
    /// with (a file swapped on disk since is refused), launch it and exit so it can replace the app's files.
    /// </summary>
    [RelayCommand]
    private async Task InstallUpdate()
    {
        var sha = AutoUpdateService.LastVerifiedSha256;
        if (_updatePath is not { } path || string.IsNullOrEmpty(sha)) return;
        var lifetime = Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        if (lifetime?.MainWindow is not { } owner) return;
        if (!await Dialogs.ConfirmAsync(owner, $"Install the downloaded update and restart?\n\n{path}\nSHA-256 {sha}")) return;

        if (!await Task.Run(() => Nexus.Core.Updates.UpdateChecker.HashMatches(path, sha)))
        {
            Trace.TraceWarning($"Update: {path} failed re-verification; not installing");
            UpdateAvailable = false;
            _updatePath = null;
            return;
        }

        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Update: failed to launch installer {path}: {ex.Message}");
            return;
        }
        lifetime.Shutdown();
    }

    /// <summary>Idempotent: the app's shutdown path reaches this from more than one event.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _timer?.Stop();
        AutoUpdateService.UpdateDownloaded -= OnUpdateDownloaded;
        StopOverlay();
        StarCitizen.Dispose();
        StopDiscord();
        _boot.KeybindBackup.Dispose();
    }
}
