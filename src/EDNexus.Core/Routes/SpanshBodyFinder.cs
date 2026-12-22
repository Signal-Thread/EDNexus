using System.Globalization;
using System.Text.Json;
using EDNexus.Core.Trade;
using SignalThread.Elite.Spansh;

namespace EDNexus.Core.Routes;

/// <summary>
/// The engine-side <see cref="IBodyFinder"/> adapter over Spansh's body search. Maps the finder's body kinds
/// onto Spansh sub-type names and caches answers on disk: bodies don't move, so repeating a search from the
/// same system is instant.
/// </summary>
public sealed class SpanshBodyFinder : IBodyFinder
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly SpanshClient _client;
    private readonly IResponseCache? _cache;

    /// <inheritdoc />
    public string SourceName => "Spansh";

    /// <summary>Create the finder over <paramref name="client"/>, optionally caching answers in <paramref name="cache"/>.</summary>
    public SpanshBodyFinder(SpanshClient client, IResponseCache? cache = null)
    {
        _client = client;
        _cache = cache;
    }

    /// <summary>The Spansh sub-type name for <paramref name="kind"/>.</summary>
    public static string SubTypeFor(BodySearchKind kind) => kind switch
    {
        BodySearchKind.WaterWorld => SpanshBodyTypes.WaterWorld,
        BodySearchKind.Ammonia => SpanshBodyTypes.Ammonia,
        BodySearchKind.HighMetalContent => SpanshBodyTypes.HighMetalContent,
        _ => SpanshBodyTypes.EarthLike,
    };

    /// <inheritdoc />
    public async Task<BodySearchResult> FindAsync(BodySearchRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.ReferenceSystem)) return BodySearchResult.Failure("no reference system");

        var reference = request.ReferenceSystem.Trim();
        var key = "spansh|bodies|" + string.Join("|", request.Kind.ToString().ToLowerInvariant(),
            request.LandableOnly ? "landable" : "any", reference.ToLowerInvariant(),
            request.MaxResults.ToString(CultureInfo.InvariantCulture));
        if (_cache.GetTyped<List<BodySearchHit>>(key, Json) is { } cached) return BodySearchResult.Ok(cached);

        var result = await _client.SearchBodiesAsync(new SpanshBodyQuery
        {
            ReferenceSystem = reference,
            SubTypes = new[] { SubTypeFor(request.Kind) },
            Landable = request.LandableOnly ? true : null,
            MaxResults = request.MaxResults,
        }, ct).ConfigureAwait(false);

        // A failure is transient: report it without caching, so the next attempt retries.
        if (!result.IsOk) return BodySearchResult.Failure(result.Error ?? "lookup failed");

        var hits = result.Bodies
            .Select(b => new BodySearchHit(b.Name, b.SystemName, b.SubType, b.DistanceLy, b.DistanceToArrivalLs, b.IsLandable))
            .ToList();
        _cache?.Put(key, JsonSerializer.Serialize(hits, Json));
        return BodySearchResult.Ok(hits);
    }
}
