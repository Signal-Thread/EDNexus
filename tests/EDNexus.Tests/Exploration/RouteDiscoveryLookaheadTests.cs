using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using EDNexus.Core.Exploration;
using SignalThread.Elite.Journal;
using EDNexus.Core.Trade;
using EDNexus.Tests.Reporting;
using SignalThread.Elite.Spansh;
using Xunit;

namespace EDNexus.Tests.Exploration;

public class RouteDiscoveryLookaheadTests
{
    private static void Publish(JournalEventBus bus, string json, bool historical = false)
    {
        Assert.True(JournalEntry.TryParse(json, historical, out var entry), "sample JSON failed to parse");
        bus.Publish(entry);
    }

    /// <summary>A NavRoute.json-shaped event: the origin first, then each hop.</summary>
    private static string NavRoute(params (string Name, long Address)[] hops)
    {
        var route = string.Join(",", hops.Select(h => $$"""{ "StarSystem":"{{h.Name}}", "SystemAddress":{{h.Address}}, "StarClass":"M" }"""));
        return $$"""{ "timestamp":"2026-12-05T20:00:00Z", "event":"NavRoute", "Route":[ {{route}} ] }""";
    }

    private static string Jump(string name, long address) =>
        $$"""{ "timestamp":"2026-12-05T20:01:00Z", "event":"FSDJump", "StarSystem":"{{name}}", "SystemAddress":{{address}} }""";

    private sealed class FakeSource : ISystemDiscoverySource
    {
        public Dictionary<long, SystemDiscoveryInfo> Known { get; } = new();
        public Func<IReadOnlyList<RouteSystem>, Task>? Gate { get; set; }
        public bool Down { get; set; }
        public List<IReadOnlyList<RouteSystem>> Calls { get; } = new();
        public string SourceName => "Fake";

        public async Task<IReadOnlyList<SystemDiscoveryInfo>> LookupAsync(IReadOnlyList<RouteSystem> systems, CancellationToken ct)
        {
            lock (Calls) Calls.Add(systems);
            if (Gate is not null) await Gate(systems);
            if (Down) throw new InvalidOperationException("source is down");
            return systems.Where(s => s.SystemAddress is long a && Known.ContainsKey(a)).Select(s => Known[s.SystemAddress!.Value]).ToList();
        }
    }

    [Theory]
    [InlineData(null, 0, DiscoveryMark.Unknown)]
    [InlineData(null, 1, DiscoveryMark.PartlyKnown)]
    [InlineData(10, 1, DiscoveryMark.PartlyKnown)]
    [InlineData(10, 10, DiscoveryMark.Known)]
    [InlineData(2, 0, DiscoveryMark.Unknown)]
    public void Classify_follows_the_marking_rule(int? bodyCount, int known, DiscoveryMark expected)
        => Assert.Equal(expected, DiscoveryMarks.Classify(new SystemDiscoveryInfo(1, "X", bodyCount, known)));

    [Fact]
    public void Classify_marks_a_system_the_source_does_not_know_unknown()
        => Assert.Equal(DiscoveryMark.Unknown, DiscoveryMarks.Classify(null));

    [Fact]
    public async Task Marks_the_upcoming_nav_route_systems_after_the_origin()
    {
        var bus = new JournalEventBus();
        var source = new FakeSource();
        source.Known[2] = new SystemDiscoveryInfo(2, "B", 5, 5);
        source.Known[3] = new SystemDiscoveryInfo(3, "C", 10, 1);
        var lookahead = new RouteDiscoveryLookahead(bus, source);

        Publish(bus, NavRoute(("A", 1), ("B", 2), ("C", 3), ("D", 4)));
        await lookahead.WhenSettledAsync();

        var marks = lookahead.Current.NavRoute;
        Assert.Equal(new[] { "B", "C", "D" }, marks.Select(m => m.Name));
        Assert.Equal(new[] { DiscoveryMark.Known, DiscoveryMark.PartlyKnown, DiscoveryMark.Unknown }, marks.Select(m => m.Mark));
        Assert.Equal("B", lookahead.Current.NextJump!.Name);
        Assert.Single(source.Calls);   // one batch for the whole route
    }

    [Fact]
    public async Task Only_the_next_N_systems_are_looked_up_and_progress_moves_the_window()
    {
        var bus = new JournalEventBus();
        var source = new FakeSource();
        var lookahead = new RouteDiscoveryLookahead(bus, source, lookahead: 2);

        Publish(bus, NavRoute(("A", 1), ("B", 2), ("C", 3), ("D", 4), ("E", 5)));
        await lookahead.WhenSettledAsync();
        Assert.Equal(new long?[] { 2, 3 }, source.Calls.SelectMany(c => c).Select(s => s.SystemAddress));

        Publish(bus, Jump("C", 3));
        await lookahead.WhenSettledAsync();
        Assert.Equal(new[] { "D", "E" }, lookahead.Current.NavRoute.Select(m => m.Name));
        // B and C were already answered: only D and E go out.
        Assert.Equal(new long?[] { 4, 5 }, source.Calls.Last().Select(s => s.SystemAddress));
    }

    [Fact]
    public async Task An_empty_or_cleared_route_marks_nothing_and_sends_nothing()
    {
        var bus = new JournalEventBus();
        var source = new FakeSource();
        var lookahead = new RouteDiscoveryLookahead(bus, source);

        Publish(bus, """{ "timestamp":"2026-12-05T20:00:00Z", "event":"NavRoute", "Route":[] }""");
        Publish(bus, """{ "timestamp":"2026-12-05T20:00:00Z", "event":"NavRoute" }""");   // the journal line: no Route
        await lookahead.WhenSettledAsync();
        Assert.Empty(lookahead.Current.NavRoute);

        Publish(bus, NavRoute(("A", 1), ("B", 2)));
        await lookahead.WhenSettledAsync();
        Publish(bus, """{ "timestamp":"2026-12-05T20:00:00Z", "event":"NavRouteClear", "Route":[] }""");
        Assert.Empty(lookahead.Current.NavRoute);
        Assert.Single(source.Calls);
    }

    [Fact]
    public async Task A_source_that_is_down_marks_failed_and_does_not_throw()
    {
        var bus = new JournalEventBus();
        var source = new FakeSource { Down = true };
        var lookahead = new RouteDiscoveryLookahead(bus, source);

        Publish(bus, NavRoute(("A", 1), ("B", 2)));
        await lookahead.WhenSettledAsync();

        Assert.Equal(DiscoveryMark.Failed, lookahead.Current.NavRoute.Single().Mark);
        Assert.Single(source.Calls);   // not retried in a loop

        // A fresh arrival tries again.
        source.Down = false;
        source.Known[2] = new SystemDiscoveryInfo(2, "B", 3, 3);
        Publish(bus, Jump("A", 1));
        await lookahead.WhenSettledAsync();
        Assert.Equal(DiscoveryMark.Known, lookahead.Current.NavRoute.Single().Mark);
    }

    [Fact]
    public async Task A_route_changed_mid_flight_is_looked_up_once_the_first_batch_is_back()
    {
        var bus = new JournalEventBus();
        var release = new TaskCompletionSource();
        var source = new FakeSource();
        source.Known[3] = new SystemDiscoveryInfo(3, "C", 4, 4);
        source.Gate = systems => systems.Any(s => s.SystemAddress == 2) ? release.Task : Task.CompletedTask;
        var lookahead = new RouteDiscoveryLookahead(bus, source);

        Publish(bus, NavRoute(("A", 1), ("B", 2)));
        await WaitFor(() => { lock (source.Calls) return source.Calls.Count == 1; });
        // While B's lookup is in flight the commander re-plots to C.
        Publish(bus, NavRoute(("A", 1), ("C", 3)));
        Assert.Equal(DiscoveryMark.Pending, lookahead.Current.NavRoute.Single().Mark);
        release.SetResult();
        await WaitFor(() => lookahead.Current.NavRoute.Single().Mark == DiscoveryMark.Known);

        Assert.Equal("C", lookahead.Current.NavRoute.Single().Name);
        Assert.Equal(2, source.Calls.Count);
        Assert.Equal(3, source.Calls[1].Single().SystemAddress);
    }

    [Fact]
    public async Task Replayed_routes_send_nothing_until_asked()
    {
        var bus = new JournalEventBus();
        var source = new FakeSource();
        var lookahead = new RouteDiscoveryLookahead(bus, source);

        Publish(bus, NavRoute(("A", 1), ("B", 2)), historical: true);
        Publish(bus, Jump("A", 1).Replace("FSDJump", "Location"), historical: true);
        await lookahead.WhenSettledAsync();
        Assert.Empty(source.Calls);
        Assert.Equal(DiscoveryMark.Pending, lookahead.Current.NavRoute.Single().Mark);

        lookahead.RequestLookups();   // what the engine does once the replay is done
        await lookahead.WhenSettledAsync();
        Assert.Single(source.Calls);
    }

    [Fact]
    public async Task Turning_online_lookups_off_stops_all_traffic()
    {
        var bus = new JournalEventBus();
        var source = new FakeSource();
        var on = false;
        var lookahead = new RouteDiscoveryLookahead(bus, source, () => on);

        Publish(bus, NavRoute(("A", 1), ("B", 2)));
        lookahead.SetPlottedRoute(new[] { "A", "X", "Y" });
        Publish(bus, Jump("A", 1));
        await lookahead.WhenSettledAsync();

        Assert.Empty(source.Calls);
        Assert.All(lookahead.Current.NavRoute.Concat(lookahead.Current.PlottedRoute), m => Assert.Equal(DiscoveryMark.Off, m.Mark));

        on = true;
        lookahead.RequestLookups();
        await lookahead.WhenSettledAsync();
        Assert.Single(source.Calls);
    }

    [Fact]
    public async Task The_plotted_route_is_looked_up_by_name()
    {
        var bus = new JournalEventBus();
        var source = new FakeSource();
        var lookahead = new RouteDiscoveryLookahead(bus, source);

        lookahead.SetPlottedRoute(new[] { "Origin", "Hop 1", "Hop 2" });
        await lookahead.WhenSettledAsync();

        Assert.Equal(new[] { "Hop 1", "Hop 2" }, source.Calls.Single().Select(s => s.Name));
        Assert.All(lookahead.Current.PlottedRoute, m => Assert.Equal(DiscoveryMark.Unknown, m.Mark));

        lookahead.SetPlottedRoute(null);
        Assert.Empty(lookahead.Current.PlottedRoute);
    }

    [Fact]
    public async Task The_developer_mode_sample_drives_the_lookahead_and_the_tally_offline()
    {
        var bus = new JournalEventBus();
        var lookahead = new RouteDiscoveryLookahead(bus, new EDNexus.Core.Dev.SampleSystemDiscoverySource());
        var tally = new ExplorationSessionTally(bus);
        var survey = new SystemSurveyTracker(bus, new EDNexus.Core.Dev.SampleSystemBodySource());
        var source = new EDNexus.Core.Dev.ExobiologySampleSource();

        var sawFootfall = false;
        for (var seed = 0; seed < 40; seed++)
        {
            foreach (var line in source.Sample(new Random(seed)))
                if (JournalEntry.TryParse(line, historical: false, out var entry)) bus.Publish(entry);
            await lookahead.WhenSettledAsync();
            await survey.WhenLookupSettledAsync();

            Assert.NotEmpty(lookahead.Current.NavRoute);
            Assert.All(lookahead.Current.NavRoute, m => Assert.Contains(m.Mark, new[] { DiscoveryMark.Unknown, DiscoveryMark.PartlyKnown, DiscoveryMark.Known }));
            Assert.NotEqual(SystemDiscovery.NotChecked, survey.Current!.Discovery);
            Assert.True(survey.Current.UnreportedBodies > 0);   // the honk's count is above what the sample source knows
            sawFootfall |= tally.Current.FirstFootfalls > 0;
        }
        Assert.True(sawFootfall);
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }

    // --- The Spansh-backed source: batching, caching and spacing. ---

    private const string SearchReply = """
    { "count": 2, "results": [
        { "id64": 650821667441, "name": "Ceeckaea OD-N b13-0", "body_count": 2,
          "bodies": [ { "type": "Star", "name": "a" }, { "type": "Planet", "name": "b" }, { "type": "Barycentre", "name": "c" } ] },
        { "id64": 650821667433, "name": "Ceeckaea KX-O b12-0", "body_count": null, "bodies": [] }
    ] }
    """;

    private sealed class InMemoryCache : IResponseCache
    {
        private readonly Dictionary<string, string> _store = new();
        public string? Get(string key) => _store.TryGetValue(key, out var v) ? v : null;
        public void Put(string key, string body) => _store[key] = body;
    }

    private static SpanshClient Client(RecordingHandler handler) => new(
        new SpanshClientOptions { SoftwareName = "t", SoftwareVersion = "1", TransientRetryDelay = TimeSpan.Zero },
        new HttpClient(handler));

    [Fact]
    public async Task Spansh_search_parses_counts_and_skips_barycentres()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, SearchReply);
        var result = await Client(handler).SearchSystemsAsync(new long[] { 650821667441, 650821667433, 1 }, null, TestContext.Current.CancellationToken);

        Assert.True(result.IsOk);
        Assert.Equal(2, result.Systems.Count);
        Assert.Equal(new SpanshSystemSummary(650821667441, "Ceeckaea OD-N b13-0", 2, 2), result.Systems[0]);
        Assert.Equal(new SpanshSystemSummary(650821667433, "Ceeckaea KX-O b12-0", null, 0), result.Systems[1]);
        Assert.Contains("\"id64\"", handler.Bodies.Single());
        Assert.EndsWith("/systems/search", handler.Uris.Single()!.AbsolutePath);
    }

    [Fact]
    public async Task Spansh_source_caches_known_and_unknown_answers()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, SearchReply);
        var source = new SpanshSystemDiscoverySource(Client(handler), new InMemoryCache(), new InMemoryCache(), TimeSpan.Zero);
        var route = new[]
        {
            new RouteSystem("Ceeckaea OD-N b13-0", 650821667441),
            new RouteSystem("Ceeckaea KX-O b12-0", 650821667433),
            new RouteSystem("Nowhere", 7),
        };

        var first = await source.LookupAsync(route, CancellationToken.None);
        var second = await source.LookupAsync(route, CancellationToken.None);

        Assert.Equal(1, handler.CallCount);   // everything, including "not known", came from the cache
        Assert.Equal(first.Select(f => f.SystemAddress).OrderBy(a => a), second.Select(f => f.SystemAddress).OrderBy(a => a));
        Assert.DoesNotContain(second, f => f.SystemAddress == 7);
    }

    [Fact]
    public async Task Spansh_source_throws_when_the_search_fails_and_caches_nothing()
    {
        var handler = new RecordingHandler(HttpStatusCode.InternalServerError, "oops");
        var known = new InMemoryCache();
        var source = new SpanshSystemDiscoverySource(Client(handler), known, new InMemoryCache(), TimeSpan.Zero);

        await Assert.ThrowsAsync<InvalidOperationException>(() => source.LookupAsync(new[] { new RouteSystem("A", 1) }, CancellationToken.None));
        Assert.Null(known.Get("spansh|system-summary|id|1"));
    }

    [Fact]
    public async Task Spansh_source_spaces_its_requests()
    {
        var time = new ManualTimeProvider();
        var calls = 0;
        var source = new SpanshSystemDiscoverySource(
            (_, _, _) => { Interlocked.Increment(ref calls); return Task.FromResult(SpanshSystemSearchResult.Ok(Array.Empty<SpanshSystemSummary>())); },
            null, null, TimeSpan.FromSeconds(2), time);

        await source.LookupAsync(new[] { new RouteSystem("A", 1) }, CancellationToken.None);
        var timer = time.NextTimerCreated;
        var second = source.LookupAsync(new[] { new RouteSystem("B", 2) }, CancellationToken.None);
        await timer;

        Assert.False(second.IsCompleted);   // waiting out the spacing
        Assert.Equal(1, calls);
        time.Advance(TimeSpan.FromSeconds(2));
        await second;
        Assert.Equal(2, calls);
    }
}
