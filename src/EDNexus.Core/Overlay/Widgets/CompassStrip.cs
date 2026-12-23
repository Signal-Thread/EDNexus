using EDNexus.Core.Surface;

namespace EDNexus.Core.Overlay.Widgets;

/// <summary>How prominent a compass tick is.</summary>
public enum CompassTickKind
{
    /// <summary>Every 5°: a short line, no label.</summary>
    Minor,

    /// <summary>Every 15°: a longer line with its degrees.</summary>
    Major,

    /// <summary>Every 45°: a long line with N, NE, E and so on.</summary>
    Cardinal,
}

/// <summary>One tick on the strip, at a horizontal position measured from its left edge.</summary>
/// <param name="X">Horizontal position from the strip's left edge, in the strip's units.</param>
/// <param name="Degrees">The bearing this tick marks, [0, 360).</param>
/// <param name="Kind">How prominent it is.</param>
/// <param name="Label">The text above it, or null for a minor tick.</param>
public readonly record struct CompassTick(double X, int Degrees, CompassTickKind Kind, string? Label);

/// <summary>Where a marker lands on the strip.</summary>
/// <param name="X">Horizontal position, clamped to the strip when the marker is outside the field of view.</param>
/// <param name="Marker">The marker placed.</param>
/// <param name="Offscreen">-1 when it is off the left edge, +1 off the right edge, 0 when it is in view.</param>
public readonly record struct PlacedCompassMarker(double X, CompassMarker Marker, int Offscreen);

/// <summary>
/// Layout of a horizontal heading strip: which ticks and markers fall where for a heading, a field of view
/// and a width. Pure maths, so the drawing code stays thin and this part is unit-tested.
/// </summary>
public static class CompassStrip
{
    /// <summary>How many degrees the strip spans edge to edge by default.</summary>
    public const double DefaultFieldOfView = 120;

    private static readonly string[] Cardinals = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"];

    /// <summary>The ticks visible across a strip <paramref name="width"/> wide, left to right.</summary>
    /// <param name="heading">The heading at the centre of the strip, degrees.</param>
    /// <param name="width">The strip's width, in any unit; positions come back in the same unit.</param>
    /// <param name="fieldOfView">Degrees spanned edge to edge, clamped to (0, 360].</param>
    public static IReadOnlyList<CompassTick> Ticks(double heading, double width, double fieldOfView = DefaultFieldOfView)
    {
        if (!(width > 0) || !double.IsFinite(heading)) return [];
        var fov = ClampFov(fieldOfView);
        var pxPerDegree = width / fov;
        var left = heading - fov / 2;

        var ticks = new List<CompassTick>();
        // First multiple of 5 at or right of the left edge, walking in whole degrees to avoid drift.
        var first = (int)Math.Ceiling(left / 5.0) * 5;
        for (var d = first; d <= left + fov + 1e-9; d += 5)
        {
            var x = (d - left) * pxPerDegree;
            var deg = (int)GreatCircle.NormalizeDegrees(d);
            ticks.Add(deg % 45 == 0
                ? new CompassTick(x, deg, CompassTickKind.Cardinal, Cardinals[deg / 45])
                : deg % 15 == 0
                    ? new CompassTick(x, deg, CompassTickKind.Major, deg.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    : new CompassTick(x, deg, CompassTickKind.Minor, null));
        }

        return ticks;
    }

    /// <summary>
    /// Where each marker lands. A marker outside the field of view is pinned to the nearer edge (the
    /// shorter way round), so the commander still sees which way to turn.
    /// </summary>
    public static IReadOnlyList<PlacedCompassMarker> Place(
        double heading, double width, IReadOnlyList<CompassMarker> markers, double fieldOfView = DefaultFieldOfView)
    {
        if (!(width > 0) || !double.IsFinite(heading) || markers.Count == 0) return [];
        var fov = ClampFov(fieldOfView);
        var pxPerDegree = width / fov;
        var placed = new List<PlacedCompassMarker>(markers.Count);

        foreach (var m in markers)
        {
            if (!double.IsFinite(m.Bearing)) continue;
            var relative = GreatCircle.RelativeBearing(m.Bearing, heading);   // (-180, 180], + is right
            var offscreen = relative < -fov / 2 ? -1 : relative > fov / 2 ? 1 : 0;
            var x = offscreen switch
            {
                -1 => 0,
                1 => width,
                _ => width / 2 + relative * pxPerDegree,
            };
            placed.Add(new PlacedCompassMarker(x, m, offscreen));
        }

        return placed;
    }

    /// <summary>
    /// Left edge of a label centred under its marker, moved beside the heading readout when it would run
    /// under it: that is exactly where the label of a target dead ahead falls.
    /// </summary>
    /// <param name="markerX">The marker's horizontal position.</param>
    /// <param name="labelWidth">The label's width.</param>
    /// <param name="readoutLeft">The readout box's left edge.</param>
    /// <param name="readoutRight">The readout box's right edge.</param>
    public static double LabelLeft(double markerX, double labelWidth, double readoutLeft, double readoutRight)
    {
        const double gap = 4;
        var left = markerX - labelWidth / 2;
        if (left + labelWidth <= readoutLeft - gap || left >= readoutRight + gap) return left;
        return markerX < (readoutLeft + readoutRight) / 2 ? readoutLeft - gap - labelWidth : readoutRight + gap;
    }

    /// <summary>A heading as the strip's centre readout shows it: whole degrees, 000–359.</summary>
    public static string FormatHeading(double heading)
        => ((int)Math.Round(GreatCircle.NormalizeDegrees(heading)) % 360).ToString("000", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A distance short enough for a marker label: "850 m", "12.4 km", "1,204 km".</summary>
    public static string FormatDistance(double meters)
    {
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        if (meters < 1000) return Math.Round(meters).ToString("0", ci) + " m";
        var km = meters / 1000;
        return km < 100 ? km.ToString("0.0", ci) + " km" : km.ToString("#,0", ci) + " km";
    }

    private static double ClampFov(double fov) => double.IsFinite(fov) && fov > 0 ? Math.Min(fov, 360) : DefaultFieldOfView;
}
