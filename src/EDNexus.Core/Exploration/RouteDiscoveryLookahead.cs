using System.Text.Json;
using SignalThread.Elite.Journal;

namespace EDNexus.Core.Exploration;

/// <summary>How much other commanders have reported about a system the commander has not reached yet.</summary>
public enum DiscoveryMark
{
    /// <summary>Online lookups are switched off (or there is no source): nothing was asked.</summary>
    Off,

    /// <summary>Queued or in flight.</summary>
    Pending,

    /// <summary>
    /// The source does not know the system, or knows it only by name with no bodies (a route someone
    /// uploaded): very likely undiscovered.
    /// </summary>
    Unknown,

    /// <summary>The source has seen some bodies, but fewer than the system's body count (or no honk was reported).</summary>
    PartlyKnown,

    /// <summary>The source has seen every body the system's honk reported.</summary>
    Known,

    /// <summary>The source could not be reached or answered with something unreadable.</summary>
    Failed,
}

/// <summary>A system on a route: its name, and its journal address when the route carried one.</summary>
public sealed record RouteSystem(string Name, long? SystemAddress);

/// <summary>What an online source knows about one system.</summary>
/// <param name="BodyCount">Bodies according to someone's FSS honk; null when nobody reported one.</param>
/// <param name="KnownBodies">Stars and planets the source has actually seen.</param>
public sealed record SystemDiscoveryInfo(long SystemAddress, string Name, int? BodyCount, int KnownBodies);

/// <summary>
/// Looks systems up in batches for route lookahead. Network-bound; returns only the systems the source
/// knows (absent ones are unknown to it) and throws when the lookup itself fails.
/// </summary>
public interface ISystemDiscoverySource
{
    /// <summary>Human-readable name, e.g. "Spansh".</summary>
    string SourceName { get; }

    /// <summary>Look up <paramref name="systems"/>; the answer lists the ones the source knows.</summary>
    Task<IReadOnlyList<SystemDiscoveryInfo>> LookupAsync(IReadOnlyList<RouteSystem> systems, CancellationToken ct);
}

/// <summary>One upcoming system with its mark.</summary>
public sealed record RouteSystemMark(string Name, long? SystemAddress, DiscoveryMark Mark, int? BodyCount, int? KnownBodies);

/// <summary>The marks for the next systems on the in-game nav route and on the plotted route.</summary>
public sealed record RouteLookahead(IReadOnlyList<RouteSystemMark> NavRoute, IReadOnlyList<RouteSystemMark> PlottedRoute)
{
    /// <summary>The next jump on the in-game route, or null when no route is plotted in game.</summary>
    public RouteSystemMark? NextJump => NavRoute.Count > 0 ? NavRoute[0] : null;
}

/// <summary>The marking rule, kept pure so it can be tested on its own.</summary>
public static class DiscoveryMarks
{
    /// <summary>
    /// Unknown when the source has no record or a record with no bodies (systems seen only in someone's
    /// route upload); partly known when no honk was reported or fewer bodies are known than the honk
    /// counted; known otherwise.
    /// </summary>
    public static DiscoveryMark Classify(SystemDiscoveryInfo? info)
    {
        if (info is null || info.KnownBodies <= 0) return DiscoveryMark.Unknown;
        if (info.BodyCount is not int count || info.KnownBodies < count) return DiscoveryMark.PartlyKnown;
        return DiscoveryMark.Known;
    }
}

/// <summary>
/// Feature service for route lookahead: marks the next <c>N</c> systems on the in-game nav route
/// (<c>NavRoute.json</c>, which the watcher publishes as a <c>NavRoute</c> event carrying <c>Route</c>)
/// and on the route plotted in the Route card as unknown, partly known or known to an online source.
/// Owns its own state; never touches <c>CommanderState</c>.
/// </summary>
/// <remarks>
/// Lookups are batched, run one batch at a time (the source spaces its requests), remembered for the
/// life of the service (the source also caches on disk), skipped while the journal is replayed, and
/// gated on a live predicate so switching online lookups off stops all traffic at the next request.
/// A route that changes mid-flight just re-targets the queue: answers already in flight are kept,
/// because they are per system, not per route.
/// </remarks>
public sealed class RouteDiscoveryLookahead
{
    /// <summary>How many upcoming systems are marked on each route by default.</summary>
    public const int DefaultLookahead = 8;

    /// <summary>The most systems asked about in one batch.</summary>
    public const int BatchSize = 20;

    private readonly ISystemDiscoverySource? _source;
    private readonly Func<bool> _enabled;
    private readonly int _lookahead;
    private readonly CancellationToken _ct;
    private readonly object _gate = new();

    private List<RouteSystem> _nav = new();
    private List<RouteSystem> _plotted = new();
    private long? _currentAddress;
    private string _currentName = "";

    private readonly Dictionary<string, SystemDiscoveryInfo?> _answers = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _failed = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _inFlight = new(StringComparer.OrdinalIgnoreCase);
    private Task _pump = Task.CompletedTask;
    private bool _pumping;

    /// <summary>Raised after the routes or any mark change. May fire on a background thread.</summary>
    public event Action? Changed;

    /// <param name="source">Where systems are looked up; null for no lookups (tests, offline CLI).</param>
    /// <param name="enabled">Read before every batch, so a settings change applies straight away.</param>
    /// <param name="lookahead">How many upcoming systems to mark on each route.</param>
    public RouteDiscoveryLookahead(
        JournalEventBus bus,
        ISystemDiscoverySource? source = null,
        Func<bool>? enabled = null,
        int lookahead = DefaultLookahead,
        CancellationToken ct = default)
    {
        _source = source;
        _enabled = enabled ?? (() => true);
        _lookahead = Math.Max(1, lookahead);
        _ct = ct;

        bus.Subscribe("NavRoute", OnNavRoute);
        bus.Subscribe("NavRouteClear", OnNavRouteClear);
        bus.Subscribe("FSDJump", OnArrival);
        bus.Subscribe("CarrierJump", OnArrival);
        bus.Subscribe("Location", OnArrival);
    }

    /// <summary>Name of the source, for the UI ("Spansh"), or null with no source.</summary>
    public string? SourceName => _source?.SourceName;

    /// <summary>Whether lookups can happen right now (a source is wired and switched on).</summary>
    public bool LookupsOn => _source is not null && _enabled();

    /// <summary>The upcoming systems on both routes, with their marks.</summary>
    public RouteLookahead Current
    {
        get
        {
            var on = LookupsOn;
            lock (_gate) return new RouteLookahead(Marks(Upcoming(_nav), on), Marks(Upcoming(_plotted), on));
        }
    }

    /// <summary>
    /// Set (or clear, with null) the route plotted in the Route card, origin first. Looks the upcoming
    /// systems up straight away when lookups are on.
    /// </summary>
    public void SetPlottedRoute(IReadOnlyList<string>? systems)
    {
        lock (_gate)
            _plotted = systems?.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => new RouteSystem(s.Trim(), null)).ToList() ?? new();
        Changed?.Invoke();
        RequestLookups();
    }

    /// <summary>Completes when the lookups queued so far have been answered (or failed).</summary>
    public Task WhenSettledAsync()
    {
        lock (_gate) return _pump;
    }

    /// <summary>
    /// Look up the upcoming systems that have no answer yet, if lookups are on. Returns at once. The
    /// engine calls this once the replay is done; live route changes and arrivals call it themselves.
    /// </summary>
    public void RequestLookups()
    {
        if (_source is null || !_enabled()) return;
        lock (_gate)
        {
            if (_pumping) return;   // the running pump re-reads the routes before every batch
            if (Wanted().Count == 0) return;
            _pumping = true;
            _pump = Task.Run(PumpAsync);
        }
    }

    // --- Journal. ---

    private void OnNavRoute(JournalEntry e)
    {
        // The journal line has no Route; the NavRoute.json sidecar that follows it does.
        if (!e.Raw.TryGetProperty("Route", out var route) || route.ValueKind != JsonValueKind.Array) return;

        var systems = new List<RouteSystem>();
        foreach (var hop in route.EnumerateArray())
        {
            if (hop.ValueKind != JsonValueKind.Object) continue;
            var name = hop.TryGetProperty("StarSystem", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            long? address = hop.TryGetProperty("SystemAddress", out var a) && a.ValueKind == JsonValueKind.Number && a.TryGetInt64(out var v) ? v : null;
            if (string.IsNullOrWhiteSpace(name) && address is null) continue;
            systems.Add(new RouteSystem(name ?? "", address));
        }

        lock (_gate) _nav = systems;
        Changed?.Invoke();
        if (!e.IsHistorical) RequestLookups();
    }

    private void OnNavRouteClear(JournalEntry e)
    {
        lock (_gate) _nav = new();
        Changed?.Invoke();
    }

    private void OnArrival(JournalEntry e)
    {
        lock (_gate)
        {
            _currentAddress = e.GetInt64("SystemAddress") ?? _currentAddress;
            _currentName = e.GetString("StarSystem") ?? _currentName;
            // A fresh arrival is a fair moment to try failed systems again.
            if (!e.IsHistorical) _failed.Clear();
        }
        Changed?.Invoke();
        if (!e.IsHistorical) RequestLookups();
    }

    // --- Lookups. ---

    private async Task PumpAsync()
    {
        try
        {
            while (!_ct.IsCancellationRequested)
            {
                List<RouteSystem> batch;
                lock (_gate)
                {
                    batch = _enabled() ? Wanted().Take(BatchSize).ToList() : new();
                    if (batch.Count == 0) { _pumping = false; return; }
                    foreach (var s in batch) _inFlight.Add(Key(s));
                }
                Changed?.Invoke();

                IReadOnlyList<SystemDiscoveryInfo>? found = null;
                var failed = false;
                try { found = await _source!.LookupAsync(batch, _ct).ConfigureAwait(false); }
                catch (OperationCanceledException) when (_ct.IsCancellationRequested) { return; }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.TraceWarning($"Route lookahead lookup failed: {ex.Message}");
                    failed = true;
                }

                lock (_gate)
                {
                    foreach (var s in batch)
                    {
                        var key = Key(s);
                        _inFlight.Remove(key);
                        if (failed) { _failed.Add(key); continue; }
                        _answers[key] = found?.FirstOrDefault(f => Matches(s, f));
                    }
                }
                Changed?.Invoke();
            }
        }
        finally
        {
            lock (_gate) _pumping = false;
        }
    }

    /// <summary>Upcoming systems on both routes with no answer, not failed and not in flight. Under <c>_gate</c>.</summary>
    private List<RouteSystem> Wanted()
        => Upcoming(_nav).Concat(Upcoming(_plotted))
            .Where(s => { var k = Key(s); return !_answers.ContainsKey(k) && !_failed.Contains(k) && !_inFlight.Contains(k); })
            .DistinctBy(Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>The next <c>N</c> systems after the commander's position on the route (the whole route when they are not on it).</summary>
    private List<RouteSystem> Upcoming(List<RouteSystem> route)
    {
        var here = route.FindLastIndex(IsCurrent);
        // Not on the route: the origin (first entry) is where they plotted from, so skip it.
        var start = here >= 0 ? here + 1 : Math.Min(1, route.Count);
        return route.Skip(start).Take(_lookahead).ToList();
    }

    private bool IsCurrent(RouteSystem s)
        => (s.SystemAddress is long a && _currentAddress == a)
           || (_currentName.Length > 0 && string.Equals(s.Name, _currentName, StringComparison.OrdinalIgnoreCase));

    private List<RouteSystemMark> Marks(List<RouteSystem> systems, bool on)
        => systems.Select(s =>
        {
            var key = Key(s);
            if (_answers.TryGetValue(key, out var info))
                return new RouteSystemMark(s.Name, s.SystemAddress ?? info?.SystemAddress, DiscoveryMarks.Classify(info), info?.BodyCount, info?.KnownBodies ?? 0);
            var mark = _failed.Contains(key) ? DiscoveryMark.Failed : on ? DiscoveryMark.Pending : DiscoveryMark.Off;
            return new RouteSystemMark(s.Name, s.SystemAddress, mark, null, null);
        }).ToList();

    private static string Key(RouteSystem s) => s.SystemAddress is long a ? "#" + a : "n:" + s.Name;

    private static bool Matches(RouteSystem s, SystemDiscoveryInfo f)
        => s.SystemAddress is long a ? f.SystemAddress == a : string.Equals(s.Name, f.Name, StringComparison.Ordinal);
}
