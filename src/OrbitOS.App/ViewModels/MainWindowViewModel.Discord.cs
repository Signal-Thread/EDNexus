using Avalonia.Threading;
using Nexus.Core.Discord;
using Nexus.Core.Telemetry;
using OrbitOS.App.Services;

namespace OrbitOS.App.ViewModels;

// Discord Rich Presence, fed by the dashboard's raw picture through ScDiscordPresenceMapper. Opt-in
// (OrbitOSSettings.Discord.Enabled, off by default) and withheld while the dashboard shows sample data,
// so fabricated activity never reaches a real Discord profile.
public sealed partial class MainWindowViewModel
{
    private PresencePublisher? _discord;

    /// <summary>Creates the presence and applies the saved choice. Called once from <see cref="Start"/>.</summary>
    private void StartDiscord()
    {
        if (_discord is not null) return;
        _discord = new PresencePublisher(BuildPresence, () =>
        {
            try { return new DiscordRpcClientAdapter(ScDiscordPresenceMapper.ResolveApplicationId(_boot.Settings.Discord.ApplicationId)); }
            catch (Exception ex) { Failures.Report("Discord: create client", ex); return NoOpDiscordRpcClient.Instance; }   // unsupported platform, etc.
        });
        _boot.DiscordSettingsChanged += OnDiscordSettingsChanged;
        _discord.SetEnabled(_boot.Settings.Discord.Enabled);
    }

    private void StopDiscord()
    {
        _boot.DiscordSettingsChanged -= OnDiscordSettingsChanged;
        _discord?.Dispose();   // clears the presence and closes its connection
        _discord = null;
    }

    /// <summary>Per tick (UI thread): unchanged payloads are not re-sent and sends are throttled.</summary>
    private void RefreshDiscord() => _discord?.Refresh();

    /// <summary>Settings saved (UI thread): switch on or off, and push a privacy change at once.</summary>
    private void OnDiscordSettingsChanged()
    {
        void Apply()
        {
            _discord?.SetEnabled(_boot.Settings.Discord.Enabled);
            _discord?.Refresh(immediate: true);
        }

        // The payload source reads the dashboard's session, which only the UI thread may touch.
        if (Dispatcher.UIThread.CheckAccess()) Apply();
        else Dispatcher.UIThread.Post(Apply);
    }

    /// <summary>The presence's payload source; called on the UI thread (see the callers above).</summary>
    private DiscordPresencePayload? BuildPresence()
    {
        if (_boot.SampleData || !StarCitizen.IsRunning) return null;
        return ScDiscordPresenceMapper.Map(StarCitizen.PresenceTelemetry, StarCitizen.PresenceSession,
            ScPresencePrivacy.From(_boot.Settings.Discord));
    }
}
