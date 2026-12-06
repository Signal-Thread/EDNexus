using System.Globalization;
using EDNexus.App.Resources;
using EDNexus.App.ViewModels;
using EDNexus.Core.Ship;

namespace EDNexus.App.Tests;

public sealed class ShipCardFleetTests
{
    private static FleetShip Ship(
        long id = 26, string? type = "explorer_nx", string? typeName = "Caspian Explorer", string? name = "WOrmhole",
        string? ident = "DEM-WH", string? system = "Colonia", string? station = "Q3Z-BQL", bool transit = false,
        DateTimeOffset? arrives = null, bool current = false, DateTimeOffset? seen = null, string? json = null)
        => new(id, type, typeName, name, ident, system, station, transit, arrives, current, seen, json);

    [Fact]
    public void The_strings_come_from_the_embedded_resources()
    {
        // A missing resource would fall back to the key itself.
        Assert.Equal("Open in EDSY", ShipCardStrings.OpenInEdsy);
        Assert.Equal("Fleet · 3 ships, 2 exportable", ShipCardStrings.FleetHeader(3, 2));
    }

    [Fact]
    public void Placeholders_are_filled_by_name_in_any_order()
    {
        Assert.Equal("b then a", ShipCardStrings.Fill("{second} then {first}", ("first", "a"), ("second", "b")));
        Assert.Equal("{unknown} stays", ShipCardStrings.Fill("{unknown} stays"));
        Assert.Equal("open { brace", ShipCardStrings.Fill("open { brace"));
    }

    [Fact]
    public void A_stored_ship_with_a_loadout_shows_where_it_is_and_can_be_exported()
    {
        var seen = new DateTimeOffset(2026, 12, 5, 20, 12, 0, TimeSpan.Zero);
        var row = new FleetShipRowViewModel(Ship(seen: seen, json: """{ "event":"Loadout" }"""));

        Assert.Equal("WOrmhole", row.Title);
        Assert.Equal("Caspian Explorer  ·  DEM-WH", row.Detail);
        Assert.Equal("Q3Z-BQL, Colonia", row.Location);
        Assert.True(row.HasLoadout);
        Assert.StartsWith("Loadout from ", row.LoadoutSeen);
    }

    [Fact]
    public void An_unflown_ship_says_to_fly_it_once()
    {
        var row = new FleetShipRowViewModel(Ship(name: null, ident: null, station: null, system: "Sol"));

        Assert.Equal("Caspian Explorer", row.Title);
        Assert.False(row.HasDetail);
        Assert.Equal("Sol", row.Location);
        Assert.False(row.HasLoadout);
        Assert.Equal("Fly it once to export", row.LoadoutSeen);
    }

    [Fact]
    public void Current_in_transit_and_arriving_ships_say_so()
    {
        Assert.Equal("Current ship", new FleetShipRowViewModel(Ship(current: true)).Location);
        Assert.Equal("In transit", new FleetShipRowViewModel(Ship(transit: true, station: null, system: null)).Location);
        Assert.StartsWith("Arriving at Q3Z-BQL, Colonia at ",
            new FleetShipRowViewModel(Ship(arrives: DateTimeOffset.UtcNow.AddMinutes(10))).Location);
        Assert.Equal("Q3Z-BQL, Colonia", new FleetShipRowViewModel(Ship(arrives: DateTimeOffset.UtcNow.AddMinutes(-1))).Location);
        Assert.Equal("Ship #7", new FleetShipRowViewModel(Ship(id: 7, type: null, typeName: null, name: null)).Title);
    }
}
