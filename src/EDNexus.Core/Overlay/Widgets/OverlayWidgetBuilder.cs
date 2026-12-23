using EDNexus.Core.Exobio;
using EDNexus.Core.State;
using EDNexus.Core.Surface;

namespace EDNexus.Core.Overlay.Widgets;

/// <summary>
/// Pure function that turns live state into an <see cref="OverlayWidgetFrame"/>, the drawable-widget
/// counterpart of <see cref="OverlayContentBuilder"/>. Free of UI and platform code so tests and the
/// Windows overlay drive it the same way.
/// </summary>
public static class OverlayWidgetBuilder
{
    /// <param name="state">The live commander state (never mutated).</param>
    /// <param name="compassMarkers">
    /// Markers other features contribute to the compass (sample sites, a coordinate target). Bearings are
    /// recomputed by the caller from the current position each tick; null or empty for none.
    /// </param>
    /// <param name="sampling">
    /// The exobiology sampling guide for the run in progress (<see cref="SampleSiteTracker.Guide"/>), or null.
    /// It drives the sampling radar and adds a compass marker for each earlier sample.
    /// </param>
    public static OverlayWidgetFrame Build(
        CommanderState state,
        IReadOnlyList<CompassMarker>? compassMarkers = null,
        SamplingGuide? sampling = null)
    {
        var markers = new List<CompassMarker>();
        if (compassMarkers is not null) markers.AddRange(compassMarkers);
        markers.AddRange(SampleMarkers(sampling));

        var states = new List<OverlayWidgetState>(2);
        if (Compass(state, markers) is { } compass) states.Add(compass);
        if (SamplingRadarWidgetState.From(sampling, state.Position) is { } radar) states.Add(radar);
        return states.Count == 0 ? OverlayWidgetFrame.Empty : new OverlayWidgetFrame(states);
    }

    /// <summary>The compass marker for the tracked ground target, or none when the commander is not on its body.</summary>
    public static IReadOnlyList<CompassMarker> TargetMarkers(GroundTargetFix? fix)
        => fix is null ? [] : [new CompassMarker(fix.Bearing, ShortLabel(fix.Target.Name), fix.DistanceMeters, CompassMarkerKind.Target)];

    private static string ShortLabel(string name) => name.Length <= 14 ? name : name[..13].TrimEnd() + "…";

    /// <summary>A compass marker per earlier sample ("S1", "S2"), coloured by whether it is still too close.</summary>
    private static IEnumerable<CompassMarker> SampleMarkers(SamplingGuide? guide)
    {
        if (guide is not { OnBody: true }) yield break;
        foreach (var s in guide.Samples)
            yield return new CompassMarker(s.Bearing, "S" + s.Site.Stage, s.DistanceMeters, CompassMarkerKind.Sample);
    }

    /// <summary>
    /// The compass needs a heading, which the game only reports alongside a surface position (near or on a
    /// body). Off a planet there is nothing to show, so the widget is hidden rather than frozen.
    /// </summary>
    private static CompassWidgetState? Compass(CommanderState state, IReadOnlyList<CompassMarker>? markers)
    {
        if (state.Position?.Heading is not double heading || !double.IsFinite(heading)) return null;

        // Status.json heading is whole degrees already; rounding keeps an idle snapshot identical tick to tick.
        IReadOnlyList<CompassMarker> rounded = markers is { Count: > 0 }
            ? markers.Select(m => m with
            {
                Bearing = Math.Round(m.Bearing, 1),
                DistanceMeters = m.DistanceMeters is double d ? Math.Round(d) : null,
            }).ToList()
            : [];

        return new CompassWidgetState(Math.Round(heading) % 360, rounded);
    }
}
