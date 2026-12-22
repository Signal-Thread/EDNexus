using SignalThread.Elite.Journal;
using EDNexus.Core.Navigation;
using EDNexus.Core.Survey;

namespace EDNexus.Tests.Survey;

public sealed class RegionSurveyServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ednexus-survey-" + Guid.NewGuid().ToString("N"));

    public RegionSurveyServiceTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    // Five systems on the X axis at 0, 10, 20, 30, 40 ly.
    private static readonly RegionSystem[] Line = Enumerable.Range(0, 5)
        .Select(i => new RegionSystem(1000 + i, $"Line {i}", new SystemCoords(i * 10, 0, 0), i + 1))
        .ToArray();

    private sealed class StubSource(RegionListing listing) : IRegionSystemSource
    {
        public int Calls;
        public string SourceName => "Stub";

        public Task<RegionListing> ListAsync(SurveyRegion region, int maxSystems, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(listing);
        }
    }

    private static StubSource LineSource() => new(RegionListing.Ok(Line, new SystemCoords(20, 0, 0), false, "Stub"));

    private static void Publish(JournalEventBus bus, string json)
    {
        Assert.True(JournalEntry.TryParse(json, historical: false, out var e));
        bus.Publish(e);
    }

    private static string Jump(long address, string name, double x, string at = "2026-12-01T00:00:00Z")
        => $$"""{ "timestamp":"{{at}}", "event":"FSDJump", "StarSystem":"{{name}}", "SystemAddress":{{address}}, "StarPos":[{{x}},0,0] }""";

    private static string AllFound(long address, string name, string at = "2026-12-01T00:05:00Z")
        => $$"""{ "timestamp":"{{at}}", "event":"FSSAllBodiesFound", "SystemName":"{{name}}", "SystemAddress":{{address}}, "Count":3 }""";

    private static SurveyRegion Sphere => SurveyRegion.Sphere("Line 2", 25)!;

    [Fact]
    public async Task Jumps_and_scans_update_progress_and_the_next_system()
    {
        var bus = new JournalEventBus();
        using var service = new RegionSurveyService(bus, LineSource());
        var created = await service.CreateAsync(Sphere, SurveyGoal.Visit, "Test", TestContext.Current.CancellationToken);
        Assert.True(created.IsOk);
        var id = created.Survey!.Id;

        // Position unknown: distances from the centre (x = 20), so Line 2 is next.
        var s = service.Get(id)!;
        Assert.Equal((5, 0, 0, 5), (s.Total, s.Visited, s.Scanned, s.Remaining));
        Assert.True(s.DistancesFromCentre);
        Assert.Equal("Line 2", s.Next!.Name);

        Publish(bus, Jump(1000, "Line 0", 0));
        s = service.Get(id)!;
        Assert.Equal((1, 4), (s.Visited, s.Remaining));
        Assert.False(s.DistancesFromCentre);
        Assert.Equal("Line 1", s.Next!.Name);
        Assert.Equal(10, s.Next.DistanceLy, 6);

        Publish(bus, AllFound(1001, "Line 1"));   // a scan implies a visit
        s = service.Get(id)!;
        Assert.Equal((2, 1, 3), (s.Visited, s.Scanned, s.Remaining));
        Assert.Equal("Line 2", s.Next!.Name);
        Assert.Equal(20, s.Next.DistanceLy, 6);   // still measured from Line 0, where the commander is

        Assert.Equal(new[] { "Line 2", "Line 3", "Line 4" }, service.Remaining(id, 10).Select(t => t.Name));
        Assert.Equal(new[] { "Line 2", "Line 3" }, service.Tour(id, 2).Select(t => t.Name));

        // With the scan goal, visited-but-unscanned Line 0 counts as remaining again.
        Assert.True(service.SetGoal(id, SurveyGoal.Scan));
        s = service.Get(id)!;
        Assert.Equal(4, s.Remaining);
        Assert.Equal("Line 0", s.Next!.Name);
        Assert.Equal(0, s.Next.DistanceLy, 6);
    }

    [Fact]
    public async Task Events_without_an_address_match_by_name_and_unknown_systems_are_ignored()
    {
        var bus = new JournalEventBus();
        using var service = new RegionSurveyService(bus, LineSource());
        var id = (await service.CreateAsync(Sphere, SurveyGoal.Visit, ct: TestContext.Current.CancellationToken)).Survey!.Id;
        var version = service.Version;

        Publish(bus, """{ "timestamp":"2026-12-01T00:00:00Z", "event":"FSDJump", "StarSystem":"line 3" }""");
        Publish(bus, """{ "timestamp":"2026-12-01T00:00:00Z", "event":"FSDJump", "StarSystem":"Elsewhere", "SystemAddress":42, "StarPos":"bad" }""");
        Publish(bus, """{ "timestamp":"2026-12-01T00:00:00Z", "event":"FSSAllBodiesFound" }""");

        Assert.Equal(1, service.Get(id)!.Visited);
        Assert.True(service.Version > version);
        Assert.Null(service.Position);   // a malformed StarPos is not a position
    }

    [Fact]
    public async Task A_new_survey_starts_with_what_was_seen_since_start_up()
    {
        var bus = new JournalEventBus();
        using var service = new RegionSurveyService(bus, LineSource());
        Publish(bus, Jump(1003, "Line 3", 30));
        Publish(bus, AllFound(1003, "Line 3"));

        var s = (await service.CreateAsync(Sphere, SurveyGoal.Scan, ct: TestContext.Current.CancellationToken)).Survey!;
        Assert.Equal((1, 1, 4), (s.Visited, s.Scanned, s.Remaining));
        // From x = 30 the unscanned Line 2 and Line 4 are both 10 ly away; a tie keeps the earlier one.
        Assert.Equal("Line 2", s.Next!.Name);
        Assert.Equal(10, s.Next.DistanceLy, 6);
    }

    [Fact]
    public async Task A_new_survey_is_filled_from_the_journals_on_disk()
    {
        var journals = Path.Combine(_dir, "journals");
        Directory.CreateDirectory(journals);
        File.WriteAllLines(Path.Combine(journals, "Journal.2026-11-01T000000.01.log"), new[]
        {
            """{ "timestamp":"2026-11-01T00:00:00Z", "event":"Fileheader", "part":1 }""",
            Jump(1004, "Line 4", 40, "2026-11-01T00:01:00Z"),
            AllFound(1004, "Line 4", "2026-11-01T00:02:00Z"),
            "not json at all",
            """{ "timestamp":"2026-11-01T00:03:00Z", "event":"Location", "StarSystem":"Line 1", "SystemAddress":1001 }""",
        });

        var bus = new JournalEventBus();
        using var service = new RegionSurveyService(bus, LineSource(), journalDirectory: journals);
        var id = (await service.CreateAsync(Sphere, SurveyGoal.Visit, ct: TestContext.Current.CancellationToken)).Survey!.Id;
        await service.WhenHistorySweptAsync();

        var s = service.Get(id)!;
        Assert.Equal((2, 1), (s.Visited, s.Scanned));
        Assert.Equal(3, service.Remaining(id, 10).Count);
        var line4 = service.Export().Surveys![0]!.Systems!.Single(x => x!.Address == 1004)!;
        Assert.Equal(DateTimeOffset.Parse("2026-11-01T00:01:00Z"), line4.Visited);   // the journal's own time
        Assert.Equal(DateTimeOffset.Parse("2026-11-01T00:02:00Z"), line4.Scanned);
    }

    [Fact]
    public async Task Failures_are_reported_and_add_nothing()
    {
        var bus = new JournalEventBus();
        using (var none = new RegionSurveyService(bus))
            Assert.Equal(SurveyCreateError.NoSource, (await none.CreateAsync(Sphere, SurveyGoal.Visit, ct: TestContext.Current.CancellationToken)).Error);

        using var failing = new RegionSurveyService(bus, new StubSource(RegionListing.Failure("HTTP 400: Invalid request")));
        var r = await failing.CreateAsync(Sphere, SurveyGoal.Visit, ct: TestContext.Current.CancellationToken);
        Assert.Equal((SurveyCreateError.ListingFailed, "HTTP 400: Invalid request"), (r.Error, r.Detail));

        using var empty = new RegionSurveyService(bus, new StubSource(RegionListing.Ok(Array.Empty<RegionSystem>(), null, false, "Stub")));
        Assert.Equal(SurveyCreateError.NoSystems, (await empty.CreateAsync(Sphere, SurveyGoal.Visit, ct: TestContext.Current.CancellationToken)).Error);
        Assert.Empty(empty.Surveys);
    }

    [Fact]
    public async Task Surveys_and_progress_persist_and_can_be_removed()
    {
        var store = new RegionSurveyStore(_dir);
        string id;
        var bus = new JournalEventBus();
        using (var service = new RegionSurveyService(bus, LineSource(), store, saveDelay: TimeSpan.FromHours(1)))
        {
            id = (await service.CreateAsync(Sphere, SurveyGoal.Scan, "Keep me", TestContext.Current.CancellationToken)).Survey!.Id;
            Publish(bus, Jump(1002, "Line 2", 20));
            Publish(bus, AllFound(1002, "Line 2"));
        }   // Dispose flushes the pending save

        Assert.True(File.Exists(store.Path));
        using (var reloaded = new RegionSurveyService(new JournalEventBus(), LineSource(), store, saveDelay: TimeSpan.FromHours(1)))
        {
            var s = Assert.Single(reloaded.Surveys);
            Assert.Equal((id, "Keep me", SurveyGoal.Scan), (s.Id, s.Label, s.Goal));
            Assert.Equal((5, 1, 1, 4), (s.Total, s.Visited, s.Scanned, s.Remaining));
            Assert.Equal(id, reloaded.SelectedId);
            Assert.Equal(20, reloaded.Export().Surveys![0]!.CentreX);

            Assert.True(reloaded.Remove(id));
            Assert.False(reloaded.Remove(id));
            Assert.Null(reloaded.SelectedId);
            reloaded.Flush();
        }

        using var again = new RegionSurveyService(new JournalEventBus(), null, store);
        Assert.Empty(again.Surveys);
    }

    [Fact]
    public async Task Nothing_is_saved_while_suppressed()
    {
        var store = new RegionSurveyStore(_dir);
        using (var service = new RegionSurveyService(new JournalEventBus(), LineSource(), store, suppressed: () => true))
        {
            await service.CreateAsync(Sphere, SurveyGoal.Visit, ct: TestContext.Current.CancellationToken);
            service.Flush();
        }
        Assert.False(File.Exists(store.Path));
    }

    [Fact]
    public void Unusable_records_are_dropped_and_a_corrupt_file_is_moved_aside()
    {
        var store = new RegionSurveyStore(_dir);
        File.WriteAllText(store.Path, """
        { "Version": 1, "SelectedId": "nope", "Surveys": [
            null,
            { "Id": "a", "Kind": "Sphere", "Centre": "Sol", "RadiusLy": -1, "Systems": [ { "a": 1, "n": "Sol" } ] },
            { "Id": "b", "Kind": "Boxel", "Centre": "not a boxel", "Systems": [ { "a": 1, "n": "Sol" } ] },
            { "Id": "c", "Kind": "Sphere", "Centre": "Sol", "RadiusLy": 10, "Goal": "Scan",
              "Systems": [ null, { "a": 0, "n": "Zero" }, { "a": 5, "n": "" }, { "a": 7, "n": "Ok", "x": 1, "y": 2, "z": 3, "v": "2026-01-01T00:00:00Z" } ] },
            { "Id": "c", "Kind": "Sphere", "Centre": "Dup", "RadiusLy": 10, "Systems": [ { "a": 8, "n": "Dup" } ] }
        ] }
        """);

        using (var service = new RegionSurveyService(new JournalEventBus(), null, store))
        {
            var s = Assert.Single(service.Surveys);
            Assert.Equal(("c", 1, 1, 0, 1), (s.Id, s.Total, s.Visited, s.Scanned, s.Remaining));
            Assert.Equal("c", service.SelectedId);
        }

        File.WriteAllText(store.Path, "{ this is not json");
        Assert.Empty(store.Load().Surveys ?? []);
        Assert.False(File.Exists(store.Path));
        Assert.Single(Directory.GetFiles(_dir, "surveys.json.corrupt-*"));
    }
}
