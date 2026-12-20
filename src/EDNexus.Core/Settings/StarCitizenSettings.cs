using System.Text.Json.Serialization;
using Nexus.Core.Dashboard;

namespace EDNexus.Core.Settings;

/// <summary>
/// EXPERIMENTAL Star Citizen mode. When <see cref="Enabled"/> is on the app follows Star Citizen
/// (its local gRPC telemetry and Game.log) instead of the Elite Dangerous journal, in the Star Citizen
/// theme. Off by default; the main window offers it when the game's telemetry is detected.
/// </summary>
public sealed class StarCitizenSettings
{
    /// <summary>Show the Star Citizen dashboard and theme instead of Elite Dangerous.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// While in Elite Dangerous mode, look for Star Citizen's telemetry service now and then (one local
    /// connection to 127.0.0.1:<see cref="TelemetryPort"/>) and offer to switch when it answers.
    /// </summary>
    public bool DetectTelemetry { get; set; } = true;

    /// <summary>The game's <c>grpc.client.server.port</c>. Left at 2942, the value in the game's <c>user.cfg</c> is used when it sets one.</summary>
    public int TelemetryPort { get; set; } = 2942;

    /// <summary>
    /// Read the telemetry passphrase from the game's player profile (where the game saves it when Game
    /// Telemetry is turned on). On by default; <see cref="TelemetryPassphrase"/> is used when this is off
    /// or the profile has none.
    /// </summary>
    public bool ReadPassphraseFromGame { get; set; } = true;

    /// <summary>
    /// The telemetry passphrase pasted from the game (Options &gt; Comms, FOIP, VR &amp; Head Tracking), kept in
    /// the settings file on this machine like the Inara key and removed from crash reports. Null: none.
    /// </summary>
    public string? TelemetryPassphrase { get; set; }

    /// <summary>A Game.log to follow instead of the auto-detected one. Null: auto-detect.</summary>
    public string? GameLogPath { get; set; }

    /// <summary>
    /// Speak Star Citizen alerts (low oxygen, hull, quantum fuel before a jump...) through the voice callouts.
    /// Only has an effect while voice callouts are on (<see cref="VoiceSettings.Enabled"/>). On by default.
    /// </summary>
    public bool SpeakAlerts { get; set; } = true;

    /// <summary>
    /// Look up ship specs on the Star Citizen Wiki API and commodity prices on UEX Corp (the only outbound
    /// requests Star Citizen mode makes besides Discord, see <see cref="DiscordPresence"/>). Specs load when
    /// you board a ship; prices only when asked. Only static identifiers leave the PC: the ship's class name
    /// for specs, nothing at all for prices (every price is fetched and filtered here). Never a position,
    /// balance or handle.
    /// </summary>
    /// <remarks>
    /// Off by default (Star Citizen Developer Terms: telemetry stays on the player's device unless the player
    /// enables a transfer). Saved under a new key, <c>CommunityDataOptIn</c>: the old <c>UseCommunityData</c>
    /// key defaulted to on and was written whether or not the player ever chose, so it cannot be told apart
    /// from a real choice and is ignored. Everyone starts off and turns it on in Settings.
    /// </remarks>
    [JsonPropertyName("CommunityDataOptIn")]
    public bool UseCommunityData { get; set; }

    /// <summary>
    /// Show a hint on the combat console when one shield face is falling while another is much stronger ("turn to
    /// put Right toward the attacker"). Off by default: combat moves fast, and the hint is a manoeuvre suggestion
    /// only, because the telemetry does not report how shield power is spread across the faces.
    /// </summary>
    public bool ShieldAdvice { get; set; }

    /// <summary>
    /// Show Star Citizen activity on Discord Rich Presence (only while <see cref="DiscordSettings.Enabled"/> is
    /// also on, and within its privacy toggles). Off by default and separate from the Elite presence, so turning
    /// Discord on for Elite never shares Star Citizen telemetry. A settings file without this key reads off.
    /// </summary>
    public bool DiscordPresence { get; set; }

    /// <summary>
    /// Activities that do NOT switch the dashboard tab when the player starts them: any of "ship", "foot", "combat",
    /// "mining", "salvage", "scan". Empty (the default): every activity switches, as long as an activity tab is shown.
    /// </summary>
    public List<string> TabFollowOff { get; set; } = new();

    /// <summary>
    /// Seconds an activity must last before the dashboard switches to its tab (0: at once), so a quick hop into
    /// a turret or out of the seat does not flip tabs back and forth.
    /// </summary>
    public int TabFollowDelaySeconds { get; set; }

    /// <summary>
    /// Add ping and server FPS to the overlay HUD. Needs Game Telemetry Debug Info on in the game; the row
    /// is left out while the game sends no debug statistics. Off by default.
    /// </summary>
    public bool OverlayShowsNetwork { get; set; }

    /// <summary>
    /// Show the Action pad card, whose buttons press game actions (lights, gear, doors...) through the game's
    /// TriggerGameAction RPC, only when the player clicks one. Off by default. The game also needs
    /// Game Telemetry Actions on in Options &gt; Comms, FOIP, VR &amp; Head Tracking (off there by default too).
    /// </summary>
    public bool GameActionsEnabled { get; set; }

    /// <summary>The game action ids the player put on the Action pad, in button order.</summary>
    public List<string> ActionPad { get; set; } = new();

    /// <summary>
    /// The Star Citizen dashboard's own workspaces and card arrangement, kept apart from the Elite
    /// <see cref="DashboardSettings"/> so switching games never disturbs either. Empty until first changed.
    /// </summary>
    public DashboardSettings Dashboard { get; set; } = new();
}
