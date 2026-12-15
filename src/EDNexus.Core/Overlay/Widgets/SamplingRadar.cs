using EDNexus.Core.Exobio;
using EDNexus.Core.Surface;

namespace EDNexus.Core.Overlay.Widgets;

/// <summary>One earlier sample on the radar.</summary>
/// <param name="Bearing">True bearing from the commander, degrees.</param>
/// <param name="DistanceMeters">Distance in metres.</param>
/// <param name="Stage">1 or 2: which sample of the three it was.</param>
/// <param name="Clear">Whether the commander is outside its exclusion ring; null when unknown.</param>
public sealed record RadarSample(double Bearing, double DistanceMeters, int Stage, bool? Clear);

/// <summary>
/// The sampling radar's content: a top-down view centred on the commander, heading up, with a ring of
/// the genus's minimum distance around each earlier sample of the species in progress.
/// </summary>
/// <param name="Heading">The commander's heading, degrees; null draws north-up.</param>
/// <param name="RequiredMeters">The minimum distance between samples, metres.</param>
/// <param name="Samples">Earlier samples with known distances.</param>
/// <param name="Clear">Whether every earlier sample is far enough away; null when unknown.</param>
/// <param name="Caption">The guide's one-line summary, drawn under the radar.</param>
public sealed record SamplingRadarWidgetState(
    double? Heading,
    int RequiredMeters,
    IReadOnlyList<RadarSample> Samples,
    bool? Clear,
    string Caption) : OverlayWidgetState(OverlayWidgetCatalog.SamplingRadarId)
{
    /// <inheritdoc />
    public override bool SameAs(OverlayWidgetState? other)
        => other is SamplingRadarWidgetState r
            && Heading == r.Heading
            && RequiredMeters == r.RequiredMeters
            && Clear == r.Clear
            && Caption == r.Caption
            && Samples.SequenceEqual(r.Samples);

    /// <summary>
    /// The radar for a sampling guide, or null when there is nothing to draw: no run in progress, off its
    /// body, no recorded positions, or no minimum distance for the genus.
    /// </summary>
    public static SamplingRadarWidgetState? From(SamplingGuide? guide, SurfacePosition? position)
    {
        if (guide is not { OnBody: true, RequiredMeters: > 0 } || guide.Samples.Count == 0) return null;
        var samples = guide.Samples
            .Where(s => s.DistanceMeters is not null)
            .Select(s => new RadarSample(Math.Round(s.Bearing), Math.Round(s.DistanceMeters!.Value), s.Site.Stage, s.Clear))
            .ToList();
        if (samples.Count == 0) return null;

        var heading = position?.Heading is double h ? Math.Round(h) % 360 : (double?)null;
        return new SamplingRadarWidgetState(heading, guide.RequiredMeters, samples, guide.Clear, guide.Summary);
    }
}

/// <summary>Where a sample lands on the radar.</summary>
/// <param name="X">Offset right of the centre, in the radar's units.</param>
/// <param name="Y">Offset down from the centre, in the radar's units.</param>
/// <param name="RingRadius">The sample's exclusion ring radius, in the radar's units.</param>
/// <param name="Pinned">True when the sample is beyond the radar's range and pinned to its edge.</param>
public readonly record struct RadarPoint(double X, double Y, double RingRadius, bool Pinned);

/// <summary>
/// Radar maths: a flat top-down projection centred on the commander. Fine at sampling distances (a few
/// hundred metres), where the planet's curvature does not matter.
/// </summary>
public static class SamplingRadar
{
    /// <summary>
    /// The metres from the centre to the radar's edge: enough to show the nearest sample's whole ring,
    /// from 1.5× to 4× the required distance.
    /// </summary>
    public static double RangeMeters(SamplingRadarWidgetState state)
    {
        var required = Math.Max(1, state.RequiredMeters);
        var nearest = state.Samples.Count == 0 ? 0 : state.Samples.Min(s => s.DistanceMeters);
        return Math.Clamp(nearest + required * 1.1, required * 1.5, required * 4);
    }

    /// <summary>Project one sample onto a radar of <paramref name="radius"/> units for a range in metres.</summary>
    /// <param name="heading">Up on the radar; null for north-up.</param>
    public static RadarPoint Project(RadarSample sample, double? heading, double requiredMeters, double rangeMeters, double radius)
    {
        var scale = radius / Math.Max(1, rangeMeters);
        var angle = (heading is double h ? GreatCircle.RelativeBearing(sample.Bearing, h) : sample.Bearing) * Math.PI / 180;
        var d = sample.DistanceMeters * scale;
        var pinned = d > radius;
        if (pinned) d = radius;
        return new RadarPoint(Math.Sin(angle) * d, -Math.Cos(angle) * d, requiredMeters * scale, pinned);
    }
}
