using EDNexus.Core.Overlay.Widgets;
using Xunit;

namespace EDNexus.Tests.Overlay;

public class CompassStripTests
{
    [Fact]
    public void Heading_is_at_the_centre_of_the_strip()
    {
        var ticks = CompassStrip.Ticks(heading: 90, width: 240, fieldOfView: 120);

        var east = Assert.Single(ticks, t => t.Degrees == 90);
        Assert.Equal(120, east.X, 6);
        Assert.Equal(CompassTickKind.Cardinal, east.Kind);
        Assert.Equal("E", east.Label);
    }

    [Fact]
    public void Ticks_wrap_through_north()
    {
        var ticks = CompassStrip.Ticks(heading: 5, width: 120, fieldOfView: 60);

        // 335..35 in 5° steps: wraps through 360.
        Assert.Equal(335, ticks[0].Degrees);
        Assert.Equal(35, ticks[^1].Degrees);
        var north = Assert.Single(ticks, t => t.Degrees == 0);
        Assert.Equal("N", north.Label);
        Assert.Equal(50, north.X, 6);   // 5° left of centre at 2 px/°.
        Assert.All(ticks, t => Assert.InRange(t.X, 0, 120));
    }

    [Fact]
    public void Tick_kinds_follow_5_15_45()
    {
        // A full circle has 0° at both ends, so keep the first of each.
        var ticks = CompassStrip.Ticks(heading: 180, width: 360, fieldOfView: 360).DistinctBy(t => t.Degrees).ToDictionary(t => t.Degrees);

        Assert.Equal(CompassTickKind.Minor, ticks[5].Kind);
        Assert.Null(ticks[5].Label);
        Assert.Equal(CompassTickKind.Major, ticks[30].Kind);
        Assert.Equal("30", ticks[30].Label);
        Assert.Equal(CompassTickKind.Cardinal, ticks[225].Kind);
        Assert.Equal("SW", ticks[225].Label);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    [InlineData(double.NaN)]
    public void A_strip_with_no_width_has_no_ticks(double width)
        => Assert.Empty(CompassStrip.Ticks(0, width));

    [Fact]
    public void Markers_in_view_sit_at_their_relative_bearing()
    {
        var marker = new CompassMarker(30, "T", 100, CompassMarkerKind.Target);

        var placed = Assert.Single(CompassStrip.Place(heading: 10, width: 240, [marker], fieldOfView: 120));

        Assert.Equal(0, placed.Offscreen);
        Assert.Equal(120 + 20 * 2, placed.X, 6);
    }

    [Fact]
    public void Markers_behind_are_pinned_to_the_shorter_way_round()
    {
        var right = new CompassMarker(100, "", null, CompassMarkerKind.Target);   // 100° right of north
        var left = new CompassMarker(250, "", null, CompassMarkerKind.Sample);    // 110° left of north

        var placed = CompassStrip.Place(heading: 0, width: 240, [right, left], fieldOfView: 120);

        Assert.Equal((1, 240.0), (placed[0].Offscreen, placed[0].X));
        Assert.Equal((-1, 0.0), (placed[1].Offscreen, placed[1].X));
    }

    [Fact]
    public void A_marker_with_a_bad_bearing_is_skipped()
        => Assert.Empty(CompassStrip.Place(0, 100, [new CompassMarker(double.NaN, "", null, CompassMarkerKind.Target)]));

    [Theory]
    [InlineData(0, "000")]
    [InlineData(7.4, "007")]
    [InlineData(359.6, "000")]
    [InlineData(-90, "270")]
    public void Heading_readout_is_three_digits(double heading, string expected)
        => Assert.Equal(expected, CompassStrip.FormatHeading(heading));

    [Theory]
    [InlineData(0, "0 m")]
    [InlineData(849.6, "850 m")]
    [InlineData(12_400, "12.4 km")]
    [InlineData(1_204_000, "1,204 km")]
    public void Distances_are_short(double meters, string expected)
        => Assert.Equal(expected, CompassStrip.FormatDistance(meters));

    [Theory]
    [InlineData(100, 70)]    // clear on the left: centred
    [InlineData(260, 230)]   // clear on the right: centred
    [InlineData(180, 204)]   // dead ahead: beside the readout
    [InlineData(195, 204)]
    [InlineData(170, 96)]    // a little to the left: on that side
    public void Marker_label_never_runs_under_the_readout(double markerX, double expectedLeft)
        => Assert.Equal(expectedLeft, CompassStrip.LabelLeft(markerX, 60, 160, 200));
}
