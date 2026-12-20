using Nexus.Core;
using Nexus.Core.Discord;
using StarCitizen.GameLog;
using StarCitizen.Telemetry;
using VerseNexus.App.Settings;

namespace VerseNexus.App.Services;

/// <summary>The player's Discord privacy choices, as the mapper reads them.</summary>
/// <param name="ShowLocation">Location, jurisdiction and quantum destination may be shown.</param>
/// <param name="ShowHandle">The RSI handle (profile button) and a vehicle name the player may have chosen may be shown.</param>
public readonly record struct ScPresencePrivacy(bool ShowLocation, bool ShowHandle)
{
    /// <summary>Everything the presence can show.</summary>
    public static ScPresencePrivacy Default => new(ShowLocation: true, ShowHandle: true);

    /// <summary>Snapshot the privacy flags from the saved settings.</summary>
    public static ScPresencePrivacy From(VerseNexusDiscordSettings settings) => new(settings.ShowLocation, settings.ShowHandle);
}

/// <summary>
/// Pure translation from the Star Citizen picture (live telemetry plus the Game.log session) to a
/// <see cref="DiscordPresencePayload"/>, honouring the player's Discord privacy choices. Published by
/// <see cref="PresencePublisher"/>.
/// </summary>
/// <remarks>
/// Opt-in: the presence runs only while <see cref="VerseNexusDiscordSettings.Enabled"/> is on (off by default),
/// because Discord shares it beyond this PC and the Star Citizen Developer Terms keep telemetry on the device
/// unless the player enables a transfer.
/// Privacy:
/// <list type="bullet">
/// <item><see cref="ScPresencePrivacy.ShowLocation"/> off: no location, jurisdiction or quantum destination.</item>
/// <item><see cref="ScPresencePrivacy.ShowHandle"/> off: no RSI handle (no profile button) and no vehicle name
/// that may have been chosen by the player (the class-derived name is used instead).</item>
/// <item>The aUEC balance is never shown.</item>
/// </list>
/// Party members are only ever counted, never named: their handles are other people's.
/// </remarks>
public static class ScDiscordPresenceMapper
{
    /// <summary>
    /// The Discord application the presence is registered under. VerseNexus has no Discord application of its
    /// own yet (ADR 0001: the maintainer creates one), so this is the one Star Citizen mode used inside EDNexus;
    /// swap in VerseNexus's id, with its own art assets, once it exists.
    /// </summary>
    public const string DefaultApplicationId = "1557985945393827911";

    /// <summary>Large-image tooltip.</summary>
    public const string GameName = "Star Citizen";

    /// <summary>State line when nothing more specific may or can be said.</summary>
    public const string InTheVerse = "In the 'verse";

    /// <summary>Details line in quantum travel while the location is hidden.</summary>
    public const string HiddenQuantum = "In quantum travel";

    /// <summary>Details line out of any vehicle.</summary>
    public const string OnFoot = "On foot";

    /// <summary>The button every presence carries: where to get VerseNexus.</summary>
    public static readonly DiscordPresenceButton GetVerseNexusButton =
        new("Get VerseNexus", $"https://github.com/{AppIdentity.DefaultRepository}/releases");

    // An art asset of the application above; replace with VerseNexus's own with the application id.
    private const string LargeImageKey = "ednexus_logo";
    private const string RsiCitizenUrl = "https://robertsspaceindustries.com/citizens/";

    /// <summary>The application id to connect with: the player's override when set, else <see cref="DefaultApplicationId"/>.</summary>
    public static string ResolveApplicationId(string? configured)
        => configured?.Trim() is { Length: > 0 } id ? id : DefaultApplicationId;

    /// <summary>Builds the presence, or returns null when there is no live game to show.</summary>
    /// <param name="telemetry">
    /// The latest telemetry snapshot while the telemetry stream is live, else null. A snapshot with no
    /// frames counts as no telemetry.
    /// </param>
    /// <param name="session">The Game.log session, or null when there is no log.</param>
    /// <param name="privacy">The player's Discord privacy choices.</param>
    /// <returns>
    /// Null unless telemetry is live or the log says the player is in the universe, so a stale log from
    /// a game that has since closed never shows as "playing".
    /// </returns>
    public static DiscordPresencePayload? Map(
        ScTelemetrySnapshot? telemetry, StarCitizenSession? session, ScPresencePrivacy privacy)
    {
        var live = telemetry is { Frames: > 0 };
        var inUniverse = session?.InUniverse == true;
        if (!live && !inUniverse) return null;

        var vehicle = live ? telemetry!.Vehicle : null;
        var ship = ShipName(vehicle, session, privacy.ShowHandle);
        var flying = ship is not null;

        var actor = live ? telemetry!.Actor : null;
        string details;
        if (QuantumDestination(vehicle, session) is { } destination)
            details = privacy.ShowLocation ? $"Quantum to {destination}" : HiddenQuantum;
        else if (ship is not null)
            details = vehicle?.IsLanded == true ? $"Landed in {ship}" : $"Flying {ship}";
        else
            details = OnFoot;

        var parts = new List<string>(2);
        if (privacy.ShowLocation)
        {
            var where = Text(actor?.Location?.Local?.Name) ?? Text(ScNames.Location(session?.Location))
                        ?? Text(actor?.Location?.Jurisdiction?.Name) ?? Text(session?.Jurisdiction);
            if (where is not null) parts.Add(where);
        }
        var party = session?.Party.Count ?? 0;
        if (party > 0) parts.Add($"{party} in party");
        var state = parts.Count > 0 ? string.Join(" · ", parts) : InTheVerse;

        var buttons = new List<DiscordPresenceButton> { GetVerseNexusButton };
        if (privacy.ShowHandle && (Text(actor?.PlayerName) ?? Text(session?.Handle)) is { } handle)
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
    /// <paramref name="showHandle"/> off the class-derived name is preferred.
    /// </summary>
    private static string? ShipName(ScVehicle? vehicle, StarCitizenSession? session, bool showHandle)
    {
        if (vehicle is not null)
        {
            var fromClass = Text(ScNames.Ship(vehicle.ClassName));
            var display = Text(vehicle.Name);
            var name = showHandle ? display ?? fromClass : fromClass ?? display;
            if (name is not null) return name;
        }
        return Text(ScNames.Ship(session?.CurrentShip));
    }

    private static string? Text(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
