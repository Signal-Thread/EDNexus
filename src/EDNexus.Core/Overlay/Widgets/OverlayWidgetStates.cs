namespace EDNexus.Core.Overlay.Widgets;

/// <summary>What a compass marker points at, so the widget can draw each kind in its own style.</summary>
public enum CompassMarkerKind
{
    /// <summary>A target the commander set, such as a pair of coordinates.</summary>
    Target,

    /// <summary>An earlier organic sample the commander must keep clear of.</summary>
    Sample,

    /// <summary>A known point of interest on the body.</summary>
    PointOfInterest,
}

/// <summary>One thing on the compass strip: a direction, a short label and, when known, how far away it is.</summary>
/// <param name="Bearing">True bearing from the commander to the marker, degrees [0, 360).</param>
/// <param name="Label">A short label (a few characters show best), or empty.</param>
/// <param name="DistanceMeters">Great-circle distance in metres, or null when the planet radius is unknown.</param>
/// <param name="Kind">What the marker is, for its style.</param>
public sealed record CompassMarker(double Bearing, string Label, double? DistanceMeters, CompassMarkerKind Kind);

/// <summary>
/// One widget's content for a tick. Widgets are drawn from these snapshots only, so the platform window
/// never reads engine state itself and an unchanged snapshot can be skipped without a redraw.
/// </summary>
/// <param name="Id">The <see cref="OverlayWidgetDescriptor.Id"/> this snapshot is for.</param>
public abstract record OverlayWidgetState(string Id)
{
    /// <summary>Whether <paramref name="other"/> would draw exactly the same, with lists compared by value.</summary>
    public abstract bool SameAs(OverlayWidgetState? other);
}

/// <summary>The compass strip's content: the commander's heading and the markers to place on it.</summary>
/// <param name="Heading">Compass heading in degrees [0, 360), rounded to the degree the strip can show.</param>
/// <param name="Markers">Markers to place, in drawing order. Empty when nothing is targeted.</param>
public sealed record CompassWidgetState(double Heading, IReadOnlyList<CompassMarker> Markers)
    : OverlayWidgetState(OverlayWidgetCatalog.CompassId)
{
    /// <inheritdoc />
    public override bool SameAs(OverlayWidgetState? other)
        => other is CompassWidgetState c
            && Heading.Equals(c.Heading)
            && Markers.SequenceEqual(c.Markers);
}

/// <summary>
/// Every widget's content for one tick. A widget with no entry has nothing to show (the commander is not
/// on a planet, say) and its window is hidden.
/// </summary>
public sealed class OverlayWidgetFrame
{
    private readonly Dictionary<string, OverlayWidgetState> _states;

    /// <summary>Build a frame from the widgets that have something to show.</summary>
    public OverlayWidgetFrame(IEnumerable<OverlayWidgetState> states)
    {
        _states = new Dictionary<string, OverlayWidgetState>(StringComparer.Ordinal);
        foreach (var s in states) _states[s.Id] = s;
    }

    /// <summary>A frame in which no widget has anything to show.</summary>
    public static OverlayWidgetFrame Empty { get; } = new([]);

    /// <summary>The widgets that have something to show, by id.</summary>
    public IReadOnlyDictionary<string, OverlayWidgetState> States => _states;

    /// <summary>The content for one widget, or null when it has nothing to show.</summary>
    public OverlayWidgetState? Get(string id) => _states.GetValueOrDefault(id);
}
