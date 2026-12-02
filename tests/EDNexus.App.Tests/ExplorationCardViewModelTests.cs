using EDNexus.App.ViewModels;
using EDNexus.Core.Exobio;
using EDNexus.Core.Exploration;
using EDNexus.Core.State;

namespace EDNexus.App.Tests;

public sealed class ExplorationCardViewModelTests
{
    // Only the system section is exercised; the host and every other service are absent.
    private static ExplorationCardViewModel Card() => new(new DashboardContext(
        null!, () => false, new Random(3), null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!));

    private static SurveyBody Planet(
        string name = "Nervi 2 a", BodySource source = BodySource.Journal, bool tf = true, long map = 2_700_541,
        int bio = 2, (long, long)? range = null, bool footfall = true, bool mapped = false) => new(
        12, name, source, IsStar: false, "High metal content body", 412.7, tf, Landable: true,
        ScanValue: 449_200, MapValue: map, bio, Array.Empty<BioGenus>(), range ?? (3_000_000, 95_054_000),
        FirstDiscovery: source == BodySource.Journal, FirstFootfall: footfall, ScannedByMe: source == BodySource.Journal,
        MappedByMe: mapped);

    private static SurveyBody Star() => new(
        0, "Nervi", BodySource.Journal, IsStar: true, "G", 0, false, false, 1_218, 1_218, 0,
        Array.Empty<BioGenus>(), null, false, false, true, false);

    [Fact]
    public void The_header_counts_bodies_and_sums_what_is_left_to_earn()
    {
        var card = Card();
        card.UpdateSystem(new SystemSurvey(1, "Nervi", 14, new[] { Planet(), Star() }, LookupStatus.Found));

        Assert.True(card.HasSystem);
        Assert.Equal("Nervi", card.SystemName);
        Assert.Equal("2 / 14 bodies", card.BodiesFound);
        Assert.Equal("2.7M cr", card.UnclaimedMap);
        Assert.Equal("3M – 95.1M cr", card.BioTotal);
    }

    [Fact]
    public void Each_row_shows_the_short_name_values_and_tags()
    {
        var card = Card();
        card.UpdateSystem(new SystemSurvey(1, "Nervi", 14, new[] { Planet(), Star() }, LookupStatus.Found));

        var p = card.SystemBodies[0];
        Assert.Equal("2 a", p.Name);
        Assert.Equal("HMC", p.Class);
        Assert.Equal("413 ls", p.Distance);
        Assert.Equal("2.7M cr", p.MapValue);
        Assert.Equal("3M – 95.1M cr", p.BioValue);
        Assert.True(p.Terraformable);
        Assert.Contains("first discovery", p.Tags);
        Assert.Contains("first footfall", p.Tags);
        Assert.Contains("2 bio", p.Tags);
        Assert.Equal("Journal", p.Source);

        var s = card.SystemBodies[1];
        Assert.Equal("Nervi", s.Name);   // the main star keeps its name rather than an empty one
        Assert.Equal("G star", s.Class);
        Assert.Equal("", s.BioValue);
    }

    [Fact]
    public void A_body_known_only_from_Spansh_says_so()
    {
        var card = Card();
        card.UpdateSystem(new SystemSurvey(1, "Nervi", null, new[] { Planet(source: BodySource.Spansh, footfall: false) }, LookupStatus.Found));

        var p = Assert.Single(card.SystemBodies);
        Assert.Equal("Spansh", p.Source);
        Assert.True(p.FromApi);
        Assert.Equal("1 body found", card.BodiesFound);
    }

    [Theory]
    [InlineData(LookupStatus.Off, "Spansh lookup off")]
    [InlineData(LookupStatus.Pending, "Checking Spansh…")]
    [InlineData(LookupStatus.NotFound, "Not on Spansh yet: nobody has reported this system")]
    [InlineData(LookupStatus.Failed, "Spansh lookup failed")]
    [InlineData(LookupStatus.Found, "")]
    public void The_lookup_state_is_spelled_out(LookupStatus status, string expected)
    {
        var card = Card();
        card.UpdateSystem(new SystemSurvey(1, "Nervi", null, Array.Empty<SurveyBody>(), status));

        Assert.Equal(expected, card.LookupNote);
    }

    [Fact]
    public void A_mapped_body_shows_nothing_left_to_earn()
    {
        var card = Card();
        card.UpdateSystem(new SystemSurvey(1, "Nervi", 1, new[] { Planet(mapped: true) }, LookupStatus.Found));

        Assert.Equal("0 cr", card.UnclaimedMap);
        Assert.Contains("mapped", card.SystemBodies[0].Tags);
    }

    [Fact]
    public void No_system_hides_the_section()
    {
        var card = Card();
        card.UpdateSystem(null);

        Assert.False(card.HasSystem);
        Assert.Empty(card.SystemBodies);
    }

    // --- Where the commander is: what the Location card used to show. ---

    [Fact]
    public void Before_any_survey_the_header_shows_the_journal_location()
    {
        var card = Card();
        card.UpdateSystem(null);
        card.UpdateLocation(new CommanderState { StarSystem = "Sol", Body = "Earth" });

        Assert.True(card.HasLocation);
        Assert.Equal("Sol", card.SystemName);
        Assert.Equal("Earth", card.Body);
        Assert.Equal("In flight", card.LocationStatus);
        Assert.False(card.NoExobio);
    }

    [Fact]
    public void Docked_shows_the_station()
    {
        var card = Card();
        card.UpdateSystem(new SystemSurvey(1, "Nervi", null, Array.Empty<SurveyBody>(), LookupStatus.Off));
        card.UpdateLocation(new CommanderState { StarSystem = "Nervi", Body = "Nervi 2", Docked = true, StationName = "Test Port" });

        Assert.Equal("Nervi", card.SystemName);
        Assert.Equal("Docked · Test Port", card.LocationStatus);
    }

    [Fact]
    public void Nothing_known_explains_itself()
    {
        var card = Card();
        card.UpdateSystem(null);
        card.UpdateLocation(new CommanderState());

        Assert.False(card.HasLocation);
        Assert.True(card.NoExobio);
    }
}
