using System.Collections.Generic;
using System.Linq;
using EDNexus.Core.Carrier;
using SignalThread.Elite.Journal;
using EDNexus.Core.State;
using Xunit;

namespace EDNexus.Tests.Carrier;

public class CarrierFinanceTrackerTests
{
    private const long Own = 3700005632;

    // Shaped on a real CarrierStats (names and figures changed).
    private const string Stats = """
    { "timestamp":"2026-12-06T00:50:17Z", "event":"CarrierStats", "CarrierID":3700005632, "CarrierType":"FleetCarrier",
      "Callsign":"K7Q-B3L", "Name":"NOMAD'S REACH", "DockingAccess":"friends", "AllowNotorious":true, "FuelLevel":164,
      "JumpRangeCurr":500.0, "JumpRangeMax":500.0, "PendingDecommission":false,
      "SpaceUsage":{ "TotalCapacity":25000, "Crew":4620, "Cargo":2365, "CargoSpaceReserved":0, "ShipPacks":0, "ModulePacks":0, "FreeSpace":18015 },
      "Finance":{ "CarrierBalance":1306051989, "ReserveBalance":206604838, "AvailableBalance":1095964151, "ReservePercent":16,
                  "TaxRate_pioneersupplies":5, "TaxRate_shipyard":5, "TaxRate_rearm":5, "TaxRate_refuel":5, "TaxRate_repair":4 },
      "Crew":[ { "CrewRole":"BlackMarket", "Activated":false },
               { "CrewRole":"Captain", "Activated":true, "Enabled":true, "CrewName":"Boris Terrell" },
               { "CrewRole":"Refuel", "Activated":true, "Enabled":true, "CrewName":"Beau Foley" },
               { "CrewRole":"Repair", "Activated":true, "Enabled":true, "CrewName":"Desmond Brewer" },
               { "CrewRole":"Rearm", "Activated":true, "Enabled":true, "CrewName":"Alannah Bridges" },
               { "CrewRole":"Commodities", "Activated":true, "Enabled":true, "CrewName":"Adalee Dervishi" },
               { "CrewRole":"VoucherRedemption", "Activated":true, "Enabled":true, "CrewName":"Lucille Mcintosh" },
               { "CrewRole":"Exploration", "Activated":true, "Enabled":true, "CrewName":"Murray Solomon" },
               { "CrewRole":"Shipyard", "Activated":true, "Enabled":true, "CrewName":"Todd Solis" },
               { "CrewRole":"Outfitting", "Activated":false },
               { "CrewRole":"CarrierFuel", "Activated":true, "Enabled":true, "CrewName":"Chelsea Charles" },
               { "CrewRole":"VistaGenomics", "Activated":true, "Enabled":true, "CrewName":"Monroe Salinas" },
               { "CrewRole":"PioneerSupplies", "Activated":true, "Enabled":true, "CrewName":"Kent Ball" },
               { "CrewRole":"Bartender", "Activated":true, "Enabled":true, "CrewName":"Dale Carr" } ],
      "ShipPacks":[], "ModulePacks":[] }
    """;

    private static (JournalEventBus Bus, CommanderState State, CarrierFinanceTracker Finance) NewTracker()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        return (bus, state, new CarrierFinanceTracker(bus, state));
    }

    private static void Publish(JournalEventBus bus, string json, bool historical = false)
    {
        Assert.True(JournalEntry.TryParse(json, historical, out var entry), "sample JSON failed to parse");
        bus.Publish(entry);
    }

    [Fact]
    public void CarrierStats_finance_is_read_with_its_tax_rates()
    {
        var (bus, _, tracker) = NewTracker();
        Publish(bus, Stats);

        var f = Assert.IsType<CarrierFinanceSnapshot>(tracker.Finance);
        Assert.Equal(1306051989, f.CarrierBalance);
        Assert.Equal(206604838, f.ReserveBalance);
        Assert.Equal(1095964151, f.AvailableBalance);
        Assert.Equal(16, f.ReservePercent);
        Assert.Equal(5, f.TaxRates.Count);
        Assert.Equal(4, f.TaxRates["repair"]);
        Assert.Equal(5, f.TaxRates["pioneersupplies"]);
    }

    [Fact]
    public void Crew_is_read_as_installed_active_or_suspended()
    {
        var (bus, _, tracker) = NewTracker();
        Publish(bus, Stats.Replace("""{ "CrewRole":"Shipyard", "Activated":true, "Enabled":true""", """{ "CrewRole":"Shipyard", "Activated":true, "Enabled":false"""));

        var services = tracker.Services.ToDictionary(s => s.Role);
        Assert.Equal(14, services.Count);
        Assert.Equal(CarrierServiceState.NotInstalled, services["BlackMarket"].State);
        Assert.Equal(CarrierServiceState.Active, services["Refuel"].State);
        Assert.Equal(CarrierServiceState.Paused, services["Shipyard"].State);
        Assert.Equal("Todd Solis", services["Shipyard"].CrewName);
    }

    [Fact]
    public void Docking_permission_is_read_from_stats_and_follows_changes()
    {
        var (bus, _, tracker) = NewTracker();
        Publish(bus, Stats);
        Assert.Equal(new CarrierDocking("friends", true), tracker.Docking);

        Publish(bus, $$"""{ "timestamp":"2026-12-06T01:00:00Z", "event":"CarrierDockingPermission", "CarrierID":{{Own}}, "CarrierType":"FleetCarrier", "DockingAccess":"all", "AllowNotorious":false }""");
        Assert.Equal(new CarrierDocking("all", false), tracker.Docking);
    }

    [Fact]
    public void A_bank_deposit_moves_the_balance_and_the_available_balance()
    {
        var (bus, _, tracker) = NewTracker();
        Publish(bus, Stats);
        Publish(bus, $$"""{ "timestamp":"2026-12-06T01:00:00Z", "event":"CarrierBankTransfer", "CarrierID":{{Own}}, "CarrierType":"FleetCarrier", "Deposit":700000000, "PlayerBalance":1434605121, "CarrierBalance":2006051989 }""");

        var f = tracker.Finance!;
        Assert.Equal(2006051989, f.CarrierBalance);
        Assert.Equal(206604838, f.ReserveBalance);
        Assert.Equal(1795964151, f.AvailableBalance);
        Assert.Equal(10, f.ReservePercent);   // 206.6M of 2,006M
    }

    [Fact]
    public void CarrierFinance_replaces_the_tax_rates_and_reserve()
    {
        var (bus, _, tracker) = NewTracker();
        Publish(bus, Stats);
        Publish(bus, $$"""
        { "timestamp":"2026-12-06T01:00:00Z", "event":"CarrierFinance", "CarrierID":{{Own}}, "CarrierType":"FleetCarrier",
          "CarrierBalance":650639828, "ReserveBalance":206604838, "AvailableBalance":441260550, "ReservePercent":32,
          "TaxRate_rearm":5, "TaxRate_outfitting":7, "TaxRate_refuel":5, "TaxRate_repair":5 }
        """);

        var f = tracker.Finance!;
        Assert.Equal(650639828, f.CarrierBalance);
        Assert.Equal(32, f.ReservePercent);
        Assert.Equal(7, f.TaxRates["outfitting"]);
        Assert.False(f.TaxRates.ContainsKey("shipyard"));
    }

    [Theory]
    [InlineData("Pause", CarrierServiceState.Paused)]
    [InlineData("Resume", CarrierServiceState.Active)]
    [InlineData("Deactivate", CarrierServiceState.NotInstalled)]
    public void Crew_service_changes_follow_CarrierCrewServices(string operation, CarrierServiceState expected)
    {
        var (bus, _, tracker) = NewTracker();
        Publish(bus, Stats);
        Publish(bus, $$"""{ "timestamp":"2026-12-06T01:00:00Z", "event":"CarrierCrewServices", "CarrierID":{{Own}}, "CarrierType":"FleetCarrier", "CrewRole":"Refuel", "Operation":"{{operation}}", "CrewName":"Beau Foley" }""");

        Assert.Equal(expected, tracker.Services.Single(s => s.Role == "Refuel").State);
    }

    [Fact]
    public void Activating_a_service_installs_it_and_replace_renames_the_crew()
    {
        var (bus, _, tracker) = NewTracker();
        Publish(bus, Stats);
        Publish(bus, $$"""{ "timestamp":"2026-12-06T01:00:00Z", "event":"CarrierCrewServices", "CarrierID":{{Own}}, "CrewRole":"Outfitting", "Operation":"Activate", "CrewName":"Foster Hudson" }""");
        Publish(bus, $$"""{ "timestamp":"2026-12-06T01:01:00Z", "event":"CarrierCrewServices", "CarrierID":{{Own}}, "CrewRole":"Outfitting", "Operation":"Replace", "CrewName":"Ada Byrne" }""");

        var outfitting = tracker.Services.Single(s => s.Role == "Outfitting");
        Assert.Equal(CarrierServiceState.Active, outfitting.State);
        Assert.Equal("Ada Byrne", outfitting.CrewName);
    }

    [Fact]
    public void An_unknown_crew_operation_changes_nothing()
    {
        var (bus, _, tracker) = NewTracker();
        Publish(bus, Stats);
        Publish(bus, $$"""{ "timestamp":"2026-12-06T01:00:00Z", "event":"CarrierCrewServices", "CarrierID":{{Own}}, "CrewRole":"Refuel", "Operation":"Promote" }""");

        Assert.Equal(CarrierServiceState.Active, tracker.Services.Single(s => s.Role == "Refuel").State);
    }

    [Fact]
    public void Decommission_is_recorded_and_cancelled()
    {
        var (bus, _, tracker) = NewTracker();
        Publish(bus, Stats);
        Publish(bus, $$"""{ "timestamp":"2026-12-06T01:00:00Z", "event":"CarrierDecommission", "CarrierID":{{Own}}, "ScrapRefund":4850000000, "ScrapTime":1765436400 }""");

        var d = Assert.IsType<CarrierDecommissionInfo>(tracker.Decommission);
        Assert.Equal(4850000000, d.Refund);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1765436400), d.ScrapTime);

        Publish(bus, $$"""{ "timestamp":"2026-12-06T01:05:00Z", "event":"CarrierCancelDecommission", "CarrierID":{{Own}} }""");
        Assert.Null(tracker.Decommission);
    }

    [Fact]
    public void Squadron_carriers_and_other_carriers_are_ignored()
    {
        var (bus, _, tracker) = NewTracker();
        Publish(bus, Stats.Replace("\"FleetCarrier\"", "\"SquadronCarrier\""));
        Assert.Null(tracker.Finance);
        Assert.Empty(tracker.Services);

        Publish(bus, Stats);
        Publish(bus, """{ "timestamp":"2026-12-06T01:00:00Z", "event":"CarrierBankTransfer", "CarrierID":3700009999, "Deposit":5, "CarrierBalance":5 }""");
        Publish(bus, $$"""{ "timestamp":"2026-12-06T01:00:00Z", "event":"CarrierBankTransfer", "CarrierID":{{Own}}, "CarrierType":"SquadronCarrier", "Deposit":5, "CarrierBalance":5 }""");
        Assert.Equal(1306051989, tracker.Finance!.CarrierBalance);
    }

    [Fact]
    public void Missing_or_odd_fields_do_not_throw()
    {
        var (bus, _, tracker) = NewTracker();
        Publish(bus, """{ "timestamp":"2026-12-06T00:00:00Z", "event":"CarrierStats", "CarrierID":3700005632, "Finance":"nope", "Crew":[ 1, { "Activated":true }, { "CrewRole":"Refuel" } ] }""");
        Publish(bus, """{ "timestamp":"2026-12-06T00:00:00Z", "event":"CarrierFinance" }""");
        Publish(bus, """{ "timestamp":"2026-12-06T00:00:00Z", "event":"CarrierCrewServices" }""");
        Publish(bus, """{ "timestamp":"2026-12-06T00:00:00Z", "event":"CarrierDecommission" }""");

        Assert.Null(tracker.Finance);
        Assert.Equal(CarrierServiceState.NotInstalled, Assert.Single(tracker.Services).State);
    }

    [Fact]
    public void Weeks_covered_divides_the_balance_by_the_upkeep_of_the_services()
    {
        var (bus, _, tracker) = NewTracker();
        Publish(bus, Stats);

        // Core 5M + Refuel/Repair/Rearm 4.5M + Redemption 1.85M + Cartographics 1.85M + Shipyard 6.5M
        // + Vista 1.5M + Pioneer 5M + Bartender 1.75M = 27.95M — the figure real journals show.
        Assert.Equal(27_950_000, tracker.WeeklyUpkeep);
        Assert.Equal(1306051989 / 27_950_000.0, tracker.WeeksCovered!.Value, 6);
        Assert.Empty(tracker.UncostedServices);
    }

    [Fact]
    public void Switching_commander_forgets_the_carrier_finances()
    {
        var (bus, _, tracker) = NewTracker();
        Publish(bus, """{ "timestamp":"2026-12-06T00:00:00Z", "event":"Commander", "Name":"Jane" }""");
        Publish(bus, Stats);
        Publish(bus, """{ "timestamp":"2026-12-06T02:00:00Z", "event":"Commander", "Name":"Bob" }""");

        Assert.Null(tracker.Finance);
        Assert.Empty(tracker.Services);
    }
}

public class CarrierSampleSourceTests
{
    [Fact]
    public void The_carrier_sample_drives_the_card_through_the_real_pipeline()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        var cargo = new EDNexus.Core.Colonisation.CarrierCargoTracker(bus, state);
        var orders = new EDNexus.Core.Holdings.CarrierOrdersTracker(bus, state);
        var finance = new CarrierFinanceTracker(bus, state);

        new EDNexus.Core.Dev.DeveloperMode().Randomize(bus, new Random(302), "carrier");

        Assert.Equal(EDNexus.Core.Dev.CarrierSampleSource.SampleCarrierId, state.CarrierId);
        Assert.False(string.IsNullOrEmpty(state.CarrierName));
        Assert.NotNull(finance.Finance);
        Assert.NotEmpty(finance.Services);
        Assert.NotNull(finance.WeeksCovered);
        Assert.NotEmpty(orders.PurchaseOrders);
        Assert.NotEmpty(orders.Oversold(cargo.Stock));
    }
}

public class CarrierUpkeepTableTests
{
    private static readonly CarrierUpkeepTable Table = new(
        coreWeekly: 5_000_000,
        perJump: 100_000,
        lockdownLead: TimeSpan.FromSeconds(200),
        services: new Dictionary<string, (long, long)>
        {
            ["Refuel"] = (1_500_000, 750_000),
            ["Shipyard"] = (6_500_000, 1_800_000),
        },
        coreRoles: new[] { "Captain" });

    [Fact]
    public void Active_services_cost_full_paused_cost_the_retainer_and_uninstalled_nothing()
    {
        var upkeep = Table.WeeklyUpkeep(new[]
        {
            new CarrierService("Captain", CarrierServiceState.Active, null),
            new CarrierService("Refuel", CarrierServiceState.Active, null),
            new CarrierService("Shipyard", CarrierServiceState.Paused, null),
            new CarrierService("Outfitting", CarrierServiceState.NotInstalled, null),
        }, out var unknown);

        Assert.Equal(5_000_000 + 1_500_000 + 1_800_000, upkeep);
        Assert.Empty(unknown);
    }

    [Fact]
    public void A_service_missing_from_the_table_is_reported_not_guessed()
    {
        var upkeep = Table.WeeklyUpkeep(new[] { new CarrierService("Hangar", CarrierServiceState.Active, null) }, out var unknown);

        Assert.Equal(5_000_000, upkeep);
        Assert.Equal(new[] { "Hangar" }, unknown);
    }

    [Theory]
    [InlineData(100_000_000, 25_000_000, 4.0)]
    [InlineData(0, 25_000_000, 0.0)]
    [InlineData(-50_000_000, 25_000_000, 0.0)]
    public void Weeks_covered(long balance, long upkeep, double weeks)
        => Assert.Equal(weeks, CarrierUpkeepTable.WeeksCovered(balance, upkeep));

    [Fact]
    public void No_upkeep_means_no_weeks_figure() => Assert.Null(CarrierUpkeepTable.WeeksCovered(1, 0));

    [Fact]
    public void The_embedded_table_loads_with_core_and_optional_services()
    {
        var table = CarrierUpkeepTable.Default;
        Assert.Equal(5_000_000, table.CoreWeekly);
        Assert.Equal(100_000, table.PerJumpMaintenance);
        Assert.Equal(TimeSpan.FromSeconds(200), table.JumpLockdownLead);
        Assert.True(table.IsCore("CarrierFuel"));
        Assert.Equal(6_500_000, table.WeeklyCost(new CarrierService("Shipyard", CarrierServiceState.Active, null)));
        Assert.Equal(1_500_000, table.WeeklyCost(new CarrierService("Outfitting", CarrierServiceState.Paused, null)));
    }
}
