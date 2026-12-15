namespace EDNexus.Core.Overlay.Widgets;

/// <summary>
/// Stand-in content shown while the commander arranges the widgets, so each one is visible at its real size
/// even when the game is not reporting anything for it (not on a planet, say).
/// </summary>
public static class OverlayWidgetSamples
{
    /// <summary>Sample content for a widget id, or null for one this build does not know.</summary>
    public static OverlayWidgetState? For(string id) => id switch
    {
        OverlayWidgetCatalog.CompassId => new CompassWidgetState(
            Heading: 20,
            Markers:
            [
                new CompassMarker(48, "Target", 1250, CompassMarkerKind.Target),
                new CompassMarker(355, "", 180, CompassMarkerKind.Sample),
                new CompassMarker(200, "Site", 4300, CompassMarkerKind.PointOfInterest),
            ]),
        OverlayWidgetCatalog.SamplingRadarId => new SamplingRadarWidgetState(
            Heading: 20,
            RequiredMeters: 150,
            Samples:
            [
                new RadarSample(200, 95, 1, false),
                new RadarSample(120, 240, 2, true),
            ],
            Clear: false,
            Caption: "Move 55 m · nearest 95 of 150 m"),
        _ => null,
    };
}
