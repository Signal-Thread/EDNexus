using Avalonia.Threading;
using EDNexus.App.Services;
using EDNexus.Core.Discord;
using EDNexus.Core.Settings;
using Nexus.Core.Discord;

namespace EDNexus.App.ViewModels;

// EXPERIMENTAL Star Citizen mode: Discord Rich Presence. While Star Citizen mode is on, the Elite presence
// (owned by the engine host) is paused and this one, fed by the SC dashboard's raw picture through
// ScDiscordPresenceMapper, takes over; on the way back it is the other way round. Both honour the same
// Discord privacy settings and only ever one of them is connected. The SC one is opt-in on top of the Discord
// switch (StarCitizenSettings.DiscordPresence, off by default): see ScDiscordPresenceMapper.EffectiveSettings.
public sealed partial class MainWindowViewModel
{
    private const int ScModeUnknown = -1, ScModeOff = 0, ScModeOn = 1;

    /// <summary>
    /// Which presence owns Discord: unknown until Star Citizen mode is first applied (the saved setting
    /// decides until then, so an engine built at startup in SC mode never connects), then the applied mode.
    /// Written on the UI thread, read by the engine's predicate from any thread.
    /// </summary>
    private volatile int _scDiscordMode = ScModeUnknown;

    private DiscordPresenceController? _scDiscord;

    /// <summary>The engine host's "Discord paused" predicate: the Elite presence stands down in Star Citizen mode.</summary>
    private bool IsEliteDiscordPaused() => _scDiscordMode switch
    {
        ScModeOn => true,
        ScModeOff => false,
        _ => _boot.Settings.StarCitizen.Enabled,
    };

    /// <summary>Creates the Star Citizen presence (idle until SC mode is applied). Called before the mode is first applied.</summary>
    private void StartStarCitizenDiscord()
    {
        if (_scDiscord is not null) return;
        _scDiscord = new DiscordPresenceController(StarCitizenPresence, () =>
        {
            try { return new DiscordRpcClientAdapter(ScDiscordPresenceMapper.ResolveApplicationId(_boot.Settings.Discord.ApplicationId)); }
            catch { return NoOpDiscordRpcClient.Instance; }   // unsupported platform, etc.
        }, isPaused: () => _scDiscordMode != ScModeOn);
        _boot.DiscordSettingsChanged += OnStarCitizenDiscordSettingsChanged;
        _scDiscord.Apply(StarCitizenDiscordSettings(_boot.Settings.Discord));
    }

    private void StopStarCitizenDiscord()
    {
        _boot.DiscordSettingsChanged -= OnStarCitizenDiscordSettingsChanged;
        _scDiscord?.Dispose();   // clears the SC presence and closes its connection
        _scDiscord = null;
    }

    /// <summary>
    /// Hands Discord over between the two presences when the mode is applied (UI thread). The outgoing one
    /// is taken down (presence cleared, connection closed) before the incoming one connects.
    /// </summary>
    private void SyncStarCitizenDiscord(bool enabled)
    {
        _scDiscordMode = enabled ? ScModeOn : ScModeOff;
        if (enabled)
        {
            if (!_hostFailed) _host.RefreshDiscordPresence();
            _scDiscord?.Refresh();
        }
        else
        {
            _scDiscord?.Refresh();
            if (!_hostFailed) _host.RefreshDiscordPresence();
        }
    }

    /// <summary>Per tick (UI thread): recompute the SC presence; unchanged payloads are not re-sent and sends are throttled.</summary>
    private void RefreshStarCitizenDiscord()
    {
        if (_scDiscordMode == ScModeOn) _scDiscord?.Refresh();
    }

    /// <summary>
    /// Settings → Discord saved: apply enable/privacy to the SC presence too (the ED host gets its own call),
    /// gated by the Star Citizen opt-in, which is saved before this is raised.
    /// </summary>
    private void OnStarCitizenDiscordSettingsChanged(DiscordSettings settings)
    {
        // The payload source reads the dashboard's session, which only the UI thread may touch.
        if (Dispatcher.UIThread.CheckAccess()) _scDiscord?.Apply(StarCitizenDiscordSettings(settings));
        else Dispatcher.UIThread.Post(() => _scDiscord?.Apply(StarCitizenDiscordSettings(settings)));
    }

    /// <summary>The Discord settings with the Star Citizen opt-in folded into the switch.</summary>
    private DiscordSettings StarCitizenDiscordSettings(DiscordSettings settings) =>
        ScDiscordPresenceMapper.EffectiveSettings(settings, _boot.Settings.StarCitizen.DiscordPresence);

    /// <summary>The SC presence's payload source; called on the UI thread (see the callers above).</summary>
    private DiscordPresencePayload? StarCitizenPresence(DiscordPrivacyOptions privacy)
    {
        if (_starCitizen is not { IsRunning: true } sc) return null;
        return ScDiscordPresenceMapper.Map(sc.PresenceTelemetry, sc.PresenceSession, privacy);
    }
}
