using EDNexus.Core.Navigation;
using EDNexus.Core.Survey;

namespace EDNexus.Tests.Survey;

public class BoxelNameTests
{
    [Fact]
    public void A_system_with_a_hyphen_belongs_to_the_numbered_boxel()
    {
        Assert.True(BoxelName.TryParseSystem("Synuefe XR-H d11-102", out var b));
        Assert.Equal(new BoxelName("Synuefe", "XR-H", 'd', 11), b);
        Assert.Equal("Synuefe XR-H d11", b.Id);
        Assert.Equal("Synuefe XR-H d11-", b.NamePrefix);
        Assert.Equal(80, b.EdgeLy);
    }

    [Fact]
    public void A_system_without_a_hyphen_is_in_boxel_zero()
    {
        Assert.True(BoxelName.TryParseSystem("Col 285 Sector AB-C a17", out var b));
        Assert.Equal(new BoxelName("Col 285 Sector", "AB-C", 'a', 0), b);
        Assert.Equal("Col 285 Sector AB-C a0", b.Id);
        Assert.Equal(10, b.EdgeLy);
        Assert.True(b.Contains("Col 285 Sector AB-C a3"));
        Assert.False(b.Contains("Col 285 Sector AB-C a3-1"));   // boxel 3, not 0
    }

    [Fact]
    public void A_typed_identifier_names_the_boxel_by_its_number()
    {
        Assert.True(BoxelName.TryParseBoxel("synuefe xr-h D11", out var b));
        Assert.Equal(new BoxelName("synuefe", "XR-H", 'd', 11), b);
        Assert.Equal(b, new BoxelName("Synuefe", "XR-H", 'd', 11));   // case-insensitive
        Assert.True(b.Contains("Synuefe XR-H d11-0"));
        Assert.False(b.Contains("Synuefe XR-H d12-0"));
        Assert.False(b.Contains("Synuefe XR-H c11-0"));
    }

    [Theory]
    [InlineData("Sol")]
    [InlineData("HIP 12837")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("Sector AB-C z1-2")]   // no mass code z
    public void Hand_named_systems_have_no_boxel(string? name)
    {
        Assert.False(BoxelName.TryParseSystem(name, out _));
        Assert.False(BoxelName.TryParseBoxel(name, out _));
    }
}

public class SurveyPlannerTests
{
    private static readonly SystemCoords Origin = new(0, 0, 0);

    [Fact]
    public void Nearest_picks_the_closest_and_reports_its_distance()
    {
        var points = new[] { new SystemCoords(10, 0, 0), new SystemCoords(0, 3, 4), new SystemCoords(-6, 0, 0) };
        var (item, distance) = SurveyPlanner.Nearest(points, p => p, Origin);
        Assert.Equal(new SystemCoords(0, 3, 4), item);
        Assert.Equal(5, distance, 6);
    }

    [Fact]
    public void Nearest_of_nothing_is_nothing()
    {
        var (item, _) = SurveyPlanner.Nearest(Array.Empty<SystemCoords>(), p => p, Origin);
        Assert.Null(item);
    }

    [Fact]
    public void NearestFirst_sorts_and_caps()
    {
        var points = Enumerable.Range(1, 100).Select(i => new SystemCoords(101 - i, 0, 0)).ToList();
        var list = SurveyPlanner.NearestFirst(points, p => p, Origin, 3);
        Assert.Equal(new double[] { 1, 2, 3 }, list.Select(x => x.DistanceLy));
        Assert.Empty(SurveyPlanner.NearestFirst(points, p => p, Origin, 0));
    }

    [Fact]
    public void GreedyTour_hops_to_the_nearest_remaining_each_time()
    {
        // Along a line: from 0 the tour should walk 1, 2, 3, then back past 0 to -5.
        var points = new[] { new SystemCoords(3, 0, 0), new SystemCoords(-5, 0, 0), new SystemCoords(1, 0, 0), new SystemCoords(2, 0, 0) };
        var tour = SurveyPlanner.GreedyTour(points, p => p, Origin, 10);
        Assert.Equal(new double[] { 1, 2, 3, -5 }, tour.Select(t => t.Item.X));
        Assert.Equal(new double[] { 1, 1, 1, 8 }, tour.Select(t => t.LegLy));
        Assert.Equal(2, SurveyPlanner.GreedyTour(points, p => p, Origin, 2).Count);
    }
}
