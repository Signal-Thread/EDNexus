using EDNexus.Core.Surface;

namespace EDNexus.Core.Exobio;

/// <summary>How far the commander is from one earlier sample.</summary>
/// <param name="Site">The earlier sample.</param>
/// <param name="DistanceMeters">Great-circle distance in metres, or null when the planet radius is unknown.</param>
/// <param name="Bearing">True bearing from the commander to the sample, degrees [0, 360).</param>
/// <param name="Clear">Whether the commander is far enough from it; null when either distance is unknown.</param>
public sealed record SampleDistance(SampleSite Site, double? DistanceMeters, double Bearing, bool? Clear);

/// <summary>
/// The answer to "can I take the next sample here?": the distance to every earlier sample of the species
/// in progress, the nearest, and whether all of them are far enough away.
/// </summary>
/// <param name="Scan">The run in progress.</param>
/// <param name="RequiredMeters">The genus's minimum distance between samples, from the bundled data; 0 when unknown.</param>
/// <param name="Samples">Each earlier sample with its distance and bearing, oldest first. Empty off the body.</param>
/// <param name="OnBody">Whether the live position is on the run's body (no distances otherwise).</param>
public sealed record SamplingGuide(
    OrganicScan Scan,
    int RequiredMeters,
    IReadOnlyList<SampleDistance> Samples,
    bool OnBody)
{
    /// <summary>The nearest earlier sample's distance in metres, or null when none is known.</summary>
    public double? NearestMeters => Samples.Select(s => s.DistanceMeters).Where(d => d is not null).Min();

    /// <summary>
    /// True when every earlier sample is at least <see cref="RequiredMeters"/> away, false when one is
    /// closer, null when that cannot be told (no positions recorded, no radius, or the distance unknown).
    /// </summary>
    public bool? Clear
    {
        get
        {
            if (!OnBody || RequiredMeters <= 0 || Samples.Count == 0) return null;
            if (Samples.Any(s => s.Clear == false)) return false;
            return Samples.All(s => s.Clear == true) ? true : null;
        }
    }

    /// <summary>Metres still to walk before the nearest sample is far enough away; 0 when clear, null when unknown.</summary>
    public double? RemainingMeters => Clear is null || NearestMeters is not double nearest
        ? null
        : Math.Max(0, RequiredMeters - nearest);

    /// <summary>One line for the card and overlay, e.g. "Clear to sample · nearest 212 m" or "Move 38 m · nearest 112 of 150 m".</summary>
    public string Summary
    {
        get
        {
            var progress = $"{Scan.SpeciesName} {Scan.Progress}";
            if (!OnBody) return $"{progress} · return to {Scan.BodyName} to continue";
            if (Samples.Count == 0)
                return RequiredMeters > 0 ? $"{progress} · {RequiredMeters} m between samples" : progress;
            if (Clear is not bool clear || NearestMeters is not double nearest)
                return $"{progress} · distance unknown (no planet radius yet)";
            return clear
                ? $"Clear to sample · nearest {Math.Round(nearest):0} m"
                : $"Move {Math.Ceiling(RequiredMeters - nearest):0} m · nearest {Math.Round(nearest):0} of {RequiredMeters} m";
        }
    }

    /// <summary>Build the guide for <paramref name="scan"/> from its recorded positions and the live position.</summary>
    public static SamplingGuide For(OrganicScan scan, IReadOnlyList<SampleSite> sites, SurfacePosition? position)
    {
        var required = scan.SampleDistanceMeters;
        var onBody = position is not null && sites.Count > 0
            ? string.Equals(position.BodyName, sites[0].BodyName, StringComparison.OrdinalIgnoreCase)
            : position is not null && string.Equals(position.BodyName, scan.BodyName, StringComparison.OrdinalIgnoreCase);

        if (!onBody || position is null) return new SamplingGuide(scan, required, [], onBody);

        var distances = sites
            .Select(s =>
            {
                var d = position.DistanceTo(s.Latitude, s.Longitude);
                bool? clear = d is double m && required > 0 ? m >= required : null;
                return new SampleDistance(s, d, position.BearingTo(s.Latitude, s.Longitude), clear);
            })
            .ToList();

        return new SamplingGuide(scan, required, distances, true);
    }
}
