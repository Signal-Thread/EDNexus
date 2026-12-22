using System.Collections.Generic;
using System.Linq;
using EDNexus.Core.Carrier;
using SignalThread.Elite.Journal;
using EDNexus.Core.Routes;
using EDNexus.Core.State;
using Xunit;

namespace EDNexus.Tests.Carrier;

public class CarrierRouteProgressTests
{
    private const long Own = 3700005632;

    private static RoutePlan Route(params string[] systems)
        => new("Origin", systems[^1],
            new[] { new RouteHop("Origin", 0, false, 0, 2000, FuelUsed: 0) }
                .Concat(systems.Select(s => new RouteHop(s, 1, false, 500, 0, FuelUsed: 100)))
                .ToList(),
            RouteMode.FleetCarrier);

    private static (JournalEventBus Bus, CommanderState State, CarrierRouteProgress Progress) New()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        Publish(bus, $$"""{ "timestamp":"2026-12-06T00:00:00Z", "event":"CarrierStats", "CarrierID":{{Own}}, "CarrierType":"FleetCarrier", "Callsign":"K7Q-B3L", "Name":"NOMAD" }""");
        return (bus, state, new CarrierRouteProgress(bus, state));
    }

    private static void Publish(JournalEventBus bus, string json)
    {
        Assert.True(JournalEntry.TryParse(json, historical: false, out var entry), "sample JSON failed to parse");
        bus.Publish(entry);
    }

    private static void Arrive(JournalEventBus bus, string system, long id = Own, string type = "FleetCarrier")
        => Publish(bus, $$"""{ "timestamp":"2026-12-06T01:00:00Z", "event":"CarrierLocation", "CarrierType":"{{type}}", "CarrierID":{{id}}, "StarSystem":"{{system}}" }""");

    [Fact]
    public void A_new_route_starts_at_the_first_waypoint_after_the_origin()
    {
        var (_, _, progress) = New();
        progress.SetRoute(Route("A", "B", "C"));

        Assert.Equal("A", progress.NextWaypoint?.System);
        Assert.Equal(3, progress.JumpsLeft);
        Assert.Equal(300, progress.TritiumStillNeeded);
    }

    [Fact]
    public void Arriving_at_the_next_waypoint_moves_to_the_one_after()
    {
        var (bus, _, progress) = New();
        progress.SetRoute(Route("A", "B", "C"));
        var advanced = 0;
        progress.Advanced += () => advanced++;

        Arrive(bus, "A");

        Assert.Equal("B", progress.NextWaypoint?.System);
        Assert.Equal(200, progress.TritiumStillNeeded);
        Assert.Equal(1, advanced);
    }

    [Fact]
    public void Arriving_somewhere_off_the_route_keeps_the_next_waypoint()
    {
        var (bus, _, progress) = New();
        progress.SetRoute(Route("A", "B", "C"));
        var advanced = 0;
        progress.Advanced += () => advanced++;

        Arrive(bus, "Somewhere Else");

        Assert.Equal("A", progress.NextWaypoint?.System);
        Assert.Equal(0, advanced);
    }

    [Fact]
    public void Arriving_at_a_later_waypoint_skips_ahead()
    {
        var (bus, _, progress) = New();
        progress.SetRoute(Route("A", "B", "C", "D"));

        Arrive(bus, "c");   // case differs, still the waypoint

        Assert.Equal("D", progress.NextWaypoint?.System);
    }

    [Fact]
    public void Arriving_back_at_an_earlier_waypoint_does_not_go_backwards()
    {
        var (bus, _, progress) = New();
        progress.SetRoute(Route("A", "B", "C"));
        Arrive(bus, "B");

        Arrive(bus, "A");

        Assert.Equal("C", progress.NextWaypoint?.System);
    }

    [Fact]
    public void Reaching_the_destination_completes_the_route()
    {
        var (bus, _, progress) = New();
        progress.SetRoute(Route("A", "B"));
        Arrive(bus, "A");
        Arrive(bus, "B");

        Assert.True(progress.IsComplete);
        Assert.Null(progress.NextWaypoint);
        Assert.Equal(0, progress.TritiumStillNeeded);
    }

    [Fact]
    public void A_squadron_carrier_or_another_carrier_does_not_move_the_route()
    {
        var (bus, _, progress) = New();
        progress.SetRoute(Route("A", "B"));

        Arrive(bus, "A", type: "SquadronCarrier");
        Arrive(bus, "A", id: 3700009999);

        Assert.Equal("A", progress.NextWaypoint?.System);
    }

    [Fact]
    public void A_docked_carrier_jump_on_the_own_carrier_counts_as_arrival()
    {
        var (bus, _, progress) = New();
        progress.SetRoute(Route("A", "B"));

        Publish(bus, $$"""{ "timestamp":"2026-12-06T01:01:00Z", "event":"CarrierJump", "Docked":true, "StationName":"K7Q-B3L", "StationType":"FleetCarrier", "MarketID":{{Own}}, "StarSystem":"A" }""");

        Assert.Equal("B", progress.NextWaypoint?.System);
    }

    [Fact]
    public void A_route_set_while_the_carrier_is_already_on_it_starts_after_the_carrier()
    {
        var (bus, state, progress) = New();
        Arrive(bus, "B");
        Assert.Equal("B", state.CarrierSystem);

        progress.SetRoute(Route("A", "B", "C"));

        Assert.Equal("C", progress.NextWaypoint?.System);
    }

    [Fact]
    public void Setting_the_same_route_again_keeps_the_position_and_a_non_carrier_route_clears_it()
    {
        var (bus, _, progress) = New();
        progress.SetRoute(Route("A", "B", "C"));
        Arrive(bus, "A");

        progress.SetRoute(Route("A", "B", "C"));
        Assert.Equal("B", progress.NextWaypoint?.System);

        var neutron = Route("A", "B") with { Mode = RouteMode.NeutronHighway };
        progress.SetRoute(neutron);
        Assert.Null(progress.Plan);
        Assert.Null(progress.NextWaypoint);
    }
}

public class CarrierTritiumPlanTests
{
    [Fact]
    public void On_hand_adds_reserve_carrier_cargo_and_ship_cargo()
    {
        var plan = CarrierTritiumPlan.From(
            reserve: 400,
            carrierStock: new Dictionary<string, int> { ["tritium"] = 250, ["steel"] = 900 },
            shipCargo: new Dictionary<string, int> { ["Tritium"] = 120, ["Gold"] = 4 },
            needed: 1000);

        Assert.Equal(770, plan.OnHand);
        Assert.Equal(230, plan.Shortfall);
    }

    [Fact]
    public void No_shortfall_when_covered_and_none_without_a_route()
    {
        Assert.Equal(0, CarrierTritiumPlan.From(900, null, null, 500).Shortfall);
        Assert.Null(CarrierTritiumPlan.From(900, null, null, null).Shortfall);
    }
}
