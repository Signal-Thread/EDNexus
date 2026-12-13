namespace EDNexus.Core.Routes;

/// <summary>The body types the "nearest body" finder can look for.</summary>
public enum BodySearchKind
{
    EarthLike,
    WaterWorld,
    Ammonia,
    HighMetalContent,
}

/// <summary>A "nearest body" search: the closest bodies of <see cref="Kind"/> to <see cref="ReferenceSystem"/>.</summary>
/// <param name="LandableOnly">Only bodies a ship can land on.</param>
/// <param name="MaxResults">Rows wanted; the source clamps it to its own limit.</param>
public sealed record BodySearchRequest(string ReferenceSystem, BodySearchKind Kind, bool LandableOnly = false, int MaxResults = 10);

/// <summary>A body the finder returned, with its distance from the reference system and from its arrival star.</summary>
public sealed record BodySearchHit(
    string Name,
    string System,
    string SubType,
    double DistanceLy,
    double DistanceToArrivalLs,
    bool IsLandable);

/// <summary>The finder's answer: the hits nearest first, or why there are none. Never thrown.</summary>
public sealed record BodySearchResult(IReadOnlyList<BodySearchHit>? Hits, string? Error)
{
    public bool IsOk => Hits is not null;
    public static BodySearchResult Ok(IReadOnlyList<BodySearchHit> hits) => new(hits, null);
    public static BodySearchResult Failure(string error) => new(null, error);
}

/// <summary>
/// Finds the nearest bodies of a given type ("nearest Earth-like world"). Backed by an external source
/// (Spansh); implementations are network-bound and cancellable, and report failures in the result rather
/// than throwing (cancellation excepted).
/// </summary>
public interface IBodyFinder
{
    /// <summary>Human-readable name of the backing data source, e.g. "Spansh".</summary>
    string SourceName { get; }

    /// <summary>The bodies matching <paramref name="request"/>, nearest first.</summary>
    Task<BodySearchResult> FindAsync(BodySearchRequest request, CancellationToken ct = default);
}
