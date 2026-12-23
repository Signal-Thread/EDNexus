using System.Text.Json.Serialization;

namespace EDNexus.Core.SiteSurveys;

/// <summary>What sort of site a survey is of. Saved and exported by name; never rename a value.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SiteKind>))]
public enum SiteKind
{
    /// <summary>Guardian ruins or a Guardian structure.</summary>
    Guardian,

    /// <summary>A human settlement on a planet's surface.</summary>
    Settlement,
}

/// <summary>What the commander marked. Saved and exported by name; never rename a value.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SitePointKind>))]
public enum SitePointKind
{
    /// <summary>A part of the site that was visited.</summary>
    Area,

    /// <summary>Something found there.</summary>
    Item,

    /// <summary>A Guardian obelisk.</summary>
    Obelisk,

    /// <summary>A console or terminal at a settlement.</summary>
    Console,

    /// <summary>A data port at a settlement.</summary>
    DataPort,

    /// <summary>Somewhere supplies are found at a settlement: a locker, a container, a shelf.</summary>
    Supplies,

    /// <summary>Something to stay clear of.</summary>
    Hazard,

    /// <summary>Anything else, including kinds a newer version wrote that this one does not know.</summary>
    Other,
}

/// <summary>One point recorded at a site.</summary>
public sealed record SitePoint
{
    /// <summary>Stable id, kept through export and import so the same point is never added twice.</summary>
    public string Id { get; init; } = "";

    /// <summary>What it is.</summary>
    public SitePointKind Kind { get; init; }

    /// <summary>The commander's name for it; may be empty.</summary>
    public string Name { get; init; } = "";

    /// <summary>The commander's note; may be empty.</summary>
    public string Note { get; init; } = "";

    /// <summary>Degrees, where the recording commander stood.</summary>
    public double Latitude { get; init; }

    /// <summary>Degrees, where the recording commander stood.</summary>
    public double Longitude { get; init; }

    /// <summary>When it was recorded, when known.</summary>
    public DateTimeOffset? Recorded { get; init; }

    /// <summary>True when it came from an imported file rather than this commander's own visit.</summary>
    public bool Imported { get; init; }
}

/// <summary>
/// One site and everything recorded there. Immutable: <see cref="SiteSurveyService"/> replaces it on change.
/// This is also the on-disk form, so a loaded one goes through <see cref="SiteRules.Repair"/> first.
/// </summary>
public sealed record SiteSurvey
{
    /// <summary>Stable local id.</summary>
    public string Id { get; init; } = "";

    /// <summary>What sort of site it is.</summary>
    public SiteKind Kind { get; init; }

    /// <summary>The site's name as the game showed it.</summary>
    public string Name { get; init; } = "";

    /// <summary>The journal's raw name symbol, when there was one.</summary>
    public string? Symbol { get; init; }

    /// <summary>The journal's <c>MarketID</c>, when there was one: a settlement's own id. Guardian sites have none.</summary>
    public long? MarketId { get; init; }

    /// <summary>A settlement's economy as the game named it, in the game's language. The game does not report the layout.</summary>
    public string? Economy { get; init; }

    /// <summary>Star system, when known.</summary>
    public string? System { get; init; }

    /// <summary>The journal's <c>SystemAddress</c>, when known.</summary>
    public long? SystemAddress { get; init; }

    /// <summary>Body name.</summary>
    public string Body { get; init; } = "";

    /// <summary>Degrees: the site's own position, as the game logged it.</summary>
    public double Latitude { get; init; }

    /// <summary>Degrees: the site's own position, as the game logged it.</summary>
    public double Longitude { get; init; }

    /// <summary>The body's radius in metres, once the game has said it.</summary>
    public double? PlanetRadius { get; init; }

    /// <summary>The commander's notes on the site as a whole.</summary>
    public string Note { get; init; } = "";

    /// <summary>When this commander first approached it; null for an imported site not visited yet.</summary>
    public DateTimeOffset? FirstVisited { get; init; }

    /// <summary>When this commander last approached it; null for an imported site not visited yet.</summary>
    public DateTimeOffset? LastVisited { get; init; }

    /// <summary>The recorded points, in the order they were added.</summary>
    public IReadOnlyList<SitePoint> Points { get; init; } = [];
}

/// <summary>Everything remembered about surveyed sites (<c>site-surveys.json</c>).</summary>
public sealed record SiteSurveyData
{
    /// <summary>The newest file version this build reads and writes.</summary>
    public const int CurrentVersion = 1;

    /// <summary>File format version.</summary>
    public int Version { get; init; } = CurrentVersion;

    /// <summary>The site the card shows.</summary>
    public string? SelectedId { get; init; }

    /// <summary>
    /// Timestamp of the last approach applied. The start-up replay skips approaches up to it, so a survey
    /// the commander deleted does not come back.
    /// </summary>
    public DateTimeOffset? HandledThrough { get; init; }

    /// <summary>The surveyed sites, oldest record first.</summary>
    public IReadOnlyList<SiteSurvey> Sites { get; init; } = [];

    /// <summary>
    /// The settlement approached last, while nothing has been recorded there. Never saved: it joins
    /// <see cref="Sites"/> with its first point or note, and the next approach replaces it.
    /// </summary>
    [JsonIgnore]
    public SiteSurvey? Draft { get; init; }

    /// <summary>
    /// The place approached last, when the game did not say enough to tell what it is. Never saved, and only
    /// surveyed if the commander asks.
    /// </summary>
    [JsonIgnore]
    public SiteSurvey? Offer { get; init; }
}

/// <summary>What an <c>ApproachSettlement</c> event says about the place approached.</summary>
public enum ApproachKind
{
    /// <summary>Not surveyed: a planetary port, a Thargoid site, a beacon, or an event without usable data.</summary>
    Other,

    /// <summary>A Guardian site.</summary>
    Guardian,

    /// <summary>A human settlement that is not a port.</summary>
    Settlement,

    /// <summary>A human place whose services the game did not list, so a settlement and a port look the same.</summary>
    Unclear,
}

/// <summary>Why a point cannot be recorded at the current position.</summary>
public enum SitePositionProblem
{
    /// <summary>It can.</summary>
    None,

    /// <summary>The game reports no surface position (or not which body it is on).</summary>
    NoPosition,

    /// <summary>The commander is on another body.</summary>
    OtherBody,

    /// <summary>The commander is on the body but further than <see cref="SiteRules.MaxDistanceMeters"/> from the site.</summary>
    TooFar,

    /// <summary>The site already holds <see cref="SiteRules.MaxPoints"/> points.</summary>
    Full,
}
