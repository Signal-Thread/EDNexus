using System.Globalization;
using System.Text;
using EDNexus.Core.Dev;
using EDNexus.Core.Journal;
using EDNexus.Core.SiteSurveys;
using EDNexus.Core.State;
using EDNexus.Core.Surface;

namespace EDNexus.Tests.SiteSurveys;

public sealed class SiteSurveyServiceTests : IDisposable
{
    private const double Radius = 1_500_000;
    private const string Body = "Synth Sys A 1";
    private readonly string _dir = Directory.CreateTempSubdirectory("ednexus-sitesurveys-").FullName;
    private readonly List<IDisposable> _open = [];

    public void Dispose()
    {
        foreach (var d in _open) d.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private sealed record Rig(JournalEventBus Bus, CommanderState State, SiteSurveyService Service)
    {
        public SiteSurvey Only => Assert.Single(Service.Sites);
    }

    private Rig New(bool saved = false, Func<bool>? suppressed = null)
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        var service = new SiteSurveyService(bus, state, saved ? new SiteSurveyStore(_dir) : null, suppressed, saveDelay: TimeSpan.FromHours(1));
        _open.Add(service);
        return new Rig(bus, state, service);
    }

    private static void Publish(Rig r, string json, bool historical = false)
    {
        Assert.True(JournalEntry.TryParse(json, historical, out var e));
        r.Bus.Publish(e);
    }

    private static void Approach(Rig r, string name = "$Ancient:#index=1;", string localised = "Guardian Ruins", string time = "2026-12-01T12:00:00Z", bool historical = false, string body = Body)
        => Publish(r, $$"""{ "timestamp":"{{time}}", "event":"ApproachSettlement", "Name":"{{name}}", "Name_Localised":"{{localised}}", "SystemAddress":42, "BodyID":3, "BodyName":"{{body}}", "Latitude":-12.5, "Longitude":40.25 }""", historical);

    /// <summary>Stand the commander a distance and bearing from the site.</summary>
    private static void Stand(Rig r, double metres = 0, double bearing = 0, string body = Body)
    {
        var (lat, lon) = GreatCircle.Destination(-12.5, 40.25, bearing, metres, Radius);
        Publish(r, string.Create(CultureInfo.InvariantCulture,
            $$"""{ "timestamp":"2026-12-01T12:01:00Z", "event":"Status", "Flags":2097152, "Flags2":17, "BodyName":"{{body}}", "PlanetRadius":{{Radius}}, "Latitude":{{lat}}, "Longitude":{{lon}}, "Heading":90 }"""));
    }

    private static Task<SiteImportResult> Import(Rig r, byte[] file) => r.Service.ImportAsync(new MemoryStream(file), TestContext.Current.CancellationToken);
    private static Task<SiteImportResult> Import(Rig r, string file) => Import(r, Encoding.UTF8.GetBytes(file));

    [Fact]
    public void An_approach_creates_a_record_and_a_second_one_reopens_it()
    {
        var r = New();
        Publish(r, """{ "timestamp":"2026-12-01T11:00:00Z", "event":"FSDJump", "StarSystem":"Synth Sys", "SystemAddress":42 }""");
        Approach(r);
        Stand(r, 50);
        Assert.Equal(SitePositionProblem.None, r.Service.AddPoint(r.Only.Id, SitePointKind.Obelisk));
        Approach(r, name: "$Ancient:#index=2;", localised: "Second ruins", time: "2026-12-01T13:00:00Z");
        var first = r.Service.Sites[0];
        Assert.Equal(r.Service.Sites[1].Id, r.Service.SelectedId);

        Approach(r, time: "2026-12-02T12:00:00Z");

        Assert.Equal(2, r.Service.Sites.Count);
        var again = r.Service.Sites[0];
        Assert.Equal(first.Id, r.Service.SelectedId);
        Assert.Equal((first.Id, "Guardian Ruins", "Synth Sys", Body), (again.Id, again.Name, again.System, again.Body));
        Assert.Single(again.Points);
        Assert.Equal(DateTimeOffset.Parse("2026-12-01T12:00:00Z", CultureInfo.InvariantCulture), again.FirstVisited);
        Assert.Equal(DateTimeOffset.Parse("2026-12-02T12:00:00Z", CultureInfo.InvariantCulture), again.LastVisited);
    }

    [Theory]
    [InlineData("""{ "event":"ApproachSettlement", "Name":"Fermi Horizons", "BodyName":"B", "Latitude":1, "Longitude":2 }""")]
    [InlineData("""{ "event":"ApproachSettlement", "Name":"$Ancient:#index=1;" }""")]
    [InlineData("""{ "event":"ApproachSettlement", "Name":"$Ancient:#index=1;", "BodyName":"B", "Latitude":91, "Longitude":2 }""")]
    [InlineData("""{ "event":"ApproachSettlement", "Name":5, "BodyName":[], "Latitude":"x" }""")]
    public void Other_settlements_and_unusable_events_are_ignored(string json)
    {
        var r = New();
        Publish(r, json);
        Assert.Empty(r.Service.Sites);
    }

    [Fact]
    public void Points_take_the_live_position_and_need_one_at_the_site()
    {
        var r = New();
        Approach(r);
        var id = r.Only.Id;
        Assert.Equal(SitePositionProblem.NoPosition, r.Service.AddPoint(id, SitePointKind.Item));
        Stand(r, 100, body: "Elsewhere 2");
        Assert.Equal(SitePositionProblem.OtherBody, r.Service.AddPoint(id, SitePointKind.Item));
        Stand(r, SiteRules.MaxDistanceMeters + 100);
        Assert.Equal(SitePositionProblem.TooFar, r.Service.AddPoint(id, SitePointKind.Item));
        Assert.Empty(r.Only.Points);

        Stand(r, 200, 90);
        Assert.Equal(SitePositionProblem.None, r.Service.AddPoint(id, SitePointKind.Item, " Relic\u202E\n ", "by the door"));

        var p = Assert.Single(r.Only.Points);
        Assert.Equal((SitePointKind.Item, "Relic", "by the door", false), (p.Kind, p.Name, p.Note, p.Imported));
        Assert.Equal(r.State.Position!.Latitude, p.Latitude);
        Assert.Equal(r.State.Position.Longitude, p.Longitude);
        Assert.Equal(Radius, r.Only.PlanetRadius);

        Assert.True(r.Service.RemovePoint(id, p.Id));
        Assert.False(r.Service.RemovePoint(id, p.Id));
        Assert.Empty(r.Only.Points);
    }

    [Fact]
    public void Surveys_survive_a_restart()
    {
        var r = New(saved: true);
        Approach(r);
        Stand(r, 200, 90);
        r.Service.AddPoint(r.Only.Id, SitePointKind.Hazard, "Sentinel");
        r.Service.SetNote(r.Only.Id, "Bring an SRV");
        r.Service.Dispose();
        Assert.False(r.Service.SaveFailed);

        var again = New(saved: true);
        Assert.Equal(r.Only.Points, again.Only.Points);
        Assert.Equal((r.Only.Id, "Bring an SRV", r.Only.Id), (again.Only.Id, again.Only.Note, again.Service.SelectedId));
    }

    [Fact]
    public void The_replay_records_a_missed_visit_but_does_not_bring_back_a_deleted_survey()
    {
        var r = New(saved: true);
        Approach(r, historical: true);
        Assert.True(r.Service.Remove(r.Only.Id));
        r.Service.Dispose();

        var again = New(saved: true);
        Approach(again, historical: true);
        Assert.Empty(again.Service.Sites);
        Approach(again, time: "2026-12-03T12:00:00Z", historical: true);
        Assert.Single(again.Service.Sites);
    }

    [Fact]
    public void Developer_mode_changes_are_not_saved_and_earlier_ones_are()
    {
        var dev = false;
        var r = New(saved: true, suppressed: () => dev);
        Approach(r);
        dev = true;
        Approach(r, name: "$Ancient:#index=9;", localised: "Made up", time: "2026-12-01T14:00:00Z");
        Assert.Equal(2, r.Service.Sites.Count);
        r.Service.Dispose();

        Assert.Equal("Guardian Ruins", New(saved: true).Only.Name);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{ "Version": 2, "Sites": [] }""")]
    public void A_file_that_cannot_be_used_is_kept_aside(string content)
    {
        File.WriteAllText(Path.Combine(_dir, "site-surveys.json"), content);
        var r = New(saved: true);
        Approach(r);
        r.Service.Flush();
        Assert.Equal(content, File.ReadAllText(Assert.Single(Directory.GetFiles(_dir, "*.corrupt-*"))));
        Assert.Single(New(saved: true).Service.Sites);
    }

    [Fact]
    public void Damaged_records_are_dropped_and_the_rest_kept()
    {
        File.WriteAllText(Path.Combine(_dir, "site-surveys.json"), """
            { "Version": 1, "Sites": [ null, { "Id": "x" },
              { "Id": "ok", "Kind": "Guardian", "Name": "Ruins", "Body": "B", "Latitude": 1, "Longitude": 2, "Note": null, "PlanetRadius": -4,
                "Points": [ null, { "Id": "p", "Kind": "Item", "Name": null, "Latitude": 1, "Longitude": 2 }, { "Id": "q", "Latitude": 999 } ] } ] }
            """);
        var site = New(saved: true).Only;
        Assert.Equal(("ok", "", null), (site.Id, site.Note, site.PlanetRadius));
        Assert.Equal("", Assert.Single(site.Points).Name);
    }

    [Fact]
    public async Task An_exported_survey_imports_elsewhere_and_a_later_visit_reopens_it()
    {
        var a = New();
        Approach(a);
        Stand(a, 200, 90);
        a.Service.AddPoint(a.Only.Id, SitePointKind.Obelisk, "Größe ✦", "lit");
        a.Service.SetNote(a.Only.Id, "line 1\nline 2");
        var file = SiteSurveyFile.Write(a.Only);
        Assert.DoesNotContain("2026-12-01T12:00:00", Encoding.UTF8.GetString(file));   // no visit dates

        var b = New();
        var result = await Import(b, file);

        Assert.Equal((SiteImportError.None, 1, 0), (result.Error, result.Added, result.Skipped));
        Assert.Equal(a.Only.Points[0] with { Imported = true }, Assert.Single(b.Only.Points));
        Assert.Equal(("line 1\nline 2", null), (b.Only.Note, b.Only.LastVisited));

        Approach(b, localised: "Guardianruinen");   // the symbol matches, whatever the game's language
        Assert.NotNull(b.Only.LastVisited);
        Assert.Single(b.Only.Points);
    }

    [Fact]
    public async Task Merging_adds_only_new_points_and_leaves_the_players_own_alone()
    {
        var a = New();
        Approach(a);
        Stand(a, 200, 90);
        a.Service.AddPoint(a.Only.Id, SitePointKind.Item, "Mine");
        a.Service.SetNote(a.Only.Id, "My note");
        var mine = a.Only.Points[0];

        var theirs = a.Only with
        {
            Note = "Their note",
            Points = [mine with { Name = "Overwritten", Latitude = -12.5001 }, mine with { Id = Guid.NewGuid().ToString("N"), Name = "New" }],
        };
        var result = await Import(a, SiteSurveyFile.Write(theirs));

        Assert.Equal((SiteImportError.None, 1, 1), (result.Error, result.Added, result.Skipped));
        Assert.Equal(mine, a.Only.Points[0]);
        Assert.Equal(("New", true), (a.Only.Points[1].Name, a.Only.Points[1].Imported));
        Assert.Equal("My note", a.Only.Note);
    }

    private const string Id1 = "0123456789abcdef0123456789abcdef";

    private static string FileWith(string site = "", string points = "", string head = "\"format\":\"ednexus-site-survey\",\"version\":1")
        => $$"""{ {{head}}, "site": { "kind":"Guardian","name":"Ruins","body":"B 1","latitude":1,"longitude":2,"planetRadius":1000000 {{site}} }, "points":[{{points}}] }""";

    private static string Point(string rest = "\"latitude\":1,\"longitude\":2", string id = Id1) => $$"""{ "id":"{{id}}","kind":"Item",{{rest}} }""";

    public static TheoryData<string, SiteImportError, int> BadFiles => new()
    {
        { "", SiteImportError.NotASurvey, 0 },
        { "null", SiteImportError.NotASurvey, 0 },
        { "[1,2]", SiteImportError.NotASurvey, 0 },
        { "MZ\0\0", SiteImportError.NotASurvey, 0 },
        { """{ "cards": [] }""", SiteImportError.NotASurvey, 0 },
        { new string('[', 5000), SiteImportError.NotASurvey, 0 },
        { FileWith(points: Point("\"latitude\":\"1\",\"longitude\":2")), SiteImportError.NotASurvey, 0 },
        { """{ "format":"ednexus-site-survey","version":2,"site":"moved" }""", SiteImportError.NewerVersion, 0 },
        { """{ "format":"ednexus-site-survey","version":1 }""", SiteImportError.BadSite, 0 },
        { FileWith(site: ",\"kind\":\"Moonbase\""), SiteImportError.UnknownSiteKind, 0 },
        { FileWith(site: ",\"kind\":\"0\""), SiteImportError.UnknownSiteKind, 0 },
        { FileWith(site: ",\"name\":\" \\u200b \""), SiteImportError.BadSite, 0 },
        { FileWith(site: ",\"latitude\":1e999"), SiteImportError.BadSite, 0 },
        { FileWith(site: ",\"planetRadius\":1"), SiteImportError.BadSite, 0 },
        { FileWith(site: ",\"note\":\"" + new string('n', SiteRules.MaxSiteNoteLength + 1) + "\""), SiteImportError.BadSite, 0 },
        { FileWith(points: "null"), SiteImportError.BadPoint, 1 },
        { FileWith(points: Point() + "," + Point()), SiteImportError.BadPoint, 2 },
        { FileWith(points: Point(id: "../../x")), SiteImportError.BadPoint, 1 },
        { FileWith(points: Point("\"latitude\":1")), SiteImportError.BadPoint, 1 },
        { FileWith(points: Point("\"latitude\":1,\"longitude\":181")), SiteImportError.BadPoint, 1 },
        { FileWith(points: Point("\"latitude\":1,\"longitude\":2,\"name\":\"" + new string('n', SiteRules.MaxNameLength + 1) + "\"")), SiteImportError.BadPoint, 1 },
        { FileWith(points: Point("\"latitude\":10,\"longitude\":2")), SiteImportError.PointTooFar, 1 },
        { FileWith(points: Point()).Replace(",\"planetRadius\":1000000", ""), SiteImportError.NoPlanetRadius, 0 },
        { FileWith(points: string.Join(",", Enumerable.Range(0, SiteRules.MaxPoints + 1).Select(_ => Point(id: Guid.NewGuid().ToString("N"))))), SiteImportError.TooManyPoints, 0 },
    };

    [Theory]
    [MemberData(nameof(BadFiles))]
    public async Task A_bad_file_is_refused_whole(string file, SiteImportError error, int point)
    {
        var r = New();
        var result = await Import(r, file);
        Assert.Equal((error, point), (result.Error, result.PointNumber));
        Assert.Empty(r.Service.Sites);
    }

    [Fact]
    public async Task A_good_minimal_file_imports_and_unknown_point_kinds_become_other()
    {
        var r = New();
        var file = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(FileWith(points: Point().Replace("Item", "FromTheFuture")))).ToArray();
        Assert.True((await Import(r, file)).IsOk);
        Assert.Equal(SitePointKind.Other, Assert.Single(r.Only.Points).Kind);
    }

    /// <summary>A stream that never ends, as a hostile or special file could be.</summary>
    private sealed class Endless : MemoryStream
    {
        public override long Length => 0;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => new(buffer.Length);
    }

    [Fact]
    public async Task Reading_stops_at_the_size_limit()
        => Assert.Equal(SiteImportError.TooLarge, (await New().Service.ImportAsync(new Endless(), TestContext.Current.CancellationToken)).Error);

    [Fact]
    public async Task The_largest_survey_this_app_can_hold_still_round_trips()
    {
        var site = new SiteSurvey
        {
            Id = "s", Name = new string('é', SiteRules.MaxNameLength), Body = "B", Note = new string('é', SiteRules.MaxSiteNoteLength), PlanetRadius = Radius,
            Points = Enumerable.Range(0, SiteRules.MaxPoints).Select(i => new SitePoint
            {
                Id = Guid.NewGuid().ToString("N"), Kind = SitePointKind.Obelisk, Latitude = 0.0123456789012345, Longitude = -0.0123456789012345,
                Name = new string('é', SiteRules.MaxNameLength), Note = new string('é', SiteRules.MaxPointNoteLength), Recorded = DateTimeOffset.UtcNow,
            }).ToList(),
        };
        var file = SiteSurveyFile.Write(site);
        Assert.InRange(file.Length, 1, SiteSurveyFile.MaxBytes);
        var r = New();
        Assert.Equal(SiteRules.MaxPoints, (await Import(r, file)).Added);

        // One more by hand, or by a merge, is refused.
        Assert.Equal(SitePositionProblem.Full, SiteRules.Check(r.Only, new SurfacePosition(0, 0, null, null, Radius, "B")));
        var more = await Import(r, SiteSurveyFile.Write(site with { Points = [site.Points[0] with { Id = Id1 }] }));
        Assert.Equal(SiteImportError.TooManyPoints, more.Error);
        Assert.Equal(SiteRules.MaxPoints, r.Only.Points.Count);
    }

    [Fact]
    public void The_map_is_north_up_in_metres_around_the_site()
    {
        var r = New();
        Approach(r);
        foreach (var bearing in new[] { 0, 90 })
        {
            Stand(r, 200, bearing);
            r.Service.AddPoint(r.Only.Id, SitePointKind.Item);
        }
        Stand(r, 100, 180);
        var map = SiteMap.For(r.Only, r.State.Position);

        Assert.Equal((0, 200), (Math.Round(map.Points[0].East), Math.Round(map.Points[0].North)));
        Assert.Equal((200, 0), (Math.Round(map.Points[1].East), Math.Round(map.Points[1].North)));
        Assert.Equal((0, -100, 90, false), (Math.Round(map.Commander!.East), Math.Round(map.Commander.North), map.Commander.Heading, map.Commander.Outside));
        Assert.Equal(300, map.RangeMeters);
        Assert.True(map.ScaleKnown);

        Stand(r, 5_000, 90);   // far off: pinned to the edge, not zoomed out to
        map = SiteMap.For(r.Only, r.State.Position);
        Assert.Equal((300, 300, true), (map.RangeMeters, Math.Round(map.Commander!.East), map.Commander.Outside));

        Stand(r, 100, body: "Elsewhere 2");
        Assert.Null(SiteMap.For(r.Only, r.State.Position).Commander);
    }

    [Fact]
    public void A_map_without_a_planet_radius_says_its_scale_is_unknown()
    {
        var map = SiteMap.For(new SiteSurvey { Body = "B", Points = [new SitePoint { Latitude = 0.01 }] }, null);
        Assert.False(map.ScaleKnown);
        Assert.True(map.Points[0].North > 0);
    }

    [Fact]
    public void The_developer_sample_reopens_one_site_with_a_usable_position()
    {
        var r = New();
        var dev = new DeveloperMode();
        for (var i = 1; i <= 3; i++)
        {
            dev.Randomize(r.Bus, new Random(i), "site-surveys");
            Assert.Equal(SitePositionProblem.None, r.Service.AddPoint(r.Only.Id, SitePointKind.Area));
        }
        Assert.Equal(3, r.Only.Points.DistinctBy(p => p.Latitude).Count());
    }
}
