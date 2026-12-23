using Nexus.UI.Controls;
using Nexus.UI.Dashboard;

namespace Nexus.UI.Tests;

public class CardAlertsTests
{
    private sealed class Card(string id) : DashboardCard(id, id, NarrowWidth);

    private readonly Card _ship = new("ship"), _market = new("market");

    private CardAlert Apply(params (string?, bool)[] alerts) => CardAlerts.Apply([_ship, _market], alerts);

    [Fact]
    public void A_warning_lights_only_the_card_it_is_about()
    {
        Assert.Equal(CardAlert.Warning, Apply(("ship", false)));
        Assert.Equal(CardAlert.Warning, _ship.Alert);
        Assert.Equal(CardAlert.None, _market.Alert);
    }

    [Fact]
    public void A_critical_alert_lights_every_card_and_wins_over_a_warning()
    {
        Assert.Equal(CardAlert.Critical, Apply(("market", false), ("ship", true)));
        Assert.Equal(CardAlert.Critical, _ship.Alert);
        Assert.Equal(CardAlert.Alarm, _market.Alert);
    }

    [Fact]
    public void An_alert_about_no_card_still_counts()
    {
        Assert.Equal(CardAlert.Warning, Apply((null, false)));
        Assert.Equal(CardAlert.None, _ship.Alert);
        Apply((null, true));
        Assert.Equal(CardAlert.Alarm, _ship.Alert);
    }

    [Fact]
    public void Frames_go_quiet_when_the_alerts_end()
    {
        Apply(("ship", true));
        Assert.Equal(CardAlert.None, Apply());
        Assert.Equal(CardAlert.None, _ship.Alert);
        Assert.Equal(CardAlert.None, _market.Alert);
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData(double.NaN, 0)]
    [InlineData(-1.0, 0)]
    [InlineData(0.0, 0)]
    [InlineData(0.001, 1)]
    [InlineData(0.5, 15)]
    [InlineData(0.999, 29)]
    [InlineData(1.0, 30)]
    [InlineData(1.4, 30)]
    public void A_dial_is_dark_only_at_zero_and_full_only_at_full(double? fraction, int lit)
        => Assert.Equal(lit, HudDial.LitSegments(fraction));

    [Fact]
    public void A_planet_looks_the_same_on_every_run()
    {
        // FNV-1a's published values: a change here would redraw every body.
        Assert.Equal(unchecked((int)2166136261u), HologramPlanet.StableSeed(""));
        Assert.Equal(unchecked((int)0xE40C292Cu), HologramPlanet.StableSeed("a"));
    }
}
