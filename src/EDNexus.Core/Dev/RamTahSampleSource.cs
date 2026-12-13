namespace EDNexus.Core.Dev;

/// <summary>
/// Developer-mode sample for the Ram Tah card: a Guardian site approach, a surface position on that
/// body with a few obelisk data pick-ups (so their positions are recorded and the materials held),
/// two active Ram Tah missions (one asking for obelisk data, one for an ancient artefact in the hold),
/// and one each completed, failed and abandoned. The missions are recognised by name, so nothing here
/// docks the commander anywhere.
/// </summary>
public sealed class RamTahSampleSource : JournalSampleSource
{
    private const long NearSurfaceFlags = (1L << 24) | (1L << 21);   // InMainShip | HasLatLong
    private const double RadiusMetres = 1_850_000;

    private static readonly string[] ObeliskData =
    {
        "ancientbiologicaldata", "ancientculturaldata", "ancienthistoricaldata", "ancientlanguagedata", "ancienttechnologicaldata",
    };

    private static readonly (string Symbol, string Name)[] Artefacts =
    {
        ("$AncientRelic_Name;", "Ancient Relic"), ("$AncientOrb_Name;", "Ancient Orb"), ("$AncientCasket_Name;", "Ancient Casket"),
        ("$AncientTablet_Name;", "Ancient Tablet"), ("$AncientTotem_Name;", "Ancient Totem"), ("$AncientUrn_Name;", "Ancient Urn"),
    };

    public override string CardKey => "ramtah";
    public override string DisplayName => "Ram Tah";

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var system = Pick(rng, SamplePools.Systems);
        var body = system + Pick(rng, SamplePools.BodySuffixes);
        var siteLat = Math.Round(rng.NextDouble() * 120 - 60, 4);
        var siteLon = Math.Round(rng.NextDouble() * 360 - 180, 4);
        var id = (long)rng.Next(900_000_000, 990_000_000);
        var lines = new List<string>
        {
            Event("Scan", o => { o["BodyName"] = body; o["Radius"] = RadiusMetres; o["StarSystem"] = system; }),
            Event("ApproachSettlement", o =>
            {
                o["Name"] = "$Ancient:#index=1;";
                o["Name_Localised"] = "Guardian Ruins";
                o["BodyName"] = body;
                o["Latitude"] = siteLat;
                o["Longitude"] = siteLon;
            }),
        };

        // A few obelisk pick-ups a short walk from the site, each with the position up at the time.
        var (lat, lon) = (siteLat, siteLon);
        var wanted = Pick(rng, ObeliskData);
        for (var i = 0; i < rng.Next(2, 5); i++)
        {
            (lat, lon) = Surface.GreatCircle.Destination(lat, lon, rng.Next(360), rng.Next(40, 400), RadiusMetres);
            var (la, lo) = (Math.Round(lat, 4), Math.Round(lon, 4));
            lines.Add(Event("Status", o =>
            {
                o["Flags"] = NearSurfaceFlags;
                o["Flags2"] = 0;
                o["BodyName"] = body;
                o["Latitude"] = la;
                o["Longitude"] = lo;
                o["Heading"] = rng.Next(360);
                o["Altitude"] = 0;
            }));
            var material = i == 0 ? wanted : Pick(rng, ObeliskData);
            lines.Add(Event("MaterialCollected", o =>
            {
                o["Category"] = "Encoded";
                o["Name"] = material;
                o["Count"] = rng.Next(1, 4);
            }));
        }

        var artefact = Pick(rng, Artefacts);
        lines.Add(Accepted(++id, "Ram Tah: obelisk data for the decryption effort", "$" + wanted + "_Name;", null, rng.Next(6, 25), DateTimeOffset.UtcNow.AddDays(3)));
        lines.Add(Accepted(++id, "Ram Tah: recover Guardian artefacts", artefact.Symbol, artefact.Name, rng.Next(1, 4), DateTimeOffset.UtcNow.AddHours(rng.Next(2, 40))));

        foreach (var ending in new[] { "MissionCompleted", "MissionFailed", "MissionAbandoned" })
        {
            var endedId = ++id;
            lines.Add(Accepted(endedId, "Ram Tah: obelisk survey", "$" + Pick(rng, ObeliskData) + "_Name;", null, rng.Next(4, 12), DateTimeOffset.UtcNow.AddDays(1)));
            lines.Add(Event(ending, o =>
            {
                o["MissionID"] = endedId;
                o["Name"] = "Mission_Sample_RamTah_name";
                o["LocalisedName"] = "Ram Tah: obelisk survey";
                if (ending == "MissionCompleted") o["Reward"] = rng.Next(200_000, 2_000_000);
            }));
        }

        return lines;
    }

    private static string Accepted(long id, string title, string commodity, string? commodityName, int count, DateTimeOffset expiry) =>
        Event("MissionAccepted", o =>
        {
            o["Faction"] = "Ram Tah";
            o["Name"] = "Mission_Sample_RamTah";
            o["LocalisedName"] = title;
            o["Commodity"] = commodity;
            if (commodityName is not null) o["Commodity_Localised"] = commodityName;
            o["Count"] = count;
            o["DestinationSystem"] = "Meene";
            o["DestinationStation"] = "Phoenix Base";
            o["Expiry"] = expiry.ToString("o");
            o["Reward"] = 500_000 + count * 25_000;
            o["MissionID"] = id;
        });
}
