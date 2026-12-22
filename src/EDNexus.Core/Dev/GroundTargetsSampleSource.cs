using EDNexus.Core.Surface;

namespace EDNexus.Core.Dev;

/// <summary>
/// Developer-mode sample for the Ground Targets card: puts the commander near a fixed made-up site, in a
/// ship, an SRV or on foot, at a random distance. Pressing it again moves them, sometimes to within the
/// arrival radius, so the cue and its re-arming can be tried. The card adds <see cref="Seed"/>'s targets.
/// </summary>
public sealed class GroundTargetsSampleSource : JournalSampleSource
{
    private const string Body = "Sample System A 1";
    private const double RadiusMetres = 1_800_000;
    private const double SiteLatitude = -12.5042;
    private const double SiteLongitude = 48.2210;
    private const long HasLatLong = 1L << 21;

    // Ship, SRV, on foot (OnFoot | OnFootOnPlanet).
    private static readonly (long Flags, long Flags2)[] Vehicles = [(1L << 24, 0), (1L << 26, 0), (0, (1L << 0) | (1L << 4))];
    private static readonly double[] Distances = [35, 420, 1800, 6500];

    public override string CardKey => "ground-targets";
    public override string DisplayName => "Ground targets";

    /// <summary>Not part of a full reshuffle: it would replace the exploration samples' landing.</summary>
    public override bool InFullReshuffle => false;

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var (lat, lon) = GreatCircle.Destination(SiteLatitude, SiteLongitude, rng.Next(360), Pick(rng, Distances), RadiusMetres);
        var (flags, flags2) = Pick(rng, Vehicles);
        return
        [
            Event("Status", o =>
            {
                o["Flags"] = flags | HasLatLong;
                o["Flags2"] = flags2;
                o["BodyName"] = Body;
                o["Latitude"] = Math.Round(lat, 6);
                o["Longitude"] = Math.Round(lon, 6);
                o["Heading"] = rng.Next(360);
                o["Altitude"] = flags == 1L << 24 ? 900 : 0;
                o["PlanetRadius"] = RadiusMetres;
            }),
        ];
    }

    /// <summary>Give the sample body two targets when the commander is on it and it has none. Call only in developer mode.</summary>
    public static void Seed(GroundTargetTracker tracker, SurfacePosition? position)
    {
        if (position?.BodyName != Body || tracker.Targets.Any(t => t.Body == Body)) return;
        tracker.Add("Parked ship", -12.5371, 48.2632, Body);
        tracker.Add("Crash site", SiteLatitude, SiteLongitude, Body);
    }
}
