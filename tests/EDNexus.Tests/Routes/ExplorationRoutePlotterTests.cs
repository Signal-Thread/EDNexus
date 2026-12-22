using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using EDNexus.Core.Dev;
using EDNexus.Core.Routes;
using EDNexus.Core.Trade;
using EDNexus.Tests.Reporting;   // shared RecordingHandler test double
using SignalThread.Elite.Spansh;
using Xunit;

namespace EDNexus.Tests.Routes;

/// <summary>The Road to Riches, exobiology and tourist modes of <see cref="SpanshRoutePlotter"/>, and the body finder, over stubbed HTTP.</summary>
public class ExplorationRoutePlotterTests
{
    private static readonly SpanshClientOptions Options = new()
    {
        SoftwareName = "EDNexus.Tests",
        SoftwareVersion = "1.0.0",
        RoutePollInterval = TimeSpan.Zero,
        TransientRetryDelay = TimeSpan.Zero,
    };

    private const string Submit = """{ "job": "j1", "status": "queued" }""";

    // The router leaves the origin out here, so the plotter has to put it back.
    private const string Riches = """
    { "status": "ok", "result": [
        { "name": "Barnard's Star", "jumps": 2, "distance_jumped": 12.5, "bodies": [
            { "name": "Barnard's Star A 1", "subtype": "Earth-like world", "distance_to_arrival": 1200,
              "estimated_scan_value": 500000, "estimated_mapping_value": 3200000, "is_terraformable": false },
            { "name": "Barnard's Star A 2", "subtype": "Water world", "estimated_scan_value": 300000, "is_terraformable": true } ] },
        { "name": "Wolf 359", "jumps": 1, "distance_jumped": 7.5, "bodies": [
            { "name": "Wolf 359 1", "subtype": "Ammonia world", "estimated_scan_value": 400000, "estimated_mapping_value": 1400000 } ] }
    ] }
    """;

    private const string Exobio = """
    { "status": "ok", "result": [
        { "name": "Sol", "jumps": 0, "distance_jumped": 0, "bodies": [] },
        { "name": "Eta Carinae", "jumps": 4, "distance_jumped": 40, "bodies": [
            { "name": "Eta Carinae 3 a", "subtype": "Rocky body", "distance_to_arrival": 50,
              "landmarks": [ { "type": "Bacterium", "subtype": "Bacterium Aurasus", "count": 2, "value": 1000000 },
                             { "type": "Stratum", "subtype": "Stratum Tectonicas", "count": 1, "value": 19010800 } ] } ] }
    ] }
    """;

    private const string Tourist = """
    { "status": "ok", "result": { "system_jumps": [
        { "system": "Sol", "jumps": 0, "distance_jumped": 0, "distance_left": 0 },
        { "system": "Sirius", "jumps": 1, "distance_jumped": 8.6, "distance_left": 0 },
        { "system": "Procyon", "jumps": 1, "distance_jumped": 5.2, "distance_left": 0 } ] } }
    """;

    private static SpanshRoutePlotter NewPlotter(RecordingHandler handler, IResponseCache? cache = null)
        => new(new SpanshClient(Options, new HttpClient(handler)), cache);

    private static RecordingHandler Job(string ready) => new(n => (HttpStatusCode.OK, n == 1 ? Submit : ready));

    [Fact]
    public async Task Road_to_riches_maps_bodies_puts_the_origin_first_and_derives_distance_left()
    {
        var handler = Job(Riches);
        var plan = await NewPlotter(handler).PlotAsync(
            new RoutePlotRequest("Sol", "", 30, Mode: RouteMode.RoadToRiches), TestContext.Current.CancellationToken);

        Assert.NotNull(plan);
        Assert.Equal(RouteMode.RoadToRiches, plan!.Mode);
        Assert.Equal(new[] { "Sol", "Barnard's Star", "Wolf 359" }, plan.Hops.Select(h => h.System));
        Assert.Equal(new[] { 20.0, 7.5, 0.0 }, plan.Hops.Select(h => h.DistanceRemainingLy));
        Assert.Null(plan.Hops[0].Bodies);
        Assert.Equal(3, plan.BodyCount());
        // Mapping value where there is one, the scan otherwise.
        Assert.Equal(3_200_000 + 300_000 + 1_400_000, plan.TotalBodyValue());
        Assert.True(plan.Hops[1].Bodies![1].IsTerraformable);
        Assert.Contains("/riches/route", handler.Uris[0]!.ToString());
        Assert.DoesNotContain("to=", handler.Bodies[0]);   // an empty destination is left out of the form
    }

    [Fact]
    public async Task Survey_options_reach_the_form()
    {
        var handler = Job(Riches);
        var request = new RoutePlotRequest("Sol", "Colonia", 30, Mode: RouteMode.RoadToRiches)
        {
            Survey = new SurveyRouteOptions(RadiusLy: 40, MaxSystems: 12, MinValue: 500_000, Loop: true, UseMappingValue: false, AvoidThargoids: false),
        };

        await NewPlotter(handler).PlotAsync(request, TestContext.Current.CancellationToken);

        var form = handler.Bodies[0];
        Assert.Contains("radius=40", form);
        Assert.Contains("max_results=12", form);
        Assert.Contains("min_value=500000", form);
        Assert.Contains("loop=1", form);
        Assert.Contains("use_mapping_value=0", form);
        Assert.Contains("avoid_thargoids=0", form);
        Assert.Contains("to=Colonia", form);
    }

    [Fact]
    public async Task Exobiology_values_bodies_by_their_landmarks()
    {
        var plan = await NewPlotter(Job(Exobio)).PlotAsync(
            new RoutePlotRequest("Sol", "", 30, Mode: RouteMode.Exobiology), TestContext.Current.CancellationToken);

        Assert.NotNull(plan);
        Assert.Equal(2, plan!.Hops.Count);   // the router's own origin is kept, not doubled
        var body = Assert.Single(plan.Hops[1].Bodies!);
        Assert.Equal(2, body.Landmarks!.Count);
        Assert.Equal(20_010_800, body.ValueFor(RouteMode.Exobiology));
        Assert.Equal(20_010_800, plan.TotalBodyValue());
    }

    [Fact]
    public async Task Tourist_sends_the_targets_and_ends_at_the_last_stop()
    {
        var handler = Job(Tourist);
        var request = new RoutePlotRequest("Sol", "ignored", 20, Mode: RouteMode.Tourist)
        {
            Targets = new[] { "Sirius", " Procyon ", "sirius", "" },
        };

        var plan = await NewPlotter(handler).PlotAsync(request, TestContext.Current.CancellationToken);

        Assert.NotNull(plan);
        Assert.Equal("Procyon", plan!.To);
        Assert.Equal(new[] { 13.8, 5.2, 0.0 }, plan.Hops.Select(h => Math.Round(h.DistanceRemainingLy, 1)));
        Assert.Contains("/tourist/route", handler.Uris[0]!.ToString());
        Assert.Contains("systems=Sirius%2CProcyon", handler.Bodies[0]);   // trimmed, blank and repeat dropped
    }

    [Fact]
    public async Task Invalid_exploration_requests_fail_without_touching_the_network()
    {
        var handler = Job(Riches);
        var plotter = NewPlotter(handler);
        var ct = TestContext.Current.CancellationToken;

        Assert.Null(await plotter.PlotAsync(new RoutePlotRequest("", "", 30, Mode: RouteMode.RoadToRiches), ct));
        Assert.Null(await plotter.PlotAsync(new RoutePlotRequest("Sol", "", 0, Mode: RouteMode.Exobiology), ct));
        var noTargets = await plotter.PlotDetailedAsync(new RoutePlotRequest("Sol", "", 30, Mode: RouteMode.Tourist) { Targets = new[] { " " } }, ct);
        Assert.Null(noTargets.Plan);
        Assert.Contains("target", noTargets.Error);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task A_router_error_is_reported_and_not_cached()
    {
        var handler = new RecordingHandler(n => (HttpStatusCode.OK, n == 1 ? Submit : """{ "status": "error", "error": "no systems" }"""));
        var cache = new InMemoryCache();

        var outcome = await NewPlotter(handler, cache).PlotDetailedAsync(
            new RoutePlotRequest("Sol", "", 30, Mode: RouteMode.RoadToRiches), TestContext.Current.CancellationToken);

        Assert.Null(outcome.Plan);
        Assert.Equal("no systems", outcome.Error);
        Assert.Empty(cache.Keys);
    }

    [Fact]
    public async Task Cached_survey_keeps_its_bodies_and_different_options_miss_the_cache()
    {
        var handler = Job(Riches);
        var plotter = NewPlotter(handler, new InMemoryCache());
        var ct = TestContext.Current.CancellationToken;
        var request = new RoutePlotRequest("Sol", "", 30, Mode: RouteMode.RoadToRiches);

        await plotter.PlotAsync(request, ct);
        var calls = handler.CallCount;
        var again = await plotter.PlotAsync(request, ct);

        Assert.Equal(calls, handler.CallCount);
        Assert.Equal(3, again!.BodyCount());
        Assert.Equal(1_400_000, again.Hops[2].Bodies![0].MappingValue);

        await plotter.PlotAsync(request with { Survey = new SurveyRouteOptions(MinValue: 1) }, ct);
        Assert.True(handler.CallCount > calls);
    }

    [Fact]
    public async Task An_injection_is_not_applied_to_a_survey_route()
    {
        var handler = Job(Riches);
        await NewPlotter(handler).PlotAsync(
            new RoutePlotRequest("Sol", "", 30, Mode: RouteMode.RoadToRiches, FirstJumpMultiplier: 2), TestContext.Current.CancellationToken);

        Assert.Contains("range=30", handler.Bodies[0]);
        Assert.Equal(2, handler.CallCount);   // one job, not the boosted-then-plain pair
    }

    [Fact]
    public async Task Body_finder_maps_hits_and_caches_them()
    {
        const string reply = """
        { "results": [
            { "name": "Sirius 3", "system_name": "Sirius", "subtype": "Earth-like world", "distance": 8.6, "distance_to_arrival": 420, "is_landable": false } ] }
        """;
        var handler = new RecordingHandler(HttpStatusCode.OK, reply);
        var finder = new SpanshBodyFinder(new SpanshClient(Options, new HttpClient(handler)), new InMemoryCache());
        var request = new BodySearchRequest("Sol", BodySearchKind.EarthLike);

        var first = await finder.FindAsync(request, TestContext.Current.CancellationToken);
        var second = await finder.FindAsync(request, TestContext.Current.CancellationToken);

        Assert.True(first.IsOk);
        var hit = Assert.Single(first.Hits!);
        Assert.Equal(new BodySearchHit("Sirius 3", "Sirius", "Earth-like world", 8.6, 420, false), hit);
        Assert.Equal(first.Hits, second.Hits);
        Assert.Equal(1, handler.CallCount);
        Assert.Contains("Earth-like world", handler.Bodies[0]);
        Assert.DoesNotContain("is_landable", handler.Bodies[0]);
    }

    [Fact]
    public async Task Body_finder_failure_is_reported_and_not_cached()
    {
        var cache = new InMemoryCache();
        var finder = new SpanshBodyFinder(
            new SpanshClient(Options, new HttpClient(new RecordingHandler(HttpStatusCode.BadRequest, "nope"))), cache);

        var result = await finder.FindAsync(new BodySearchRequest("Sol", BodySearchKind.Ammonia, LandableOnly: true), TestContext.Current.CancellationToken);

        Assert.False(result.IsOk);
        Assert.Contains("400", result.Error);
        Assert.Empty(cache.Keys);
    }

    [Theory]
    [InlineData(RouteMode.RoadToRiches)]
    [InlineData(RouteMode.Exobiology)]
    [InlineData(RouteMode.Tourist)]
    public async Task The_dev_sample_plotter_answers_every_exploration_mode(RouteMode mode)
    {
        var plotter = new SampleRoutePlotter(new Random(7));
        var request = new RoutePlotRequest("Sol", "", 30, Mode: mode) { Targets = new[] { "Sirius", "Procyon" } };

        var plan = await plotter.PlotAsync(request, TestContext.Current.CancellationToken);

        Assert.NotNull(plan);
        Assert.Equal("Sol", plan!.Hops[0].System);
        Assert.Equal(0, plan.Hops[^1].DistanceRemainingLy);
        if (mode.IsSurvey()) Assert.True(plan.TotalBodyValue() > 0);
        else Assert.Equal(new[] { "Procyon", "Sirius" }, plan.Hops.Skip(1).Select(h => h.System).Order());
    }

    private sealed class InMemoryCache : IResponseCache
    {
        private readonly Dictionary<string, string> _store = new();
        public IReadOnlyCollection<string> Keys => _store.Keys;
        public string? Get(string key) => _store.TryGetValue(key, out var v) ? v : null;
        public void Put(string key, string body) => _store[key] = body;
    }
}
