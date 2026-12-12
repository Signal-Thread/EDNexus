namespace EDNexus.Core.RamTah;

/// <summary>Where a Ram Tah mission stands, as the journal last described it.</summary>
public enum RamTahMissionStatus
{
    /// <summary>Accepted and not yet ended.</summary>
    Active,

    /// <summary>Handed in (<c>MissionCompleted</c>).</summary>
    Completed,

    /// <summary>Failed, which includes running out of time (<c>MissionFailed</c>).</summary>
    Failed,

    /// <summary>Given up by the commander (<c>MissionAbandoned</c>).</summary>
    Abandoned,

    /// <summary>
    /// Missing from the game's start-up <c>Missions</c> snapshot with no end event in the journal (it ended
    /// while EDNexus was not watching). How it ended is not known, so it is not guessed.
    /// </summary>
    Gone,
}

/// <summary>Which inventory an item was found in.</summary>
public enum RamTahItemSource
{
    /// <summary>Not held anywhere EDNexus can see.</summary>
    None,

    /// <summary>The ship's cargo hold.</summary>
    Cargo,

    /// <summary>Engineering materials (raw, manufactured, encoded).</summary>
    Materials,

    /// <summary>The on-foot ship locker / backpack.</summary>
    ShipLocker,
}

/// <summary>One item a mission asks for.</summary>
/// <param name="Symbol">The journal symbol, normalised (e.g. <c>ancientlanguagedata</c>); empty when the journal gave only a display name.</param>
/// <param name="DisplayName">The <c>_Localised</c> name when the journal gave one, else the best readable fallback.</param>
/// <param name="Required">How many the mission asks for (at least 1).</param>
public sealed record RamTahRequirement(string Symbol, string DisplayName, int Required);

/// <summary>A Ram Tah mission and what it needs.</summary>
/// <param name="MissionId">The game's mission id.</param>
/// <param name="Title">Localised mission name, falling back to the raw symbol.</param>
/// <param name="Faction">Faction that issued it, when the journal said.</param>
/// <param name="Requirements">Items the mission asks for; empty when the journal does not say.</param>
/// <param name="DestinationSystem">Hand-in system, when the journal said.</param>
/// <param name="DestinationStation">Hand-in station, when the journal said.</param>
/// <param name="Expiry">Deadline, when it has one.</param>
/// <param name="Reward">Credit reward offered (or paid, once completed).</param>
/// <param name="Accepted">When it was accepted.</param>
/// <param name="Status">Where it stands.</param>
/// <param name="Ended">When it ended; null while <see cref="RamTahMissionStatus.Active"/>.</param>
public sealed record RamTahMission(
    long MissionId,
    string Title,
    string? Faction,
    IReadOnlyList<RamTahRequirement> Requirements,
    string? DestinationSystem,
    string? DestinationStation,
    DateTimeOffset? Expiry,
    long Reward,
    DateTimeOffset Accepted,
    RamTahMissionStatus Status,
    DateTimeOffset? Ended = null)
{
    /// <summary>True while the mission is still held.</summary>
    public bool IsActive => Status == RamTahMissionStatus.Active;
}

/// <summary>One required item across every active Ram Tah mission, against what is held.</summary>
/// <param name="Symbol">Normalised journal symbol (may be empty, see <see cref="RamTahRequirement.Symbol"/>).</param>
/// <param name="DisplayName">Name to show.</param>
/// <param name="Required">Total asked for across the active missions.</param>
/// <param name="Held">How many the commander holds across cargo, materials and the ship locker.</param>
/// <param name="Source">Where the held items were found (the first inventory that had any).</param>
public sealed record RamTahNeed(string Symbol, string DisplayName, int Required, int Held, RamTahItemSource Source)
{
    /// <summary>How many are still to collect; never negative.</summary>
    public int Missing => Math.Max(0, Required - Held);

    /// <summary>True when enough are held.</summary>
    public bool IsMet => Missing == 0;
}

/// <summary>A Guardian item the commander holds, for the card's "Guardian holdings" list.</summary>
/// <param name="Symbol">Normalised journal symbol.</param>
/// <param name="DisplayName">Name to show.</param>
/// <param name="Held">Count held.</param>
/// <param name="Source">Which inventory it is in.</param>
public sealed record GuardianHolding(string Symbol, string DisplayName, int Held, RamTahItemSource Source);

/// <summary>
/// A Guardian site the commander has approached, with the coordinates the game logged in its
/// <c>ApproachSettlement</c> event. Recorded from the commander's own journal only.
/// </summary>
/// <param name="System">Star system, when known.</param>
/// <param name="Body">Body name.</param>
/// <param name="Name">The site's <c>_Localised</c> name, falling back to the raw symbol.</param>
/// <param name="Latitude">Degrees.</param>
/// <param name="Longitude">Degrees.</param>
/// <param name="LastVisited">When it was last approached.</param>
public sealed record GuardianSite(string? System, string Body, string Name, double Latitude, double Longitude, DateTimeOffset LastVisited);

/// <summary>
/// Where the commander was standing when they collected obelisk data: the live surface position at
/// the moment of a <c>MaterialCollected</c> for one of the Guardian obelisk data materials.
/// </summary>
/// <param name="System">Star system, when known.</param>
/// <param name="Body">Body name, when known.</param>
/// <param name="Latitude">Degrees.</param>
/// <param name="Longitude">Degrees.</param>
/// <param name="Material">Normalised material symbol.</param>
/// <param name="MaterialName">Name to show for the material.</param>
/// <param name="When">When it was collected.</param>
public sealed record ObeliskScan(
    string? System, string? Body, double Latitude, double Longitude, string Material, string MaterialName, DateTimeOffset When);

/// <summary>Everything the Ram Tah card shows, taken in one go.</summary>
/// <param name="Active">Missions still held, newest first.</param>
/// <param name="Ended">Recently ended missions (completed, failed, abandoned, gone), newest first.</param>
/// <param name="Needs">Required items across the active missions, against what is held.</param>
/// <param name="Holdings">Guardian items held right now.</param>
/// <param name="Sites">Guardian sites approached, most recent first.</param>
/// <param name="Scans">Obelisk data pick-ups with a position, most recent first.</param>
public sealed record RamTahSnapshot(
    IReadOnlyList<RamTahMission> Active,
    IReadOnlyList<RamTahMission> Ended,
    IReadOnlyList<RamTahNeed> Needs,
    IReadOnlyList<GuardianHolding> Holdings,
    IReadOnlyList<GuardianSite> Sites,
    IReadOnlyList<ObeliskScan> Scans)
{
    /// <summary>An empty snapshot.</summary>
    public static RamTahSnapshot Empty { get; } = new([], [], [], [], [], []);
}
