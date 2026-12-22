using EDNexus.App.ViewModels;
using EDNexus.Core.Engineering;
using SignalThread.Elite.Journal;

namespace EDNexus.App.Tests;

public sealed class EngineerRowTests
{
    private static EngineeringTracker Tracker(string? entry = null)
    {
        var bus = new JournalEventBus();
        var tracker = new EngineeringTracker(bus);
        if (entry is not null)
        {
            Assert.True(JournalEntry.TryParse(
                $$"""{ "timestamp":"2026-12-02T00:00:00Z", "event":"EngineerProgress", "Engineers":[{{entry}}] }""",
                historical: false, out var e));
            bus.Publish(e);
        }
        return tracker;
    }

    private static EngineerRow Row(EngineeringTracker tracker, string id, string query = "", bool expanded = false)
    {
        var match = EngineerSearch.Find(tracker.Standings(), query).Single(m => m.Standing.Engineer.Id == id);
        return EngineerRow.From(match, expanded, _ => { }, _ => Task.CompletedTask);
    }

    [Fact]
    public void An_unlocked_engineer_shows_grade_and_rank_progress_in_a_good_pill()
    {
        var row = Row(Tracker("""{ "Engineer":"Felicity Farseer", "Progress":"Unlocked", "Rank":3, "RankProgress":40 }"""), "farseer");

        Assert.Equal("G3 40%", row.Status);
        Assert.True(row.IsGood);
        Assert.False(row.IsBlocked);
        Assert.Equal("Deciat", row.System);
    }

    [Fact]
    public void A_referral_engineer_is_marked_blocked()
    {
        var row = Row(Tracker(), "ishmaak");
        Assert.True(row.IsBlocked);
        Assert.Equal("UNKNOWN", row.Status);
    }

    [Fact]
    public void A_search_shows_the_matched_module_and_grade()
    {
        var row = Row(Tracker(), "palin", "thrusters");
        Assert.Equal("Thrusters G5", row.Matched);
        Assert.Equal("", Row(Tracker(), "palin").Matched);
    }

    [Fact]
    public void Modules_list_every_module_highest_grade_first()
        => Assert.StartsWith("Frame Shift Drive G5 · ", Row(Tracker(), "farseer").Modules);

    [Fact]
    public void Toggling_flips_expansion_and_reports_the_engineer()
    {
        string? toggled = null;
        var match = EngineerSearch.Find(Tracker().Standings(), "").Single(m => m.Standing.Engineer.Id == "farseer");
        var row = EngineerRow.From(match, expanded: false, id => toggled = id, _ => Task.CompletedTask);

        row.ToggleCommand.Execute(null);

        Assert.True(row.IsExpanded);
        Assert.Equal("farseer", toggled);
    }

    [Fact]
    public async Task Copy_sends_the_system()
    {
        string? copied = null;
        var match = EngineerSearch.Find(Tracker().Standings(), "").Single(m => m.Standing.Engineer.Id == "palin");
        var row = EngineerRow.From(match, false, _ => { }, s => { copied = s; return Task.CompletedTask; });

        await row.CopySystemCommand.ExecuteAsync(null);

        Assert.Equal("Arque", copied);
    }
}
