using System.Globalization;
using EDNexus.App.Resources;
using EDNexus.App.ViewModels;
using EDNexus.Core.Ship;
using EDNexus.Core.State;

namespace EDNexus.App.Tests;

/// <summary>The Trade card's Route mode: following live state, respecting what the commander typed, and plotting.</summary>
public sealed class TradeRouteCardTests : IDisposable
{
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly CultureInfo _uiCulture = CultureInfo.CurrentUICulture;

    public TradeRouteCardTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        CultureInfo.CurrentUICulture = _uiCulture;
    }

    // Developer mode on, so plotting goes to the offline sample router and never touches the network or the host.
    private static TradeCardViewModel Card() => new(new DashboardContext(
        null!, () => true, new Random(3), null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!));

    private static CommanderState Docked(string system = "Sol", string station = "Abraham Lincoln", long market = 128016896, long balance = 5_000_000) => new()
    {
        StarSystem = system, Docked = true, StationName = station, MarketId = market, Balance = balance, Ship = "anaconda",
        Fsd = new ShipFsdProfile(0, 0, 0, 0, 0, 0, 0, 0, CargoCapacity: 256),
    };

    [Fact]
    public void Docking_fills_the_start_cargo_credits_and_pad_size()
    {
        var card = Card();
        card.Update(Docked());

        Assert.Equal("Sol", card.RouteSystem);
        Assert.Equal("Abraham Lincoln", card.RouteStation);
        Assert.Equal("256", card.RouteCargo);
        Assert.Equal("5,000,000", card.RouteCapital);
        Assert.True(card.RouteLargePad);
        Assert.Equal(128016896, card.BuildRouteRequest(out _)!.MarketId);
    }

    [Fact]
    public void Auto_filled_fields_follow_the_commander_to_the_next_station()
    {
        var card = Card();
        card.Update(Docked());
        card.Update(Docked("Tau Ceti", "Jesogen Port", 128982795, balance: 6_000_000));

        Assert.Equal("Jesogen Port", card.RouteStation);
        Assert.Equal("6,000,000", card.RouteCapital);
        Assert.Equal(128982795, card.BuildRouteRequest(out _)!.MarketId);
    }

    [Fact]
    public void What_the_commander_typed_is_kept_and_a_typed_station_is_looked_up_by_name()
    {
        var card = Card();
        card.Update(Docked());
        card.RouteStation = "Galileo";
        card.RouteCapital = "1,000,000";
        card.RouteLargePad = false;

        card.Update(Docked("Tau Ceti", "Jesogen Port", 128982795, balance: 9_000_000));

        Assert.Equal("Sol", card.RouteSystem);   // the pair is the commander's now, so neither half moves
        Assert.Equal("Galileo", card.RouteStation);
        Assert.Equal("1,000,000", card.RouteCapital);
        Assert.False(card.RouteLargePad);
        var request = card.BuildRouteRequest(out _)!;
        Assert.Null(request.MarketId);           // the docked market id belongs to a different station
        Assert.Equal(1_000_000, request.Capital);
    }

    [Fact]
    public void Undocking_keeps_the_last_station_as_the_start()
    {
        var card = Card();
        card.Update(Docked());
        var undocked = Docked();
        undocked.Docked = false;
        card.Update(undocked);

        Assert.Equal("Abraham Lincoln", card.RouteStation);
        Assert.Equal(128016896, card.BuildRouteRequest(out _)!.MarketId);
    }

    [Theory]
    [InlineData("", "Station", "256", "1000", "4", "30", nameof(TradeRouteStrings.NeedStart))]
    [InlineData("Sol", "Station", "0", "1000", "4", "30", nameof(TradeRouteStrings.NeedCargo))]
    [InlineData("Sol", "Station", "lots", "1000", "4", "30", nameof(TradeRouteStrings.NeedCargo))]
    [InlineData("Sol", "Station", "256", "-5", "4", "30", nameof(TradeRouteStrings.NeedCapital))]
    [InlineData("Sol", "Station", "256", "1000", "11", "30", "NeedHops")]
    [InlineData("Sol", "Station", "256", "1000", "4", "0", nameof(TradeRouteStrings.NeedHopDistance))]
    [InlineData("Sol", "Station", "256", "1000", "4", "Infinity", nameof(TradeRouteStrings.NeedHopDistance))]
    public void Bad_fields_say_what_to_fix(string system, string station, string cargo, string capital, string hops, string hopLy, string expected)
    {
        var card = Card();
        card.RouteSystem = system;
        card.RouteStation = station;
        card.RouteCargo = cargo;
        card.RouteCapital = capital;
        card.RouteHops = hops;
        card.RouteHopDistance = hopLy;

        Assert.Null(card.BuildRouteRequest(out var problem));
        var message = expected == "NeedHops" ? TradeRouteStrings.NeedHops(TradeCardViewModel.MaxRouteHops)
            : (string)typeof(TradeRouteStrings).GetProperty(expected)!.GetValue(null)!;
        Assert.Equal(message, problem);
    }

    [Theory]
    [InlineData("1,500,000", 1_500_000)]
    [InlineData("1500000", 1_500_000)]
    [InlineData(" 2 000 ", 2_000)]
    public void Credits_parse_with_or_without_separators(string text, long expected)
    {
        Assert.True(TradeCardViewModel.TryParseWhole(text, out var value));
        Assert.Equal(expected, value);
    }

    [Fact]
    public async Task Plotting_shows_each_leg_and_the_total()
    {
        var card = Card();
        card.Update(Docked());
        card.ModeRoute = true;

        await card.PlotTradeRouteCommand.ExecuteAsync(null);

        Assert.True(card.RouteHasResults, card.RouteStatus);
        Assert.NotEmpty(card.RouteLegs);
        Assert.StartsWith("1.", card.RouteLegs[0].Number);
        Assert.Contains("Abraham Lincoln →", card.RouteLegs[0].Stations);
        Assert.NotEmpty(card.RouteLegs[0].Cargo);
        Assert.Contains("via Spansh (dev)", card.RouteSummary);
        Assert.False(card.ModeCommodity);
    }

    [Fact]
    public async Task Plotting_with_a_missing_field_explains_instead_of_plotting()
    {
        var card = Card();

        await card.PlotTradeRouteCommand.ExecuteAsync(null);

        Assert.False(card.RouteHasResults);
        Assert.Equal(TradeRouteStrings.NeedStart, card.RouteStatus);
    }
}
