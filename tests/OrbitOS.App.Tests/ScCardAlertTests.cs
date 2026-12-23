using OrbitOS.App.ViewModels;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.Tests;

public class ScCardAlertTests
{
    [Fact]
    public void Every_alert_that_lights_all_frames_names_the_card_it_is_about()
        => Assert.All(Enum.GetValues<ScAlertKind>().Where(StarCitizenViewModel.LightsEveryFrame),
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
