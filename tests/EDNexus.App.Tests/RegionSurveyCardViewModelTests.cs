using System.Globalization;
using EDNexus.App.ViewModels;
using EDNexus.Core;
using SignalThread.Elite.Journal;
using EDNexus.Core.Survey;

namespace EDNexus.App.Tests;

public sealed class RegionSurveyCardViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ednexus-surveycard-" + Guid.NewGuid().ToString("N"));
    private readonly EngineHost _host;
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly CultureInfo _uiCulture = CultureInfo.CurrentUICulture;

    public RegionSurveyCardViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        _host = new EngineHost(_dir);   // never started; no settings, so nothing is listed online or saved
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        CultureInfo.CurrentUICulture = _uiCulture;
        _host.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private RegionSurveyCardViewModel Card() => new(new DashboardContext(
        () => _host, () => false, new Random(3), null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!));

    private static RegionSurveyData Data(int systems) => new()
    {
        Surveys =
        [
            new RegionSurveyRecord
            {
                Id = "s1", Label = "Bubble edge", Kind = SurveyRegionKind.Sphere, Centre = "Centre", RadiusLy = 50,
                Systems = Enumerable.Range(0, systems).Select(i => (RegionSurveySystemRecord?)new RegionSurveySystemRecord
                {
                    Address = 100 + i, Name = $"S{i}", X = i, BodyCount = 2,
                }).ToList(),
            },
        ],
    };

    [Fact]
    public void Without_a_survey_the_card_says_so()
    {
        var card = Card();
        card.Update(_host.State);
        Assert.Equal("REGION SURVEY", card.Title);
        Assert.False(card.HasSurvey);
        Assert.Empty(card.Surveys);
    }

    [Fact]
    public void A_large_survey_lists_only_the_nearest_and_follows_jumps()
    {
        _host.Surveys.Restore(Data(3000));
        var card = Card();
        card.Update(_host.State);

        Assert.True(card.HasSurvey);
        Assert.Equal("Bubble edge · 50 ly around Centre", Assert.Single(card.Surveys).Text);
        Assert.Equal("3,000", card.RemainingText);
        Assert.Equal(RegionSurveyCardViewModel.ListedSystems, card.Remaining.Count);
        Assert.Equal("NEAREST 25 OF 3,000 REMAINING", card.RemainingHeader);

        Assert.True(JournalEntry.TryParse(
            """{ "timestamp":"2026-12-01T00:00:00Z", "event":"FSDJump", "StarSystem":"S10", "SystemAddress":110, "StarPos":[10,0,0] }""",
            historical: false, out var e));
        _host.Bus.Publish(e);
        card.Update(_host.State);

        Assert.Equal("1", card.VisitedText);
        Assert.Equal("1 of 3,000 visited", card.ProgressText);
        Assert.True(card.HasNext);
        Assert.Equal("1.0 ly · 2 bodies", card.NextDetail);
        Assert.DoesNotContain(card.Remaining, l => l.Name == "S10");
    }
}
