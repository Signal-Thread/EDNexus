using EDNexus.Core.Overlay.Widgets;
using EDNexus.Core.State;
using EDNexus.Core.Surface;
using Xunit;

namespace EDNexus.Tests.Overlay;

public class OverlayWidgetBuilderTests
{
    private static CommanderState At(double? heading)
        => new() { Position = new SurfacePosition(10, 20, 500, heading, 3_000_000, "Body A 1") };

    [Fact]
    public void No_position_means_no_compass()
    {
        var frame = OverlayWidgetBuilder.Build(new CommanderState());

        Assert.Null(frame.Get(OverlayWidgetCatalog.CompassId));
        Assert.Same(OverlayWidgetFrame.Empty, frame);
    }

    [Fact]
    public void A_position_without_a_heading_means_no_compass()
        => Assert.Null(OverlayWidgetBuilder.Build(At(null)).Get(OverlayWidgetCatalog.CompassId));

    [Fact]
    public void A_heading_shows_the_compass()
    {
        var compass = Assert.IsType<CompassWidgetState>(OverlayWidgetBuilder.Build(At(271)).Get(OverlayWidgetCatalog.CompassId));

        Assert.Equal(271, compass.Heading);
        Assert.Empty(compass.Markers);
    }

    [Fact]
    public void Markers_are_rounded_so_an_idle_snapshot_does_not_change()
    {
        var a = OverlayWidgetBuilder.Build(At(90), [new CompassMarker(45.0101, "T", 1234.4, CompassMarkerKind.Target)])
            .Get(OverlayWidgetCatalog.CompassId)!;
        var b = OverlayWidgetBuilder.Build(At(90), [new CompassMarker(45.0399, "T", 1233.6, CompassMarkerKind.Target)])
            .Get(OverlayWidgetCatalog.CompassId)!;

        Assert.True(a.SameAs(b));
    }

    [Fact]
    public void Same_as_compares_markers_by_value()
    {
        var a = new CompassWidgetState(10, [new CompassMarker(1, "x", 2, CompassMarkerKind.Sample)]);
        var b = new CompassWidgetState(10, [new CompassMarker(1, "x", 2, CompassMarkerKind.Sample)]);
        var c = new CompassWidgetState(11, [new CompassMarker(1, "x", 2, CompassMarkerKind.Sample)]);

        Assert.True(a.SameAs(b));
        Assert.False(a.SameAs(c));
        Assert.False(a.SameAs(null));
    }

    [Fact]
    public void Every_catalogued_widget_has_sample_content_for_arrange_mode()
        => Assert.All(OverlayWidgetCatalog.All, d => Assert.Equal(d.Id, OverlayWidgetSamples.For(d.Id)?.Id));

    [Fact]
    public void Catalog_ids_are_unique()
        => Assert.Equal(OverlayWidgetCatalog.All.Count, OverlayWidgetCatalog.All.Select(d => d.Id).Distinct().Count());
}
