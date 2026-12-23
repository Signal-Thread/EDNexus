using EDNexus.App.ViewModels;
using EDNexus.Core.State;

namespace EDNexus.App.Tests;

public class DashboardAlertsTests
{
    private static CommanderState State(double fuel, FlightMode flight = FlightMode.Supercruise)
        => new() { FuelMain = fuel, FuelCapacity = 32, HasFuelReading = true, Flight = flight };

    [Theory]
    [InlineData(32, null)]
    [InlineData(8.1, null)]
    [InlineData(8, false)]
    [InlineData(3.2, true)]
    [InlineData(0, true)]
    public void Fuel_warns_at_a_quarter_and_is_critical_at_a_tenth(double fuel, bool? critical)
        => Assert.Equal(critical, DashboardAlerts.Read(State(fuel)).SingleOrDefault()?.Critical);

    [Theory]
    [InlineData(FlightMode.Docked)]
    [InlineData(FlightMode.Landed)]
    [InlineData(FlightMode.OnFoot)]
    [InlineData(FlightMode.Srv)]
    [InlineData(FlightMode.Unknown)]
    public void An_empty_tank_is_only_a_warning_when_not_flying(FlightMode flight)
        => Assert.False(DashboardAlerts.Read(State(1, flight)).Single().Critical);

    [Fact]
    public void No_ship_seen_yet_raises_nothing() => Assert.Empty(DashboardAlerts.Read(new CommanderState()));

    [Fact]
    public void A_tank_size_without_a_fuel_reading_raises_nothing()
        => Assert.Empty(DashboardAlerts.Read(new CommanderState { FuelCapacity = 32, Flight = FlightMode.Supercruise }));

    [Fact]
    public void Interdiction_comes_first_and_has_its_text()
    {
        var s = State(1);
        s.IsBeingInterdicted = s.IsOverheating = true;
        Assert.Equal(["INTERDICTION", "OVERHEATING", "FUEL CRITICAL"], DashboardAlerts.Read(s).Select(a => a.Text));
    }
}
