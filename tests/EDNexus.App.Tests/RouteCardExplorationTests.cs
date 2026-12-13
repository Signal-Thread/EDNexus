using System.Globalization;
using EDNexus.App.Resources;
using EDNexus.App.ViewModels;
using EDNexus.Core.Routes;
using EDNexus.Core.Settings;
using EDNexus.Core.Ship;
using EDNexus.Core.State;

namespace EDNexus.App.Tests;

/// <summary>The Route card's Road to Riches, exobiology and tourist modes and its nearest-body finder.</summary>
public sealed class RouteCardExplorationTests : IDisposable
{
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly CultureInfo _uiCulture = CultureInfo.CurrentUICulture;

    public RouteCardExplorationTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        CultureInfo.CurrentUICulture = _uiCulture;
    }

    private static readonly ShipFsdProfile Fsd = new(1050, 280, 32, 0.63, 0.012, 2.45, 5, 0, 64);

    /// <summary>
    /// A card over a saved route and a save sink. Developer mode on means plots and finds go to the offline
    /// samples (never the network or the host); off, nothing may plot.
    /// </summary>
    private static RouteCardViewModel Card(bool dev = true, RouteSettings? saved = null, Action<RouteSettings>? save = null) => new(new DashboardContext(
        null!, () => dev, new Random(3), null!, null!, null!, null!, () => saved ?? new RouteSettings(), save ?? (_ => { }),
        null!, null!, null!, null!, null!, null!));

    private static CommanderState At(string system, ShipFsdProfile? fsd = null, double cargo = 0)
    {
        var s = new CommanderState { StarSystem = system, Fsd = fsd ?? Fsd };
        if (cargo > 0) s.CargoTons = cargo;
        return s;
    }

    [Fact]
    public void Each_exploration_mode_shows_its_own_inputs()
    {
        var card = Card();

        card.ModeNeutron = false;
        card.ModeRiches = true;
        Assert.Equal(RouteMode.RoadToRiches, card.CurrentMode);
        Assert.True(card.ShowSurveyOptions && card.ShowMappingOption && card.ShowJumpRange && card.ShowTo);
        Assert.Equal(RouteCardStrings.ToOptional, card.ToLabel);
        Assert.Equal(RouteCardStrings.HintRiches, card.ModeHint);

        card.ModeRiches = false;
        card.ModeExobio = true;
        Assert.True(card.ShowSurveyOptions);
        Assert.False(card.ShowMappingOption);

        card.ModeExobio = false;
        card.ModeTourist = true;
        Assert.False(card.ShowTo || card.ShowSurveyOptions);
        Assert.True(card.ShowTargets);
        Assert.Equal(RouteCardStrings.HintTourist, card.ModeHint);
    }

    [Fact]
    public void Origin_and_jump_range_follow_the_commander_until_typed_over()
    {
        var card = Card();
        card.ApplyState(At("Sol"));

        Assert.Equal("Sol", card.RouteFrom);
        var laden = RouteCardViewModel.LadenRange(Fsd, 0);
        Assert.True(laden > 0);
        Assert.Equal(laden.ToString("0.0", CultureInfo.InvariantCulture), card.RouteJumpRange);

        card.ApplyState(At("Sirius", cargo: 40));   // cargo shortens the range
        Assert.Equal("Sirius", card.RouteFrom);
        Assert.True(double.Parse(card.RouteJumpRange, CultureInfo.InvariantCulture) < laden);

        card.RouteFrom = "Colonia";
        card.RouteJumpRange = "12.5";
        card.ApplyState(At("Procyon"));
        Assert.Equal("Colonia", card.RouteFrom);
        Assert.Equal("12.5", card.RouteJumpRange);
    }

    [Fact]
    public async Task Road_to_riches_plots_from_the_current_system_with_valued_bodies()
    {
        var card = Card();
        card.ApplyState(At("Sol"));
        card.ModeNeutron = false;
        card.ModeRiches = true;

        await card.PlotRouteCommand.ExecuteAsync(null);   // no destination needed

        Assert.True(card.RouteHasPlan, card.RouteStatus);
        Assert.Equal("Sol", card.RouteHops[0].System);
        var stops = card.RouteHops.Skip(1).ToList();
        Assert.NotEmpty(stops);
        Assert.All(stops, h => Assert.True(h.HasBodies && h.HasValue));
        Assert.Contains("bodies worth", card.RouteSummary);
        Assert.Equal(card.RouteHops[1].System, card.RouteNextSystem);
    }

    [Fact]
    public async Task Exobiology_stops_list_their_predicted_landmarks()
    {
        var card = Card();
        card.ApplyState(At("Sol"));
        card.ModeNeutron = false;
        card.ModeExobio = true;

        await card.PlotRouteCommand.ExecuteAsync(null);

        Assert.True(card.RouteHasPlan, card.RouteStatus);
        Assert.All(card.RouteHops.Skip(1).SelectMany(h => h.Bodies), b => Assert.True(b.HasLandmarks));
    }

    [Fact]
    public async Task Bad_survey_numbers_and_tourist_targets_are_explained_not_plotted()
    {
        var card = Card();
        card.ApplyState(At("Sol"));
        card.ModeNeutron = false;
        card.ModeRiches = true;
        card.SurveyRadius = "0";
        await card.PlotRouteCommand.ExecuteAsync(null);
        Assert.Equal(RouteCardStrings.NeedSurveyNumbers, card.RouteStatus);

        card.ModeRiches = false;
        card.ModeTourist = true;
        await card.PlotRouteCommand.ExecuteAsync(null);
        Assert.Equal(RouteCardStrings.NeedTargets, card.RouteStatus);

        card.RouteTargets = "Sirius\nAlpha, Centauri";
        await card.PlotRouteCommand.ExecuteAsync(null);
        Assert.Equal(RouteCardStrings.TargetComma("Alpha, Centauri"), card.RouteStatus);
        Assert.False(card.RouteHasPlan);
    }

    [Fact]
    public async Task A_tourist_route_visits_every_listed_target()
    {
        var card = Card();
        card.ApplyState(At("Sol"));
        card.ModeNeutron = false;
        card.ModeTourist = true;
        card.RouteTargets = "Sirius\r\n  Procyon \n\nsirius;Altair";

        await card.PlotRouteCommand.ExecuteAsync(null);

        Assert.True(card.RouteHasPlan, card.RouteStatus);
        Assert.Equal(new[] { "Altair", "Procyon", "Sirius" }, card.RouteHops.Skip(1).Select(h => h.System).Order());
        Assert.StartsWith("3 stops", card.RouteSummary);
    }

    [Fact]
    public void Targets_parse_one_per_line_without_blanks_or_repeats()
        => Assert.Equal(new[] { "Sirius", "Procyon", "Altair" }, RouteCardViewModel.ParseTargets(" Sirius \n\nProcyon\r\nSIRIUS;Altair"));

    [Fact]
    public void A_saved_survey_route_comes_back_with_its_bodies_and_is_saved_with_them()
    {
        var saved = new RouteSettings
        {
            From = "Sol",
            Mode = nameof(RouteMode.Exobiology),
            JumpRangeText = "30",
            Hops =
            {
                new SavedRouteHop { System = "Sol" },
                new SavedRouteHop
                {
                    System = "Eta Carinae", Jumps = 4, DistanceJumpedLy = 40,
                    Bodies = new() { new SavedRouteBody
                    {
                        Name = "Eta Carinae 3 a", SubType = "Rocky body", DistanceToArrivalLs = 50,
                        Landmarks = new() { new SavedRouteLandmark { Type = "Stratum", Subtype = "Stratum Tectonicas", Count = 1, Value = 19_010_800 } },
                    } },
                },
                new SavedRouteHop { System = "Wolf 359", Jumps = 1 },
            },
        };
        RouteSettings? written = null;
        var card = Card(dev: false, saved, s => written = s);

        Assert.True(card.ModeExobio);
        Assert.True(card.RouteHasPlan);
        var body = Assert.Single(card.RouteHops[1].Bodies);
        Assert.Equal("3 a", body.Name);   // shortened against the system name
        Assert.Equal(RouteCardStrings.Credits(19_010_800), body.Value);
        Assert.Single(body.Landmarks);

        card.NextHopCommand.Execute(null);   // stepping saves the route

        Assert.NotNull(written);
        Assert.Equal(nameof(RouteMode.Exobiology), written!.Mode);
        Assert.Equal(19_010_800, written.Hops[1].Bodies!.Single().Landmarks!.Single().Value);
    }

    [Fact]
    public async Task The_body_finder_searches_from_the_start_system()
    {
        var card = Card();
        card.ApplyState(At("Sol"));
        card.SelectedBodyKind = card.BodyKinds.Single(k => k.Kind == BodySearchKind.Ammonia);

        // The sample finder sometimes finds nothing (to show the empty state); try until it answers with rows.
        for (var i = 0; i < 10 && !card.HasBodyHits; i++) await card.FindBodiesCommand.ExecuteAsync(null);

        Assert.True(card.HasBodyHits, card.BodyStatus);
        Assert.Equal(RouteCardStrings.FinderVia("Sol", "Spansh (dev)"), card.BodyStatus);
        Assert.All(card.BodyHits, h => Assert.StartsWith(h.System, h.Name));
    }

    [Fact]
    public async Task The_body_finder_needs_a_system()
    {
        var card = Card();
        await card.FindBodiesCommand.ExecuteAsync(null);

        Assert.Equal(RouteCardStrings.FinderNeedSystem, card.BodyStatus);
        Assert.False(card.HasBodyHits);
    }
}
