using SignalThread.Elite.Journal;
using EDNexus.Core.Ship;
using Xunit;

namespace EDNexus.Tests.Ship;

public sealed class FleetLoadoutCacheTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ednexus-fleet-" + Guid.NewGuid().ToString("N"));

    public FleetLoadoutCacheTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private static string At(int minute) => $"2026-12-05T20:{minute:00}:00Z";

    private static string Loadout(int minute, long id, string ship, string? name = "Ship", string ident = "AB-12C", string item = "int_hyperdrive_size5_class5")
        => $$"""
           { "timestamp":"{{At(minute)}}", "event":"Loadout", "Ship":"{{ship}}", "ShipID":{{id}}, "ShipName":"{{name}}", "ShipIdent":"{{ident}}",
             "FuelCapacity":{ "Main":32.0, "Reserve":0.6 },
             "Modules":[ { "Slot":"FrameShiftDrive", "Item":"{{item}}", "On":true, "Priority":0,
               "Engineering":{ "BlueprintName":"FSD_LongRange", "Level":5, "Quality":1.0, "ExperimentalEffect":"special_fsd_heavy" } } ] }
           """.ReplaceLineEndings(" ");

    private static string Login(int minute = 0, string cmdr = "Jameson")
        => $$"""{ "timestamp":"{{At(minute)}}", "event":"Commander", "FID":"F1", "Name":"{{cmdr}}" }""";

    private static string Docked(int minute, string station = "Jameson Memorial", string system = "Shinrarta Dezhra")
        => $$"""{ "timestamp":"{{At(minute)}}", "event":"Docked", "StationName":"{{station}}", "StarSystem":"{{system}}", "MarketID":128666762 }""";

    private static void Publish(JournalEventBus bus, params string[] lines)
    {
        foreach (var line in lines)
        {
            Assert.True(JournalEntry.TryParse(line, historical: false, out var e), line);
            bus.Publish(e);
        }
    }

    private static FleetShip Ship(FleetLoadoutCache cache, long id) => Assert.Single(cache.Snapshot(), s => s.ShipId == id);

    [Fact]
    public void Keeps_the_latest_loadout_for_each_ship_id()
    {
        var bus = new JournalEventBus();
        var cache = new FleetLoadoutCache(bus);
        var first = Loadout(1, 10, "anaconda", item: "int_hyperdrive_size6_class5");
        var newer = Loadout(5, 10, "anaconda", item: "int_hyperdrive_overcharge_size6_class5");

        Publish(bus, Login(), first, Loadout(2, 14, "lakonminer"), newer);

        var snapshot = cache.Snapshot();
        Assert.Equal(2, snapshot.Count);
        var conda = Ship(cache, 10);
        Assert.Equal(newer, conda.LoadoutJson);                // verbatim
        Assert.True(conda.IsCurrent);
        Assert.Equal("Anaconda", conda.ShipTypeName);
        Assert.Equal(10, snapshot[0].ShipId);                  // the ship in use lists first

        // An older loadout arriving late (history) doesn't overwrite the newer one.
        Publish(bus, first);
        Assert.Equal(newer, Ship(cache, 10).LoadoutJson);
    }

    [Fact]
    public void A_loadout_without_modules_is_tolerated_and_does_not_replace_a_good_one()
    {
        var bus = new JournalEventBus();
        var cache = new FleetLoadoutCache(bus);

        Publish(bus, Login(),
            """{ "timestamp":"2026-12-05T20:01:00Z", "event":"Loadout", "Ship":"asp", "ShipID":3, "ShipName":"Bare" }""",
            """{ "timestamp":"2026-12-05T20:01:30Z", "event":"Loadout", "Ship":"asp", "ShipID":3, "Modules":"nope" }""",
            """{ "timestamp":"2026-12-05T20:01:40Z", "event":"Loadout", "Ship":"asp" }""");

        var asp = Ship(cache, 3);
        Assert.False(asp.HasLoadout);
        Assert.Equal("Bare", asp.Name);
        Assert.Null(EdsyShareLink.Build(asp.LoadoutJson));

        var good = Loadout(2, 3, "asp");
        Publish(bus, good, """{ "timestamp":"2026-12-05T20:03:00Z", "event":"Loadout", "Ship":"asp", "ShipID":3, "Modules":[] }""");
        Assert.Equal(good, Ship(cache, 3).LoadoutJson);
    }

    [Fact]
    public void Swap_stores_the_old_ship_where_the_commander_is_docked()
    {
        var bus = new JournalEventBus();
        var cache = new FleetLoadoutCache(bus);

        Publish(bus, Login(), Docked(1), Loadout(2, 26, "explorer_nx", name: "WOrmhole"),
            """{ "timestamp":"2026-12-05T20:03:00Z", "event":"ShipyardSwap", "ShipType":"lakonminer", "ShipType_Localised":"Type-11 Prospector", "ShipID":14, "StoreOldShip":"Explorer_NX", "StoreShipID":26, "MarketID":128666762 }""");

        var caspian = Ship(cache, 26);
        Assert.False(caspian.IsCurrent);
        Assert.Equal("Jameson Memorial", caspian.StationName);
        Assert.Equal("Shinrarta Dezhra", caspian.StarSystem);
        Assert.True(caspian.HasLoadout);                       // still exportable after being stored

        var prospector = Ship(cache, 14);
        Assert.True(prospector.IsCurrent);
        Assert.Equal("Type-11 Prospector", prospector.ShipTypeName);
        Assert.False(prospector.HasLoadout);                   // "fly it once to export"
    }

    [Fact]
    public void Transfer_moves_the_ship_to_the_station_it_was_ordered_from()
    {
        var bus = new JournalEventBus();
        var cache = new FleetLoadoutCache(bus);

        Publish(bus, Login(), Loadout(1, 9, "type9"), Loadout(2, 10, "anaconda"), Docked(3, "Ray Gateway", "Diaguandri"),
            """{ "timestamp":"2026-12-05T20:04:00Z", "event":"ShipyardTransfer", "ShipType":"Type9", "ShipType_Localised":"Type-9 Heavy", "ShipID":9, "System":"Sol", "ShipMarketID":18446744073709551615, "Distance":17.9, "TransferPrice":2216, "TransferTime":600, "MarketID":3223343616 }""");

        var t9 = Ship(cache, 9);
        Assert.Equal("Ray Gateway", t9.StationName);
        Assert.Equal("Diaguandri", t9.StarSystem);
        Assert.Equal(DateTimeOffset.Parse("2026-12-05T20:14:00Z"), t9.TransferArrives);
    }

    [Fact]
    public void Selling_drops_the_ship_and_older_history_cannot_bring_it_back()
    {
        var bus = new JournalEventBus();
        var cache = new FleetLoadoutCache(bus);
        var old = Loadout(1, 5, "diamondbackxl");

        Publish(bus, Login(), old, Loadout(2, 10, "anaconda"), Loadout(3, 7, "cobramkiii"), Loadout(4, 10, "anaconda"),
            """{ "timestamp":"2026-12-05T20:05:00Z", "event":"ShipyardSell", "ShipType":"diamondbackxl", "SellShipID":5, "ShipPrice":1000, "MarketID":1 }""",
            """{ "timestamp":"2026-12-05T20:06:00Z", "event":"SellShipOnRebuy", "ShipType":"cobramkiii", "System":"Sol", "SellShipId":7, "ShipPrice":2000 }""");

        Assert.Equal(new long[] { 10 }, cache.Snapshot().Select(s => s.ShipId));

        Publish(bus, old);                                     // replayed history from before the sale
        Assert.DoesNotContain(cache.Snapshot(), s => s.ShipId == 5);
    }

    [Fact]
    public void Rename_updates_name_and_ident()
    {
        var bus = new JournalEventBus();
        var cache = new FleetLoadoutCache(bus);

        Publish(bus, Login(), Loadout(1, 35, "anacondamkii", name: "Old", ident: "OLD-01"),
            """{ "timestamp":"2026-12-05T20:02:00Z", "event":"SetUserShipName", "Ship":"anacondamkii", "ShipID":35, "UserShipName":"NO BUNS", "UserShipId":"KY-JEL" }""");

        var ship = Ship(cache, 35);
        Assert.Equal("NO BUNS", ship.Name);
        Assert.Equal("KY-JEL", ship.Ident);
        Assert.Equal("Anaconda Mk II", ship.ShipTypeName);
    }

    [Fact]
    public void Stored_ships_give_locations_and_prune_ships_that_are_gone()
    {
        var bus = new JournalEventBus();
        var cache = new FleetLoadoutCache(bus);

        Publish(bus, Login(), Loadout(1, 99, "sidewinder"), Loadout(2, 10, "anaconda"),
            """
            { "timestamp":"2026-12-05T20:03:00Z", "event":"StoredShips", "StationName":"X8J-LVZ", "MarketID":3711552256, "StarSystem":"Traikee",
              "ShipsHere":[ { "ShipID":20, "ShipType":"mandalay", "Name":"Hung Mausoleum", "Value":0, "Hot":false }, "junk", { "ShipType":"no id" } ],
              "ShipsRemote":[ { "ShipID":24, "ShipType":"Type8", "ShipType_Localised":"Type-8 Transporter", "Name":"", "StarSystem":"Sol", "ShipMarketID":1, "Value":0, "Hot":false },
                              { "ShipID":31, "ShipType":"Vulture", "InTransit":true, "Value":0, "Hot":false } ] }
            """.ReplaceLineEndings(" "));

        var ids = cache.Snapshot().Select(s => s.ShipId).Order().ToArray();
        Assert.Equal(new long[] { 10, 20, 24, 31 }, ids);      // 99 wasn't listed and isn't flown: sold elsewhere

        var mandalay = Ship(cache, 20);
        Assert.Equal("X8J-LVZ", mandalay.StationName);
        Assert.Equal("Traikee", mandalay.StarSystem);
        Assert.Equal("Hung Mausoleum", mandalay.Name);
        Assert.False(mandalay.HasLoadout);

        var t8 = Ship(cache, 24);
        Assert.Equal("Sol", t8.StarSystem);
        Assert.Null(t8.StationName);
        Assert.Null(t8.Name);                                  // "" is an unnamed ship
        Assert.Equal("Type-8 Transporter", t8.ShipTypeName);

        Assert.True(Ship(cache, 31).InTransit);
    }

    [Fact]
    public void LoadGame_on_foot_does_not_add_the_suit_as_a_ship()
    {
        var bus = new JournalEventBus();
        var cache = new FleetLoadoutCache(bus);

        Publish(bus, """{ "timestamp":"2026-12-05T20:00:00Z", "event":"LoadGame", "Commander":"Jameson", "Ship":"ExplorationSuit_Class1", "Ship_Localised":"Artemis Suit", "ShipID":4293000003, "ShipName":"", "ShipIdent":"" }""",
            """{ "timestamp":"2026-12-05T20:00:01Z", "event":"LoadGame", "Commander":"Jameson", "Ship":"MEV_Rhino", "ShipID":32 }""");
        Assert.Empty(cache.Snapshot());

        Publish(bus, """{ "timestamp":"2026-12-05T20:00:02Z", "event":"LoadGame", "Commander":"Jameson", "Ship":"PantherMkII", "Ship_Localised":"Panther Clipper Mk II", "ShipID":16, "ShipName":"Bone Orchard Express", "ShipIdent":"BO-01" }""");
        var panther = Assert.Single(cache.Snapshot());
        Assert.True(panther.IsCurrent);
        Assert.Equal("panthermkii", panther.ShipType);
    }

    [Fact]
    public void Unknown_and_malformed_events_do_not_throw()
    {
        var bus = new JournalEventBus();
        Exception? error = null;
        bus.HandlerError += (_, ex) => error = ex;
        var cache = new FleetLoadoutCache(bus);

        Publish(bus,
            """{ "timestamp":"2026-12-05T20:00:00Z", "event":"Loadout", "ShipID":1 }""",   // before any commander
            Login(),
            """{ "event":"StoredShips", "ShipsHere":5, "ShipsRemote":null }""",
            """{ "timestamp":"x", "event":"ShipyardSwap", "ShipID":"twelve", "StoreShipID":1.5 }""",
            """{ "timestamp":"2026-12-05T20:01:00Z", "event":"ShipyardTransfer", "ShipID":4, "TransferTime":"soon" }""",
            """{ "timestamp":"2026-12-05T20:01:00Z", "event":"SellShipOnRebuy" }""",
            """{ "timestamp":"2026-12-05T20:01:00Z", "event":"SetUserShipName", "ShipID":4, "UserShipName":7 }""");

        Assert.Null(error);
        var ship = Ship(cache, 4);
        Assert.Null(ship.TransferArrives);
    }

    [Fact]
    public void Survives_a_restart_through_the_store()
    {
        var store = new FleetLoadoutStore(_dir);
        var loadout = Loadout(1, 10, "anaconda");
        var bus = new JournalEventBus();
        using (var first = new FleetLoadoutCache(bus, store))
        {
            Publish(bus, Login(), Docked(0), Loadout(2, 14, "lakonminer"), loadout.Replace(At(1), At(3)),
                """{ "timestamp":"2026-12-05T20:04:00Z", "event":"ShipyardSell", "SellShipID":14 }""");
        }   // Dispose flushes
        loadout = loadout.Replace(At(1), At(3));

        Assert.True(File.Exists(store.PathFor("Jameson")));

        var bus2 = new JournalEventBus();
        using var restored = new FleetLoadoutCache(bus2, store);
        Publish(bus2, Login(10));
        var conda = Assert.Single(restored.Snapshot());
        Assert.Equal(loadout, conda.LoadoutJson);
        Assert.True(conda.IsCurrent);

        // The removal is remembered too: replaying the sold ship's old loadout doesn't revive it.
        Publish(bus2, Loadout(2, 14, "lakonminer"));
        Assert.Single(restored.Snapshot());
    }

    [Fact]
    public void A_corrupt_file_is_set_aside_rather_than_trusted()
    {
        var store = new FleetLoadoutStore(_dir);
        File.WriteAllText(store.PathFor("Jameson"), "{ not json");

        var bus = new JournalEventBus();
        using var cache = new FleetLoadoutCache(bus, store);
        Publish(bus, Login());

        Assert.Empty(cache.Snapshot());
        Assert.Single(Directory.GetFiles(_dir, "fleet.jameson.json.corrupt-*"));
    }

    [Fact]
    public void Sweep_fills_the_cache_from_every_journal_file_in_order()
    {
        var journals = Path.Combine(_dir, "journals");
        Directory.CreateDirectory(journals);
        File.WriteAllLines(Path.Combine(journals, "Journal.2026-11-01T100000.01.log"), new[]
        {
            """{ "timestamp":"2026-11-01T20:00:00Z", "event":"Fileheader", "part":1 }""",
            """{ "timestamp":"2026-11-01T20:00:01Z", "event":"Commander", "FID":"F1", "Name":"Jameson" }""",
            Loadout(1, 26, "explorer_nx").Replace("2026-12-05", "2026-11-01"),
            """{ "timestamp":"2026-11-01T20:30:00Z", "event":"Docked", "StationName":"Q3Z-BQL", "StarSystem":"Colonia" }""",
            """{ "timestamp":"2026-11-01T20:31:00Z", "event":"ShipyardSwap", "ShipType":"anaconda", "ShipID":10, "StoreOldShip":"Explorer_NX", "StoreShipID":26 }""",
            "not json at all",
        });
        File.WriteAllLines(Path.Combine(journals, "Journal.2026-11-02T100000.01.log"), new[]
        {
            """{ "timestamp":"2026-11-02T20:00:00Z", "event":"Fileheader", "part":1 }""",
            """{ "timestamp":"2026-11-02T20:00:01Z", "event":"Commander", "FID":"F2", "Name":"Someone Else" }""",
            Loadout(1, 26, "sidewinder").Replace("2026-12-05", "2026-11-02"),   // another commander's ship 26
        });

        var bus = new JournalEventBus();
        var cache = new FleetLoadoutCache(bus);
        Assert.True(cache.SweepHistory(journals, TestContext.Current.CancellationToken) > 0);

        // The live replay names the commander; the sweep has already filled their fleet.
        Publish(bus, Login(59));
        var caspian = Ship(cache, 26);
        Assert.Equal("explorer_nx", caspian.ShipType);
        Assert.Equal("Q3Z-BQL", caspian.StationName);
        Assert.True(caspian.HasLoadout);
        Assert.True(Ship(cache, 10).IsCurrent);
    }

    [Fact]
    public void The_ship_sample_source_fills_a_fleet_with_exportable_and_unflown_ships()
    {
        var bus = new JournalEventBus();
        var cache = new FleetLoadoutCache(bus, isSuppressed: () => true);

        new EDNexus.Core.Dev.DeveloperMode().Randomize(bus, new Random(305), "ship");

        var fleet = cache.Snapshot();
        Assert.Equal(4, fleet.Count);
        Assert.Equal(3, fleet.Count(s => s.HasLoadout));
        Assert.True(fleet[0].IsCurrent);
        Assert.All(fleet.Where(s => s.HasLoadout), s => Assert.NotNull(EdsyShareLink.Build(s.LoadoutJson)));
        Assert.Contains(fleet, s => !s.HasLoadout && s.StationName is not null);
        Assert.Contains(fleet, s => !s.IsCurrent && s.StationName is null && s.StarSystem is not null);
    }

    [Fact]
    public void Developer_mode_events_never_reach_the_real_fleet_or_disk()
    {
        var store = new FleetLoadoutStore(_dir);
        var dev = false;
        var bus = new JournalEventBus();
        using var cache = new FleetLoadoutCache(bus, store, () => dev);
        Publish(bus, Login(), Loadout(1, 10, "anaconda"));
        cache.Flush();
        var saved = File.ReadAllText(store.PathFor("Jameson"));

        dev = true;
        Publish(bus, Loadout(2, 77, "sidewinder"));                // before any fabricated commander: dropped
        Assert.DoesNotContain(cache.Snapshot(), s => s.ShipId == 77);
        Publish(bus, Login(3), Loadout(4, 77, "sidewinder"));      // a fabricated session, same name
        Assert.Contains(cache.Snapshot(), s => s.ShipId == 77);
        cache.Flush();
        Assert.Equal(saved, File.ReadAllText(store.PathFor("Jameson")));
        Assert.Equal(0, cache.SweepHistory(_dir, TestContext.Current.CancellationToken));
    }
}
