using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDNexus.App.Services;
using EDNexus.Core.Dev;
using StarCitizen.Telemetry;

namespace EDNexus.App.ViewModels;

// EXPERIMENTAL Star Citizen mode: the detection banner, the switch, the theme and the SC dashboard.
public sealed partial class MainWindowViewModel
{
    private static readonly TimeSpan DetectInterval = TimeSpan.FromSeconds(15);
    private CancellationTokenSource? _detectCts;
    private bool _starCitizenBannerDismissed;

    /// <summary>The Star Citizen dashboard (runs only while Star Citizen mode is on).</summary>
    public StarCitizenViewModel StarCitizen => _starCitizen ??= new StarCitizenViewModel(
        () => _boot.Settings.StarCitizen,
        () => FeatureFlags.DeveloperTools && _boot.Dev.Enabled,
        SpeakStarCitizenAlert,
        _boot.ApplyWorkspaces);
    private StarCitizenViewModel? _starCitizen;

    /// <summary>True while the app shows Star Citizen instead of Elite Dangerous.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsEliteMode), nameof(ShowStarCitizenBanner), nameof(ConsoleTitle))]
    private bool _isStarCitizenMode;

    /// <summary>The inverse of <see cref="IsStarCitizenMode"/>, for bindings.</summary>
    public bool IsEliteMode => !IsStarCitizenMode;

    /// <summary>Set when the last probe found Star Citizen's telemetry service answering.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowStarCitizenBanner))]
    private bool _starCitizenDetected;

    /// <summary>The bottom "Star Citizen detected" bar: detected, not already in SC mode, not dismissed this run.</summary>
    public bool ShowStarCitizenBanner => StarCitizenDetected && !IsStarCitizenMode && !_starCitizenBannerDismissed;

    /// <summary>The header's subtitle.</summary>
    public string ConsoleTitle => IsStarCitizenMode ? "CITIZEN CONSOLE" : "COMMANDER CONSOLE";

    /// <summary>Applies the saved mode and starts looking for the game. Called from <see cref="Start"/>.</summary>
    private void StartStarCitizenMode()
    {
        StartStarCitizenDiscord();
        _boot.StarCitizenModeChanged += OnStarCitizenModeChanged;
        ApplyStarCitizenMode(_boot.Settings.StarCitizen.Enabled);
        _detectCts = new CancellationTokenSource();
        DetectLoopAsync(_detectCts.Token).Forget("Star Citizen: detection");
        StartStarCitizenOverlay();
    }

    private void StopStarCitizenMode()
    {
        StopStarCitizenOverlay();
        _boot.StarCitizenModeChanged -= OnStarCitizenModeChanged;
        _detectCts?.Cancel();
        _detectCts?.Dispose();
        _detectCts = null;
        _starCitizen?.Dispose();
        StopStarCitizenDiscord();
    }

    private void OnStarCitizenModeChanged(bool enabled) => Dispatcher.UIThread.Post(() => ApplyStarCitizenMode(enabled));

    private void ApplyStarCitizenMode(bool enabled)
    {
        IsStarCitizenMode = enabled;
        try { Nexus.UI.Themes.AppTheme.Apply(enabled ? Nexus.UI.Themes.AppTheme.Blue : null); }
        catch (Exception ex) { Trace.TraceWarning("Star Citizen: could not switch the theme: " + ex.Message); }
        if (enabled) StarCitizen.Start(); else _starCitizen?.Stop();
        SyncStarCitizenDiscord(enabled);
    }

    /// <summary>
    /// Speaks a Star Citizen alert through the same voice as the Elite callouts, when voice callouts are on,
    /// Star Citizen alerts are on, and this alert kind is not silenced ("Sc" + kind in the disabled list).
    /// </summary>
    private void SpeakStarCitizenAlert(ScAlert alert)
    {
        ShowStarCitizenAlert(alert.Text);
        var voice = _boot.Settings.Voice;
        if (!voice.Enabled || !_boot.Settings.StarCitizen.SpeakAlerts) return;
        if (voice.DisabledCallouts.Contains("Sc" + alert.Kind)) return;
        _boot.Voice.Speak(alert.Text);
    }

    /// <summary>Per refresh tick (UI thread).</summary>
    private void RefreshStarCitizen()
    {
        if (IsStarCitizenMode) StarCitizen.Refresh();
        RefreshStarCitizenDiscord();
        UpdateStarCitizenOverlay();
    }

    /// <summary>The banner's "Switch" button, and the way back from the SC header.</summary>
    [RelayCommand]
    private void SwitchToStarCitizen() => _boot.ApplyStarCitizenMode(true);

    /// <summary>Back to Elite Dangerous.</summary>
    [RelayCommand]
    private void SwitchToElite() => _boot.ApplyStarCitizenMode(false);

    /// <summary>Hides the banner until the next launch.</summary>
    [RelayCommand]
    private void DismissStarCitizenBanner()
    {
        _starCitizenBannerDismissed = true;
        OnPropertyChanged(nameof(ShowStarCitizenBanner));
    }

    /// <summary>
    /// While in Elite mode, every 15 s, asks 127.0.0.1:port whether Star Citizen's telemetry is there.
    /// One local connection per probe and nothing leaves the machine. Stops probing once the banner was
    /// dismissed or detection is switched off in Settings.
    /// </summary>
    private async Task DetectLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(DetectInterval);
        do
        {
            var sc = _boot.Settings.StarCitizen;
            if (IsStarCitizenMode || _starCitizenBannerDismissed || !sc.DetectTelemetry) continue;
            ScProbeResult result;
            try
            {
                result = await ScTelemetryProbe.ProbeAsync(ScTelemetryProbe.DefaultHost, StarCitizenViewModel.TelemetryPortFor(sc),
                    TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                Trace.TraceWarning("Star Citizen: telemetry probe failed: " + ex.Message);
                continue;
            }
            // 5.0 answers a call without the passphrase with UNAUTHENTICATED: the game is still there.
            var found = result is ScProbeResult.StarCitizen or ScProbeResult.StarCitizenNeedsPassphrase;
            Dispatcher.UIThread.Post(() => StarCitizenDetected = found);
        } while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
    }
}
