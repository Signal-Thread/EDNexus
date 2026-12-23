using EDNexus.Core.Surface;

namespace EDNexus.Core.SiteSurveys;

/// <summary>One recorded point on the map.</summary>
/// <param name="Number">Its number in the card's list, from 1.</param>
/// <param name="Kind">What it is.</param>
/// <param name="East">Metres east of the site's logged position.</param>
/// <param name="North">Metres north of the site's logged position.</param>
public sealed record SiteMapPoint(int Number, SitePointKind Kind, double East, double North);

/// <summary>The commander on the map.</summary>
/// <param name="East">Metres east of the site's logged position.</param>
/// <param name="North">Metres north of the site's logged position.</param>
/// <param name="Heading">Degrees, or null when unknown.</param>
/// <param name="Outside">True when they are off the map and drawn at its edge.</param>
public sealed record SiteMapCommander(double East, double North, double? Heading, bool Outside);

/// <summary>
/// What the site map draws: north up, centred on the site's logged position. Flat projection, which is fine
/// within <see cref="SiteRules.MaxDistanceMeters"/>.
/// </summary>
/// <param name="Points">The recorded points.</param>
/// <param name="Commander">The commander, when they are on the site's body.</param>
/// <param name="RangeMeters">Metres from the centre to the nearest map edge.</param>
/// <param name="ScaleKnown">False while the planet radius is unknown: positions are in proportion, distances are not.</param>
public sealed record SiteMap(IReadOnlyList<SiteMapPoint> Points, SiteMapCommander? Commander, double RangeMeters, bool ScaleKnown)
{
    private const double StandInRadius = 1_000_000;
    private const double MinRange = 100;
    private const double Margin = 1.15;
    private static readonly double[] Steps = [1, 1.5, 2, 3, 5, 7.5, 10];

    /// <summary>Lay out a survey and, when they are on its body, the commander.</summary>
    public static SiteMap For(SiteSurvey site, SurfacePosition? position)
    {
        var here = position is not null && string.Equals(position.BodyName, site.Body, StringComparison.OrdinalIgnoreCase) ? position : null;
        var known = here?.PlanetRadius ?? site.PlanetRadius;
        var radius = known ?? StandInRadius;

        (double East, double North) Offset(double lat, double lon)
        {
            var d = GreatCircle.Distance(site.Latitude, site.Longitude, lat, lon, radius);
            var b = GreatCircle.InitialBearing(site.Latitude, site.Longitude, lat, lon) * Math.PI / 180;
            return (d * Math.Sin(b), d * Math.Cos(b));
        }

        var points = site.Points.Select((p, i) =>
        {
            var (east, north) = Offset(p.Latitude, p.Longitude);
            return new SiteMapPoint(i + 1, p.Kind, east, north);
        }).ToList();

        var range = NiceRange(points.Count == 0 ? 0 : points.Max(p => Math.Max(Math.Abs(p.East), Math.Abs(p.North))) * Margin);
        SiteMapCommander? commander = null;
        if (here is not null)
        {
            var (east, north) = Offset(here.Latitude, here.Longitude);
            // Zoom out for the commander, but not so far that the recorded points bunch up.
            var reach = Math.Max(Math.Abs(east), Math.Abs(north));
            var wide = NiceRange(reach * Margin);
            var outside = points.Count > 0 ? wide > range * 2 : reach > SiteRules.MaxDistanceMeters;
            if (outside) (east, north) = (east / reach * range, north / reach * range);
            else range = Math.Max(range, wide);
            commander = new SiteMapCommander(east, north, here.Heading, outside);
        }
        return new SiteMap(points, commander, range, known is not null);
    }

    /// <summary>The next round number of metres up, so the scale does not shift with every step.</summary>
    private static double NiceRange(double metres)
    {
        if (!(metres > MinRange)) return MinRange;
        var unit = Math.Pow(10, Math.Floor(Math.Log10(metres)));
        return unit * Steps.First(s => s * unit >= metres * 0.999999);
    }
}
