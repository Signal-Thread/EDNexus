using System.Text.Json.Nodes;
using EDNexus.Core.Surface;

namespace EDNexus.Core.Dev;

/// <summary>
/// Developer-mode sample for the Site Surveys card: an approach to a made-up Guardian site or a made-up
/// settlement, then the commander on foot somewhere within 400 m of it. The two sites are the same every time,
/// so a reshuffle reopens a survey at a new position and points can be added to it one by one.
/// </summary>
public sealed class SiteSurveySampleSource : JournalSampleSource
{
    private const long HasLatLongFlag = 1L << 21;
    private const long OnFootFlags2 = (1L << 0) | (1L << 4);   // OnFoot | OnFootOnPlanet
    private const double RadiusMetres = 1_450_000;
    private const double SiteLatitude = -31.7421;
    private const double SiteLongitude = 128.9308;
    private const string System = "Dev Survey AB-C d1-0";
    private const string Body = "Dev Survey AB-C d1-0 2 a";

    public override string CardKey => "site-surveys";
    public override string DisplayName => "Site surveys";

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var (lat, lon) = GreatCircle.Destination(SiteLatitude, SiteLongitude, rng.Next(360), rng.Next(30, 400), RadiusMetres);
        var settlement = rng.Next(2) == 0;
        return
        [
            Event("ApproachSettlement", o =>
            {
                if (settlement)
                {
                    o["Name"] = "Dev Survey Extraction Works";
                    o["MarketID"] = 9_190_000_001;
                    o["StationServices"] = new JsonArray("dock", "autodock", "commodities", "contacts", "missions", "refuel", "repair");
                    o["StationEconomy"] = "$economy_Extraction;";
                    o["StationEconomy_Localised"] = "Extraction";
                }
                else
                {
                    o["Name"] = "$Ancient:#index=1;";
                    o["Name_Localised"] = "Guardian Ruins";
                }
                o["StarSystem"] = System;   // not in the real event; keeps the sample's system and body in step
                o["SystemAddress"] = 9_190_000_000;
                o["BodyID"] = 12;
                o["BodyName"] = Body;
                o["Latitude"] = SiteLatitude;
                o["Longitude"] = SiteLongitude;
            }),
            Event("Status", o =>
            {
                o["Flags"] = HasLatLongFlag;
                o["Flags2"] = OnFootFlags2;
                o["BodyName"] = Body;
                o["PlanetRadius"] = RadiusMetres;
                o["Latitude"] = Math.Round(lat, 6);
                o["Longitude"] = Math.Round(lon, 6);
                o["Heading"] = rng.Next(360);
            }),
        ];
    }
}
