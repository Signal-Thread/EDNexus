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

    /// <summary>The game's <c>grpc.client.server.port</c>; 2942 unless changed in USER.cfg.</summary>
    public int TelemetryPort { get; set; } = 2942;

    /// <summary>A Game.log to follow instead of the auto-detected one. Null: auto-detect.</summary>
    public string? GameLogPath { get; set; }

    /// <summary>
    /// Speak Star Citizen alerts (low oxygen, hull, quantum fuel before a jump...) through the voice callouts.
    /// Only has an effect while voice callouts are on (<see cref="VoiceSettings.Enabled"/>). On by default.
    /// </summary>
    public bool SpeakAlerts { get; set; } = true;

    /// <summary>
    /// Look up ship specs on the Star Citizen Wiki API and commodity prices on UEX Corp (the only outbound
    /// requests Star Citizen mode makes). Specs load when you board a ship; prices only when asked. On by default.
    /// </summary>
    public bool UseCommunityData { get; set; } = true;

    /// <summary>The Star Citizen dashboard's selected workspace tab id (overview, flight, foot, trading, session).</summary>
    public string? WorkspaceTab { get; set; }

    /// <summary>Ids of the Star Citizen cards the player collapsed.</summary>
    public List<string> CollapsedCards { get; set; } = new();
}
