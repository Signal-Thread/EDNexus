using System.Text.Json.Nodes;

namespace EDNexus.Core.Dev;

/// <summary>
/// The Fleet carrier card: a <c>CarrierStats</c> with Finance and Crew (services in random states), a
/// bank deposit, a crew-service change, a tritium donation, some cargo moved aboard, purchase and sale
/// orders (one sale order larger than the cargo tally, so the warning shows), and a booked jump that half
/// the time has already departed (followed by its <c>CarrierLocation</c>). The balance is sometimes low
/// enough to trip the low-balance warning.
/// </summary>
public sealed class CarrierSampleSource : JournalSampleSource
{
    /// <summary>The sample carrier's id; also its market id.</summary>
    public const long SampleCarrierId = 3700000042;

    private const string Callsign = "K7Q-B3L";

    private static readonly string[] Names = { "NOMAD'S REACH", "DEEP HORIZON", "LAST LIGHT", "IRON HARBOUR" };

    private static readonly string[] CrewNames =
    {
        "Boris Terrell", "Adalee Dervishi", "Lucille Mcintosh", "Murray Solomon", "Todd Solis",
        "Chelsea Charles", "Monroe Salinas", "Kent Ball", "Dale Carr", "Foster Hudson",
    };

    private static readonly string[] CoreRoles = { "Captain", "Commodities", "CarrierFuel" };

    private static readonly string[] OptionalRoles =
    {
        "Refuel", "Repair", "Rearm", "VoucherRedemption", "Shipyard", "Outfitting",
        "BlackMarket", "Exploration", "Bartender", "VistaGenomics", "PioneerSupplies",
    };

    private static readonly (string Sym, string? Loc)[] Commodities =
    {
        ("tritium", null), ("steel", null), ("aluminium", null), ("liquidoxygen", "Liquid oxygen"),
        ("cmmcomposite", "CMM Composite"), ("polymers", null), ("insulatingmembrane", "Insulating Membrane"),
    };

    public override string CardKey => "carrier";
    public override string DisplayName => "Fleet carrier";

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var name = Pick(rng, Names);
        // Low (under ~4 weeks of a ~25M/week upkeep) a third of the time, so the warning shows.
        var balance = rng.Next(3) == 0 ? rng.NextInt64(10_000_000, 90_000_000) : rng.NextInt64(300_000_000, 2_000_000_000);
        var reserve = balance / 100 * rng.Next(5, 30);
        var fuel = rng.Next(50, 1000);
        var crew = new JsonArray();
        var names = CrewNames.OrderBy(_ => rng.Next()).ToArray();
        var n = 0;
        foreach (var role in CoreRoles)
            crew.Add(new JsonObject { ["CrewRole"] = role, ["Activated"] = true, ["Enabled"] = true, ["CrewName"] = names[n++ % names.Length] });
        foreach (var role in OptionalRoles)
        {
            var roll = rng.Next(10);
            var member = new JsonObject { ["CrewRole"] = role, ["Activated"] = roll > 1 };
            if (roll > 1)
            {
                member["Enabled"] = roll > 3;
                member["CrewName"] = names[n++ % names.Length];
            }
            crew.Add(member);
        }

        var lines = new List<string>
        {
            Event("CarrierStats", o =>
            {
                o["CarrierID"] = SampleCarrierId;
                o["CarrierType"] = "FleetCarrier";
                o["Callsign"] = Callsign;
                o["Name"] = name;
                o["DockingAccess"] = Pick(rng, new[] { "all", "friends", "squadron", "squadronfriends", "none" });
                o["AllowNotorious"] = rng.Next(2) == 0;
                o["FuelLevel"] = fuel;
                o["JumpRangeCurr"] = 500.0;
                o["JumpRangeMax"] = 500.0;
                o["PendingDecommission"] = rng.Next(10) == 0;
                o["SpaceUsage"] = new JsonObject
                {
                    ["TotalCapacity"] = 25000, ["Crew"] = 4620, ["Cargo"] = 2365, ["CargoSpaceReserved"] = 0,
                    ["ShipPacks"] = 0, ["ModulePacks"] = 0, ["FreeSpace"] = 18015,
                };
                o["Finance"] = new JsonObject
                {
                    ["CarrierBalance"] = balance,
                    ["ReserveBalance"] = reserve,
                    ["AvailableBalance"] = balance - reserve,
                    ["ReservePercent"] = (int)Math.Round(reserve * 100.0 / Math.Max(1, balance)),
                    ["TaxRate_pioneersupplies"] = rng.Next(0, 26),
                    ["TaxRate_shipyard"] = rng.Next(0, 26),
                    ["TaxRate_rearm"] = rng.Next(0, 26),
                    ["TaxRate_refuel"] = rng.Next(0, 26),
                    ["TaxRate_repair"] = rng.Next(0, 26),
                };
                o["Crew"] = crew;
                o["ShipPacks"] = new JsonArray();
                o["ModulePacks"] = new JsonArray();
            }),
        };

        if (rng.Next(2) == 0)
        {
            var deposit = rng.NextInt64(1_000_000, 50_000_000);
            lines.Add(Event("CarrierBankTransfer", o =>
            {
                o["CarrierID"] = SampleCarrierId;
                o["CarrierType"] = "FleetCarrier";
                o["Deposit"] = deposit;
                o["PlayerBalance"] = rng.NextInt64(10_000_000, 900_000_000);
                o["CarrierBalance"] = balance + deposit;
            }));
        }

        var changed = Pick(rng, OptionalRoles);
        lines.Add(Event("CarrierCrewServices", o =>
        {
            o["CarrierID"] = SampleCarrierId;
            o["CarrierType"] = "FleetCarrier";
            o["CrewRole"] = changed;
            o["Operation"] = Pick(rng, new[] { "Pause", "Resume", "Activate", "Replace" });
            o["CrewName"] = Pick(rng, CrewNames);
        }));

        var donated = rng.Next(1, 200);
        lines.Add(Event("CarrierDepositFuel", o =>
        {
            o["CarrierID"] = SampleCarrierId;
            o["Amount"] = donated;
            o["Total"] = Math.Min(1000, fuel + donated);
        }));

        // Docked at the carrier so the transfers count towards its cargo tally.
        lines.Add(Event("Docked", o =>
        {
            o["StationName"] = Callsign;
            o["StationType"] = "FleetCarrier";
            o["MarketID"] = SampleCarrierId;
        }));
        var stocked = Commodities.OrderBy(_ => rng.Next()).Take(4).ToArray();
        var transfers = new JsonArray();
        var held = new Dictionary<string, int>();
        foreach (var (sym, _) in stocked)
        {
            var count = rng.Next(50, 800);
            held[sym] = count;
            transfers.Add(new JsonObject { ["Type"] = sym, ["Count"] = count, ["Direction"] = "tocarrier" });
        }
        lines.Add(Event("CargoTransfer", o => o["Transfers"] = transfers));

        // Two sale orders (the first offers more than is aboard) and a purchase order.
        for (var i = 0; i < stocked.Length; i++)
        {
            var (sym, loc) = stocked[i];
            var isPurchase = i == stocked.Length - 1;
            var units = i == 0 ? held[sym] + rng.Next(10, 200) : Math.Max(1, held[sym] / 2);
            lines.Add(Event("CarrierTradeOrder", o =>
            {
                o["CarrierID"] = SampleCarrierId;
                o["CarrierType"] = "FleetCarrier";
                o["BlackMarket"] = false;
                o["Commodity"] = sym;
                if (loc is not null) o["Commodity_Localised"] = loc;
                o[isPurchase ? "PurchaseOrder" : "SaleOrder"] = units;
                o["Price"] = rng.Next(500, 60_000);
            }));
        }

        // A booked jump, half the time already gone (then the arrival follows).
        var destination = Pick(rng, SamplePools.Systems);
        var departed = rng.Next(2) == 0;
        var departure = departed
            ? DateTimeOffset.UtcNow.AddSeconds(-rng.Next(20, 120))
            : DateTimeOffset.UtcNow.AddSeconds(rng.Next(120, 900));
        lines.Add(Event("CarrierJumpRequest", o =>
        {
            o["CarrierType"] = "FleetCarrier";
            o["CarrierID"] = SampleCarrierId;
            o["SystemName"] = destination;
            o["Body"] = destination;
            o["DepartureTime"] = departure.ToString("yyyy-MM-ddTHH:mm:ssZ");
        }));
        if (departed)
        {
            lines.Add(Event("CarrierLocation", o =>
            {
                o["CarrierType"] = "FleetCarrier";
                o["CarrierID"] = SampleCarrierId;
                o["StarSystem"] = destination;
            }));
        }

        return lines;
    }
}
