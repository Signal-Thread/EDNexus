using Nexus.UI.Dashboard;
using OrbitOS.App.Settings;
using OrbitOS.App.ViewModels;
using Sc.Game.Telemetry.V1;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.Tests;

public class ScCardAlertTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 20, 6, 0, 0, TimeSpan.Zero);

    private static ScTelemetrySnapshot Frame(ScTelemetryState state, ulong sequence, VehicleState vehicle, GameState game = GameState.InGame)
        => state.Apply(new TelemetryStreamResponse
        {
            Header = new FrameHeader { Sequence = sequence, GameTimeUnixMs = T0.ToUnixTimeMilliseconds() },
            Game = new GameFrame { State = game },
            Vehicle = new VehicleFrame { State = vehicle },
        }, T0);

    private static StarCitizenViewModel NewViewModel()
        => new(() => new OrbitOSSettings { UseCommunityData = false }) { Clock = () => T0 };

    [Theory]
    [InlineData(ScTelemetryStatus.Connecting, false)] // the game was closed
    [InlineData(ScTelemetryStatus.Connected, true)]   // the stream is open, but the game has stalled
    public void Alerts_go_out_when_telemetry_stops_and_return_with_it(ScTelemetryStatus status, bool stale)
    {
        using var vm = NewViewModel();
        var damaged = Frame(new(), 1, new VehicleState { Name = "Gladius", Health = 0.1f });
        vm.ShowLiveSnapshot(damaged);
        Assert.True(vm.IsAlertCritical);
        Assert.True(vm.HullAlert);

        var last = damaged with { IsStale = stale };
        vm.ShowStatus(status, last);
        vm.ShowTelemetry(last, live: status == ScTelemetryStatus.Connected);
        Assert.False(vm.IsAlertCritical || vm.HullAlert || vm.HasAlerts);
        Assert.Equal(CardAlert.None, vm.AlertLevel);
        Assert.Empty(vm.AlertText);

        vm.ShowLiveSnapshot(damaged);
        Assert.True(vm.IsAlertCritical);
    }

    [Fact]
    public void Alerts_go_out_in_the_main_menu()
    {
        using var vm = NewViewModel();
        var state = new ScTelemetryState();
        var ship = new VehicleState { Name = "Gladius", Health = 0.1f };
        vm.ShowLiveSnapshot(Frame(state, 1, ship));
        Assert.True(vm.IsAlertCritical);

        vm.ShowLiveSnapshot(Frame(state, 2, ship, GameState.FrontEnd));
        Assert.False(vm.IsAlertCritical || vm.HasAlerts);
    }

    [Fact]
    public void Shields_down_on_a_parked_ship_light_only_its_card()
    {
        Assert.True(StarCitizenViewModel.LightsEveryFrame(ScAlertKind.ShieldsDown));
        Assert.False(StarCitizenViewModel.LightsEveryFrame(ScAlertKind.ShieldsDown, parked: true));
        Assert.True(StarCitizenViewModel.LightsEveryFrame(ScAlertKind.HullLow, parked: true));
    }

    [Fact]
    public void Every_alert_that_lights_all_frames_names_the_card_it_is_about()
        => Assert.All(Enum.GetValues<ScAlertKind>().Where(kind => StarCitizenViewModel.LightsEveryFrame(kind)),
            kind => Assert.NotNull(StarCitizenViewModel.CardFor(kind)));

    [Theory]
    [InlineData(ScAlertKind.AirNotBreathable)] // any walk outside in a suit
    [InlineData(ScAlertKind.CrimeStatRaised)]  // lasts for hours
    [InlineData(ScAlertKind.HydrogenLow)]
    public void Long_lasting_conditions_light_one_card(ScAlertKind kind)
    {
        Assert.False(StarCitizenViewModel.LightsEveryFrame(kind));
        Assert.NotNull(StarCitizenViewModel.CardFor(kind));
    }
}
