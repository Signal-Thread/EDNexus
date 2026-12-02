using System.Linq;
using EDNexus.Core.Engineering;
using EDNexus.Core.Journal;
using Xunit;

namespace EDNexus.Tests.Engineering;

public class EngineerSearchTests
{
    private static EngineeringTracker NewTracker(params string[] snapshotEntries)
    {
        var bus = new JournalEventBus();
        var tracker = new EngineeringTracker(bus);
        if (snapshotEntries.Length > 0)
        {
            var json = $$"""{ "timestamp":"2026-12-02T00:00:00Z", "event":"EngineerProgress", "Engineers":[{{string.Join(",", snapshotEntries)}}] }""";
            Assert.True(JournalEntry.TryParse(json, historical: false, out var entry));
            bus.Publish(entry);
        }
        return tracker;
    }

    private static string[] Ids(IReadOnlyList<EngineerMatch> matches) => matches.Select(m => m.Standing.Engineer.Id).ToArray();

    [Fact]
    public void An_empty_query_returns_every_engineer_in_standing_order()
    {
        var tracker = NewTracker();
        var matches = EngineerSearch.Find(tracker.Standings(), "");

        Assert.Equal(tracker.Standings().Select(s => s.Engineer.Id), Ids(matches));
        Assert.All(matches, m => Assert.Empty(m.Modules));
    }

    [Fact]
    public void A_module_name_finds_everyone_who_works_on_it_with_their_grade()
    {
        var matches = EngineerSearch.Find(NewTracker().Standings(), "thrusters");

        Assert.Equal(new[] { "brandon", "farseer", "martuuk", "palin", "sedesi" }, Ids(matches).OrderBy(x => x));
        var farseer = matches.Single(m => m.Standing.Engineer.Id == "farseer");
        Assert.Equal(("Thrusters", 3), Assert.Single(farseer.Modules));
    }

    [Fact]
    public void A_grade_token_keeps_only_engineers_who_reach_that_grade()
    {
        var matches = EngineerSearch.Find(NewTracker().Standings(), "G5 thrusters");
        Assert.Equal(new[] { "brandon", "palin", "sedesi" }, Ids(matches).OrderBy(x => x));
    }

    [Fact]
    public void A_blueprint_name_finds_the_engineers_for_its_module()
    {
        // "Dirty Drives" is a Thrusters blueprint.
        var matches = EngineerSearch.Find(NewTracker().Standings(), "dirty drives");
        Assert.Contains(matches, m => m.Standing.Engineer.Id == "palin" && m.Modules.Contains(("Thrusters", 5)));
    }

    [Fact]
    public void Common_abbreviations_match_the_module()
    {
        var matches = EngineerSearch.Find(NewTracker().Standings(), "fsd");
        Assert.Contains(matches, m => m.Standing.Engineer.Id == "farseer" && m.Modules.Contains(("Frame Shift Drive", 5)));
        Assert.DoesNotContain(matches, m => m.Modules.Any(x => x.Module == "Frame Shift Drive Interdictor"));
    }

    [Fact]
    public void Plurals_match_the_singular_module_name()
        => Assert.Contains(EngineerSearch.Find(NewTracker().Standings(), "pulse lasers"), m => m.Standing.Engineer.Id == "tarquin");

    [Fact]
    public void Engineer_name_or_system_matches_without_module_detail()
    {
        var byName = EngineerSearch.Find(NewTracker().Standings(), "farseer");
        Assert.Equal("farseer", Assert.Single(byName).Standing.Engineer.Id);

        var bySystem = EngineerSearch.Find(NewTracker().Standings(), "deciat");
        Assert.Equal("farseer", Assert.Single(bySystem).Standing.Engineer.Id);
    }

    [Fact]
    public void Unlocked_engineers_lead_then_the_higher_grade()
    {
        var tracker = NewTracker("""{ "Engineer":"Felicity Farseer", "Progress":"Unlocked", "Rank":2 }""");
        var ids = Ids(EngineerSearch.Find(tracker.Standings(), "thrusters"));

        Assert.Equal("farseer", ids[0]);                    // unlocked, though only G3
        Assert.Equal(new[] { "brandon", "palin", "sedesi" }, ids.Skip(1).Take(3).OrderBy(x => x));
    }

    [Fact]
    public void Nothing_matching_returns_nothing()
        => Assert.Empty(EngineerSearch.Find(NewTracker().Standings(), "zzzz"));
}
