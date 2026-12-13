using System.Text.Json.Nodes;

namespace EDNexus.Core.Dev;

/// <summary>
/// The Route card's developer-mode sample: a hyperspace jump to a random system (the card plots from the
/// current system), and now and then an FSD injection synthesis, so the card's injector hint and boosted
/// first jump show up. The routers themselves (neutron, no-boost, carrier, Road to Riches, exobiology,
/// tourist) and the body finder are answered offline by <see cref="SampleRoutePlotter"/> and
/// <see cref="SampleBodyFinder"/> while developer mode is on, so nothing goes to Spansh.
/// </summary>
/// <remarks>
/// Listed first in <see cref="DeveloperMode.Sources"/>: a full reshuffle then moves the commander again with
/// the Location sample straight after, so this jump never undoes the docked states later samples set up.
/// </remarks>
public sealed class RouteSampleSource : JournalSampleSource
{
    /// <summary>The injection recipes' synthesis names (x1.25, x1.5, x2 range on the next jump).</summary>
    private static readonly string[] Injections = { "FSD Basic", "FSD Standard", "FSD Premium" };

    public override string CardKey => "route";
    public override string DisplayName => "Route";

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var system = Pick(rng, SamplePools.Systems);
        var jump = Math.Round(8 + rng.NextDouble() * 60, 2);
        var lines = new List<string>
        {
            Event("FSDJump", o =>
            {
                o["StarSystem"] = system;
                o["SystemAddress"] = (long)rng.Next(1_000_000, int.MaxValue) * 100 + rng.Next(100);
                o["StarPos"] = new JsonArray(Math.Round(rng.NextDouble() * 2000 - 1000, 3),
                    Math.Round(rng.NextDouble() * 200 - 100, 3), Math.Round(rng.NextDouble() * 2000 - 1000, 3));
                o["Body"] = system;
                o["BodyType"] = "Star";
                o["JumpDist"] = jump;
                o["FuelUsed"] = Math.Round(0.5 + rng.NextDouble() * 4, 3);
                o["FuelLevel"] = Math.Round(8 + rng.NextDouble() * 24, 3);
            }),
        };

        // About a third of the time the commander has an injection primed for the next jump.
        if (rng.Next(3) == 0)
        {
            var name = Pick(rng, Injections);
            lines.Add(Event("Synthesis", o =>
            {
                o["Name"] = name;
                o["Materials"] = new JsonArray(
                    new JsonObject { ["Name"] = "carbon", ["Count"] = 1 },
                    new JsonObject { ["Name"] = "vanadium", ["Count"] = 1 },
                    new JsonObject { ["Name"] = "germanium", ["Count"] = 1 });
            }));
        }

        return lines;
    }
}
