using System.Globalization;
using EDNexus.App.ViewModels;
using EDNexus.Core;
using EDNexus.Core.Dev;
using EDNexus.Core.Surface;

namespace EDNexus.App.Tests;

public sealed class GroundTargetsCardViewModelTests : IDisposable
{
    private const string Body = "Testia 7 e";
    private readonly string _dir = Directory.CreateTempSubdirectory("ednexus-targetcard-").FullName;
    private readonly EngineHost _host;
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private bool _dev;

    public GroundTargetsCardViewModelTests()
    {
        _host = new EngineHost(_dir);   // never started; no settings, so nothing is saved
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        _host.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private GroundTargetsCardViewModel Card()
    {
        var card = new GroundTargetsCardViewModel(new DashboardContext(
            () => _host, () => _dev, new Random(3), null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!));
        card.Update(_host.State);
        return card;
    }

    private void Stand(double metresEast, double heading = 0, string body = Body, double? radius = 1_000_000)
    {
        var (lat, lon) = GreatCircle.Destination(0, 0, 90, metresEast, 1_000_000);
        _host.State.Position = new SurfacePosition(lat, lon, 0, heading, radius, body);
    }

    [Fact]
    public void Empty_card_cannot_mark_without_a_position()
    {
        var card = Card();
        Assert.False(card.HasTargets);
        Assert.False(card.HasActive);
        Assert.False(card.MarkHereCommand.CanExecute(null));
    }

    [Fact]
    public void Marking_then_walking_off_shows_the_way_back()
    {
        Stand(0);
        var card = Card();
        card.MarkHereCommand.Execute(null);
        Assert.True(card.IsReached);

        Stand(1200, heading: 300);
        card.Update(_host.State);
        Assert.False(card.IsReached);
        Assert.Equal(("Target 1", "1.2 km", "bearing 270° · 30° to the left"), (card.ActiveName, card.ActiveDistance, card.ActiveDetail));
        Assert.Equal("1.2 km · 270°", Assert.Single(card.Rows).Range);
    }

    [Fact]
    public void Ranges_move_without_rebuilding_the_rows()
    {
        Stand(0);
        var card = Card();
        card.MarkHereCommand.Execute(null);
        var row = card.Rows[0];
        Stand(300);
        card.Update(_host.State);
        Assert.Same(row, card.Rows[0]);
        Assert.Equal("300 m · 270°", row.Range);
    }

    [Fact]
    public void Form_adds_and_edits_and_explains_what_is_wrong()
    {
        Stand(0);
        var card = Card();
        card.OpenAddCommand.Execute(null);
        Assert.Equal(Body, card.FormBody);

        card.FormCoordinates = "12,5";
        card.SaveFormCommand.Execute(null);
        Assert.Equal(GroundTargetsText.BadCoordinates, card.FormError);
        Assert.True(card.IsFormOpen);

        card.FormCoordinates = "12.5 S 40.25 W";
        card.FormBody = " ";
        card.SaveFormCommand.Execute(null);
        Assert.Equal(GroundTargetsText.NeedBody, card.FormError);

        card.FormBody = "Testia 8";
        card.FormName = "Wreck";
        card.SaveFormCommand.Execute(null);
        Assert.False(card.IsFormOpen);
        Assert.Equal("On Testia 8", card.ActiveDetail);
        Assert.Equal("Testia 8 · 12.5000° S, 40.2500° W", card.Rows[0].Where);

        card.Rows[0].EditCommand.Execute(null);
        Assert.Equal("-12.5, -40.25", card.FormCoordinates);
        card.FormName = "Wreck 2";
        card.SaveFormCommand.Execute(null);
        Assert.Equal("Wreck 2", Assert.Single(card.Rows).Name);
    }

    [Fact]
    public void Targets_here_come_first_and_can_be_tracked_untracked_and_deleted()
    {
        _host.GroundTargets.Add("Elsewhere", 1, 1, "A body");
        _host.GroundTargets.Add("Here", 0, 0, Body);
        Stand(500);
        var card = Card();
        Assert.Equal(["Here", "Elsewhere"], card.Rows.Select(r => r.Name));

        card.Rows[1].TrackCommand.Execute(null);
        Assert.Equal("Elsewhere", card.ActiveName);
        card.Rows[1].StopTrackingCommand.Execute(null);
        Assert.False(card.HasActive);
        card.Rows[1].DeleteCommand.Execute(null);
        Assert.Equal("Here", Assert.Single(card.Rows).Name);
    }

    [Fact]
    public void Without_the_planet_radius_the_bearing_still_shows()
    {
        _host.GroundTargets.Add("Here", 0, 0, Body);
        Stand(500, heading: 270, radius: null);
        var card = Card();
        Assert.Equal("", card.ActiveDistance);
        Assert.Equal("bearing 270° · straight ahead · " + GroundTargetsText.NoRadius, card.ActiveDetail);
    }

    [Fact]
    public void Developer_sample_fills_the_card()
    {
        _dev = true;
        new DeveloperMode().Randomize(_host.Bus, new Random(1), "ground-targets");
        var card = Card();
        Assert.Equal(card.Id, new GroundTargetsSampleSource().CardKey);
        Assert.Equal(2, card.Rows.Count);
        Assert.NotEqual("", card.ActiveDistance);
    }
}
