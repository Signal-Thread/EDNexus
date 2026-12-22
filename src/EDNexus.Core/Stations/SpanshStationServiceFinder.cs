using System.Text.Json;
using EDNexus.Core.Trade;
using SignalThread.Elite.Spansh;

namespace EDNexus.Core.Stations;

/// <summary>
/// The engine-side <see cref="IStationServiceFinder"/> adapter over the reusable
/// <see cref="SignalThread.Elite.Spansh"/> client. The library is pure transport; this applies the
/// EDNexus policy on top: mapping the curated service catalogue onto the source's own field names
/// and caching answers on disk so repeat lookups skip the network.
/// </summary>
/// <remarks>
/// Station services move far more slowly than commodity prices (a port does not stop having a
/// shipyard between sessions), so this tolerates a much longer cache TTL than the trade search does.
/// </remarks>
public sealed class SpanshStationServiceFinder : IStationServiceFinder
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly SpanshClient _client;
    private readonly IResponseCache? _cache;

    /// <inheritdoc />
    public string SourceName => "Spansh";

    /// <summary>Create the finder over <paramref name="client"/>, optionally caching answers in <paramref name="cache"/>.</summary>
    public SpanshStationServiceFinder(SpanshClient client, IResponseCache? cache = null)
    {
        _client = client;
        _cache = cache;
    }

    /// <inheritdoc />
    public async Task<StationServiceSearch> FindAsync(StationServiceQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (string.IsNullOrWhiteSpace(query.ReferenceSystem))
            return StationServiceSearch.Failed("no reference system");

        // Only pass a flavour the service actually has, so a stale setting can't filter everything out.
        var flavour = query.Service.HasFlavours && !string.IsNullOrWhiteSpace(query.Flavour) ? query.Flavour : null;
        var reference = query.ReferenceSystem.Trim();

        var key = CacheKey(query.Service, flavour, query.RequireLargePad, reference, query.MaxResults);
        if (_cache.GetTyped<List<StationServiceResult>>(key, Json) is { } cached)
            return StationServiceSearch.Ok(cached);

        var result = await _client.SearchStationsByServiceAsync(new SpanshServiceQuery
        {
            ReferenceSystem = reference,
            Services = new[] { query.Service.SourceName },
            RequireLargePad = query.RequireLargePad,
            SubtypeField = flavour is null ? null : query.Service.SubtypeField,
            Subtype = flavour,
            MaxResults = query.MaxResults,
        }, ct).ConfigureAwait(false);

        // A failure is transient: report it without caching, so the next attempt retries rather than
        // serving an empty answer for the whole TTL.
        if (!result.IsOk) return StationServiceSearch.Failed(result.Error ?? "lookup failed");

        var mapped = result.Stations.Select(s => new StationServiceResult(
            s.SystemName, s.StationName, s.DistanceLy, s.DistanceToArrivalLs,
            string.IsNullOrEmpty(s.StationType) ? null : s.StationType,
            s.IsPlanetary, s.HasLargePad, s.Subtype ?? flavour, s.Updated)).ToList();

        _cache?.Put(key, JsonSerializer.Serialize(mapped, Json));
        return StationServiceSearch.Ok(mapped);
    }

    private static string CacheKey(StationServiceKind service, string? flavour, bool largePad, string reference, int max) =>
        $"spansh|services|{service.Id}|{flavour?.ToLowerInvariant() ?? "any"}|{(largePad ? "lg" : "any")}" +
        $"|{reference.ToLowerInvariant()}|{max}";
}
