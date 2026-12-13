namespace EDNexus.Core.Factions;

/// <summary>Where a faction row's figures came from.</summary>
public enum FactionDataSource
{
    /// <summary>The commander's own journal (the arrival event's <c>Factions</c> list).</summary>
    Journal,

    /// <summary>EliteBGS only: the journal had nothing for this system.</summary>
    EliteBgs,

    /// <summary>The journal, with gaps filled in from EliteBGS.</summary>
    Both,
}

/// <summary>The state of the optional EliteBGS enrichment for the current system.</summary>
public enum EliteBgsLookupStatus
{
    /// <summary>Not looked up: the opt-in is off, or the host has no EliteBGS source (the CLI without <c>--elitebgs</c>).</summary>
    Off,

    /// <summary>A lookup is scheduled or in flight.</summary>
    Pending,

    /// <summary>EliteBGS answered with this system.</summary>
    Found,

    /// <summary>EliteBGS answered but does not know this system.</summary>
    NotFound,

    /// <summary>EliteBGS could not be reached or answered with an error (it has returned HTTP 500s for days).</summary>
    Unavailable,
}

/// <summary>
/// A background-simulation state (Boom, War, Election, ...) as a canonical key: lower-case with spaces,
/// underscores and hyphens removed, so the journal's <c>CivilWar</c> and EliteBGS's <c>civilwar</c> are
/// the same state. Turning the key into display text is the UI's job.
/// </summary>
/// <param name="Key">Canonical key, e.g. <c>civilwar</c>, <c>publicholiday</c>.</param>
/// <param name="Trend">The trend the source reported for a pending/recovering state; null when none.</param>
public sealed record FactionStateEntry(string Key, int? Trend = null)
{
    /// <summary>
    /// Canonicalise a state name as either source spells it; null for empty input and for "None",
    /// which both sources use to mean no state.
    /// </summary>
    public static string? Canonical(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var key = new string(raw.Where(c => !char.IsWhiteSpace(c) && c is not ('_' or '-')).ToArray()).ToLowerInvariant();
        return key is "" or "none" ? null : key;
    }
}

/// <summary>A faction present in a system, with its standing there.</summary>
/// <param name="Name">The faction's name.</param>
/// <param name="Influence">Influence as a 0..1 fraction; null when the source did not give a usable figure.</param>
/// <param name="InfluenceChange">
/// Change in influence (a fraction, so 0.012 = +1.2 points) since the previous snapshot of this system;
/// null when there is no earlier snapshot naming this faction.
/// </param>
/// <param name="Government">Government type as the source spells it, or null.</param>
/// <param name="Allegiance">Allegiance, or null.</param>
/// <param name="Happiness">Happiness, preferring the journal's localised text, or null.</param>
/// <param name="Active">Active states.</param>
/// <param name="Pending">Pending states.</param>
/// <param name="Recovering">Recovering states.</param>
/// <param name="IsControlling">True for the system's controlling faction.</param>
/// <param name="MyReputation">The commander's reputation with it (journal only, -100..100), or null.</param>
/// <param name="Source">Where the figures came from.</param>
public sealed record FactionStanding(
    string Name,
    double? Influence,
    double? InfluenceChange,
    string? Government,
    string? Allegiance,
    string? Happiness,
    IReadOnlyList<FactionStateEntry> Active,
    IReadOnlyList<FactionStateEntry> Pending,
    IReadOnlyList<FactionStateEntry> Recovering,
    bool IsControlling,
    double? MyReputation,
    FactionDataSource Source);

/// <summary>A conflict (war, civil war or election) between two factions in the system, from the journal.</summary>
/// <param name="WarType">Canonical conflict type: <c>war</c>, <c>civilwar</c> or <c>election</c>.</param>
/// <param name="Status">"active", "pending" or empty as the journal reports it, or null.</param>
/// <param name="Faction1">The first faction.</param>
/// <param name="Faction1Days">Days the first faction has won, or null.</param>
/// <param name="Faction2">The second faction.</param>
/// <param name="Faction2Days">Days the second faction has won, or null.</param>
public sealed record FactionConflictInfo(
    string WarType,
    string? Status,
    string Faction1,
    int? Faction1Days,
    string Faction2,
    int? Faction2Days);

/// <summary>
/// One source's view of the factions in a system at one moment: what an arrival event in the journal
/// listed, or what EliteBGS returned. Merged into a <see cref="SystemFactionsSnapshot"/> by
/// <see cref="FactionMerger"/>.
/// </summary>
/// <param name="SystemName">The system.</param>
/// <param name="SystemAddress">The system address, when the source gives one (the journal does).</param>
/// <param name="At">When the data was true: the journal event's timestamp, or EliteBGS's <c>updated_at</c>.</param>
/// <param name="ControllingFaction">The controlling faction, or null when not reported.</param>
/// <param name="Factions">Every faction listed, with influence and states.</param>
/// <param name="Conflicts">Conflicts listed (the journal only).</param>
public sealed record FactionReport(
    string SystemName,
    long? SystemAddress,
    DateTimeOffset? At,
    string? ControllingFaction,
    IReadOnlyList<FactionStanding> Factions,
    IReadOnlyList<FactionConflictInfo> Conflicts);

/// <summary>Everything the Factions card shows about the current system.</summary>
/// <param name="SystemName">The current system.</param>
/// <param name="SystemAddress">Its address, when known.</param>
/// <param name="ControllingFaction">The controlling faction (journal first, then EliteBGS), or null.</param>
/// <param name="JournalAt">When the journal last listed this system's factions; null when it has not.</param>
/// <param name="EliteBgsUpdatedAt">When EliteBGS last updated this system, when it answered with a date.</param>
/// <param name="TrendSince">When the snapshot the <see cref="FactionStanding.InfluenceChange"/> figures compare against was taken.</param>
/// <param name="Factions">Factions, highest influence first.</param>
/// <param name="Conflicts">Conflicts in the system (from the journal).</param>
/// <param name="EliteBgs">State of the EliteBGS enrichment.</param>
/// <param name="EliteBgsError">Why EliteBGS was unavailable, for a tooltip; null otherwise.</param>
public sealed record SystemFactionsSnapshot(
    string SystemName,
    long? SystemAddress,
    string? ControllingFaction,
    DateTimeOffset? JournalAt,
    DateTimeOffset? EliteBgsUpdatedAt,
    DateTimeOffset? TrendSince,
    IReadOnlyList<FactionStanding> Factions,
    IReadOnlyList<FactionConflictInfo> Conflicts,
    EliteBgsLookupStatus EliteBgs,
    string? EliteBgsError);
