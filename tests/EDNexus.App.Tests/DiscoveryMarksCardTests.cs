using EDNexus.App.ViewModels;
using EDNexus.Core.Exobio;
using EDNexus.Core.Exploration;
using EDNexus.Core.Settings;

namespace EDNexus.App.Tests;

/// <summary>The discovery marks (#306) as the Route and Exploration cards show them.</summary>
public sealed class DiscoveryMarksCardTests
{
    private static ExplorationCardViewModel ExplorationCard() => new(new DashboardContext(
        null!, () => false, new Random(3), null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!));

    private static RouteCardViewModel RouteCard(RouteSettings saved) => new(new DashboardContext(
        null!, () => false, new Random(3), null!, null!, null!, null!, () => saved, _ => { }, null!, null!, null!, null!, null!, null!));

    private static SurveyBody SpanshLandable() => new(
        12, "Nervi 2 a", BodySource.Spansh, IsStar: false, "High metal content world", 400, false, Landable: true,
        ScanValue: 10_000, MapValue: 40_000, 0, Array.Empty<BioGenus>(), null,
        FirstDiscovery: false, FirstFootfall: false, ScannedByMe: false, MappedByMe: false, FootfallUnknown: true);

    [Fact]
    public void An_unknown_system_gets_the_undiscovered_badge_and_the_unreported_count()
    {
        var card = ExplorationCard();
        card.UpdateSystem(new SystemSurvey(1, "Nervi", 9, Array.Empty<SurveyBody>(), LookupStatus.NotFound)
        {
            Discovery = SystemDiscovery.Undiscovered,
            UnreportedBodies = 9,
        });

        Assert.True(card.HasDiscoveryBadge);
        Assert.Equal(DiscoveryText.UndiscoveredBadge, card.DiscoveryBadge);
        Assert.Equal("9 bodies nobody has reported", card.UnreportedNote);
    }

    [Fact]
    public void A_known_system_has_no_badge()
    {
        var card = ExplorationCard();
        card.UpdateSystem(new SystemSurvey(1, "Nervi", 2, Array.Empty<SurveyBody>(), LookupStatus.Found) { Discovery = SystemDiscovery.Known, UnreportedBodies = 0 });

        Assert.False(card.HasDiscoveryBadge);
        Assert.Equal("", card.UnreportedNote);
    }

    [Fact]
    public void A_landable_known_only_from_Spansh_is_tagged_footfall_unknown()
    {
        var card = ExplorationCard();
        card.UpdateSystem(new SystemSurvey(1, "Nervi", null, new[] { SpanshLandable() }, LookupStatus.Found));

        var line = card.SystemBodies.Single();
        Assert.Contains("footfall unknown", line.Tags);
        Assert.DoesNotContain("first footfall", line.Tags);
    }

    [Fact]
    public void The_session_tally_shows_counts_and_bonus()
    {
        var card = ExplorationCard();
        card.UpdateTally(new ExplorationSessionSummary(DateTimeOffset.UtcNow, 3, 60_000, 1, 20_000, 1, 1_000_000, false));

        Assert.True(card.HasTally);
        Assert.Contains("3 first discoveries", card.TallyText);
        Assert.Contains("1 first mapped", card.TallyText);
        Assert.Contains("1 first footfalls", card.TallyText);
        Assert.Contains("1.1M cr", card.TallyBonus);
    }

    [Fact]
    public void The_route_card_marks_upcoming_hops_and_lists_the_nav_route()
    {
        var saved = new RouteSettings
        {
            From = "A",
            To = "C",
            Hops = new List<SavedRouteHop>
            {
                new() { System = "A", Jumps = 0 },
                new() { System = "B", Jumps = 1 },
                new() { System = "C", Jumps = 1 },
            },
        };
        var card = RouteCard(saved);

        card.ShowLookahead(new RouteLookahead(
            new[] { new RouteSystemMark("X", 7, DiscoveryMark.Unknown, null, 0), new RouteSystemMark("Y", 8, DiscoveryMark.Known, 3, 3) },
            new[] { new RouteSystemMark("B", null, DiscoveryMark.PartlyKnown, 10, 1), new RouteSystemMark("C", null, DiscoveryMark.Unknown, null, 0) }),
            lookupsOn: true);

        Assert.True(card.HasNavLookahead);
        Assert.Equal(new[] { "undiscovered", "known" }, card.NavLookahead.Select(l => l.Mark));
        Assert.True(card.NavLookahead[0].IsUndiscovered);
        Assert.Equal(new[] { "", "partly known", "undiscovered" }, card.RouteHops.Select(h => h.Discovery));
        Assert.True(card.RouteHops[2].IsUndiscovered);
        Assert.Equal("", card.LookaheadNote);
    }

    [Fact]
    public void The_route_card_explains_when_lookups_are_off()
    {
        var card = RouteCard(new RouteSettings());
        card.ShowLookahead(new RouteLookahead(
            new[] { new RouteSystemMark("X", 7, DiscoveryMark.Off, null, null) }, Array.Empty<RouteSystemMark>()), lookupsOn: false);

        Assert.Equal(DiscoveryText.LookupsOffNote, card.LookaheadNote);
        Assert.Equal("", card.NavLookahead.Single().Mark);
    }
}
