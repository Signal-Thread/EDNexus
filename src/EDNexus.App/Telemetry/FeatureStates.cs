using EDNexus.Core.Settings;

namespace EDNexus.App.Telemetry;

/// <summary>
/// The on/off state of each feature the commander can switch in Settings, keyed by a stable id that
/// usage statistics report. Captured before and after a save so only real changes are reported.
/// Only booleans: never keys, names, URLs or anything else the commander typed.
/// </summary>
public static class FeatureStates
{
    /// <summary>Read every tracked feature's current state from <paramref name="s"/>.</summary>
    public static IReadOnlyDictionary<string, bool> Capture(AppSettings s) => new SortedDictionary<string, bool>(StringComparer.Ordinal)
    {
        ["radio"] = s.Radio.RadioEnabled,
        ["twitch_signed_in"] = !string.IsNullOrWhiteSpace(s.Twitch.Token),
        ["twitch_stream_card"] = s.Twitch.StreamCardEnabled,
        ["discord_presence"] = s.Discord.Enabled,
        ["discord_show_system"] = s.Discord.ShowSystem,
        ["discord_show_commander"] = s.Discord.ShowCommander,
        ["overlay"] = s.Overlay.Enabled,
        ["overlay_only_when_game_focused"] = s.Overlay.OnlyWhenGameFocused,
        ["voice_callouts"] = s.Voice.Enabled,
        ["eddn"] = s.Reporting.Eddn.Enabled,
        ["inara"] = s.Reporting.Inara.Enabled,
        ["elitebgs"] = s.EliteBgs.Enabled,
        ["raven_project_lookup"] = s.Colonisation.SharedProjectLookup,
        ["raven_share_deliveries"] = s.Colonisation.ShareDeliveries,
        ["raven_share_carrier_cargo"] = s.Colonisation.ShareCarrierCargo,
        ["system_body_lookup"] = s.Exploration.LookupSystemBodies,
        ["mining_spot_announcements"] = s.Mining.AnnounceKnownSpots,
        ["auto_download_updates"] = s.AutoDownloadUpdates,
        ["close_when_game_exits"] = s.CloseWhenGameExits,
        ["crash_reports"] = s.CrashReportingEnabled == true,
    };
}
