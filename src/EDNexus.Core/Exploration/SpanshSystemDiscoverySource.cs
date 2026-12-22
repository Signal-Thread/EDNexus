using System.Text.Json;
using EDNexus.Core.Trade;
using SignalThread.Elite.Spansh;

namespace EDNexus.Core.Exploration;

/// <summary>
/// <see cref="ISystemDiscoverySource"/> over Spansh's batched <c>systems/search</c>. Every answer is
/// cached on disk per system — systems Spansh knows in one cache, systems it does not in a second,
/// shorter-lived one (someone may report them soon) — and requests to Spansh are spaced at least
/// <c>minInterval</c> apart, however many callers there are.
/// </summary>
public sealed class SpanshSystemDiscoverySource : ISystemDiscoverySource
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly Func<IReadOnlyCollection<long>, IReadOnlyCollection<string>, CancellationToken, Task<SpanshSystemSearchResult>> _search;
    private readonly IResponseCache? _known;
    private readonly IResponseCache? _unknown;
    private readonly TimeSpan _minInterval;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _throttle = new(1, 1);
    private DateTimeOffset _lastRequest = DateTimeOffset.MinValue;

    /// <param name="knownCache">Answers for systems Spansh knows.</param>
    /// <param name="unknownCache">"Not known" answers; give it a short TTL.</param>
    /// <param name="minInterval">Least time between two requests to Spansh (default 2 s).</param>
    public SpanshSystemDiscoverySource(
        SpanshClient client, IResponseCache? knownCache = null, IResponseCache? unknownCache = null,
        TimeSpan? minInterval = null, TimeProvider? time = null)
        : this(client.SearchSystemsAsync, knownCache, unknownCache, minInterval, time) { }

    /// <summary>For tests: any search function in place of the live client.</summary>
    internal SpanshSystemDiscoverySource(
        Func<IReadOnlyCollection<long>, IReadOnlyCollection<string>, CancellationToken, Task<SpanshSystemSearchResult>> search,
        IResponseCache? knownCache, IResponseCache? unknownCache, TimeSpan? minInterval, TimeProvider? time)
    {
        _search = search;
        _known = knownCache;
        _unknown = unknownCache;
        _minInterval = minInterval ?? TimeSpan.FromSeconds(2);
        _time = time ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public string SourceName => "Spansh";

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The lookup failed (network, HTTP or parse error).</exception>
    public async Task<IReadOnlyList<SystemDiscoveryInfo>> LookupAsync(IReadOnlyList<RouteSystem> systems, CancellationToken ct)
    {
        var found = new List<SystemDiscoveryInfo>();
        var misses = new List<RouteSystem>();
        foreach (var s in systems)
        {
            var key = Key(s);
            if (_known.GetTyped<SystemDiscoveryInfo>(key, Json) is { } hit) found.Add(hit);
            else if (_unknown.GetTyped<UnknownMarker>(key, Json) is null) misses.Add(s);
        }
        if (misses.Count == 0) return found;

        SpanshSystemSearchResult result;
        await _throttle.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var wait = _lastRequest + _minInterval - _time.GetUtcNow();
            if (wait > TimeSpan.Zero) await Task.Delay(wait, _time, ct).ConfigureAwait(false);
            result = await _search(
                misses.Where(m => m.SystemAddress is not null).Select(m => m.SystemAddress!.Value).ToList(),
                misses.Where(m => m.SystemAddress is null).Select(m => m.Name).ToList(),
                ct).ConfigureAwait(false);
            _lastRequest = _time.GetUtcNow();
        }
        finally { _throttle.Release(); }

        if (!result.IsOk) throw new InvalidOperationException("Spansh system search failed: " + result.Error);

        foreach (var m in misses)
        {
            var hit = result.Systems.FirstOrDefault(r => m.SystemAddress is long a ? r.SystemAddress == a : string.Equals(r.Name, m.Name, StringComparison.Ordinal));
            if (hit is null)
            {
                _unknown?.Put(Key(m), JsonSerializer.Serialize(new UnknownMarker(true), Json));
                continue;
            }
            var info = new SystemDiscoveryInfo(hit.SystemAddress, hit.Name, hit.BodyCount, hit.KnownBodies);
            _known?.Put(Key(m), JsonSerializer.Serialize(info, Json));
            found.Add(info);
        }
        return found;
    }

    private static string Key(RouteSystem s)
        => s.SystemAddress is long a ? "spansh|system-summary|id|" + a : "spansh|system-summary|name|" + s.Name;

    private sealed record UnknownMarker(bool Unknown);
}
