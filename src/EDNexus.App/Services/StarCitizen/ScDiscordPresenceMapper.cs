using EDNexus.Core.Discord;
using EDNexus.Core.Settings;
using StarCitizen.GameLog;
using StarCitizen.Telemetry;
using Nexus.Core.Discord;

// Deliberately EDNexus.App.Services rather than a ...Services.StarCitizen namespace: a namespace named
// StarCitizen inside the app would shadow the StarCitizen.* libraries for code in EDNexus.App.Services.
namespace EDNexus.App.Services;

/// <summary>
/// EXPERIMENTAL: pure translation from the Star Citizen picture (live telemetry plus the Game.log session)
/// to a <see cref="DiscordPresencePayload"/>, honouring the commander's existing Discord privacy choices.
/// Lives in the app because EDNexus.Core must not reference the Star Citizen libraries; the payload is
/// pushed through Core's <see cref="DiscordPresenceService"/> payload-source seam.
/// </summary>
/// <remarks>
/// Opt-in: the Star Citizen presence runs only when both the Discord switch and Star Citizen's own
/// <see cref="StarCitizenSettings.DiscordPresence"/> are on (see <see cref="EffectiveSettings"/>), because
/// Discord shares it beyond this PC and the Star Citizen Developer Terms keep telemetry on the device unless
/// the player enables a transfer.
/// Privacy, mirroring the Elite presence:
/// <list type="bullet">
/// <item><see cref="DiscordPrivacyOptions.ShowSystem"/> off: no location, jurisdiction or quantum destination.</item>
/// <item><see cref="DiscordPrivacyOptions.ShowCommander"/> off: no RSI handle (no profile button) and no
/// vehicle name that may have been chosen by the player (the class-derived name is used instead).</item>
/// <item>The aUEC balance is never shown. The only credits option, <see cref="DiscordPrivacyOptions.ShowEarnings"/>,
/// covers a session's earnings rate, not total wealth, and Star Citizen has no such rate yet.</item>
/// </list>
/// Party members are only ever counted, never named: their handles are other people's.
/// </remarks>
public static class ScDiscordPresenceMapper
{
    /// <summary>
    /// The Discord application the Star Citizen presence is registered under. There is no Star Citizen
    /// application yet, so this is EDNexus's own (the card reads "Playing EDNexus"); swap in a dedicated
    /// application id here once one is registered (with its own art assets). While it is EDNexus's own,
    /// the commander's application-id override in settings is honoured, as for Elite.
    /// </summary>
    public const string ApplicationId = DiscordPresenceService.DefaultApplicationId;

    /// <summary>Large-image tooltip.</summary>
    public const string GameName = "Star Citizen";

    /// <summary>State line when nothing more specific may or can be said.</summary>
    public const string InTheVerse = "In the 'verse";

    /// <summary>Details line in quantum travel while the location is hidden.</summary>
    public const string HiddenQuantum = "In quantum travel";

    /// <summary>Details line out of any vehicle.</summary>
    public const string OnFoot = "On foot";

    private const string LargeImageKey = "ednexus_logo";
    private const string RsiCitizenUrl = "https://robertsspaceindustries.com/citizens/";

    /// <summary>
    /// The application id to connect with: <see cref="ApplicationId"/>, or — while that is still EDNexus's
    /// own — the commander's configured override, resolved exactly as for Elite.
    /// </summary>
    public static string ResolveApplicationId(string? configured) =>
        ApplicationId == DiscordPresenceService.DefaultApplicationId
            ? DiscordPresenceService.ResolveApplicationId(configured)
            : ApplicationId;

    /// <summary>
    /// The Discord settings the Star Citizen presence runs with: the commander's own (privacy toggles
    /// included), but enabled only when Star Citizen presence is also opted into.
    /// </summary>
    /// <param name="discord">The shared Discord settings (switch and privacy).</param>
    /// <param name="starCitizenPresence"><see cref="StarCitizenSettings.DiscordPresence"/>.</param>
    public static DiscordSettings EffectiveSettings(DiscordSettings discord, bool starCitizenPresence) => new()
    {
        Enabled = discord.Enabled && starCitizenPresence,
        ShowSystem = discord.ShowSystem,
        ShowCommander = discord.ShowCommander,
        ShowSessionEarnings = discord.ShowSessionEarnings,
        ApplicationId = discord.ApplicationId,
    };

    /// <summary>Builds the presence, or returns null when there is no live game to show.</summary>
    /// <param name="telemetry">
    /// The latest telemetry snapshot while the telemetry stream is live, else null. A snapshot with no
    /// frames counts as no telemetry.
    /// </param>
    /// <param name="session">The Game.log session, or null when there is no log.</param>
    /// <param name="privacy">The commander's Discord privacy choices.</param>
    /// <returns>
    /// Null unless telemetry is live or the log says the player is in the universe, so a stale log from
    /// a game that has since closed never shows as "playing".
    /// </returns>
    public static DiscordPresencePayload? Map(
        ScTelemetrySnapshot? telemetry, StarCitizenSession? session, DiscordPrivacyOptions privacy)
    {
        var live = telemetry is { Frames: > 0 };
        var inUniverse = session?.InUniverse == true;
        if (!live && !inUniverse) return null;

        var vehicle = live ? telemetry!.Vehicle : null;
        var ship = ShipName(vehicle, session, privacy.ShowCommander);
        var flying = ship is not null;

        var actor = live ? telemetry!.Actor : null;
        string details;
        if (QuantumDestination(vehicle, session) is { } destination)
            details = privacy.ShowSystem ? $"Quantum to {destination}" : HiddenQuantum;
        else if (ship is not null)
            details = vehicle?.IsLanded == true ? $"Landed in {ship}" : $"Flying {ship}";
        else
            details = OnFoot;

        var parts = new List<string>(2);
        if (privacy.ShowSystem)
        {
            var where = Text(actor?.Location?.Local?.Name) ?? Text(ScNames.Location(session?.Location))
                        ?? Text(actor?.Location?.Jurisdiction?.Name) ?? Text(session?.Jurisdiction);
            if (where is not null) parts.Add(where);
        }
        var party = session?.Party.Count ?? 0;
        if (party > 0) parts.Add($"{party} in party");
        var state = parts.Count > 0 ? string.Join(" · ", parts) : InTheVerse;

        var buttons = new List<DiscordPresenceButton> { DiscordPresenceMapper.GetEdNexusButton };
        if (privacy.ShowCommander && (Text(actor?.PlayerName) ?? Text(session?.Handle)) is { } handle)
            buttons.Add(new DiscordPresenceButton("RSI profile", RsiCitizenUrl + Uri.EscapeDataString(handle)));

        return new DiscordPresencePayload(
            State: state,
            Details: details,
            LargeImageKey: LargeImageKey,
            LargeImageText: GameName,
            SmallImageKey: flying ? "cruising" : null,
            SmallImageText: flying ? "In flight" : null,
            StartedAt: session?.StartedAt,
            Buttons: buttons);
    }

    /// <summary>
    /// Where quantum travel is headed: the drive's own target when the vehicle reports its quantum drive (set only
    /// while aligning or traveling), else the destination the Game.log says is selected and not yet reached.
    /// </summary>
    private static string? QuantumDestination(ScVehicle? vehicle, StarCitizenSession? session)
        => vehicle?.QuantumTravel is { } qt
            ? Text(qt.Destination?.Name)
            : Text(session?.QuantumDestination) is { } fromLog ? ScNames.Location(fromLog) : null;

    /// <summary>
    /// The vehicle being flown: telemetry's (live, also as a passenger) first, else the ship the log says
    /// the player is piloting. Telemetry's display name may be one the player chose, so with
    /// <paramref name="showCommander"/> off the class-derived name is preferred.
    /// </summary>
    private static string? ShipName(ScVehicle? vehicle, StarCitizenSession? session, bool showCommander)
    {
        if (vehicle is not null)
        {
            var fromClass = Text(ScNames.Ship(vehicle.ClassName));
            var display = Text(vehicle.Name);
            var name = showCommander ? display ?? fromClass : fromClass ?? display;
            if (name is not null) return name;
        }
        return Text(ScNames.Ship(session?.CurrentShip));
    }

    private static string? Text(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
