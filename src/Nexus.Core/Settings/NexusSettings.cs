namespace Nexus.Core.Settings;

/// <summary>
/// The settings every app shares: crash and usage consent, updates, the install id, and the overlay,
/// voice, radio and keybind-backup sections. Each app derives its own settings document from this and
/// adds its game's sections. The derived type's properties serialize at the same level as these, so
/// moving a section here (or out) does not change the JSON file.
/// </summary>
public class NexusSettings
{
    /// <summary>
    /// Crash/error reporting consent. <c>null</c> = not yet asked (show the first-run prompt);
    /// <c>false</c> = declined (the default effect — nothing is sent); <c>true</c> = opted in.
    /// </summary>
    public bool? CrashReportingEnabled { get; set; }

    /// <summary>
    /// Anonymous usage statistics consent (which features are switched on, how often some are used).
    /// Separate from crash reporting. <c>null</c> = not yet asked (prompted once); <c>false</c> =
    /// declined; <c>true</c> = opted in.
    /// </summary>
    public bool? UsageStatsEnabled { get; set; }

    /// <summary>
    /// When true, downloaded updates are automatically fetched at startup (platform-specific asset
    /// from the GitHub Releases feed). Default is false to avoid surprise network activity.
    /// </summary>
    public bool AutoDownloadUpdates { get; set; } = false;

    /// <summary>Close the app a few seconds after the player quits the game. Off by default.</summary>
    public bool CloseWhenGameExits { get; set; }

    /// <summary>
    /// Random, locally-generated correlation id. It is the only stable key attached to reports and
    /// maps to nothing outside this machine — it is not derived from the player or the OS user.
    /// </summary>
    public string InstallId { get; set; } = "";

    /// <summary>The in-game HUD overlay's on/off state.</summary>
    public OverlaySettings Overlay { get; set; } = new();

    /// <summary>Spoken-callout on/off state, chosen voice, volume and which callouts fire.</summary>
    public VoiceSettings Voice { get; set; } = new();

    /// <summary>The radio player's last selected station, volume, and mute state.</summary>
    public RadioSettings Radio { get; set; } = new();

    /// <summary>Backing the games' keybinds up to OneDrive (or another folder). Off by default.</summary>
    public KeybindBackupSettings KeybindBackup { get => _keybindBackup; set => _keybindBackup = value ?? new(); }
    private KeybindBackupSettings _keybindBackup = new();
}
