using EDNexus.Core.Exobio;
using EDNexus.Core.Overlay.Widgets;
using EDNexus.Core.State;
using EDNexus.Core.Surface;
using Xunit;

namespace EDNexus.Tests.Overlay;

public class SamplingRadarTests
{
    private const string Body = "Testia 7 e";
    private static readonly DateTimeOffset T = new(2026, 12, 1, 1, 0, 0, TimeSpan.Zero);

    private static SamplingGuide Guide(double metersEast, int required = 150, double heading = 0)
    {
        var (lat, lon) = GreatCircle.Destination(0, 0, 90, metersEast, 1_000_000);
        var position = new SurfacePosition(lat, lon, 0, heading, 1_000_000, Body);
        var scan = new OrganicScan(new BodyKey(1, 2), Body, null, "Bacterium Aurasus", "Bacterium", 1, T, required, SpeciesKey: "b");
        return SamplingGuide.For(scan, [new SampleSite(1, 2, Body, "b", 1, 0, 0, T)], position);
    }

    [Fact]
    public void Projection_puts_a_sample_dead_ahead_above_the_centre()
    {
        var p = SamplingRadar.Project(new RadarSample(90, 50, 1, false), heading: 90, requiredMeters: 100, rangeMeters: 200, radius: 100);

        Assert.Equal(0, p.X, 6);
        Assert.Equal(-25, p.Y, 6);
        Assert.Equal(50, p.RingRadius, 6);
        Assert.False(p.Pinned);
    }

    [Fact]
    public void Projection_is_north_up_without_a_heading()
    {
        var p = SamplingRadar.Project(new RadarSample(90, 100, 1, null), heading: null, requiredMeters: 100, rangeMeters: 100, radius: 100);

        Assert.Equal(100, p.X, 6);
        Assert.Equal(0, p.Y, 6);
    }

    [Fact]
    public void Samples_beyond_range_are_pinned_to_the_edge()
    {
        var p = SamplingRadar.Project(new RadarSample(180, 5000, 1, true), heading: 0, requiredMeters: 100, rangeMeters: 400, radius: 100);

        Assert.True(p.Pinned);
        Assert.Equal(100, p.Y, 6);
    }

    [Fact]
    public void Range_shows_the_nearest_ring_within_limits()
    {
        var state = new SamplingRadarWidgetState(0, 100, [new RadarSample(0, 10, 1, false)], false, "");
        Assert.Equal(150, SamplingRadar.RangeMeters(state));   // floor: 1.5x required

        var far = state with { Samples = [new RadarSample(0, 1000, 1, true)] };
        Assert.Equal(400, SamplingRadar.RangeMeters(far));     // ceiling: 4x required
    }

    [Fact]
    public void Radar_comes_from_the_guide_with_its_state()
    {
        var radar = SamplingRadarWidgetState.From(Guide(100), null)!;

        Assert.False(radar.Clear);
        var s = Assert.Single(radar.Samples);
        Assert.Equal(100, s.DistanceMeters);
        Assert.Equal(270, s.Bearing);
        Assert.StartsWith("Move 50 m", radar.Caption);
    }

    [Fact]
    public void No_radar_without_a_minimum_distance()
        => Assert.Null(SamplingRadarWidgetState.From(Guide(100, required: 0), null));

    [Fact]
    public void Builder_adds_the_radar_and_a_compass_marker_per_sample()
    {
        var guide = Guide(100, heading: 0);
        var state = new CommanderState { Position = new SurfacePosition(0, 0, 0, 0, 1_000_000, Body) };

        var frame = OverlayWidgetBuilder.Build(state, sampling: guide);

        Assert.NotNull(frame.Get(OverlayWidgetCatalog.SamplingRadarId));
        var compass = Assert.IsType<CompassWidgetState>(frame.Get(OverlayWidgetCatalog.CompassId));
        var marker = Assert.Single(compass.Markers);
        Assert.Equal(CompassMarkerKind.Sample, marker.Kind);
        Assert.Equal("S1", marker.Label);
    }

    [Fact]
    public void Radar_state_compares_by_value()
    {
        var a = SamplingRadarWidgetState.From(Guide(100), null)!;
        var b = SamplingRadarWidgetState.From(Guide(100.2), null)!;

        Assert.True(a.SameAs(b));
    }
}
