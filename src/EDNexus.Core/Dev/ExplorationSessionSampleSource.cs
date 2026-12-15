using System.Text.Json.Nodes;

namespace EDNexus.Core.Dev;

/// <summary>
/// Drives the Exploration Session card offline: a short run of FSD jumps to made-up systems, then, in
/// the last one, an FSS honk, a star and several planets scanned (some first discoveries, a
/// terraformable, a landable world with volcanism and an atmosphere), one or two surface maps, body
/// signals, sometimes the "all bodies found" completion, and an approach to the landable world so the
/// body-details panel has something to describe.
/// </summary>
/// <remarks>
/// Every line is stamped from a monotonic clock, a millisecond apart and strictly later than both "now" and
/// the previous batch. The tracker's replay guard only counts a jump later than the last one it counted,
/// and other samples in a full reshuffle stamp their own jumps with "now"; stamping these at or before
/// "now" let a fast machine drop them as replays (the flaky Randomize_all test).
/// It sends no <c>LoadGame</c>: that would start a new play session and clear the Session card.
/// </remarks>
public sealed class ExplorationSessionSampleSource : JournalSampleSource
{
    private static readonly (string Class, double MinMass, double MaxMass)[] Planets =
    [
        ("High metal content body", 0.05, 3.5),
        ("Rocky body", 0.002, 0.4),
        ("Icy body", 0.01, 2.0),
        ("Metal rich body", 0.01, 1.2),
        ("Water world", 0.3, 4.0),
        ("Sudarsky class I gas giant", 20, 300),
        ("Ammonia world", 0.2, 2.5),
    ];

    private static readonly string[] Volcanism =
    [
        "minor silicate vapour geysers volcanism", "major water magma volcanism", "minor metallic magma volcanism",
        "carbon dioxide geysers volcanism", "",
    ];

    private static readonly string[] ThinAtmospheres =
    [
        "thin sulphur dioxide atmosphere", "thin carbon dioxide atmosphere", "thin argon atmosphere", "thin ammonia atmosphere",
    ];

    public override string CardKey => "exploration-session";
    public override string DisplayName => "Exploration session";

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var lines = new List<string>();
        var jumps = rng.Next(3, 9);
        long address = 0;
        var system = "";

        for (var i = 0; i < jumps; i++)
        {
            address = rng.NextInt64(1_000_000_000, 99_999_999_999);
            system = $"{Pick(rng, SamplePools.Systems)} Sector {(char)('A' + rng.Next(26))}{(char)('A' + rng.Next(26))}-{(char)('A' + rng.Next(26))} d{rng.Next(1, 30)}-{rng.Next(1, 200)}";
            var (sysName, sysAddress) = (system, address);
            lines.Add(Next("FSDJump", o =>
            {
                o["StarSystem"] = sysName;
                o["SystemAddress"] = sysAddress;
                o["JumpDist"] = Math.Round(5 + rng.NextDouble() * 60, 3);
                o["FuelUsed"] = Math.Round(1 + rng.NextDouble() * 6, 3);
            }));
        }

        var planetCount = rng.Next(3, 7);
        var bodyCount = planetCount + 1 + rng.Next(0, 3);
        lines.Add(Next("FSSDiscoveryScan", o =>
        {
            o["Progress"] = 1.0;
            o["BodyCount"] = bodyCount;
            o["NonBodyCount"] = rng.Next(0, 12);
            o["SystemName"] = system;
            o["SystemAddress"] = address;
        }));

        var undiscovered = rng.Next(100) < 60;
        lines.Add(Next("Scan", o =>
        {
            o["ScanType"] = "AutoScan";
            o["BodyName"] = system;
            o["BodyID"] = 0;
            o["StarSystem"] = system;
            o["SystemAddress"] = address;
            o["DistanceFromArrivalLS"] = 0.0;
            o["StarType"] = Pick(rng, new[] { "K", "G", "M", "F", "DA", "N" });
            o["Subclass"] = rng.Next(0, 10);
            o["StellarMass"] = Math.Round(0.2 + rng.NextDouble() * 1.8, 6);
            o["Radius"] = 400_000_000.0 + rng.NextDouble() * 400_000_000;
            o["SurfaceTemperature"] = 2_500.0 + rng.Next(0, 6_000);
            o["Luminosity"] = "V";
            o["WasDiscovered"] = !undiscovered;
            o["WasMapped"] = false;
        }));

        // The last planet is always a landable, thin-atmosphere world with volcanism: it gets the focus.
        var focusId = planetCount;
        string focusName = "";
        for (var id = 1; id <= planetCount; id++)
        {
            var landableFocus = id == focusId;
            var (cls, min, max) = landableFocus ? Planets[0] : Pick(rng, Planets);
            var mass = Math.Round(min + rng.NextDouble() * (max - min), 6);
            var name = $"{system} {id}";
            if (landableFocus) focusName = name;
            var terraformable = cls is "High metal content body" or "Water world" or "Rocky body" && rng.Next(100) < 35;
            var gasGiant = cls.Contains("gas giant", StringComparison.Ordinal);
            var bodyId = id;
            lines.Add(Next("Scan", o =>
            {
                o["ScanType"] = "Detailed";
                o["BodyName"] = name;
                o["BodyID"] = bodyId;
                o["StarSystem"] = system;
                o["SystemAddress"] = address;
                o["DistanceFromArrivalLS"] = Math.Round(50 + rng.NextDouble() * 4_000, 3);
                o["TidalLock"] = rng.Next(2) == 0;
                o["TerraformState"] = terraformable ? "Terraformable" : "";
                o["PlanetClass"] = cls;
                o["Atmosphere"] = landableFocus ? Pick(rng, ThinAtmospheres) : "";
                o["AtmosphereType"] = landableFocus ? "SulphurDioxide" : "None";
                o["Volcanism"] = landableFocus ? Pick(rng, Volcanism[..^1]) : Pick(rng, Volcanism);
                o["MassEM"] = mass;
                o["Radius"] = gasGiant ? 50_000_000.0 : 1_000_000.0 + rng.NextDouble() * 6_000_000;
                o["SurfaceGravity"] = Math.Round(gasGiant ? 20 + rng.NextDouble() * 15 : 0.5 + rng.NextDouble() * 12, 6);
                o["SurfaceTemperature"] = Math.Round(80 + rng.NextDouble() * 600, 6);
                o["SurfacePressure"] = landableFocus ? Math.Round(rng.NextDouble() * 9_000, 6) : 0.0;
                o["Landable"] = landableFocus || (!gasGiant && cls is not "Water world" and not "Ammonia world" && rng.Next(2) == 0);
                o["WasDiscovered"] = !undiscovered;
                o["WasMapped"] = undiscovered || rng.Next(100) < 40 ? false : true;
                o["WasFootfalled"] = !undiscovered && rng.Next(100) < 30;
            }));
        }

        // Map one or two planets, one of them efficiently.
        foreach (var id in new[] { focusId, rng.Next(1, planetCount) }.Distinct())
        {
            var target = rng.Next(4, 12);
            var bodyId = id;
            lines.Add(Next("SAAScanComplete", o =>
            {
                o["BodyName"] = $"{system} {bodyId}";
                o["SystemAddress"] = address;
                o["BodyID"] = bodyId;
                o["ProbesUsed"] = bodyId == focusId ? target - rng.Next(0, 3) : target + rng.Next(0, 3);
                o["EfficiencyTarget"] = target;
            }));
        }

        if (rng.Next(100) < 50)
            lines.Add(Next("FSSAllBodiesFound", o =>
            {
                o["SystemName"] = system;
                o["SystemAddress"] = address;
                o["Count"] = bodyCount;
            }));

        lines.Add(Next("SAASignalsFound", o =>
        {
            o["BodyName"] = focusName;
            o["SystemAddress"] = address;
            o["BodyID"] = focusId;
            o["Signals"] = new JsonArray(
                new JsonObject { ["Type"] = "$SAA_SignalType_Geological;", ["Type_Localised"] = "Geological", ["Count"] = rng.Next(1, 6) },
                new JsonObject { ["Type"] = "$SAA_SignalType_Biological;", ["Type_Localised"] = "Biological", ["Count"] = rng.Next(1, 4) });
            o["Genuses"] = new JsonArray();
        }));
        lines.Add(Next("ApproachBody", o =>
        {
            o["StarSystem"] = system;
            o["SystemAddress"] = address;
            o["Body"] = focusName;
            o["BodyID"] = focusId;
        }));
        return lines;
    }

    private static readonly object ClockGate = new();
    private static DateTimeOffset _lastStamp;

    // Strictly increasing across calls and batches, and always after the wall clock's "now".
    private static string Next(string name, Action<JsonObject> build)
    {
        DateTimeOffset at;
        lock (ClockGate)
        {
            var now = DateTimeOffset.UtcNow;
            at = (now > _lastStamp ? now : _lastStamp).AddMilliseconds(1);
            _lastStamp = at;
        }
        var o = new JsonObject { ["timestamp"] = at.ToString("o"), ["event"] = name };
        build(o);
        return o.ToJsonString();
    }
}
