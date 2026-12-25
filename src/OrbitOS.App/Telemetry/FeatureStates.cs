using OrbitOS.App.Settings;

namespace OrbitOS.App.Telemetry;

/// <summary>
/// The on/off state of each OrbitOS feature the player can switch in Settings, keyed by a stable id that usage
/// statistics report. Only booleans from OrbitOS's own settings: never the passphrase, a path, anything the player
/// typed or anything read from the game.
/// </summary>
public static class FeatureStates
{
    /// <summary>Read every tracked feature's current state from <paramref name="s"/>.</summary>
    public static IReadOnlyDictionary<string, bool> Capture(OrbitOSSettings s) => new SortedDictionary<string, bool>(StringComparer.Ordinal)
    {
        ["online_lookups"] = s.UseCommunityData,
        ["discord_presence"] = s.Discord.Enabled,
        ["discord_show_location"] = s.Discord.ShowLocation,
        ["discord_show_handle"] = s.Discord.ShowHandle,
        ["overlay"] = s.Overlay.Enabled,
        ["overlay_only_when_game_focused"] = s.Overlay.OnlyWhenGameFocused,
        ["overlay_always_visible"] = s.Overlay.AlwaysVisible,
        ["overlay_network"] = s.OverlayShowsNetwork,
        ["voice_callouts"] = s.Voice.Enabled,
        ["speak_alerts"] = s.SpeakAlerts,
        ["shield_advice"] = s.ShieldAdvice,
        ["action_pad"] = s.GameActionsEnabled,
        ["keybind_backup"] = s.KeybindBackup.Enabled,
        ["auto_download_updates"] = s.AutoDownloadUpdates,
        ["crash_reports"] = s.CrashReportingEnabled == true,
    };
}
