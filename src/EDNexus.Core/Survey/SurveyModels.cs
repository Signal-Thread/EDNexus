using EDNexus.Core.Navigation;

namespace EDNexus.Core.Survey;

/// <summary>The shape of a surveyed region.</summary>
public enum SurveyRegionKind
{
    /// <summary>Every system within a radius of a centre system.</summary>
    Sphere,

    /// <summary>Every system in one boxel (a cube of the game's procedural naming grid).</summary>
    Boxel,
}

/// <summary>What finishes a system for a survey.</summary>
public enum SurveyGoal
{
    /// <summary>Arriving in the system (<c>FSDJump</c>, <c>CarrierJump</c> or <c>Location</c>).</summary>
    Visit,

    /// <summary>Finding every body with the FSS (<c>FSSAllBodiesFound</c>).</summary>
    Scan,
}

/// <summary>
/// What to survey: a sphere (centre system + radius) or a boxel (its identifier, e.g.
/// <c>Synuefe XR-H d11</c>). Create through <see cref="Sphere"/> or <see cref="ForBoxel"/>.
/// </summary>
/// <param name="Kind">Sphere or boxel.</param>
/// <param name="Centre">The sphere's centre system; for a boxel, its identifier.</param>
/// <param name="RadiusLy">The sphere's radius in light years; 0 for a boxel.</param>
public sealed record SurveyRegion(SurveyRegionKind Kind, string Centre, double RadiusLy)
{
    /// <summary>The largest sphere radius accepted, in light years.</summary>
    public const double MaxRadiusLy = 500;

    /// <summary>A sphere survey, or null when the centre is blank or the radius is not in (0, <see cref="MaxRadiusLy"/>].</summary>
    public static SurveyRegion? Sphere(string? centre, double radiusLy)
        => string.IsNullOrWhiteSpace(centre) || !double.IsFinite(radiusLy) || radiusLy <= 0 || radiusLy > MaxRadiusLy
            ? null
            : new SurveyRegion(SurveyRegionKind.Sphere, centre.Trim(), radiusLy);

    /// <summary>A boxel survey of <paramref name="boxel"/>.</summary>
    public static SurveyRegion ForBoxel(BoxelName boxel) => new(SurveyRegionKind.Boxel, boxel.Id, 0);

    /// <summary>The parsed boxel, for a boxel survey whose identifier still parses; else null.</summary>
    public BoxelName? Boxel => Kind == SurveyRegionKind.Boxel && BoxelName.TryParseBoxel(Centre, out var b) ? b : null;
}

/// <summary>One system listed in a region, with its galactic position.</summary>
/// <param name="SystemAddress">The journal's <c>SystemAddress</c>.</param>
/// <param name="Name">The system name.</param>
/// <param name="Coords">Galactic position in light years from Sol.</param>
/// <param name="BodyCount">Bodies per someone's FSS honk, when the source knows it.</param>
public sealed record RegionSystem(long SystemAddress, string Name, SystemCoords Coords, int? BodyCount);

/// <summary>The systems in a region, as a <see cref="IRegionSystemSource"/> listed them. Failures never throw.</summary>
public sealed class RegionListing
{
    /// <summary>True when the listing succeeded (it may still be empty).</summary>
    public bool IsOk { get; init; }

    /// <summary>What went wrong when <see cref="IsOk"/> is false.</summary>
    public string? Error { get; init; }

    /// <summary>The listed systems.</summary>
    public IReadOnlyList<RegionSystem> Systems { get; init; } = Array.Empty<RegionSystem>();

    /// <summary>The region's centre: the sphere's centre system, or the middle of a boxel's systems. Null when unknown.</summary>
    public SystemCoords? Centre { get; init; }

    /// <summary>True when the region holds more systems than were listed (the cap was reached).</summary>
    public bool Truncated { get; init; }

    /// <summary>Which data source answered (e.g. "Spansh").</summary>
    public string Source { get; init; } = "";

    /// <summary>A successful listing.</summary>
    public static RegionListing Ok(IReadOnlyList<RegionSystem> systems, SystemCoords? centre, bool truncated, string source)
        => new() { IsOk = true, Systems = systems, Centre = centre, Truncated = truncated, Source = source };

    /// <summary>A failed listing.</summary>
    public static RegionListing Failure(string error, string source = "") => new() { IsOk = false, Error = error, Source = source };
}

/// <summary>
/// Lists the systems in a survey region from an online catalogue. Implementations are network-bound and
/// cancellable, and report failure through <see cref="RegionListing.IsOk"/> rather than throwing.
/// </summary>
public interface IRegionSystemSource
{
    /// <summary>Human-readable name of the backing data source, e.g. "Spansh".</summary>
    string SourceName { get; }

    /// <summary>List up to <paramref name="maxSystems"/> systems in <paramref name="region"/>.</summary>
    Task<RegionListing> ListAsync(SurveyRegion region, int maxSystems, CancellationToken ct = default);
}

/// <summary>One system of a survey as the card shows it.</summary>
/// <param name="SystemAddress">The journal's <c>SystemAddress</c>.</param>
/// <param name="Name">The system name.</param>
/// <param name="DistanceLy">Distance from the commander (or from the region centre while the commander's position is unknown).</param>
/// <param name="BodyCount">Bodies per the online source, when known.</param>
/// <param name="Visited">When the commander first arrived, or null.</param>
/// <param name="Scanned">When the commander found every body, or null.</param>
public sealed record SurveyTarget(long SystemAddress, string Name, double DistanceLy, int? BodyCount, DateTimeOffset? Visited, DateTimeOffset? Scanned);

/// <summary>A survey's progress, as of one moment.</summary>
public sealed record RegionSurveySummary
{
    /// <summary>Stable id (persisted).</summary>
    public required string Id { get; init; }

    /// <summary>The commander's own name for it; may be empty.</summary>
    public string Label { get; init; } = "";

    /// <summary>What is surveyed.</summary>
    public required SurveyRegion Region { get; init; }

    /// <summary>What finishes a system.</summary>
    public SurveyGoal Goal { get; init; }

    /// <summary>When the survey was created.</summary>
    public DateTimeOffset Created { get; init; }

    /// <summary>Systems listed in the survey.</summary>
    public int Total { get; init; }

    /// <summary>Systems the commander has arrived in.</summary>
    public int Visited { get; init; }

    /// <summary>Systems the commander has fully scanned.</summary>
    public int Scanned { get; init; }

    /// <summary>Systems not yet finished for <see cref="Goal"/>.</summary>
    public int Remaining { get; init; }

    /// <summary>The nearest unfinished system, or null when the survey is complete.</summary>
    public SurveyTarget? Next { get; init; }

    /// <summary>True while the distances are measured from the region centre (the commander's position is not known yet).</summary>
    public bool DistancesFromCentre { get; init; }

    /// <summary>The data source the systems came from.</summary>
    public string Source { get; init; } = "";

    /// <summary>True when the region held more systems than were listed.</summary>
    public bool Truncated { get; init; }

    /// <summary>True when every listed system is finished.</summary>
    public bool IsComplete => Total > 0 && Remaining == 0;
}

/// <summary>Why a survey could not be created; the UI turns these into player-facing text.</summary>
public enum SurveyCreateError
{
    /// <summary>Created.</summary>
    None,

    /// <summary>No online source is wired (e.g. the CLI without a flag).</summary>
    NoSource,

    /// <summary>The data source failed; <see cref="SurveyCreateResult.Detail"/> says how.</summary>
    ListingFailed,

    /// <summary>The source answered, but the region holds no systems it knows.</summary>
    NoSystems,
}

/// <summary>The outcome of <see cref="RegionSurveyService.CreateAsync"/>.</summary>
/// <param name="Error">Why it failed, or <see cref="SurveyCreateError.None"/>.</param>
/// <param name="Detail">The source's own (technical, untranslated) failure text, when there is one.</param>
/// <param name="Survey">The created survey's first summary.</param>
public sealed record SurveyCreateResult(SurveyCreateError Error, string? Detail, RegionSurveySummary? Survey)
{
    /// <summary>True when the survey was created.</summary>
    public bool IsOk => Error == SurveyCreateError.None && Survey is not null;

    /// <summary>A created survey.</summary>
    public static SurveyCreateResult Ok(RegionSurveySummary survey) => new(SurveyCreateError.None, null, survey);

    /// <summary>A survey that could not be created.</summary>
    public static SurveyCreateResult Failure(SurveyCreateError error, string? detail = null) => new(error, detail, null);
}
