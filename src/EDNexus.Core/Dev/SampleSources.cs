using System.Text.Json.Nodes;

namespace EDNexus.Core.Dev;

/// <summary>Shared, realistic name pools so the samplers emit plausible Elite Dangerous data.</summary>
internal static class SamplePools
{
    /// <summary>
    /// Every sample commander has this Frontier id, so a new random name is a rename and not a switch,
    /// which would clear the other cards' samples.
    /// </summary>
    public const string CommanderFid = "F0000000";

    /// <summary>A <c>Commander</c> event for a random sample commander.</summary>
    public static string CommanderLine(Random rng) => new JsonObject
    {
        ["timestamp"] = DateTimeOffset.UtcNow.ToString("o"),
        ["event"] = "Commander",
        ["FID"] = CommanderFid,
        ["Name"] = Commanders[rng.Next(Commanders.Length)],
    }.ToJsonString();

    public static readonly string[] Systems =
    {
        "Sol", "Shinrarta Dezhra", "Deciat", "Colonia", "Maia", "Diaguandri", "Ratraii",
        "HIP 22460", "Synuefe XR-H d11-102", "Sagittarius A*", "Beagle Point", "Jackson's Lighthouse",
    };

    /// <summary>Sectors whose systems have generated names, e.g. "Wregoe TY-Q d5-81".</summary>
    public static readonly string[] Sectors =
    {
        "Synuefe", "Wregoe", "Col 285 Sector", "Praea Euq", "Pru Euq", "Traikaa", "Outotz", "Swoilz",
    };

    public static readonly string[] BodySuffixes = { " A 1", " A 2 a", " B 3", " 5 c", " AB 1 a", " 2", " A" };

    public static readonly string[] Stations =
    {
        "Jameson Memorial", "Ray Gateway", "Dubois Orbital", "Ehrenfried Gateway", "Garay Terminal",
        "Q3Z-BQL", "Robigo Mines", "Farseer Inc", "Ackerman Market",
    };

    // (journal symbol, localised) — the game stores the symbol in Ship and the label in Ship_Localised.
    public static readonly (string Sym, string Loc)[] Ships =
    {
        ("anaconda", "Anaconda"), ("python", "Python"), ("federation_corvette", "Federal Corvette"),
        ("cutter", "Imperial Cutter"), ("krait_mkii", "Krait Mk II"), ("type9", "Type-9 Heavy"),
        ("asp", "Asp Explorer"), ("cobramkiii", "Cobra Mk III"), ("ferdelance", "Fer-de-Lance"),
        ("explorer_nx", "Caspian Explorer"), ("mediumtransport01", "Lynx Highliner"),
        ("anacondamkii", "Anaconda Mk II"), ("smallcombat01_nx", "Kestrel Mk II"),
    };

    public static readonly string[] ShipNames =
    {
        "Massive Bone Yard", "Stellar Nomad", "Void Runner", "Iron Duke", "Nightingale",
        "Sual's Fortune", "Deep Six", "Halcyon", "Wandering Star", "Last Light",
    };

    public static readonly string[] Commanders =
    {
        "Demortes", "Jameson", "Aisling", "Salome", "Zorgon", "Brace", "Nova", "Ryder", "Kaz", "Halsey",
    };

    public static readonly string[] RawMaterials =
    {
        "iron", "nickel", "carbon", "sulphur", "phosphorus", "manganese",
        "zinc", "chromium", "vanadium", "tin", "arsenic", "cadmium",
    };

    public static readonly string[] ManufacturedMaterials =
    {
        "mechanicalcomponents", "heatdispersionplate", "gridresistors", "conductivecomponents",
        "shieldemitters", "chemicalprocessors", "focuscrystals", "compoundshielding", "militarygradealloys",
    };

    public static readonly string[] EncodedMaterials =
    {
        "shielddensityreports", "scrambledemissiondata", "bulkscandata", "disruptedwakeechoes",
        "emissiondata", "wakesolutions", "legacyfirmware", "hyperspacetrajectories",
    };

    // (journal symbol, localised) for ordinary trade commodities.
    public static readonly (string Sym, string Loc)[] Commodities =
    {
        ("gold", "Gold"), ("silver", "Silver"), ("palladium", "Palladium"), ("tritium", "Tritium"),
        ("painite", "Painite"), ("lowtemperaturediamond", "Low Temperature Diamonds"),
        ("bertrandite", "Bertrandite"), ("beryllium", "Beryllium"), ("water", "Water"),
        ("agriculturalmedicines", "Agricultural Medicines"),
    };

    // (journal symbol, localised, category, rough galactic-average price) for a station commodity market board — a broad spread
    // across the game's real market categories so the card and hold valuation have plenty of variety.
    public static readonly (string Sym, string Loc, string Cat, int TypicalPrice)[] MarketGoods =
    {
        // Metals
        ("aluminium", "Aluminium", "Metals", 340), ("beryllium", "Beryllium", "Metals", 8200),
        ("cobalt", "Cobalt", "Metals", 800), ("copper", "Copper", "Metals", 480),
        ("gallium", "Gallium", "Metals", 5100), ("gold", "Gold", "Metals", 47600),
        ("indium", "Indium", "Metals", 5800), ("lithium", "Lithium", "Metals", 1600),
        ("palladium", "Palladium", "Metals", 50600), ("platinum", "Platinum", "Metals", 58300),
        ("silver", "Silver", "Metals", 37200), ("tantalum", "Tantalum", "Metals", 4000),
        ("titanium", "Titanium", "Metals", 1000), ("uranium", "Uranium", "Metals", 2700),
        // Minerals
        ("bauxite", "Bauxite", "Minerals", 170), ("bertrandite", "Bertrandite", "Minerals", 2700),
        ("bromellite", "Bromellite", "Minerals", 9900), ("coltan", "Coltan", "Minerals", 1400),
        ("gallite", "Gallite", "Minerals", 1900), ("indite", "Indite", "Minerals", 2100),
        ("lepidolite", "Lepidolite", "Minerals", 600),
        ("lowtemperaturediamond", "Low Temperature Diamonds", "Minerals", 106000),
        ("painite", "Painite", "Minerals", 53000), ("rutile", "Rutile", "Minerals", 330),
        ("uraninite", "Uraninite", "Minerals", 900), ("opal", "Void Opals", "Minerals", 136000),
        // Chemicals
        ("explosives", "Explosives", "Chemicals", 300), ("hydrogenfuel", "Hydrogen Fuel", "Chemicals", 110),
        ("hydrogenperoxide", "Hydrogen Peroxide", "Chemicals", 920), ("liquidoxygen", "Liquid Oxygen", "Chemicals", 260),
        ("mineraloil", "Mineral Oil", "Chemicals", 200), ("tritium", "Tritium", "Chemicals", 51700),
        ("water", "Water", "Chemicals", 120),
        // Foods
        ("algae", "Algae", "Foods", 150), ("animalmeat", "Animal Meat", "Foods", 1300),
        ("coffee", "Coffee", "Foods", 1300), ("fish", "Fish", "Foods", 400),
        ("foodcartridges", "Food Cartridges", "Foods", 110), ("fruitandvegetables", "Fruit and Vegetables", "Foods", 310),
        ("grain", "Grain", "Foods", 210), ("tea", "Tea", "Foods", 1500),
        // Consumer items
        ("clothing", "Clothing", "Consumer Items", 290), ("consumertechnology", "Consumer Technology", "Consumer Items", 6800),
        ("domesticappliances", "Domestic Appliances", "Consumer Items", 500),
        // Industrial materials
        ("ceramiccomposites", "Ceramic Composites", "Industrial Materials", 230),
        ("polymers", "Polymers", "Industrial Materials", 170), ("semiconductors", "Semiconductors", "Industrial Materials", 900),
        ("superconductors", "Superconductors", "Industrial Materials", 6700),
        // Medicines
        ("agriculturalmedicines", "Agricultural Medicines", "Medicines", 1000),
        ("basicmedicines", "Basic Medicines", "Medicines", 280), ("progenitorcells", "Progenitor Cells", "Medicines", 6800),
        // Machinery
        ("powergenerators", "Power Generators", "Machinery", 460), ("waterpurifiers", "Water Purifiers", "Machinery", 260),
        ("cropharvesters", "Crop Harvesters", "Machinery", 2000),
        // Technology
        ("computercomponents", "Computer Components", "Technology", 510),
        ("medicaldiagnosticequipment", "Medical Diagnostic Equipment", "Technology", 2800),
        ("robotics", "Robotics", "Technology", 1900),
        // Weapons
        ("nonlethalweapons", "Non-Lethal Weapons", "Weapons", 1800), ("reactivearmour", "Reactive Armour", "Weapons", 2100),
    };

    // (journal symbol, localised, typical galactic-average price) for the mining card — a spread from
    // common laser fodder up through hotspot-only deep-core minerals, so both ends of "worth mining"
    // get exercised.
    public static readonly (string Sym, string Loc, int MeanPrice)[] MiningMaterials =
    {
        ("painite", "Painite", 44000), ("platinum", "Platinum", 21000),
        ("osmium", "Osmium", 8600), ("palladium", "Palladium", 14200),
        ("opal", "Void Opals", 220000), ("alexandrite", "Alexandrite", 400000),
        ("bromellite", "Bromellite", 8500), ("lowtemperaturediamond", "Low Temperature Diamonds", 80000),
        ("bauxite", "Bauxite", 850), ("cobalt", "Cobalt", 1300),
        ("rutile", "Rutile", 2100), ("uraninite", "Uraninite", 2200),
    };

    // (journal symbol, localised) for the commodities colonisation depots ask for.
    public static readonly (string Sym, string Loc)[] Construction =
    {
        ("aluminium", "Aluminium"), ("steel", "Steel"), ("titanium", "Titanium"),
        ("cmmcomposite", "CMM Composite"), ("ceramiccomposites", "Ceramic Composites"),
        ("computercomponents", "Computer Components"), ("copper", "Copper"),
        ("foodcartridges", "Food Cartridges"), ("fruitandvegetables", "Fruit and Vegetables"),
        ("insulatingmembrane", "Insulating Membrane"), ("liquidoxygen", "Liquid oxygen"),
        ("medicaldiagnosticequipment", "Medical Diagnostic Equipment"),
        ("nonlethalweapons", "Non-Lethal Weapons"), ("polymers", "Polymers"),
        ("powergenerators", "Power Generators"), ("semiconductors", "Semiconductors"),
        ("superconductors", "Superconductors"), ("water", "Water"),
        ("waterpurifiers", "Water Purifiers"), ("titanium", "Titanium"),
    };

    public static readonly string[] ConstructionSites =
    {
        "Born's Pride", "New Horizon", "Kepler's Rest", "Vanguard Foothold", "Aurora Landing",
        "Meridian Anchorage", "Halifax Reach",
    };

    /// <summary>A ship ident like "DE-19L".</summary>
    public static string Ident(Random rng)
    {
        const string letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        const string digits = "0123456789";
        return $"{letters[rng.Next(26)]}{letters[rng.Next(26)]}-{digits[rng.Next(10)]}{letters[rng.Next(26)]}";
    }

    /// <summary>Pick a single random element from a list.</summary>
    public static T Pick<T>(Random rng, IReadOnlyList<T> items) => items[rng.Next(items.Count)];

    /// <summary>Pick <paramref name="count"/> distinct entries from a list.</summary>
    public static List<T> PickDistinct<T>(Random rng, IReadOnlyList<T> items, int count)
    {
        var pool = items.ToList();
        var chosen = new List<T>();
        count = Math.Min(count, pool.Count);
        for (var i = 0; i < count; i++)
        {
            var idx = rng.Next(pool.Count);
            chosen.Add(pool[idx]);
            pool.RemoveAt(idx);
        }
        return chosen;
    }
}

/// <summary>
/// Random star system, body, and docked/in-flight state for the Exploration card's header (the old
/// Location card, now folded into it).
/// </summary>
public sealed class LocationSampleSource : JournalSampleSource
{
    public override string CardKey => "exobio";
    public override string DisplayName => "Location";

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var system = Pick(rng, SamplePools.Systems);
        if (rng.Next(2) == 0)
        {
            var station = Pick(rng, SamplePools.Stations);
            return new[]
            {
                Event("Location", o =>
                {
                    o["StarSystem"] = system;
                    o["Body"] = system + Pick(rng, SamplePools.BodySuffixes);
                    o["Docked"] = true;
                    o["StationName"] = station;
                }),
            };
        }

        return new[]
        {
            Event("FSDJump", o =>
            {
                o["StarSystem"] = system;
                o["Body"] = system + Pick(rng, SamplePools.BodySuffixes);
            }),
        };
    }
}

/// <summary>
/// A short walk across a planet's surface: a <c>Scan</c> (so the radius fallback is exercised), then
/// a run of <c>Status</c> snapshots with <c>HasLatLong</c> set whose position moves along a heading.
/// A final snapshot without <c>HasLatLong</c> follows, so the sample does not leave a stale fix behind.
/// </summary>
public sealed class SurfacePositionSampleSource : JournalSampleSource
{
    private const long NearSurfaceFlags = (1L << 24) | (1L << 21);   // InMainShip | HasLatLong
    private const long InMainShipFlag = 1L << 24;
    private const double RadiusMetres = 3_200_000;

    public override string CardKey => "surface";
    public override string DisplayName => "Surface position";

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var body = Pick(rng, SamplePools.Systems) + " " + Pick(rng, SamplePools.BodySuffixes).Trim();
        var lat = rng.NextDouble() * 140 - 70;
        var lon = rng.NextDouble() * 360 - 180;
        var heading = rng.Next(360);

        var lines = new List<string> { Event("Scan", o => { o["BodyName"] = body; o["Radius"] = RadiusMetres; }) };
        for (var i = 0; i < 5; i++)
        {
            var (la, lo) = (lat, lon);
            var (h, alt) = (heading, 1500 - i * 250);
            lines.Add(Event("Status", o =>
            {
                o["Flags"] = NearSurfaceFlags;
                o["Flags2"] = 0;
                o["BodyName"] = body;
                o["Latitude"] = Math.Round(la, 4);
                o["Longitude"] = Math.Round(lo, 4);
                o["Altitude"] = alt;
                o["Heading"] = h;
                // PlanetRadius is deliberately omitted so the Scan fallback is what supplies it.
            }));
            (lat, lon) = Core.Surface.GreatCircle.Destination(lat, lon, heading, 800, RadiusMetres);
            lon = Core.Surface.GreatCircle.NormalizeLongitude(lon);
            lat = Math.Clamp(lat, -90, 90);
        }
        lines.Add(Event("Status", o => { o["Flags"] = InMainShipFlag; o["Flags2"] = 0; }));   // flag down: Position clears
        return lines;
    }
}

/// <summary>
/// Random ship, name, ident, fuel and balance for the Ship card (and the header), plus a small fleet:
/// two stored ships flown earlier (so their loadouts are cached for export) and one never flown, all
/// listed by <c>StoredShips</c> with a location.
/// </summary>
public sealed class ShipSampleSource : JournalSampleSource
{
    public override string CardKey => "ship";
    public override string DisplayName => "Ship";

    public override IReadOnlyList<string> Sample(Random rng)
    {
        // Four distinct ship types and ids: the one in use, two flown before, one never flown.
        var ships = SamplePools.Ships.OrderBy(_ => rng.Next()).Take(4).ToArray();
        var ids = Enumerable.Range(1, 60).OrderBy(_ => rng.Next()).Take(4).Select(i => (long)i).ToArray();
        var names = SamplePools.ShipNames.OrderBy(_ => rng.Next()).Take(4).ToArray();
        var (sym, loc) = ships[0];
        var capacity = Pick(rng, new[] { 8.0, 16, 24, 32, 48, 64 });
        var main = Math.Round(rng.NextDouble() * capacity, 1);
        var name = names[0];
        var ident = SamplePools.Ident(rng);
        var commander = Pick(rng, SamplePools.Commanders);
        var credits = rng.NextInt64(250_000, 5_000_000_000);
        var station = Pick(rng, SamplePools.Stations);
        var system = Pick(rng, SamplePools.Systems);
        var remoteSystem = Pick(rng, SamplePools.Systems);

        return new[]
        {
            Event("LoadGame", o =>
            {
                o["FID"] = SamplePools.CommanderFid;
                o["Commander"] = commander;
                o["Ship"] = sym;
                o["Ship_Localised"] = loc;
                o["ShipID"] = ids[0];
                o["ShipName"] = name;
                o["ShipIdent"] = ident;
                o["Credits"] = credits;
            }),
            // Earlier flights of two stored ships, so the fleet list has loadouts to export.
            Loadout(rng, ships[1].Sym, ids[1], names[1], SamplePools.Ident(rng), 32),
            Loadout(rng, ships[2].Sym, ids[2], names[2], SamplePools.Ident(rng), 16),
            Loadout(rng, sym, ids[0], name, ident, capacity),
            Event("StoredShips", o =>
            {
                o["StationName"] = station;
                o["MarketID"] = rng.NextInt64(3_200_000_000, 3_900_000_000);
                o["StarSystem"] = system;
                o["ShipsHere"] = new JsonArray
                {
                    StoredShip(ships[1], ids[1], names[1], rng),
                    StoredShip(ships[3], ids[3], names[3], rng),
                };
                var remote = StoredShip(ships[2], ids[2], names[2], rng);
                remote["StarSystem"] = remoteSystem;
                remote["ShipMarketID"] = rng.NextInt64(3_200_000_000, 3_900_000_000);
                remote["TransferPrice"] = rng.Next(1_000, 90_000);
                remote["TransferTime"] = rng.Next(300, 3_000);
                o["ShipsRemote"] = new JsonArray { remote };
            }),
            Event("Status", o =>
            {
                var hardpoints = rng.Next(2) == 0 ? 0L : 1L << 6;   // retracted / deployed
                o["Flags"] = hardpoints | (rng.Next(6) == 0 ? 1L << 20 : 0L);   // now and then overheating, a critical alert
                o["Fuel"] = new JsonObject { ["FuelMain"] = main };
                o["Cargo"] = Math.Round(rng.NextDouble() * 64, 0);
                o["Balance"] = credits;
            }),
        };
    }

    private static string Loadout(Random rng, string sym, long id, string name, string ident, double capacity)
        => Event("Loadout", o =>
        {
            // Like the real journal: Loadout names the ship by symbol only.
            o["Ship"] = sym;
            o["ShipID"] = id;
            o["ShipName"] = name;
            o["ShipIdent"] = ident;
            o["FuelCapacity"] = new JsonObject { ["Main"] = capacity, ["Reserve"] = 0.5 };
            o["UnladenMass"] = Math.Round(200 + rng.NextDouble() * 600, 1);
            o["CargoCapacity"] = Pick(rng, new[] { 0, 16, 64, 128, 256 });
            o["Modules"] = new JsonArray
            {
                new JsonObject { ["Slot"] = "PowerPlant", ["Item"] = "int_powerplant_size5_class5", ["On"] = true },
                new JsonObject
                {
                    ["Slot"] = "FrameShiftDrive", ["Item"] = "int_hyperdrive_size5_class5", ["On"] = true,
                    // Engineered, so the planner links carry a blueprint and an experimental effect.
                    ["Engineering"] = new JsonObject
                    {
                        ["Engineer"] = "Felicity Farseer", ["EngineerID"] = 300100, ["BlueprintID"] = 128673694,
                        ["BlueprintName"] = "FSD_LongRange", ["Level"] = rng.Next(1, 6), ["Quality"] = Math.Round(rng.NextDouble(), 2),
                        ["ExperimentalEffect"] = "special_fsd_heavy", ["ExperimentalEffect_Localised"] = "Mass Manager",
                        ["Modifiers"] = new JsonArray(),
                    },
                },
                new JsonObject { ["Slot"] = "MediumHardpoint1", ["Item"] = "hpt_pulselaser_gimbal_medium", ["On"] = true },
                new JsonObject { ["Slot"] = "MediumHardpoint2", ["Item"] = "hpt_pulselaser_gimbal_medium", ["On"] = true },
                new JsonObject { ["Slot"] = "TinyHardpoint1", ["Item"] = "hpt_shieldbooster_size0_class5", ["On"] = true },
            };
        });

    private static JsonObject StoredShip((string Sym, string Loc) ship, long id, string name, Random rng) => new()
    {
        ["ShipID"] = id,
        ["ShipType"] = ship.Sym,
        ["ShipType_Localised"] = ship.Loc,
        ["Name"] = name,
        ["Value"] = rng.NextInt64(100_000, 500_000_000),
        ["Hot"] = false,
    };
}

/// <summary>Random engineering materials across all three categories for the Materials card.</summary>
public sealed class MaterialsSampleSource : JournalSampleSource
{
    public override string CardKey => "materials";
    public override string DisplayName => "Materials";

    public override IReadOnlyList<string> Sample(Random rng)
    {
        return new[]
        {
            Event("Materials", o =>
            {
                o["Raw"] = Category(rng, "Raw");
                o["Manufactured"] = Category(rng, "Manufactured");
                o["Encoded"] = Category(rng, "Encoded");
            }),
        };
    }

    /// <summary>
    /// Draw from the real catalog and respect each material's own cap, so the inventory view's
    /// grades, fill bars and at-cap warnings are exercised rather than approximated. Roughly one
    /// material in six is filled right to its cap, which is what the trader hints key off.
    /// </summary>
    private static JsonArray Category(Random rng, string category)
    {
        var pool = Engineering.EngineeringCatalog.Default.Materials
            .Where(m => string.Equals(m.Category, category, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var arr = new JsonArray();
        foreach (var material in SamplePools.PickDistinct(rng, pool, rng.Next(pool.Count / 2, pool.Count + 1)))
        {
            var count = rng.Next(6) == 0 ? material.Cap : rng.Next(1, material.Cap);
            arr.Add(new JsonObject { ["Name"] = material.Symbol, ["Count"] = count });
        }
        return arr;
    }
}

/// <summary>
/// A <c>ShipLocker</c> across all four on-foot categories for the On-foot materials card: catalogued
/// goods (so the "where to find it" tooltips show) plus a few uncatalogued symbols with only a
/// localised name, which exercise the name fallback.
/// </summary>
public sealed class OnFootMaterialsSampleSource : JournalSampleSource
{
    public override string CardKey => "onfoot-materials";
    public override string DisplayName => "On-foot materials";

    private static readonly (string Category, string Symbol, string Name)[] Extras =
    {
        ("Item", "chemicalsample", "Chemical Sample"),
        ("Item", "geneticsample", "Biological Sample"),
        ("Consumable", "healthpack", "Medkit"),
        ("Consumable", "energycell", "Energy Cell"),
        ("Consumable", "amm_grenade_frag", "Frag Grenade"),
        ("Data", "employeedirectory", "Employee Directory"),
    };

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var pool = Odyssey.OdysseyCatalog.Default.Materials;
        return new[]
        {
            Event("ShipLocker", o =>
            {
                foreach (var (prop, category) in new[]
                    { ("Items", "Item"), ("Components", "Component"), ("Consumables", "Consumable"), ("Data", "Data") })
                {
                    var arr = new JsonArray();
                    var ofCategory = pool.Where(m => string.Equals(m.Category, category, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (ofCategory.Count > 0)
                        foreach (var m in SamplePools.PickDistinct(rng, ofCategory, rng.Next(1, ofCategory.Count + 1)))
                            arr.Add(new JsonObject { ["Name"] = m.Symbol, ["Name_Localised"] = m.Name, ["OwnerID"] = 0, ["Count"] = rng.Next(1, 40) });
                    foreach (var x in Extras.Where(x => x.Category == category && rng.Next(2) == 0))
                        arr.Add(new JsonObject { ["Name"] = x.Symbol, ["Name_Localised"] = x.Name, ["OwnerID"] = 0, ["Count"] = rng.Next(1, 10) });
                    o[prop] = arr;
                }
            }),
        };
    }
}

/// <summary>
/// A random system with a star, a terraformable world and a landable body carrying biological
/// signals, plus a part-finished sample run and a Vista Genomics sale, so the Exploration card can be
/// driven without flying anywhere. Reshuffles alternate between landed on that body (the card's
/// surface view) and flying near it.
/// </summary>
public sealed class ExobiologySampleSource : JournalSampleSource
{
    public override string CardKey => "exobio";
    public override string DisplayName => "Exploration";

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var catalog = Exobio.ExobiologyCatalog.Default;
        var system = Pick(rng, SamplePools.Systems);
        var systemAddress = (long)rng.Next(1_000_000, int.MaxValue) * 1000;
        var bodyId = rng.Next(1, 40);
        var bodyName = system + Pick(rng, SamplePools.BodySuffixes);

        // A landable world whose physics the prediction engine can work with, and genera the DSS
        // reveals drawn from what those physics can grow — so the predicted and mapped views agree.
        var world = Pick(rng, Worlds);
        var environment = new Exobio.BodyEnvironment(
            world.PlanetClass, world.Atmosphere, world.AtmosphereType,
            world.GravityMs2 / 9.80665, world.TemperatureK, Landable: true, WasDiscovered: true, world.Volcanism);
        var growable = catalog.Predict(environment).Select(p => p.Genus).DistinctBy(g => g.Symbol).ToList();
        var pool = growable.Count > 0 ? growable : catalog.Genera.ToList();
        var genera = SamplePools.PickDistinct(rng, pool, rng.Next(1, Math.Min(3, pool.Count) + 1));
        var species = Pick(rng, catalog.Predict(environment, genera.Take(1).ToList()).Select(p => p.Species).ToList());
        var firstFootfall = rng.Next(2) == 0;

        var lines = new List<string>
        {
            // The system section: the honk (which the survey takes as arrival, so no FSDJump moves the
            // other cards' location), the main star and a terraformable world.
            Event("FSSDiscoveryScan", o =>
            {
                o["Progress"] = 0.5;
                o["BodyCount"] = rng.Next(6, 30);
                o["NonBodyCount"] = rng.Next(0, 10);
                o["SystemName"] = system;
                o["SystemAddress"] = systemAddress;
            }),
            Event("Scan", o =>
            {
                o["ScanType"] = "AutoScan";
                o["BodyName"] = system;
                o["BodyID"] = 0;
                o["StarSystem"] = system;
                o["SystemAddress"] = systemAddress;
                o["DistanceFromArrivalLS"] = 0.0;
                o["StarType"] = Pick(rng, new[] { "G", "K", "M", "F", "DA", "N" });
                o["StellarMass"] = Math.Round(0.3 + rng.NextDouble() * 1.5, 2);
                o["WasDiscovered"] = rng.Next(3) != 0;
                o["WasMapped"] = false;
            }),
            Event("Scan", o =>
            {
                o["ScanType"] = "Detailed";
                o["BodyName"] = system + " " + rng.Next(10, 20);   // never one of the BodySuffixes names
                o["BodyID"] = bodyId + 1;
                o["StarSystem"] = system;
                o["SystemAddress"] = systemAddress;
                o["DistanceFromArrivalLS"] = Math.Round(50 + rng.NextDouble() * 3000, 1);
                o["TerraformState"] = "Terraformable";
                o["PlanetClass"] = Pick(rng, new[] { "High metal content body", "Water world", "Rocky body" });
                o["MassEM"] = Math.Round(0.1 + rng.NextDouble() * 2, 3);
                o["Landable"] = false;
                o["WasDiscovered"] = rng.Next(2) == 0;
                o["WasMapped"] = false;
            }),
            Event("Scan", o =>
            {
                o["ScanType"] = "Detailed";
                o["StarSystem"] = system;
                o["DistanceFromArrivalLS"] = Math.Round(100 + rng.NextDouble() * 2000, 1);
                o["MassEM"] = Math.Round(0.02 + rng.NextDouble() * 0.3, 3);
                o["WasMapped"] = rng.Next(3) == 0;
                o["WasFootfalled"] = !firstFootfall;
                o["BodyName"] = bodyName;
                o["SystemAddress"] = systemAddress;
                o["BodyID"] = bodyId;
                o["PlanetClass"] = world.PlanetClass;
                o["Atmosphere"] = world.Atmosphere;
                o["AtmosphereType"] = world.AtmosphereType;
                o["Volcanism"] = world.Volcanism;
                o["SurfaceGravity"] = world.GravityMs2;
                o["SurfaceTemperature"] = world.TemperatureK;
                o["Landable"] = true;
                o["WasDiscovered"] = rng.Next(3) != 0;
            }),
            Event("SAASignalsFound", o =>
            {
                o["BodyName"] = bodyName;
                o["SystemAddress"] = systemAddress;
                o["BodyID"] = bodyId;
                o["Signals"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["Type"] = "$SAA_SignalType_Biological;",
                        ["Type_Localised"] = "Biological",
                        ["Count"] = genera.Count,
                    },
                };
                var list = new JsonArray();
                foreach (var g in genera)
                    list.Add(new JsonObject { ["Genus"] = g.Symbol, ["Genus_Localised"] = g.Name });
                o["Genuses"] = list;
            }),
            Event("ApproachBody", o =>
            {
                o["StarSystem"] = system;
                o["SystemAddress"] = systemAddress;
                o["Body"] = bodyName;
                o["BodyID"] = bodyId;
            }),
        };

        // Down on the body or flying near it: the card shows a different view for each.
        var landed = rng.Next(2) == 0;
        if (landed)
        {
            lines.Add(Event("Touchdown", o =>
            {
                o["PlayerControlled"] = true;
                o["StarSystem"] = system;
                o["SystemAddress"] = systemAddress;
                o["Body"] = bodyName;
                o["BodyID"] = bodyId;
                o["OnStation"] = false;
                o["OnPlanet"] = true;
            }));
            // Stepping out is what makes the footfall (and counts it in the session tally when the
            // body's scan said nobody had); the commander is back aboard for the Status below.
            if (firstFootfall)
            {
                foreach (var name in new[] { "Disembark", "Embark" })
                    lines.Add(Event(name, o =>
                    {
                        o["SRV"] = false;
                        o["StarSystem"] = system;
                        o["SystemAddress"] = systemAddress;
                        o["Body"] = bodyName;
                        o["BodyID"] = bodyId;
                        o["OnStation"] = false;
                        o["OnPlanet"] = true;
                    }));
            }
        }

        // An in-game route onward, shaped like NavRoute.json (the origin first), so the Route card's
        // lookahead marks have systems to mark.
        lines.Add(Event("NavRoute", o =>
        {
            var route = new JsonArray
            {
                new JsonObject { ["StarSystem"] = system, ["SystemAddress"] = systemAddress, ["StarClass"] = "K" },
            };
            var hops = rng.Next(3, 7);
            for (var i = 0; i < hops; i++)
                route.Add(new JsonObject
                {
                    ["StarSystem"] = $"Sample Sector {(char)('A' + rng.Next(26))}{(char)('A' + rng.Next(26))}-{(char)('A' + rng.Next(26))} b{rng.Next(1, 60)}-{rng.Next(0, 9)}",
                    ["SystemAddress"] = (long)rng.Next(1_000_000, int.MaxValue) * 1000 + i,
                    ["StarClass"] = Pick(rng, new[] { "M", "K", "F", "DA", "N" }),
                });
            o["Route"] = route;
        }));
        lines.Add(Event("Status", o =>
        {
            // InMainShip, plus Landed and HasLatLong when down.
            o["Flags"] = (1L << 24) | (landed ? (1L << 1) | (1L << 21) : 0L);
            o["Flags2"] = 0;
            if (!landed) return;
            o["BodyName"] = bodyName;
            o["Latitude"] = Math.Round(rng.NextDouble() * 140 - 70, 4);
            o["Longitude"] = Math.Round(rng.NextDouble() * 360 - 180, 4);
        }));

        // Walk a sample run part-way, or all the way, so both the in-progress and pending-sale
        // states show up across reshuffles.
        var stages = new[] { "Log", "Sample", "Analyse" };
        foreach (var stage in stages.Take(rng.Next(1, 4)))
            lines.Add(Event("ScanOrganic", o =>
            {
                o["ScanType"] = stage;
                o["Genus"] = species.GenusSymbol;
                o["Genus_Localised"] = species.Genus;
                o["Species"] = species.Symbol;
                o["Species_Localised"] = species.Name;
                o["SystemAddress"] = systemAddress;
                o["Body"] = bodyId;
            }));

        if (rng.Next(2) == 0)
        {
            var sold = Pick(rng, catalog.Species);
            var firstLogged = rng.Next(4) == 0;
            lines.Add(Event("SellOrganicData", o =>
            {
                o["MarketID"] = rng.Next(3_000_000, 3_900_000);
                o["BioData"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["Genus"] = sold.GenusSymbol,
                        ["Species"] = sold.Symbol,
                        ["Species_Localised"] = sold.Name,
                        ["Value"] = sold.Value,
                        ["Bonus"] = firstLogged ? sold.Value * 4 : 0,
                    },
                };
            }));
        }

        return lines;
    }

    private sealed record World(string PlanetClass, string Atmosphere, string AtmosphereType,
        double GravityMs2, double TemperatureK, string Volcanism = "");

    /// <summary>Typical bio-bearing worlds, one per major atmosphere, so reshuffles exercise different rules.</summary>
    private static readonly World[] Worlds =
    {
        new("High metal content body", "thin carbon dioxide atmosphere", "CarbonDioxide", 0.78, 182),
        new("Rocky body", "thin ammonia atmosphere", "Ammonia", 1.18, 171),
        new("Rocky body", "thin sulphur dioxide atmosphere", "SulphurDioxide", 2.35, 205),
        new("Icy body", "thin neon-rich atmosphere", "NeonRich", 1.47, 68),
        new("Rocky ice body", "thin argon atmosphere", "Argon", 0.98, 118, "minor water magma volcanism"),
        new("High metal content body", "thin water atmosphere", "Water", 1.96, 395),
    };
}

/// <summary>
/// An exobiology sampling run on foot, for the sampling guide and radar (#185): a scanned body (so the
/// radius is known), a <c>Log</c> where the commander stands, a walk and a <c>Sample</c>, then a short walk
/// that ends either still too close to the second sample or clear of both. Ends with the commander standing
/// on the body, so the guide stays on screen.
/// </summary>
public sealed class ExobioSamplingSampleSource : JournalSampleSource
{
    private const long HasLatLongFlag = 1L << 21;
    private const long OnFootFlags2 = (1L << 0) | (1L << 4);   // OnFoot | OnFootOnPlanet
    private const double RadiusMetres = 1_800_000;

    /// <summary>The key the "Simulate exobiology sampling" developer button runs.</summary>
    public const string Key = "exobio-sampling";

    public override string CardKey => Key;
    public override string DisplayName => "Exobiology sampling";

    /// <inheritdoc />
    public override bool InFullReshuffle => false;

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var catalog = Exobio.ExobiologyCatalog.Default;
        var species = Pick(rng, catalog.Species.Where(s => (catalog.Genus(s.GenusSymbol)?.SampleDistanceMeters ?? 0) > 0).ToList());
        var distance = catalog.Genus(species.GenusSymbol)!.SampleDistanceMeters;
        var systemAddress = (long)rng.Next(1_000_000, int.MaxValue) * 1000;
        var bodyId = rng.Next(1, 40);
        var bodyName = Pick(rng, SamplePools.Systems) + Pick(rng, SamplePools.BodySuffixes);

        var lines = new List<string>
        {
            Event("Scan", o =>
            {
                o["BodyName"] = bodyName;
                o["BodyID"] = bodyId;
                o["SystemAddress"] = systemAddress;
                o["Radius"] = RadiusMetres;
                o["PlanetClass"] = "Rocky body";
                o["Landable"] = true;
            }),
            Event("Touchdown", o =>
            {
                o["Body"] = bodyName;
                o["BodyID"] = bodyId;
                o["SystemAddress"] = systemAddress;
            }),
        };

        var lat = rng.NextDouble() * 100 - 50;
        var lon = rng.NextDouble() * 300 - 150;
        var heading = (double)rng.Next(360);

        void StandAt(double la, double lo, double h) => lines.Add(Event("Status", o =>
        {
            o["Flags"] = HasLatLongFlag;
            o["Flags2"] = OnFootFlags2;
            o["BodyName"] = bodyName;
            o["Latitude"] = Math.Round(la, 6);
            o["Longitude"] = Math.Round(lo, 6);
            o["Heading"] = (int)h;
            o["PlanetRadius"] = RadiusMetres;
        }));

        void Walk(double bearing, double metres)
        {
            (lat, lon) = Core.Surface.GreatCircle.Destination(lat, lon, bearing, metres, RadiusMetres);
            lon = Core.Surface.GreatCircle.NormalizeLongitude(lon);
            heading = bearing;
            StandAt(lat, lon, heading);
        }

        string Organic(string stage) => Event("ScanOrganic", o =>
        {
            o["ScanType"] = stage;
            o["Genus"] = species.GenusSymbol;
            o["Genus_Localised"] = species.Genus;
            o["Species"] = species.Symbol;
            o["Species_Localised"] = species.Name;
            o["SystemAddress"] = systemAddress;
            o["Body"] = bodyId;
        });

        StandAt(lat, lon, heading);
        lines.Add(Organic("Log"));
        Walk(heading, distance * 1.3);
        lines.Add(Organic("Sample"));
        // Half the time stop short (too close to the second sample), otherwise walk clear of both.
        Walk((heading + 90) % 360, rng.Next(2) == 0 ? distance * 0.6 : distance * 1.4);
        return lines;
    }
}

/// <summary>A random cargo hold for the Cargo card.</summary>
public sealed class CargoSampleSource : JournalSampleSource
{
    public override string CardKey => "cargo";
    public override string DisplayName => "Cargo";

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var picks = SamplePools.PickDistinct(rng, SamplePools.Commodities, rng.Next(2, 7));
        var inventory = new JsonArray();
        var total = 0;
        foreach (var (sym, locName) in picks)
        {
            var count = rng.Next(1, 500);
            total += count;
            // Now and then part or all of a stack is stolen, so the card's black market row gets seen.
            var stolen = rng.Next(4) == 0 ? rng.Next(1, count + 1) : 0;
            inventory.Add(new JsonObject
            {
                ["Name"] = sym,
                ["Name_Localised"] = locName,
                ["Count"] = count,
                ["Stolen"] = stolen,
            });
        }

        return new[]
        {
            Event("Cargo", o =>
            {
                o["Vessel"] = "Ship";
                o["Count"] = total;
                o["Inventory"] = inventory;
            }),
            Event("Status", o => o["Cargo"] = total),
        };
    }
}

/// <summary>
/// Everything the unified shopping list reads held counts from: a cargo hold, ship materials
/// (reusing the Cargo and Materials samplers) and an on-foot <c>ShipLocker</c> drawn from the
/// Odyssey catalog, so commodity, engineering and on-foot rows all move on a reshuffle.
/// </summary>
public sealed class ShoppingListSampleSource : JournalSampleSource
{
    public override string CardKey => "shopping";
    public override string DisplayName => "Shopping list";

    /// <summary>
    /// Development-only list lines, shown by the card while developer mode is on and nothing else is
    /// listed, so row quantities and the Find action can be exercised on fresh settings. They are
    /// derived each tick and never written to the commander's settings.
    /// </summary>
    public static IReadOnlyList<ShoppingList.ShoppingEntry> SampleEntries { get; } = new[]
    {
        new ShoppingList.ShoppingEntry(ShoppingList.ShoppingItemKind.Commodity, "steel", "Steel", 120, ShoppingList.ShoppingItemSource.Colonisation),
        new ShoppingList.ShoppingEntry(ShoppingList.ShoppingItemKind.Commodity, "aluminium", "Aluminium", 80, ShoppingList.ShoppingItemSource.Colonisation),
        new ShoppingList.ShoppingEntry(ShoppingList.ShoppingItemKind.Raw, "iron", "Iron", 20, ShoppingList.ShoppingItemSource.Engineering),
    };

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var lines = new List<string>();
        lines.AddRange(new CargoSampleSource().Sample(rng));
        lines.AddRange(new MaterialsSampleSource().Sample(rng));

        var pool = Odyssey.OdysseyCatalog.Default.Materials;
        lines.Add(Event("ShipLocker", o =>
        {
            foreach (var (prop, category) in new[]
                { ("Items", "Item"), ("Components", "Component"), ("Consumables", "Consumable"), ("Data", "Data") })
            {
                var arr = new JsonArray();
                var ofCategory = pool.Where(m => string.Equals(m.Category, category, StringComparison.OrdinalIgnoreCase)).ToList();
                if (ofCategory.Count > 0)
                    foreach (var m in SamplePools.PickDistinct(rng, ofCategory, rng.Next(1, ofCategory.Count + 1)))
                        arr.Add(new JsonObject { ["Name"] = m.Symbol, ["OwnerID"] = 0, ["Count"] = rng.Next(1, 30) });
                o[prop] = arr;
            }
        }));
        return lines;
    }
}

/// <summary>
/// Several concurrent colonisation projects for the Colonisation card's picker and combined list: a
/// few open builds that share some commodities, one finished build, and a delivery against the first.
/// Each depot is preceded by a <c>Docked</c> so the project carries a station and system name.
/// </summary>
public sealed class ColonisationProjectsSampleSource : JournalSampleSource
{
    public override string CardKey => "colonisation";
    public override string DisplayName => "Colonisation projects";

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var events = new List<string>();
        var sites = SamplePools.PickDistinct(rng, SamplePools.ConstructionSites, rng.Next(3, 5));
        // A shared core of commodities makes the combined list sum across projects.
        var shared = SamplePools.PickDistinct(rng, SamplePools.Construction, 4);
        (long MarketId, string Sym, string Loc)? delivery = null;

        for (var i = 0; i < sites.Count; i++)
        {
            var system = Pick(rng, SamplePools.Systems);
            var station = "Orbital Construction Site: " + sites[i];
            var marketId = 3_800_000_000L + rng.Next(0, 99_999_999);
            var finished = i == sites.Count - 1;   // the last one is already built

            var picks = new List<(string Sym, string Loc)>(shared);
            foreach (var extra in SamplePools.PickDistinct(rng, SamplePools.Construction, rng.Next(2, 6)))
                if (!picks.Any(p => p.Sym == extra.Sym)) picks.Add(extra);

            var resources = new JsonArray();
            double totalReq = 0, totalProv = 0;
            foreach (var (sym, loc) in picks)
            {
                var required = rng.Next(50, 9_000);
                var provided = finished ? required : rng.Next(0, required);
                totalReq += required;
                totalProv += provided;
                resources.Add(new JsonObject
                {
                    ["Name"] = $"${sym}_name;",
                    ["Name_Localised"] = loc,
                    ["RequiredAmount"] = required,
                    ["ProvidedAmount"] = provided,
                    ["Payment"] = rng.Next(500, 12_000),
                });
                if (i == 0 && delivery is null && !finished) delivery = (marketId, sym, loc);
            }

            events.Add(Event("Docked", o =>
            {
                o["StationName"] = station;
                o["StationType"] = "SurfaceStation";
                o["StarSystem"] = system;
                o["MarketID"] = marketId;
            }));
            var progress = finished ? 1.0 : Math.Round(totalProv / totalReq, 4);
            events.Add(Event("ColonisationConstructionDepot", o =>
            {
                o["MarketID"] = marketId;
                o["ConstructionProgress"] = progress;
                o["ConstructionComplete"] = finished;
                o["ConstructionFailed"] = false;
                o["ResourcesRequired"] = resources;
            }));
        }

        if (delivery is { } d)
            events.Add(Event("ColonisationContribution", o =>
            {
                o["MarketID"] = d.MarketId;
                o["Contributions"] = new JsonArray(new JsonObject
                {
                    ["Name"] = $"${d.Sym}_name;",
                    ["Name_Localised"] = d.Loc,
                    ["Amount"] = rng.Next(1, 40),
                });
            }));

        return events;
    }
}

/// <summary>
/// A random colonisation construction depot for the Colonisation card, plus a small cargo hold
/// carrying some of what the depot still needs — so the "in hold" cross-reference highlight shows.
/// </summary>
public sealed class ColonisationSampleSource : JournalSampleSource
{
    public override string CardKey => "colonisation";
    public override string DisplayName => "Colonisation";

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var system = Pick(rng, SamplePools.Systems);
        var station = "Orbital Construction Site: " + Pick(rng, SamplePools.ConstructionSites);
        var marketId = 3_900_000_000L + rng.Next(0, 99_999_999);

        var picks = SamplePools.PickDistinct(rng, SamplePools.Construction, rng.Next(8, 15));
        var resources = new JsonArray();
        long totalReq = 0, totalProv = 0;
        var outstanding = new List<(string Sym, string Loc, int Remaining)>();

        foreach (var (sym, loc) in picks)
        {
            var required = rng.Next(50, 15_000);
            var provided = rng.Next(0, required + 1);
            totalReq += required;
            totalProv += provided;
            if (required - provided > 0) outstanding.Add((sym, loc, required - provided));

            resources.Add(new JsonObject
            {
                ["Name"] = $"${sym}_name;",
                ["Name_Localised"] = loc,
                ["RequiredAmount"] = required,
                ["ProvidedAmount"] = provided,
                ["Payment"] = rng.Next(500, 12_000),
            });
        }

        var progress = totalReq > 0 ? Math.Round((double)totalProv / totalReq, 4) : 0;

        var events = new List<string>
        {
            // Docked first so the tracker can stamp the site's station name from live state.
            Event("Docked", o =>
            {
                o["StationName"] = station;
                o["StationType"] = "SurfaceStation";
                o["StarSystem"] = system;
            }),
            Event("ColonisationConstructionDepot", o =>
            {
                o["MarketID"] = marketId;
                o["ConstructionProgress"] = progress;
                o["ConstructionComplete"] = false;
                o["ConstructionFailed"] = false;
                o["ResourcesRequired"] = resources;
            }),
        };

        // Stock the hold with a couple of the needed commodities: one fully covered (green ✓),
        // the rest partial — so both cross-reference states are visible.
        var carried = SamplePools.PickDistinct(rng, outstanding, Math.Min(3, outstanding.Count));
        if (carried.Count > 0)
        {
            var inventory = new JsonArray();
            var total = 0;
            for (var i = 0; i < carried.Count; i++)
            {
                var (sym, loc, remaining) = carried[i];
                var count = i == 0 ? remaining + rng.Next(0, 50) : Math.Max(1, remaining / 2);
                total += count;
                inventory.Add(new JsonObject
                {
                    ["Name"] = sym,
                    ["Name_Localised"] = loc,
                    ["Count"] = count,
                    ["Stolen"] = 0,
                });
            }

            events.Add(Event("Cargo", o =>
            {
                o["Vessel"] = "Ship";
                o["Count"] = total;
                o["Inventory"] = inventory;
            }));
            events.Add(Event("Status", o => o["Cargo"] = total));
        }

        return events;
    }
}

/// <summary>
/// A random station commodity market for the Market card: a full board (some goods the station
/// buys, some it sells) plus a small cargo hold carrying a few of the commodities the station has
/// demand for — so the "your hold, sold here" valuation lights up.
/// </summary>
public sealed class MarketSampleSource : JournalSampleSource
{
    public override string CardKey => "market";
    public override string DisplayName => "Market";

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var system = Pick(rng, SamplePools.Systems);
        var station = Pick(rng, SamplePools.Stations);
        var marketId = 3_700_000_000L + rng.Next(0, 99_999_999);

        var picks = SamplePools.PickDistinct(rng, SamplePools.MarketGoods, rng.Next(10, SamplePools.MarketGoods.Length + 1));
        var items = new JsonArray();
        var demanded = new List<(string Sym, string Loc)>();

        foreach (var (sym, loc, cat, mean) in picks)
        {
            var item = new JsonObject
            {
                ["Name"] = $"${sym}_name;",
                ["Name_Localised"] = loc,
                ["Category_Localised"] = cat,
                ["MeanPrice"] = mean,
                ["Rare"] = false,
            };

            // A commodity is usually either supplied (the station sells it) or demanded (it buys it).
            if (rng.Next(2) == 0)
            {
                // Demanded: the station buys it from the commander for roughly its mean price.
                var sell = (int)Math.Round(mean * (0.85 + rng.NextDouble() * 0.4));
                item["BuyPrice"] = 0;
                item["SellPrice"] = sell;
                item["Stock"] = 0;
                item["Demand"] = rng.Next(1, 25_000);
                demanded.Add((sym, loc));
            }
            else
            {
                // Supplied: the station sells it to the commander; no meaningful demand.
                item["BuyPrice"] = (int)Math.Round(mean * (0.8 + rng.NextDouble() * 0.3));
                item["SellPrice"] = 0;
                item["Stock"] = rng.Next(1, 40_000);
                item["Demand"] = 0;
            }

            items.Add(item);
        }

        var events = new List<string>
        {
            Event("Market", o =>
            {
                o["MarketID"] = marketId;
                o["StationName"] = station;
                o["StarSystem"] = system;
                o["Items"] = items;
            }),
        };

        // Stock the hold with a couple of the commodities the station has demand for, so the card's
        // valuation shows real numbers. If nothing is demanded the card falls back to "best sells".
        var carried = SamplePools.PickDistinct(rng, demanded, Math.Min(4, demanded.Count));
        if (carried.Count > 0)
        {
            var inventory = new JsonArray();
            var total = 0;
            foreach (var (sym, loc) in carried)
            {
                var count = rng.Next(4, 200);
                total += count;
                inventory.Add(new JsonObject
                {
                    ["Name"] = sym,
                    ["Name_Localised"] = loc,
                    ["Count"] = count,
                    ["Stolen"] = 0,
                });
            }

            events.Add(Event("Cargo", o =>
            {
                o["Vessel"] = "Ship";
                o["Count"] = total;
                o["Inventory"] = inventory;
            }));
            events.Add(Event("Status", o => o["Cargo"] = total));
        }

        return events;
    }
}

/// <summary>
/// A plausible massacre stack for the Missions card: several kill missions from different giver
/// factions against one common target, a couple against a second target, and a redirect so the
/// hand-in grouping has something ready in it.
/// </summary>
public sealed class MissionsSampleSource : JournalSampleSource
{
    public override string CardKey => "missions";
    public override string DisplayName => "Missions";

    private static readonly string[] FactionSuffixes =
    {
        "Front", "Purple Council", "Jet Comms", "Blue Society", "Crimson Legal Group",
        "Corporation", "Independents", "Interstellar", "Silver Mafia",
    };

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var system = Pick(rng, SamplePools.Systems);
        var station = Pick(rng, SamplePools.Stations);
        var target = $"{system} {Pick(rng, FactionSuffixes)}";

        var lines = new List<string>();
        var missionId = rng.Next(800_000_000, 900_000_000);

        // The stack: several boards, one target. Wing missions, as massacre stacking requires. The
        // first mission gets a short deadline so the card's near-expiry highlight is exercisable in
        // developer mode without waiting a week for a real one to run down.
        var stackSize = rng.Next(3, 7);
        var givers = SamplePools.PickDistinct(rng, FactionSuffixes, stackSize);
        for (var i = 0; i < stackSize; i++)
        {
            var kills = rng.Next(8, 60);
            var expiry = i == 0
                ? DateTimeOffset.UtcNow.AddMinutes(rng.Next(20, 110))
                : DateTimeOffset.UtcNow.AddDays(7);
            lines.Add(Accepted(++missionId, $"{system} {givers[i]}", target, kills,
                rng.Next(400_000, 3_000_000), system, station, expiry));
        }

        // A second, smaller target so the card shows more than one stack.
        var otherTarget = $"{Pick(rng, SamplePools.Systems)} {Pick(rng, FactionSuffixes)}";
        for (var i = 0; i < rng.Next(1, 3); i++)
            lines.Add(Accepted(++missionId, $"{system} {Pick(rng, FactionSuffixes)}", otherTarget,
                rng.Next(6, 25), rng.Next(200_000, 900_000), system, Pick(rng, SamplePools.Stations)));

        // One already finished, so a hand-in group shows as ready.
        lines.Add(Event("MissionRedirected", o =>
        {
            o["MissionID"] = missionId;
            o["Name"] = "Mission_MassacreWing";
            o["NewDestinationSystem"] = system;
            o["NewDestinationStation"] = station;
        }));

        // Kills logged against the main target, for the running tally.
        for (var i = 0; i < rng.Next(0, 15); i++)
            lines.Add(Event("Bounty", o =>
            {
                o["VictimFaction"] = target;
                o["TotalReward"] = rng.Next(20_000, 400_000);
            }));

        return lines;
    }

    private static string Accepted(
        long id, string giver, string target, int kills, int reward, string system, string station,
        DateTimeOffset? expiry = null) =>
        Event("MissionAccepted", o =>
        {
            o["MissionID"] = id;
            o["Faction"] = giver;
            o["Name"] = "Mission_MassacreWing";
            o["LocalisedName"] = $"Kill {kills} Pirates";
            o["TargetType"] = "$MissionUtil_FactionTag_Pirate;";
            o["TargetType_Localised"] = "Pirates";
            o["TargetFaction"] = target;
            o["KillCount"] = kills;
            o["DestinationSystem"] = system;
            o["DestinationStation"] = station;
            o["Expiry"] = (expiry ?? DateTimeOffset.UtcNow.AddDays(7)).ToString("O");
            o["Wing"] = true;
            o["Influence"] = "++";
            o["Reputation"] = "++";
            o["Reward"] = reward;
        });
}

/// <summary>
/// Sample source for the pilot-rank card. Emits the same trio the game does — a <c>Rank</c> snapshot,
/// a matching <c>Progress</c> snapshot, and sometimes a <c>Promotion</c> — so the card, the ladder
/// lookup and the promotion path all get exercised through the real parsers.
/// </summary>
public sealed class RanksSampleSource : JournalSampleSource
{
    public override string CardKey => "ranks";
    public override string DisplayName => "Ranks";

    // The journal's own field names. Mercenary is "Soldier" here, as the game writes it.
    private static readonly string[] Fields = { "Combat", "Trade", "Explore", "Exobiologist", "Soldier" };

    public override IReadOnlyList<string> Sample(Random rng)
    {
        // Bias towards the mid ladder so the card usually shows names rather than a wall of Elite,
        // but let it reach the Elite tiers often enough to exercise them.
        var indices = Fields.ToDictionary(f => f, _ => rng.Next(100) < 15 ? rng.Next(8, 14) : rng.Next(0, 8));

        var lines = new List<string>
        {
            Event("Rank", o =>
            {
                foreach (var (field, index) in indices) o[field] = index;
                o["Empire"] = rng.Next(0, 14);
                o["Federation"] = rng.Next(0, 14);
                o["CQC"] = 0;
            }),
            Event("Progress", o =>
            {
                foreach (var field in Fields) o[field] = rng.Next(0, 100);
                o["Empire"] = rng.Next(0, 100);
                o["Federation"] = rng.Next(0, 100);
                o["CQC"] = 0;
            }),
        };

        // Every so often, promote one rank that has somewhere left to climb.
        if (rng.Next(100) < 40)
        {
            var climbable = Fields.Where(f => indices[f] < 13).ToList();
            if (climbable.Count > 0)
            {
                var field = Pick(rng, climbable);
                lines.Add(Event("Promotion", o => o[field] = indices[field] + 1));
            }
        }

        return lines;
    }
}

/// <summary>
/// Sample source for the mining card: a fabricated <c>ProspectedAsteroid</c> hit — sometimes with a
/// deep-core motherlode — plus a <c>Market</c> snapshot quoting real-looking mean prices, so the
/// price-learning path and the "worth mining" highlight both get exercised without flying anywhere.
/// </summary>
public sealed class MiningSampleSource : JournalSampleSource
{
    public override string CardKey => "mining";
    public override string DisplayName => "Mining";

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var picks = SamplePools.PickDistinct(rng, SamplePools.MiningMaterials, rng.Next(1, 4));
        var materials = new JsonArray();
        foreach (var (sym, loc, _) in picks)
            materials.Add(new JsonObject
            {
                ["Name"] = sym,
                ["Name_Localised"] = loc,
                ["Proportion"] = Math.Round(rng.NextDouble() * 35 + 5, 2),
            });

        var content = Pick(rng, new[] { "Low", "Medium", "High" });
        var lines = new List<string>
        {
            Event("ProspectedAsteroid", o =>
            {
                o["Materials"] = materials;
                if (rng.Next(100) < 30)
                {
                    var (sym, loc, _) = Pick(rng, SamplePools.MiningMaterials);
                    o["MotherlodeMaterial"] = sym;
                    o["MotherlodeMaterial_Localised"] = loc;
                }
                o["Content"] = $"$AsteroidMaterialContent_{content};";
                o["Content_Localised"] = $"Material Content: {content}";
                o["Remaining"] = Math.Round(100 - rng.NextDouble() * 40, 1);
            }),
        };

        // A market quote every so often, so the "known prices" count in the card actually moves.
        if (rng.Next(100) < 50)
        {
            var goods = new JsonArray();
            foreach (var (sym, loc, mean) in SamplePools.MiningMaterials)
                goods.Add(new JsonObject
                {
                    ["Name"] = sym,
                    ["Name_Localised"] = loc,
                    ["Category_Localised"] = "Minerals",
                    ["MeanPrice"] = mean,
                    ["BuyPrice"] = 0,
                    ["SellPrice"] = (int)Math.Round(mean * (0.9 + rng.NextDouble() * 0.2)),
                    ["Stock"] = 0,
                    ["Demand"] = rng.Next(1, 5000),
                    ["Rare"] = false,
                });

            lines.Add(Event("Market", o =>
            {
                o["MarketID"] = 3_700_000_000L + rng.Next(0, 99_999_999);
                o["StationName"] = Pick(rng, SamplePools.Stations);
                o["StarSystem"] = Pick(rng, SamplePools.Systems);
                o["Items"] = goods;
            }));
        }

        return lines;
    }
}

/// <summary>
/// Sample source for the Community Goals card. Emits a <c>CommunityGoal</c> snapshot with one or two
/// active goals, sometimes followed by a <c>CommunityGoalJoin</c> and occasionally a
/// <c>CommunityGoalReward</c>, so the card's joined/rewarded states get exercised too.
/// </summary>
public sealed class CommunityGoalSampleSource : JournalSampleSource
{
    public override string CardKey => "community-goals";
    public override string DisplayName => "Community Goals";

    private static readonly string[] Titles =
    {
        "Battle for the Core", "Defence of the Faucett Enterprise", "Helping the Hunt Legion Fight Back",
        "Bright Sun Imperium Combat Support", "Pirate Massacre at Robigo",
    };

    private static readonly string[] Tiers = { "Tier 1", "Tier 2", "Tier 3", "Tier 4", "Tier 5" };

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var lines = new List<string>();
        var goals = new JsonArray();

        var primaryId = rng.Next(10_000, 99_999);
        var system = Pick(rng, SamplePools.Systems);
        var station = Pick(rng, SamplePools.Stations);
        var title = Pick(rng, Titles);
        var total = rng.Next(500_000, 50_000_000);
        var mine = rng.Next(1_000, 200_000);
        var tierIndex = rng.Next(0, Tiers.Length);

        goals.Add(new JsonObject
        {
            ["CGID"] = primaryId,
            ["Title"] = title,
            ["SystemName"] = system,
            ["MarketName"] = station,
            ["Expiry"] = DateTimeOffset.UtcNow.AddDays(rng.Next(1, 10)).ToString("O"),
            ["IsComplete"] = false,
            ["CurrentTotal"] = total,
            ["PlayerContribution"] = mine,
            ["NumContributors"] = rng.Next(200, 8000),
            ["TopRankSize"] = 10,
            ["TopTier"] = new JsonObject { ["Name"] = Tiers[^1], ["Bonus"] = (5_000_000).ToString() },
            ["TierReached"] = Tiers[tierIndex],
            ["PlayerInTopRank"] = rng.Next(100) < 15,
            ["PlayerPercentileBand"] = rng.Next(1, 100),
        });

        // A second, smaller goal so the list shows more than one card.
        if (rng.Next(100) < 60)
        {
            var secondId = primaryId + 1;
            goals.Add(new JsonObject
            {
                ["CGID"] = secondId,
                ["Title"] = Pick(rng, Titles),
                ["SystemName"] = Pick(rng, SamplePools.Systems),
                ["MarketName"] = Pick(rng, SamplePools.Stations),
                ["Expiry"] = DateTimeOffset.UtcNow.AddDays(rng.Next(1, 14)).ToString("O"),
                ["IsComplete"] = false,
                ["CurrentTotal"] = rng.Next(100_000, 5_000_000),
                ["PlayerContribution"] = 0,
                ["NumContributors"] = rng.Next(50, 2000),
            });
        }

        lines.Add(Event("CommunityGoal", o => o["CurrentGoals"] = goals));

        // Most of the time this commander has actually joined the primary goal.
        if (rng.Next(100) < 70)
            lines.Add(Event("CommunityGoalJoin", o =>
            {
                o["CGID"] = primaryId;
                o["Name"] = title;
                o["System"] = system;
            }));

        // Occasionally show a completed, rewarded goal too.
        if (rng.Next(100) < 25)
            lines.Add(Event("CommunityGoalReward", o =>
            {
                o["CGID"] = primaryId;
                o["Name"] = title;
                o["System"] = system;
                o["Reward"] = rng.Next(50_000, 2_000_000);
                o["Bonus"] = rng.Next(0, 500_000);
            }));

        return lines;
    }
}

/// <summary>
/// Dev sample source for the overlay and voice-callout feature: fabricates a low-fuel status update, docking low on ammo,
/// a completed exobiology three-sample run, and a colonisation cargo delivery that fully covers a
/// shopping-list commodity — four of the moments <see cref="Voice.VoiceCalloutTracker"/> turns into
/// spoken callouts, and the same state the overlay's content is built from — so both are exercisable
/// without flying anywhere. It also books a fleet-carrier jump, either still to leave (the overlay
/// counts down to departure) or just gone (it counts down the cooldown). Has no dashboard card of its
/// own; it's triggered from Developer Options.
/// </summary>
public sealed class OverlayVoiceSampleSource : JournalSampleSource
{
    public override string CardKey => "overlay-voice";
    public override string DisplayName => "Overlay & Voice";

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var catalog = Exobio.ExobiologyCatalog.Default;
        var genus = Pick(rng, catalog.Genera);
        var species = Pick(rng, genus.Species);
        var systemAddress = (long)rng.Next(1_000_000, int.MaxValue) * 1000;
        var bodyId = rng.Next(1, 40);
        const double capacity = 32.0;

        var (constructionSym, constructionLoc) = Pick(rng, SamplePools.Construction);
        var marketId = 3_950_000_000L + rng.Next(0, 99_999_999);

        var lines = new List<string>
        {
            // Fuel low enough to cross the callout threshold (well under a quarter of the tank).
            // The same loadout has few missiles and no rounds left, so the docking below warns about ammo.
            Event("Loadout", o =>
            {
                o["FuelCapacity"] = new JsonObject { ["Main"] = capacity };
                o["Modules"] = new JsonArray
                {
                    new JsonObject { ["Slot"] = "MediumHardpoint1", ["Item"] = "hpt_dumbfiremissilerack_fixed_medium", ["AmmoInClip"] = rng.Next(1, 12), ["AmmoInHopper"] = 0 },
                    new JsonObject { ["Slot"] = "MediumHardpoint2", ["Item"] = "hpt_multicannon_gimbal_medium", ["AmmoInClip"] = 0, ["AmmoInHopper"] = 0 },
                };
            }),
            Event("Status", o => o["Fuel"] = new JsonObject { ["FuelMain"] = Math.Round(capacity * 0.1, 1) }),

            // A completed three-sample scan run: Log, Sample, then the closing Analyse.
            ScanOrganicEvent("Log", species, systemAddress, bodyId),
            ScanOrganicEvent("Sample", species, systemAddress, bodyId),
            ScanOrganicEvent("Analyse", species, systemAddress, bodyId),

            // A depot needing one commodity, then a cargo hold that fully covers it.
            Event("ColonisationConstructionDepot", o =>
            {
                o["MarketID"] = marketId;
                o["ConstructionProgress"] = 0.5;
                o["ConstructionComplete"] = false;
                o["ConstructionFailed"] = false;
                o["ResourcesRequired"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["Name"] = $"${constructionSym}_name;",
                        ["Name_Localised"] = constructionLoc,
                        ["RequiredAmount"] = 50,
                        ["ProvidedAmount"] = 0,
                        ["Payment"] = 1000,
                    },
                };
            }),
            Event("Cargo", o =>
            {
                o["Vessel"] = "Ship";
                o["Count"] = 60;
                o["Inventory"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["Name"] = constructionSym,
                        ["Name_Localised"] = constructionLoc,
                        ["Count"] = 60,
                        ["Stolen"] = 0,
                    },
                };
            }),
        };

        lines.Add(Event("Docked", o =>
        {
            o["StationName"] = Pick(rng, SamplePools.Stations);
            o["StarSystem"] = Pick(rng, SamplePools.Systems);
            o["StationServices"] = new JsonArray { "dock", "refuel", "repair", "rearm" };
        }));

        lines.AddRange(CarrierJump(rng));
        return lines;
    }

    /// <summary>
    /// A booked carrier jump, half the time still to depart and half the time already gone. A departed
    /// one is followed by the <c>CarrierLocation</c> the game logs at departure. No <c>CarrierID</c>, so
    /// it is never mistaken for some other carrier when a real one is already known.
    /// </summary>
    private static IEnumerable<string> CarrierJump(Random rng)
    {
        var destination = Pick(rng, SamplePools.Systems);
        var departed = rng.Next(2) == 0;
        var departure = departed
            ? DateTimeOffset.UtcNow.AddSeconds(-rng.Next(20, 120))
            : DateTimeOffset.UtcNow.AddSeconds(rng.Next(60, 900));

        yield return Event("CarrierJumpRequest", o =>
        {
            o["CarrierType"] = "FleetCarrier";
            o["SystemName"] = destination;
            o["DepartureTime"] = departure.ToString("yyyy-MM-ddTHH:mm:ssZ");
        });

        if (departed)
        {
            yield return Event("CarrierLocation", o =>
            {
                o["CarrierType"] = "FleetCarrier";
                o["StarSystem"] = destination;
            });
        }
    }

    private static string ScanOrganicEvent(string stage, Exobio.BioSpecies species, long systemAddress, int bodyId) =>
        Event("ScanOrganic", o =>
        {
            o["ScanType"] = stage;
            o["Genus"] = species.GenusSymbol;
            o["Genus_Localised"] = species.Genus;
            o["Species"] = species.Symbol;
            o["Species_Localised"] = species.Name;
            o["SystemAddress"] = systemAddress;
            o["Body"] = bodyId;
        });
}
