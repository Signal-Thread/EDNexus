using System.Text.Json;
using EDNexus.Core.Navigation;
using EDNexus.Core.Trade;
using Nexus.Core.Telemetry;
using SignalThread.Elite.Spansh;

namespace EDNexus.Core.Survey;

/// <summary>
/// <see cref="IRegionSystemSource"/> over Spansh's <c>systems/search</c>: a sphere is a distance search
/// around the centre system, a boxel a name-prefix search. Pages of up to 500 are fetched one after
/// another, spaced <c>pageInterval</c> apart, until the region is exhausted or the cap is reached; the
/// finished listing is cached on disk, so re-creating the same survey does not ask again.
/// </summary>
/// <remarks>
/// Retries on 429/503 are the shared <see cref="SpanshClient"/>'s. Spansh pages through at most 10,000
/// results, so a cap above that is lowered to it.
/// </remarks>
public sealed class SpanshRegionSystemSource : IRegionSystemSource
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly Func<string, double, int, int, CancellationToken, Task<SpanshRegionPage>> _sphere;
    private readonly Func<string, int, int, CancellationToken, Task<SpanshRegionPage>> _prefix;
    private readonly IResponseCache? _cache;
    private readonly TimeSpan _pageInterval;
    private readonly int _pageSize;

    /// <param name="client">The shared Spansh client.</param>
    /// <param name="cache">Where finished listings are kept; null for none.</param>
    /// <param name="pageInterval">Pause between two pages (default 1 s), to be gentle on Spansh.</param>
    public SpanshRegionSystemSource(SpanshClient client, IResponseCache? cache = null, TimeSpan? pageInterval = null)
        : this(
            (centre, radius, page, size, ct) => client.SearchSphereAsync(centre, radius, page, size, ct),
            (prefix, page, size, ct) => client.SearchNamePrefixAsync(prefix, page, size, ct),
            cache, pageInterval, SpanshClient.MaxRegionPageSize) { }

    /// <summary>For tests: any page functions in place of the live client.</summary>
    internal SpanshRegionSystemSource(
        Func<string, double, int, int, CancellationToken, Task<SpanshRegionPage>> sphere,
        Func<string, int, int, CancellationToken, Task<SpanshRegionPage>> prefix,
        IResponseCache? cache, TimeSpan? pageInterval, int pageSize)
    {
        _sphere = sphere;
        _prefix = prefix;
        _cache = cache;
        _pageInterval = pageInterval ?? TimeSpan.FromSeconds(1);
        _pageSize = Math.Clamp(pageSize, 1, SpanshClient.MaxRegionPageSize);
    }

    /// <inheritdoc />
    public string SourceName => "Spansh";

    /// <inheritdoc />
    public async Task<RegionListing> ListAsync(SurveyRegion region, int maxSystems, CancellationToken ct = default)
    {
        var cap = Math.Clamp(maxSystems, 1, SpanshClient.MaxRegionResults);
        BoxelName? boxel = null;
        if (region.Kind == SurveyRegionKind.Boxel && (boxel = region.Boxel) is null)
            return RegionListing.Failure("not a boxel name", SourceName);

        var key = region.Kind == SurveyRegionKind.Sphere
            ? $"region|sphere|{region.Centre.Trim().ToLowerInvariant()}|{region.RadiusLy.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}|{cap}"
            : $"region|boxel|{boxel!.Id.ToLowerInvariant()}|{cap}";
        if (_cache.GetTyped<CachedListing>(key, Json) is { Systems: not null } hit)
            return RegionListing.Ok(hit.Systems, hit.Centre, hit.Truncated, SourceName);

        var systems = new List<RegionSystem>();
        var seen = new HashSet<long>();
        SystemCoords? centre = null;
        var truncated = false;
        for (var page = 0; ; page++)
        {
            // Spansh refuses to page past its result limit.
            if ((page + 1) * _pageSize > SpanshClient.MaxRegionResults)
            {
                truncated = true;
                break;
            }
            if (page > 0 && _pageInterval > TimeSpan.Zero) await Task.Delay(_pageInterval, ct).ConfigureAwait(false);

            var result = region.Kind == SurveyRegionKind.Sphere
                ? await _sphere(region.Centre, region.RadiusLy, page, _pageSize, ct).ConfigureAwait(false)
                : await _prefix(boxel!.NamePrefix, page, _pageSize, ct).ConfigureAwait(false);
            if (!result.IsOk) return RegionListing.Failure(result.Error ?? "unknown error", SourceName);

            // Only a sphere's reference is its centre: a name search still echoes a default reference (Sol).
            if (region.Kind == SurveyRegionKind.Sphere && result.Reference is { } r) centre ??= new SystemCoords(r.X, r.Y, r.Z);
            foreach (var s in result.Systems)
            {
                // A boxel-0 prefix also matches other boxels of the same cube; Spansh's prefix match is
                // also looser on case than the game, so membership is decided here.
                if (boxel is not null && !boxel.Contains(s.Name)) continue;
                if (region.Kind == SurveyRegionKind.Sphere && s.DistanceLy is { } d && d > region.RadiusLy + 0.001) continue;
                if (!seen.Add(s.SystemAddress)) continue;
                if (systems.Count >= cap)
                {
                    truncated = true;
                    break;
                }
                systems.Add(new RegionSystem(s.SystemAddress, s.Name, new SystemCoords(s.X, s.Y, s.Z), s.BodyCount));
            }

            if (truncated || result.Systems.Count < _pageSize) break;
            if (result.Total is { } total && (page + 1) * _pageSize >= total) break;
        }

        if (centre is null && systems.Count > 0)
            centre = new SystemCoords(systems.Average(s => s.Coords.X), systems.Average(s => s.Coords.Y), systems.Average(s => s.Coords.Z));

        try { _cache?.Put(key, JsonSerializer.Serialize(new CachedListing(systems, centre, truncated), Json)); }
        catch (Exception ex) { Failures.Report("Cache: write", ex); /* caching is best effort */ }
        return RegionListing.Ok(systems, centre, truncated, SourceName);
    }

    private sealed record CachedListing(List<RegionSystem>? Systems, SystemCoords? Centre, bool Truncated);
}
