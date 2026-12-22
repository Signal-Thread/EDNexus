using System.Net;
using System.Net.Http;
using System.Text.Json;
using EDNexus.Core.Dev;
using EDNexus.Core.Stations;
using EDNexus.Core.Trade;
using EDNexus.Tests.Reporting;
using SignalThread.Elite.Spansh;
using Xunit;

namespace EDNexus.Tests.Stations;

public class SpanshStationServiceFinderTests
{
    // Shaped after a real /stations/search response, trimmed to the fields the finder reads.
    private const string Response = """
    { "count": 2, "results": [
        { "system_name":"Sirius", "name":"Patterson Enterprise", "distance":8.58,
          "distance_to_arrival":963.04, "type":"Coriolis Starport", "is_planetary":false,
          "has_large_pad":true, "material_trader":"Manufactured", "updated_at":"2026-08-17T23:28:41Z",
          "services":[ { "name":"Material Trader" }, { "name":"Shipyard" } ] },
        { "system_name":"61 Cygni", "name":"Broglie Terminal", "distance":11.4,
          "distance_to_arrival":18450.0, "type":"Outpost", "is_planetary":false,
          "has_large_pad":false, "material_trader":"Manufactured", "updated_at":"2026-08-16T10:00:00Z",
          "services":[ { "name":"Material Trader" } ] }
      ] }
    """;

    private static readonly SpanshClientOptions Options = new()
    {
        SoftwareName = "EDNexus.Tests",
        SoftwareVersion = "1.0.0",
    };

    private static SpanshStationServiceFinder NewFinder(RecordingHandler handler, IResponseCache? cache = null)
        => new(new SpanshClient(Options, new HttpClient(handler)), cache);

    private static StationServiceQuery Query(string serviceId = "material-trader", string? flavour = null, bool largePad = false) =>
        new(StationServices.ById(serviceId)!, "Sol", flavour, largePad);

    [Fact]
    public async Task Maps_stations_nearest_first_with_the_detail_the_card_shows()
    {
        var finder = NewFinder(new RecordingHandler(body: Response));

        var found = await finder.FindAsync(Query(flavour: "Manufactured"), TestContext.Current.CancellationToken);

        Assert.True(found.IsOk);
        Assert.Equal(2, found.Stations.Count);
        var first = found.Stations[0];
        Assert.Equal("Sirius", first.System);
        Assert.Equal("Patterson Enterprise", first.Station);
        Assert.Equal(8.58, first.DistanceLy, 2);
        Assert.Equal("Coriolis Starport", first.StationType);
        Assert.True(first.HasLargePad);
        Assert.Equal("Manufactured", first.Flavour);
        Assert.Equal(new DateTimeOffset(2026, 8, 17, 23, 28, 41, TimeSpan.Zero), first.Updated);
        // Source order is nearest-first and must be preserved, not re-sorted.
        Assert.Equal("61 Cygni", found.Stations[1].System);
    }

    [Fact]
    public async Task A_station_deep_in_the_system_is_flagged_as_far_from_entry()
    {
        var found = await NewFinder(new RecordingHandler(body: Response)).FindAsync(Query(), TestContext.Current.CancellationToken);

        Assert.False(found.Stations[0].IsFarFromEntry);   // 963 Ls: incidental
        Assert.True(found.Stations[1].IsFarFromEntry);    // 18,450 Ls: a trip in its own right
    }

    [Fact]
    public async Task Service_flavour_and_large_pad_are_sent_as_spansh_filters()
    {
        var handler = new RecordingHandler(body: Response);

        await NewFinder(handler).FindAsync(Query(flavour: "Manufactured", largePad: true), TestContext.Current.CancellationToken);

        using var sent = JsonDocument.Parse(handler.Bodies[0]);
        var root = sent.RootElement;
        Assert.Equal("Sol", root.GetProperty("reference_system").GetString());
        var filters = root.GetProperty("filters");
        Assert.Equal("Material Trader", filters.GetProperty("services")[0].GetProperty("name").GetString());
        Assert.Equal("Manufactured", filters.GetProperty("material_trader").GetProperty("value")[0].GetString());
        Assert.True(filters.GetProperty("has_large_pad").GetProperty("value").GetBoolean());
    }

    [Fact]
    public async Task A_flavour_on_a_service_without_flavours_is_not_sent()
    {
        const string reply = """{ "results": [ { "name":"Jameson Memorial", "system_name":"Shinrarta Dezhra", "services":[ "Shipyard" ] } ] }""";
        var handler = new RecordingHandler(body: reply);

        var found = await NewFinder(handler).FindAsync(Query("shipyard", flavour: "Raw"), TestContext.Current.CancellationToken);

        Assert.True(found.IsOk);
        Assert.Null(Assert.Single(found.Stations).Flavour);
        using var sent = JsonDocument.Parse(handler.Bodies[0]);
        var filters = sent.RootElement.GetProperty("filters");
        Assert.Equal("Shipyard", filters.GetProperty("services")[0].GetProperty("name").GetString());
        Assert.False(filters.TryGetProperty("material_trader", out _));
        Assert.False(filters.TryGetProperty("has_large_pad", out _));
    }

    [Fact]
    public async Task A_row_offering_a_different_flavour_is_dropped()
    {
        const string reply = """
        { "results": [
            { "name":"Right", "system_name":"A", "material_trader":"Raw", "services":[ "Material Trader" ] },
            { "name":"Wrong", "system_name":"B", "material_trader":"Encoded", "services":[ "Material Trader" ] }
        ] }
        """;

        var found = await NewFinder(new RecordingHandler(body: reply)).FindAsync(Query(flavour: "Raw"), TestContext.Current.CancellationToken);

        Assert.Equal("Right", Assert.Single(found.Stations).Station);
    }

    [Fact]
    public async Task Answers_are_cached_per_flavour_and_reused()
    {
        var handler = new RecordingHandler(body: Response);
        var cache = new InMemoryCache();
        var finder = NewFinder(handler, cache);

        await finder.FindAsync(Query(flavour: "Manufactured"), TestContext.Current.CancellationToken);
        var again = await finder.FindAsync(Query(flavour: "Manufactured"), TestContext.Current.CancellationToken);
        Assert.Equal(1, handler.CallCount);
        Assert.Equal(2, again.Stations.Count);

        // A different flavour is a different question and must not be answered from the first one.
        await finder.FindAsync(Query(flavour: "Raw"), TestContext.Current.CancellationToken);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task A_transport_failure_is_reported_and_never_cached()
    {
        var handler = new RecordingHandler(n => n == 1 ? (HttpStatusCode.InternalServerError, "") : (HttpStatusCode.OK, Response));
        var cache = new InMemoryCache();
        var finder = NewFinder(handler, cache);

        var failed = await finder.FindAsync(Query(), TestContext.Current.CancellationToken);
        Assert.False(failed.IsOk);
        Assert.Contains("500", failed.Error);
        Assert.Empty(failed.Stations);
        Assert.Equal(0, cache.Count);

        var retried = await finder.FindAsync(Query(), TestContext.Current.CancellationToken);
        Assert.True(retried.IsOk);
        Assert.Equal(2, retried.Stations.Count);
    }

    [Fact]
    public async Task No_rows_is_an_empty_success_not_a_failure()
    {
        var found = await NewFinder(new RecordingHandler(body: """{ "results": [] }""")).FindAsync(Query(), TestContext.Current.CancellationToken);

        Assert.True(found.IsOk);
        Assert.Empty(found.Stations);
    }

    [Fact]
    public async Task A_blank_reference_system_fails_without_a_request()
    {
        var handler = new RecordingHandler(body: Response);

        var found = await NewFinder(handler).FindAsync(new StationServiceQuery(StationServices.Default, "  "), TestContext.Current.CancellationToken);

        Assert.False(found.IsOk);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public void Catalogue_ids_are_unique_and_flavoured_services_name_their_field()
    {
        Assert.Equal(StationServices.All.Count, StationServices.All.Select(s => s.Id).Distinct().Count());
        Assert.All(StationServices.All.Where(s => s.HasFlavours), s => Assert.False(string.IsNullOrWhiteSpace(s.SubtypeField)));
        Assert.Same(StationServices.All[0], StationServices.ById("MATERIAL-TRADER"));
    }

    [Fact]
    public async Task Sample_finder_returns_nearest_first_in_the_requested_flavour()
    {
        var finder = new SampleStationServiceFinder(new Random(3));
        var query = new StationServiceQuery(StationServices.Default, "Sol", "Encoded", RequireLargePad: true);

        for (var i = 0; i < 20; i++)
        {
            var found = await finder.FindAsync(query, TestContext.Current.CancellationToken);
            Assert.True(found.IsOk);
            Assert.All(found.Stations, s => Assert.Equal("Encoded", s.Flavour));
            Assert.All(found.Stations, s => Assert.True(s.HasLargePad));
            Assert.Equal(found.Stations.OrderBy(s => s.DistanceLy).Select(s => s.DistanceLy), found.Stations.Select(s => s.DistanceLy));
        }
    }

    private sealed class InMemoryCache : IResponseCache
    {
        private readonly Dictionary<string, string> _store = new();
        public int Count => _store.Count;
        public string? Get(string key) => _store.TryGetValue(key, out var v) ? v : null;
        public void Put(string key, string body) => _store[key] = body;
    }
}
