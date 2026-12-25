using Nexus.Core.Overlay;
using Nexus.Core.Telemetry;
using Nexus.Core.Voice;
using Nexus.UI.Overlay;
using Nexus.UI.Services;
using Nexus.UI.Telemetry;
using OrbitOS.App.Services;
using OrbitOS.App.Settings;
using OrbitOS.App.Telemetry;

namespace OrbitOS.App;

/// <summary>Process-wide services created in <c>Program.Main</c> and read by the Avalonia app.</summary>
public sealed class Bootstrap
{
    /// <summary>Where the settings are saved.</summary>
    public OrbitOSSettingsStore Store { get; }

    /// <summary>The live settings; edited on the UI thread and saved through the Apply* methods.</summary>
    public OrbitOSSettings Settings { get; }

    /// <summary>Opt-in crash reports.</summary>
    public CrashReporting Crash { get; }

    /// <summary>Opt-in anonymous usage statistics; every call is a no-op without consent or in developer mode.</summary>
    public UsageStats Usage { get; }

    /// <summary>The in-game HUD overlay: the Windows implementation, or a no-op elsewhere.</summary>
    public IPanelOverlay Overlay { get; } = WindowsPanelOverlay.Create(ScOverlayContent.GameProcessNames);

    /// <summary>Spoken callouts: Windows SAPI, or a no-op elsewhere.</summary>
    public IVoice Voice { get; } = Nexus.UI.Services.Voice.VoiceFactory.Create();

    /// <summary>Backs Star Citizen's keybinds up to OneDrive (or the folder set in Settings) while that is on.</summary>
    public KeybindBackupMonitor KeybindBackup { get; }

    /// <summary>
    /// Developer mode: the dashboard shows random sample data instead of the game. Not saved (off every launch
    /// unless started with <c>--sample</c>); unavailable when <c>ORBITOS_DEVTOOLS=false</c>.
    /// </summary>
    public bool SampleData
    {
        get => _sampleData && DeveloperToolsAvailable;
        set => _sampleData = value;
    }
    private volatile bool _sampleData;

    /// <summary>Whether developer mode can be turned on in this build (<c>ORBITOS_DEVTOOLS</c>, default on).</summary>
    public static bool DeveloperToolsAvailable { get; } =
        !(Environment.GetEnvironmentVariable("ORBITOS_DEVTOOLS") is { } v && bool.TryParse(v, out var on) && !on);

    /// <param name="store">Where <paramref name="settings"/> came from and are saved to.</param>
    /// <param name="settings">The loaded settings.</param>
    /// <param name="crash">Opt-in crash reports and usage statistics, already started when the player agreed to either.</param>
    /// <param name="sampleData">Start in developer mode (sample data).</param>
    public Bootstrap(OrbitOSSettingsStore store, OrbitOSSettings settings, CrashReporting crash, bool sampleData = false)
    {
        Store = store;
        Settings = settings;
        Crash = crash;
        _sampleData = sampleData;
        Usage = new UsageStats(() => crash.IsUsageActive && !SampleData);
        KeybindBackup = new KeybindBackupMonitor(settings, OrbitOSApp.Identity, ScKeybindSources.For(settings),
            ex => Failures.Report("Keybind backup: run", ex));
        KeybindBackup.Start();

        // The overlay's visibility rule must be in force before it is first shown.
        Overlay.Configure(Settings.Overlay);

        // Apply the saved voice choice up front so the very first callout already uses it.
        Voice.SetVoice(Settings.Voice.VoiceName);
        Voice.SetVolume(Settings.Voice.Volume);

        Usage.ReportLaunch(FeatureStates.Capture(Settings));
    }

    /// <summary>Persist the settings after the caller changed them (e.g. the dashboard layout).</summary>
    public void Save() => Store.Save(Settings);

    /// <summary>Raised on the UI thread after the Discord choices are saved.</summary>
    public event Action? DiscordSettingsChanged;

    /// <summary>Persist the answer to the first-run online-lookups prompt.</summary>
    public void ApplyCommunityDataChoice(bool enabled)
    {
        Settings.UseCommunityData = enabled;
        Settings.CommunityDataPrompted = true;
        Save();
    }

    /// <summary>Persist the crash-report choice and start or stop reporting to match.</summary>
    public void ApplyCrashReportingChoice(bool enabled)
    {
        if (Settings.CrashReportingEnabled == enabled) return;
        Settings.CrashReportingEnabled = enabled;
        Save();
        Crash.Restart(Settings);
    }

    /// <summary>
    /// Persist the usage-statistics choice and start or stop them to match. Opting in also sends the current feature
    /// states, as a launch would, so they are known without waiting for a restart.
    /// </summary>
    public void ApplyUsageStatsChoice(bool enabled)
    {
        if (Settings.UsageStatsEnabled == enabled) return;
        Settings.UsageStatsEnabled = enabled;
        Save();
        Crash.Restart(Settings);
        if (enabled) Usage.ReportLaunch(FeatureStates.Capture(Settings));
    }

    /// <summary>Persist the Star Citizen page of Settings.</summary>
    public void ApplyGameSettings(bool readPassphraseFromGame, string? pastedPassphrase, bool communityData, bool shieldAdvice,
        bool gameActions, bool speakAlerts, IEnumerable<string> tabFollowOff, int tabFollowDelaySeconds)
    {
        var s = Settings;
        s.ReadPassphraseFromGame = readPassphraseFromGame;
        s.TelemetryPassphrase = string.IsNullOrWhiteSpace(pastedPassphrase) ? null : pastedPassphrase.Trim();
        s.UseCommunityData = communityData;
        s.CommunityDataPrompted = true;
        s.ShieldAdvice = shieldAdvice;
        s.GameActionsEnabled = gameActions;
        s.SpeakAlerts = speakAlerts;
        s.TabFollowOff = tabFollowOff.Distinct(StringComparer.Ordinal).ToList();
        s.TabFollowDelaySeconds = Math.Clamp(tabFollowDelaySeconds, 0, 120);
        Save();
    }

    /// <summary>Persist the Discord choices and apply them to the live presence.</summary>
    public void ApplyDiscordChoice(bool enabled, bool showLocation, bool showHandle)
    {
        var d = Settings.Discord;
        d.Enabled = enabled;
        d.ShowLocation = showLocation;
        d.ShowHandle = showHandle;
        Save();
        DiscordSettingsChanged?.Invoke();
    }

    /// <summary>Persist the overlay choices and show or hide it to match.</summary>
    public void ApplyOverlayChoice(bool enabled, bool onlyWhenGameFocused, bool alwaysVisible, int showSeconds,
        double backgroundOpacity, bool showNetwork)
    {
        Settings.Overlay.Enabled = enabled;
        Settings.Overlay.OnlyWhenGameFocused = onlyWhenGameFocused;
        Settings.Overlay.AlwaysVisible = alwaysVisible;
        Settings.Overlay.ShowSeconds = showSeconds;
        Settings.Overlay.BackgroundOpacity = backgroundOpacity;
        Settings.OverlayShowsNetwork = showNetwork;
        Save();
        Overlay.Configure(Settings.Overlay);
        if (enabled) Overlay.Show();
        else Overlay.Hide();
    }

    /// <summary>Persist where the player dragged the overlay to; nulls put it back in its default place.</summary>
    public void SaveOverlayPosition(int? x, int? y)
    {
        Settings.Overlay.X = x;
        Settings.Overlay.Y = y;
        Save();
        Overlay.Configure(Settings.Overlay);
    }

    /// <summary>Persist the voice choices and apply them to the live voice.</summary>
    public void ApplyVoiceChoice(bool enabled, string? voiceName, int volume)
    {
        Settings.Voice.Enabled = enabled;
        Settings.Voice.VoiceName = string.IsNullOrWhiteSpace(voiceName) ? null : voiceName;
        Settings.Voice.Volume = Math.Clamp(volume, 0, 100);
        Save();
        Voice.SetVoice(Settings.Voice.VoiceName);
        Voice.SetVolume(Settings.Voice.Volume);
    }

    /// <summary>Persist the update preference.</summary>
    public void ApplyAutoDownloadChoice(bool enabled)
    {
        Settings.AutoDownloadUpdates = enabled;
        Save();
    }

    /// <summary>
    /// Persist the keybind backup choice and folder (blank: the default folder in OneDrive). Turning it on, or
    /// moving it, backs up at once rather than waiting for the next check.
    /// </summary>
    public void ApplyKeybindBackup(bool enabled, string? folder)
    {
        var cfg = Settings.KeybindBackup;
        var trimmed = string.IsNullOrWhiteSpace(folder) ? null : folder.Trim();
        var changed = cfg.Enabled != enabled || !string.Equals(cfg.Folder, trimmed, StringComparison.Ordinal);
        cfg.Enabled = enabled;
        cfg.Folder = trimmed;
        Save();
        if (changed && enabled) KeybindBackup.RunAsync().Forget("Keybind backup: after settings change");
    }
}
