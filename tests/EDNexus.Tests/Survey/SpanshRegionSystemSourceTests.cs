using System.Net;
using System.Text.Json;
using EDNexus.Core.Dev;
using SignalThread.Elite.Journal;
using EDNexus.Core.Survey;
using EDNexus.Core.Trade;
using EDNexus.Tests.Reporting;
using SignalThread.Elite.Spansh;

namespace EDNexus.Tests.Survey;

/// <summary>The Spansh region listing (request shape, paging, boxel filtering, caching), all offline.</summary>
public class SpanshRegionSystemSourceTests
{
    private static readonly SpanshClientOptions Options = new()
    {
        SoftwareName = "EDNexus.Tests",
        SoftwareVersion = "1.0.0",
        TransientRetryDelay = TimeSpan.Zero,
    };

    private static string Row(long id, string name, double x, double? distance = null)
        => JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["id64"] = id, ["name"] = name, ["x"] = x, ["y"] = 0.0, ["z"] = 0.0, ["distance"] = distance, ["body_count"] = 3,
        });

    private static string Page(int count, params string[] rows)
        => $$"""{ "count": {{count}}, "reference": { "id64": 1, "name": "Centre", "x": 5, "y": 6, "z": 7 }, "results": [ {{string.Join(",", rows)}} ] }""";

    private static (SpanshRegionSystemSource Source, RecordingHandler Handler) Rig(Func<int, (HttpStatusCode, string)> respond, IResponseCache? cache = null, int pageSize = 2)
    {
        var handler = new RecordingHandler(respond);
        var client = new SpanshClient(Options, new HttpClient(handler));
        var source = new SpanshRegionSystemSource(
            (c, r, p, s, ct) => client.SearchSphereAsync(c, r, p, s, ct),
            (prefix, p, s, ct) => client.SearchNamePrefixAsync(prefix, p, s, ct),
            cache, TimeSpan.Zero, pageSize);
        return (source, handler);
    }

    [Fact]
    public async Task A_sphere_pages_until_the_region_is_exhausted()
    {
        var (source, handler) = Rig(n => (HttpStatusCode.OK, n switch
        {
            1 => Page(3, Row(10, "A", 0, 0), Row(11, "B", 1, 1)),
            _ => Page(3, Row(12, "C", 2, 2)),
        }));

        var listing = await source.ListAsync(SurveyRegion.Sphere("Centre", 20)!, 100, TestContext.Current.CancellationToken);

        Assert.True(listing.IsOk);
        Assert.Equal(new[] { "A", "B", "C" }, listing.Systems.Select(s => s.Name));
        Assert.Equal((5.0, 6.0, 7.0), (listing.Centre!.X, listing.Centre.Y, listing.Centre.Z));
        Assert.False(listing.Truncated);
        Assert.Equal(2, handler.CallCount);
        Assert.EndsWith("/systems/search", handler.Uris[0]!.AbsolutePath);

        using var body = JsonDocument.Parse(handler.Bodies[1]);
        Assert.Equal("Centre", body.RootElement.GetProperty("reference_system").GetString());
        Assert.Equal("20", body.RootElement.GetProperty("filters").GetProperty("distance").GetProperty("max").GetString());
        Assert.Equal(1, body.RootElement.GetProperty("page").GetInt32());
        Assert.Equal(2, body.RootElement.GetProperty("size").GetInt32());
    }

    [Fact]
    public async Task The_cap_truncates_and_rows_without_positions_are_skipped()
    {
        var (source, _) = Rig(_ => (HttpStatusCode.OK, Page(10,
            Row(10, "A", 0), """{ "id64": 11, "name": "NoPos" }""", Row(12, "B", 1), Row(13, "C", 2))), pageSize: 4);

        var listing = await source.ListAsync(SurveyRegion.Sphere("Centre", 20)!, 2, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { "A", "B" }, listing.Systems.Select(s => s.Name));
        Assert.True(listing.Truncated);
    }

    [Fact]
    public async Task A_boxel_zero_search_keeps_only_its_own_systems()
    {
        Assert.True(BoxelName.TryParseBoxel("Sector AB-C d0", out var boxel));
        var (source, handler) = Rig(_ => (HttpStatusCode.OK, Page(3,
            Row(1, "Sector AB-C d4", 0), Row(2, "Sector AB-C d4-1", 1), Row(3, "Sector AB-C d17", 2))), pageSize: 10);

        var listing = await source.ListAsync(SurveyRegion.ForBoxel(boxel), 100, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { "Sector AB-C d4", "Sector AB-C d17" }, listing.Systems.Select(s => s.Name));
        using var body = JsonDocument.Parse(handler.Bodies[0]);
        Assert.Equal("Sector AB-C d*", body.RootElement.GetProperty("filters").GetProperty("name").GetProperty("value").GetString());
        Assert.False(body.RootElement.TryGetProperty("reference_system", out _));
        // Spansh echoes a default reference (Sol) even for a name search; a boxel's centre is the middle of its systems.
        Assert.Equal(1, listing.Centre!.X, 6);
    }

    [Fact]
    public async Task Errors_surface_with_spanshs_message_and_are_not_cached()
    {
        var cache = new InMemoryCache();
        var (source, _) = Rig(_ => (HttpStatusCode.BadRequest, """{ "error": "Invalid request" }"""), cache);

        var listing = await source.ListAsync(SurveyRegion.Sphere("Nowhere", 20)!, 100, TestContext.Current.CancellationToken);

        Assert.False(listing.IsOk);
        Assert.Equal("HTTP 400: Invalid request", listing.Error);
        Assert.Empty(cache.Keys);
    }

    [Fact]
    public async Task A_finished_listing_is_answered_from_the_cache_next_time()
    {
        var cache = new InMemoryCache();
        var (source, handler) = Rig(_ => (HttpStatusCode.OK, Page(1, Row(10, "A", 0, 0))), cache);

        var first = await source.ListAsync(SurveyRegion.Sphere("Centre", 20)!, 100, TestContext.Current.CancellationToken);
        var second = await source.ListAsync(SurveyRegion.Sphere("centre", 20)!, 100, TestContext.Current.CancellationToken);

        Assert.Equal(1, handler.CallCount);
        Assert.Equal(first.Systems, second.Systems);
        Assert.Equal(first.Centre, second.Centre);
    }

    [Fact]
    public async Task Developer_mode_drives_a_survey_offline()
    {
        var bus = new JournalEventBus();
        using var service = new RegionSurveyService(bus, new SampleRegionSystemSource());
        var created = await service.CreateAsync(SurveyRegion.Sphere("Anywhere", 100)!, SurveyGoal.Visit, ct: TestContext.Current.CancellationToken);
        Assert.True(created.IsOk);
        Assert.Equal(SampleSurveyRegion.Systems.Count, created.Survey!.Total);

        new DeveloperMode().Randomize(bus, new Random(190), "survey");

        var s = service.Get(created.Survey.Id)!;
        Assert.True(s.Visited > 0);
        Assert.NotNull(service.Position);
        Assert.False(s.DistancesFromCentre);
    }

    private sealed class InMemoryCache : IResponseCache
    {
        private readonly Dictionary<string, string> _store = new();
        public IReadOnlyCollection<string> Keys => _store.Keys;
        public string? Get(string key) => _store.TryGetValue(key, out var v) ? v : null;
        public void Put(string key, string body) => _store[key] = body;
    }
}
