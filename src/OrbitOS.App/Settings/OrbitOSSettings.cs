using System.Text.Json.Serialization;
using Nexus.Core.Dashboard;
using Nexus.Core.Settings;

namespace OrbitOS.App.Settings;

/// <summary>
/// OrbitOS's settings document (<c>settings.json</c> in its own data folder): the shared sections from
/// <see cref="NexusSettings"/> (consent, updates, overlay, voice, keybind backup) plus Star Citizen's own.
/// Until the split (ADR 0001) these were EDNexus's <c>StarCitizen</c> section; the property names are kept, so
/// the first-run import from EDNexus (#408) can copy that section across as it is.
/// </summary>
public sealed class OrbitOSSettings : NexusSettings
{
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
    /// Only has an effect while voice callouts are on (<see cref="NexusSettings.Voice"/>). On by default.
    /// </summary>
    public bool SpeakAlerts { get; set; } = true;

    /// <summary>
    /// Look up ship specs on the Star Citizen Wiki API and commodity prices on UEX Corp (the only outbound
    /// requests OrbitOS makes besides Discord, see <see cref="Discord"/>, and the update check). Specs load when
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
    /// Whether the first-run prompt about online lookups (<see cref="UseCommunityData"/>) has been answered.
    /// Closing the prompt leaves it unanswered, so it is asked again on the next launch.
    /// </summary>
    public bool CommunityDataPrompted { get; set; }

    /// <summary>Discord Rich Presence: off by default, with its own privacy choices.</summary>
    public OrbitOSDiscordSettings Discord { get => _discord; set => _discord = value ?? new(); }
    private OrbitOSDiscordSettings _discord = new();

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
    /// The dashboard's workspaces and card arrangement. Empty until first changed (the default tabs are used).
    /// </summary>
    public DashboardSettings Dashboard { get; set; } = new();

    /// <summary>
    /// Ids of the built-in tabs this install has already been given. A saved layout keeps its own tabs, so a
    /// built-in tab added in a later version (or missing from a layout imported from EDNexus) is added once;
    /// a tab the player then deletes stays deleted.
    /// </summary>
    public List<string> OfferedDefaultTabs { get; set; } = new();

    /// <summary>
    /// Ids of the cards added to a built-in tab after that tab first shipped, that this install has already been
    /// given (see <see cref="OfferedDefaultTabs"/>): a card the player then removes stays removed.
    /// </summary>
    public List<string> OfferedDefaultCards { get; set; } = new();

    /// <summary>
    /// When the Star Citizen settings were imported from EDNexus on the first run (#408); null: never. Once set,
    /// the import never runs again (see <see cref="EdNexusSettingsImporter"/>).
    /// </summary>
    public DateTimeOffset? ImportedFromEDNexus { get; set; }
}

/// <summary>
/// Showing Star Citizen activity on Discord Rich Presence. Off by default (Star Citizen Developer Terms: telemetry
/// stays on the player's device unless the player enables a transfer); see <c>ScDiscordPresenceMapper</c> for what
/// each choice shares.
/// </summary>
public sealed class OrbitOSDiscordSettings
{
    /// <summary>Show Star Citizen activity on Discord. Off by default.</summary>
    public bool Enabled { get; set; }

    /// <summary>Include the location, jurisdiction and quantum destination. On by default (once Discord is on).</summary>
    public bool ShowLocation { get; set; } = true;

    /// <summary>Include the RSI handle (as a profile link) and the vehicle's own name. On by default (once Discord is on).</summary>
    public bool ShowHandle { get; set; } = true;

    /// <summary>
    /// A Discord application (Client) ID to register the presence under instead of the built-in one, e.g. for local
    /// testing. Null or blank: the built-in one.
    /// </summary>
    public string? ApplicationId { get; set; }
}
