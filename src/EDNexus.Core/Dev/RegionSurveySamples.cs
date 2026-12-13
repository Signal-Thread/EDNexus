using System.Text.Json.Nodes;
using EDNexus.Core.Navigation;
using EDNexus.Core.Survey;

namespace EDNexus.Core.Dev;

/// <summary>
/// The fixed, made-up region developer mode surveys: 80 systems scattered within 60 ly of a centre, with
/// stable addresses and names (all in the made-up boxel <c>Dev Survey AB-C d1</c>). Shared by the offline
/// <see cref="SampleRegionSystemSource"/> and the <see cref="RegionSurveySampleSource"/> journal sample,
/// so the sample jumps land in the systems a developer-mode survey lists.
/// </summary>
public static class SampleSurveyRegion
{
    /// <summary>The region's centre.</summary>
    public static SystemCoords Centre { get; } = new(1_200, -40, 2_400);

    /// <summary>The systems, nearest the centre first.</summary>
    public static IReadOnlyList<RegionSystem> Systems { get; } = Build();

    private static IReadOnlyList<RegionSystem> Build()
    {
        // A fixed seed: the same region every run, which the journal sample relies on.
        var rng = new Random(190);
        var list = new List<RegionSystem>();
        for (var i = 0; i < 80; i++)
        {
            // Uniform in a ball: a random direction and a cube-root radius.
            double x, y, z, r2;
            do
            {
                x = rng.NextDouble() * 2 - 1; y = rng.NextDouble() * 2 - 1; z = rng.NextDouble() * 2 - 1;
                r2 = x * x + y * y + z * z;
            } while (r2 > 1 || r2 == 0);
            var scale = 60 * Math.Cbrt(rng.NextDouble()) / Math.Sqrt(r2);
            var coords = new SystemCoords(
                Math.Round(Centre.X + x * scale, 5), Math.Round(Centre.Y + y * scale, 5), Math.Round(Centre.Z + z * scale, 5));
            list.Add(new RegionSystem(9_190_000_000 + i, $"Dev Survey AB-C d1-{i}", coords, rng.Next(1, 30)));
        }
        return list.OrderBy(s => SurveyPlanner.Distance(s.Coords, Centre)).ToList();
    }
}

/// <summary>
/// An offline <see cref="IRegionSystemSource"/> for developer mode: whatever centre or boxel is asked
/// for, it answers with <see cref="SampleSurveyRegion"/> (a sphere is cut to its radius around the
/// sample centre), so a survey can be created without sending anything anywhere.
/// </summary>
public sealed class SampleRegionSystemSource : IRegionSystemSource
{
    /// <inheritdoc />
    public string SourceName => "Spansh (dev)";

    /// <inheritdoc />
    public Task<RegionListing> ListAsync(SurveyRegion region, int maxSystems, CancellationToken ct = default)
    {
        var systems = region.Kind == SurveyRegionKind.Sphere
            ? SampleSurveyRegion.Systems.Where(s => SurveyPlanner.Distance(s.Coords, SampleSurveyRegion.Centre) <= region.RadiusLy).ToList()
            : SampleSurveyRegion.Systems.ToList();
        var truncated = systems.Count > maxSystems;
        return Task.FromResult(RegionListing.Ok(systems.Take(Math.Max(1, maxSystems)).ToList(), SampleSurveyRegion.Centre, truncated, SourceName));
    }
}

/// <summary>Picks the sample region source while developer mode is on and the live one otherwise.</summary>
public sealed class DevSwitchingRegionSource(IRegionSystemSource live, IRegionSystemSource sample, Func<bool> devMode) : IRegionSystemSource
{
    private IRegionSystemSource Active => FeatureFlags.DeveloperTools && devMode() ? sample : live;

    /// <inheritdoc />
    public string SourceName => Active.SourceName;

    /// <inheritdoc />
    public Task<RegionListing> ListAsync(SurveyRegion region, int maxSystems, CancellationToken ct = default)
        => Active.ListAsync(region, maxSystems, ct);
}

/// <summary>
/// Drives the Region Survey card offline: a few FSD jumps (with <c>StarPos</c>) into systems of
/// <see cref="SampleSurveyRegion"/>, some of them followed by <c>FSSAllBodiesFound</c>. Create a survey in
/// developer mode (any centre; the offline source answers with the sample region), then reshuffle this
/// card to see progress and the suggested next system move.
/// </summary>
public sealed class RegionSurveySampleSource : JournalSampleSource
{
    public override string CardKey => "survey";
    public override string DisplayName => "Region survey";

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var lines = new List<string>();
        var jumps = rng.Next(2, 6);
        for (var i = 0; i < jumps; i++)
        {
            var s = Pick(rng, SampleSurveyRegion.Systems);
            lines.Add(Event("FSDJump", o =>
            {
                o["StarSystem"] = s.Name;
                o["SystemAddress"] = s.SystemAddress;
                o["StarPos"] = new JsonArray(s.Coords.X, s.Coords.Y, s.Coords.Z);
                o["JumpDist"] = Math.Round(5 + rng.NextDouble() * 40, 3);
                o["FuelUsed"] = Math.Round(1 + rng.NextDouble() * 4, 3);
            }));
            if (rng.Next(100) < 50)
                lines.Add(Event("FSSAllBodiesFound", o =>
                {
                    o["SystemName"] = s.Name;
                    o["SystemAddress"] = s.SystemAddress;
                    o["Count"] = s.BodyCount ?? 1;
                }));
        }
        return lines;
    }
}
