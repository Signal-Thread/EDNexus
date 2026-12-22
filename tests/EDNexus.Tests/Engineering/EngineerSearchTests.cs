using System.Linq;
using EDNexus.Core.Engineering;
using SignalThread.Elite.Journal;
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

    // --- Blueprints shared by several modules (review findings) ---

    [Fact]
    public void A_weapon_blueprint_finds_engineers_for_every_weapon_it_fits()
    {
        var matches = EngineerSearch.Find(NewTracker().Standings(), "rapid fire");
        Assert.Contains(matches, m => m.Standing.Engineer.Id == "tarquin" && m.Modules.Contains(("Pulse Laser", 5)));
        Assert.Contains(matches, m => m.Standing.Engineer.Id == "mcquinn" && m.Modules.Contains(("Multi-cannon", 5)));
    }

    [Fact]
    public void A_scanner_blueprint_finds_scanner_engineers()
        => Assert.Contains(EngineerSearch.Find(NewTracker().Standings(), "fast scan"),
            m => m.Standing.Engineer.Id == "fortune" && m.Modules.Contains(("Kill Warrant Scanner", 5)));

    [Fact]
    public void A_blueprint_plus_a_module_name_narrows_to_that_module()
    {
        var matches = EngineerSearch.Find(NewTracker().Standings(), "overcharged multicannon");
        Assert.Contains(matches, m => m.Standing.Engineer.Id == "mcquinn");
        Assert.DoesNotContain(matches, m => m.Standing.Engineer.Id == "tarquin");
        Assert.All(matches, m => Assert.All(m.Modules, x => Assert.Equal("Multi-cannon", x.Module)));
    }

    [Theory]
    [InlineData("multicannon", "mcquinn")]
    [InlineData("railgun", "mcquinn")]
    [InlineData("multi cannon", "mcquinn")]
    public void Spacing_and_hyphens_do_not_matter(string query, string expected)
        => Assert.Contains(EngineerSearch.Find(NewTracker().Standings(), query), m => m.Standing.Engineer.Id == expected);

    [Fact]
    public void Grade_written_out_works_like_the_short_form()
        => Assert.Equal(
            Ids(EngineerSearch.Find(NewTracker().Standings(), "g5 thrusters")),
            Ids(EngineerSearch.Find(NewTracker().Standings(), "grade 5 thrusters")));

    [Fact]
    public void An_engineer_name_match_comes_before_module_matches()
        => Assert.Equal("ramtah", Ids(EngineerSearch.Find(NewTracker().Standings(), "ram"))[0]);
}
