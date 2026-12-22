using System.Globalization;
using EDNexus.Core.Colonisation;
using EDNexus.Core.Dev;
using EDNexus.Core.Exobio;
using SignalThread.Elite.Journal;
using EDNexus.Core.Overlay.Widgets;
using EDNexus.Core.Settings;
using EDNexus.Core.State;
using EDNexus.Core.Surface;
using EDNexus.Core.Voice;
using Xunit;

namespace EDNexus.Tests.Surface;

public sealed class GroundTargetTrackerTests : IDisposable
{
    private const string System = "Testia";
    private const string Body = "Testia 7 e";
    private const double Radius = 1_000_000;
    private const long HasLatLong = 1L << 21;

    private readonly string _dir = Directory.CreateTempSubdirectory("ednexus-targets-").FullName;
    private readonly JournalEventBus _bus = new();
    private readonly CommanderState _state = new() { StarSystem = System };
    private readonly List<string> _arrivals = [];

    public GroundTargetTrackerTests() => _ = new StateTracker(_bus, _state);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private GroundTargetTracker NewTracker(GroundTargetStore? store = null, Func<bool>? suppressed = null, Func<double>? radius = null)
    {
        var t = new GroundTargetTracker(_bus, _state, store, suppressed, radius);
        t.Arrived += target => _arrivals.Add(target.Name);
        return t;
    }

    private void Status(double lat, double lon, string body = Body, long flags = 1L << 26, long flags2 = 0, bool historical = false)
        => Publish(string.Create(CultureInfo.InvariantCulture,
            $$"""{ "timestamp":"2026-12-01T00:00:00Z", "event":"Status", "Flags":{{flags | HasLatLong}}, "Flags2":{{flags2}}, "Latitude":{{lat}}, "Longitude":{{lon}}, "Heading":0, "Altitude":0, "BodyName":"{{body}}", "PlanetRadius":{{Radius}} }"""), historical);

    private void Publish(string json, bool historical = false)
    {
        Assert.True(JournalEntry.TryParse(json, historical, out var e));
        _bus.Publish(e);
    }

    /// <summary>Stand this many metres east of (0, 0).</summary>
    private void Away(double metres, bool historical = false)
    {
        var (lat, lon) = GreatCircle.Destination(0, 0, 90, metres, Radius);
        Status(lat, lon, historical: historical);
    }

    [Fact]
    public void Typed_target_gives_the_position_models_bearing_and_distance()
    {
        var t = NewTracker();
        Assert.True(SurfaceCoordinates.TryParsePair("10.5 S, 20.25 E", out var lat, out var lon));
        Status(3, -4);

        var fix = t.Fix(t.Add("Wreck", lat, lon, Body)!)!;

        Assert.Equal(GreatCircle.Distance(3, -4, -10.5, 20.25, Radius), fix.DistanceMeters!.Value, 6);
        Assert.Equal(GreatCircle.InitialBearing(3, -4, -10.5, 20.25), fix.Bearing, 6);
        Assert.Equal(fix.Bearing, fix.RelativeBearing!.Value, 6);   // heading is 0 here
    }

    [Fact]
    public void Marked_position_is_found_again_from_elsewhere()
    {
        var t = NewTracker();
        Status(0, 0);
        var mark = t.MarkCurrentPosition()!;
        Away(750);

        Assert.Equal("Target 1", mark.Name);
        Assert.Equal((System, Body), (mark.StarSystem, mark.Body));
        var fix = t.Fix(mark)!;
        Assert.Equal(750, fix.DistanceMeters!.Value, 3);
        Assert.Equal(270, fix.Bearing, 3);
        Assert.Equal(-90, fix.RelativeBearing!.Value, 3);
    }

    [Fact]
    public void Marking_without_a_position_does_nothing()
        => Assert.Null(NewTracker().MarkCurrentPosition());

    [Theory]
    [InlineData(1L << 24, 0, FlightMode.NearSurface)]
    [InlineData(1L << 26, 0, FlightMode.Srv)]
    [InlineData(0, (1L << 0) | (1L << 4), FlightMode.OnFoot)]
    public void Works_in_ship_srv_and_on_foot(long flags, long flags2, FlightMode mode)
    {
        var t = NewTracker();
        var target = t.Add("Site", 0, 0, Body)!;
        Status(0, 0.001, flags: flags, flags2: flags2);

        Assert.Equal(mode, _state.Flight);
        Assert.NotNull(t.Fix(target));
        Assert.Equal(["Site"], _arrivals);
    }

    [Fact]
    public void Arrival_is_given_once_and_again_only_after_leaving()
    {
        var t = NewTracker();
        t.Add("Site", 0, 0, Body);
        Away(500);
        Assert.Empty(_arrivals);
        Away(101);
        Assert.Empty(_arrivals);
        Away(99);
        Away(20);
        Away(140);   // out of the radius, but not out of the re-arm margin
        Away(90);
        Publish("""{ "timestamp":"2026-12-01T00:00:00Z", "event":"Status", "Flags":16777216 }""");   // position lost
        Away(50);
        Assert.Single(_arrivals);

        Away(200);
        Away(50);
        Assert.Equal(2, _arrivals.Count);
    }

    [Fact]
    public void Picking_the_target_again_or_visiting_another_body_makes_the_cue_due_again()
    {
        var t = NewTracker();
        var site = t.Add("Site", 0, 0, Body)!;
        Away(50);
        t.Track(site.Id);
        Away(50);
        Assert.Equal(2, _arrivals.Count);

        Status(0, 0, body: "Testia 8");
        Assert.Equal(2, _arrivals.Count);
        Away(50);
        Assert.Equal(3, _arrivals.Count);
    }

    [Fact]
    public void Marking_gives_no_cue_until_the_commander_returns()
    {
        var t = NewTracker();
        Away(0);
        t.MarkCurrentPosition("Ship");
        Away(1);
        Assert.Empty(_arrivals);
        Away(400);
        Away(10);
        Assert.Equal(["Ship"], _arrivals);
    }

    [Fact]
    public void Marking_leaves_a_target_tracked_on_this_body_alone_but_replaces_one_elsewhere()
    {
        var t = NewTracker();
        var far = t.Add("Far", 5, 5, "Testia 8")!;
        Status(0, 0);
        var mark = t.MarkCurrentPosition()!;
        Assert.NotEqual(far.Id, mark.Id);
        Assert.Equal(mark.Id, t.Active!.Id);
        t.MarkCurrentPosition();
        Assert.Equal(mark.Id, t.Active!.Id);
        Assert.Equal(["Far", "Target 1", "Target 2"], t.Targets.Select(x => x.Name));
    }

    [Fact]
    public void Radius_is_read_live_replayed_status_and_untracked_targets_are_ignored()
    {
        double radius = 100;
        var t = NewTracker(radius: () => radius);
        t.Add("Site", 0, 0, Body);
        Away(50, historical: true);
        Away(400);
        Assert.Empty(_arrivals);
        radius = 500;
        Away(400);
        Assert.Single(_arrivals);

        t.Track(null);
        Away(5000);
        Away(0);
        Assert.Single(_arrivals);
    }

    [Fact]
    public void Same_body_name_in_another_system_is_a_different_body()
    {
        var t = NewTracker();
        Status(0, 0);
        var mark = t.MarkCurrentPosition()!;
        _state.StarSystem = "Elsewhere";
        Assert.Null(t.Fix(mark));
    }

    [Theory]
    [InlineData(91, 0, Body)]
    [InlineData(0, 181, Body)]
    [InlineData(double.NaN, 0, Body)]
    [InlineData(0, 0, " ")]
    public void Unusable_targets_are_refused(double lat, double lon, string body)
    {
        var t = NewTracker();
        Assert.Null(t.Add("x", lat, lon, body));
        var ok = t.Add("ok", 1, 1, Body)!;
        Assert.False(t.Edit(ok.Id, "x", lat, lon, body));
        Assert.Equal("ok", Assert.Single(t.Targets).Name);
    }

    [Fact]
    public void Edit_rearms_only_when_the_place_moves()
    {
        var t = NewTracker();
        var site = t.Add("Site", 0, 0, Body)!;
        Away(10);
        Assert.True(t.Edit(site.Id, "Renamed", 0, 0, Body));
        Away(11);
        Assert.Single(_arrivals);
        Assert.True(t.Edit(site.Id, "Renamed", 0, 0.0001, Body));
        Away(10);
        Assert.Equal(["Site", "Renamed"], _arrivals);
    }

    [Fact]
    public void Targets_the_tracked_one_and_the_given_cue_survive_a_restart()
    {
        var t = NewTracker(new GroundTargetStore(_dir));
        t.Add("Other body", -5, 6, "Testia 8");
        Status(0, 0);
        var site = t.Add("Site", 0, 0, Body)!;
        Away(20);
        Assert.Single(_arrivals);
        Assert.False(t.SaveFailed);

        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        var again = new GroundTargetTracker(bus, state, new GroundTargetStore(_dir));
        again.Arrived += x => _arrivals.Add(x.Name);
        Assert.Equal(["Testia 8", Body], again.Targets.Select(x => x.Body));
        Assert.Equal(site.Id, again.Active!.Id);
        Assert.Equal((-5, 6), (again.Targets[0].Latitude, again.Targets[0].Longitude));

        Assert.True(JournalEntry.TryParse($$"""{ "timestamp":"2026-12-01T00:00:00Z", "event":"Status", "Flags":{{HasLatLong}}, "Latitude":0, "Longitude":0, "BodyName":"{{Body}}", "PlanetRadius":1000000 }""", false, out var e));
        bus.Publish(e);
        Assert.Single(_arrivals);   // still standing there: not announced again

        again.Remove(site.Id);
        Assert.Null(again.Active);
        Assert.Single(new GroundTargetStore(_dir).Load().Targets);
    }

    [Fact]
    public void A_removed_target_can_be_put_back_in_place_until_the_list_changes()
    {
        var t = NewTracker(new GroundTargetStore(_dir));
        var first = t.Add("First", 1, 1, Body)!;
        t.Add("Second", 2, 2, Body);
        t.Track(first.Id);
        Assert.False(t.UndoRemove());

        t.Remove(first.Id);
        Assert.Equal(first, t.LastRemoved);
        Assert.True(t.UndoRemove());
        Assert.Equal(["First", "Second"], t.Targets.Select(x => x.Name));
        Assert.Equal(first.Id, t.Active!.Id);
        Assert.Equal(["First", "Second"], new GroundTargetStore(_dir).Load().Targets.Select(x => x.Name));
        Assert.False(t.UndoRemove());

        t.Remove(first.Id);
        t.Add("Third", 3, 3, Body);
        Assert.Null(t.LastRemoved);
        Assert.False(t.UndoRemove());
    }

    [Fact]
    public void Nothing_is_written_while_suppressed()
    {
        var store = new GroundTargetStore(_dir);
        NewTracker(store, suppressed: () => true).Add("x", 0, 0, Body);
        Assert.False(File.Exists(store.Path));
    }

    [Fact]
    public void Bad_entries_are_skipped_and_a_corrupt_file_is_set_aside()
    {
        var store = new GroundTargetStore(_dir);
        File.WriteAllText(store.Path, """{ "ActiveId":"gone", "Targets":[ null, {"Id":"a","Name":"ok","Body":"B","Latitude":1,"Longitude":2}, {"Id":"b","Name":"bad","Body":"B","Latitude":100}, {"Id":"c","Name":"no body"} ] }""");
        var t = NewTracker(store);
        Assert.Equal("ok", Assert.Single(t.Targets).Name);
        Assert.Null(t.Active);

        File.WriteAllText(store.Path, "{ nope");
        Assert.Empty(store.Load().Targets);
        Assert.Single(Directory.GetFiles(_dir, "*.corrupt-*"));
    }

    [Fact]
    public void A_file_from_a_newer_version_is_set_aside_not_rewritten()
    {
        var store = new GroundTargetStore(_dir);
        const string newer = """{ "Version":2, "Targets":[ {"Id":"a","Name":"ok","Body":"B","Latitude":1,"Longitude":2,"Added":"later"} ] }""";
        File.WriteAllText(store.Path, newer);

        var t = NewTracker(store);
        Assert.Empty(t.Targets);
        t.Add("mine", 0, 0, Body);

        Assert.Equal(newer, File.ReadAllText(Assert.Single(Directory.GetFiles(_dir, "*.corrupt-*"))));
        Assert.Equal("mine", Assert.Single(new GroundTargetStore(_dir).Load().Targets).Name);
    }

    [Fact]
    public void A_damaged_file_that_cannot_be_set_aside_is_never_overwritten()
    {
        var store = new GroundTargetStore(_dir, (_, _) => throw new IOException("in use"));
        File.WriteAllText(store.Path, "{ nope");

        var t = NewTracker(store);
        t.Add("mine", 0, 0, Body);

        Assert.True(t.SaveFailed);
        Assert.Equal("{ nope", File.ReadAllText(store.Path));
    }

    [Fact]
    public void Compass_gets_a_target_marker_with_distance()
    {
        var t = NewTracker();
        var target = t.Add("A rather long target name", 0, 0, Body)!;
        Away(750);
        var frame = OverlayWidgetBuilder.Build(_state, OverlayWidgetBuilder.TargetMarkers(t.Fix(target)));

        var marker = Assert.Single(((CompassWidgetState)frame.Get(OverlayWidgetCatalog.CompassId)!).Markers);
        Assert.Equal((270, 750, CompassMarkerKind.Target), (marker.Bearing, marker.DistanceMeters, marker.Kind));
        Assert.Equal("A rather long…", marker.Label);
        Assert.Empty(OverlayWidgetBuilder.TargetMarkers(null));
    }

    [Fact]
    public void Arrival_is_spoken_through_the_voice_callouts()
    {
        var voice = new VoiceCalloutTracker(_bus, _state, new ExobiologyTracker(_bus, _state), new ColonisationTracker(_bus, _state));
        var spoken = new List<VoiceCallout>();
        voice.CalloutRaised += spoken.Add;
        var t = NewTracker();
        voice.AttachGroundTargets(t);
        t.Add("Crash site", 0, 0, Body);
        Away(10);
        Away(9);
        Assert.Equal(new VoiceCallout(VoiceCalloutKind.GroundTargetReached, "Arrived at Crash site."), Assert.Single(spoken));
    }

    [Theory]
    [InlineData(1, GroundTargetSettings.MinArrivalRadius)]
    [InlineData(250, 250)]
    [InlineData(1_000_000, GroundTargetSettings.MaxArrivalRadius)]
    public void Radius_setting_stays_within_limits(int set, int expected)
        => Assert.Equal(expected, new GroundTargetSettings { ArrivalRadiusMetres = set }.ArrivalRadiusMetres);

    [Fact]
    public void Developer_sample_puts_the_commander_near_seeded_targets()
    {
        var t = NewTracker();
        for (var seed = 0; seed < 20; seed++)
        {
            new DeveloperMode().Randomize(_bus, new Random(seed), "ground-targets");
            GroundTargetsSampleSource.Seed(t, _state.Position);
            Assert.InRange(t.Fix(t.Active!)!.DistanceMeters!.Value, 30, 6600);
        }
        Assert.Equal(2, t.Targets.Count);
        Assert.NotEmpty(_arrivals);
    }
}
