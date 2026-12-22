using System.Linq;
using EDNexus.Core.Engineering;
using SignalThread.Elite.Journal;
using Xunit;

namespace EDNexus.Tests.Engineering;

/// <summary>
/// Pins the engineer facts and journal shapes the Engineers card got wrong: rank-up updates that carry
/// no <c>Progress</c>, McQuinn's quoting, <c>RankProgress</c> as a percentage, referrals, and the grade
/// each engineer takes each module to.
/// </summary>
public class EngineerDataAccuracyTests
{
    private static (JournalEventBus bus, EngineeringTracker tracker) NewTracker()
    {
        var bus = new JournalEventBus();
        return (bus, new EngineeringTracker(bus));
    }

    private static void Publish(JournalEventBus bus, string json)
    {
        Assert.True(JournalEntry.TryParse(json, historical: false, out var entry), "sample JSON failed to parse");
        bus.Publish(entry);
    }

    private static string Snapshot(string entry) =>
        $$"""{ "timestamp":"2026-12-02T00:00:00Z", "event":"EngineerProgress", "Engineers":[{{entry}}] }""";

    private static EngineerStanding Standing(EngineeringTracker t, string id)
        => t.Standing(EngineeringCatalog.Default.Engineer(id)!);

    // --- Journal shapes ---

    [Fact]
    public void A_rank_up_update_without_Progress_keeps_the_engineer_unlocked()
    {
        var (bus, tracker) = NewTracker();
        Publish(bus, Snapshot("""{ "Engineer":"Felicity Farseer", "EngineerID":300100, "Progress":"Unlocked", "Rank":3, "RankProgress":50 }"""));

        // The journal's rank-up form: Rank and RankProgress only.
        Publish(bus, """{ "timestamp":"2026-12-02T01:00:00Z", "event":"EngineerProgress", "Engineer":"Felicity Farseer", "EngineerID":300100, "Rank":4, "RankProgress":0 }""");

        var farseer = Standing(tracker, "farseer");
        Assert.Equal(EngineerStatus.Unlocked, farseer.Status);
        Assert.Equal(4, farseer.Rank);
        Assert.Equal(4, tracker.UnlockedRanks["Felicity Farseer"]);
    }

    [Fact]
    public void An_update_with_neither_Progress_nor_Rank_keeps_the_rank()
    {
        var (bus, tracker) = NewTracker();
        Publish(bus, Snapshot("""{ "Engineer":"Felicity Farseer", "Progress":"Unlocked", "Rank":3, "RankProgress":50 }"""));
        Publish(bus, """{ "timestamp":"2026-12-02T01:00:00Z", "event":"EngineerProgress", "Engineer":"Felicity Farseer", "RankProgress":60 }""");

        var farseer = Standing(tracker, "farseer");
        Assert.Equal(EngineerStatus.Unlocked, farseer.Status);
        Assert.Equal(3, farseer.Rank);
        Assert.Equal(3, tracker.UnlockedRanks["Felicity Farseer"]);
    }

    [Fact]
    public void McQuinn_matches_whichever_quotes_the_journal_uses()
    {
        var (bus, tracker) = NewTracker();
        Publish(bus, Snapshot("""{ "Engineer":"Tod 'The Blaster' McQuinn", "EngineerID":300260, "Progress":"Unlocked", "Rank":3, "RankProgress":97 }"""));

        var mcquinn = Standing(tracker, "mcquinn");
        Assert.Equal(EngineerStatus.Unlocked, mcquinn.Status);
        Assert.True(tracker.IsUnlocked(EngineeringCatalog.Default.Engineer("mcquinn")!));
    }

    [Fact]
    public void RankProgress_is_a_percentage_even_when_it_is_small()
    {
        var (bus, tracker) = NewTracker();
        Publish(bus, Snapshot("""{ "Engineer":"Felicity Farseer", "Progress":"Unlocked", "Rank":2, "RankProgress":1 }"""));

        Assert.Equal(0.01, Standing(tracker, "farseer").RankProgress, 3);
    }

    [Fact]
    public void Acquainted_counts_as_known()
    {
        var (bus, tracker) = NewTracker();
        Publish(bus, Snapshot("""{ "Engineer":"The Dweller", "Progress":"Acquainted" }"""));

        Assert.Equal(EngineerStatus.Known, Standing(tracker, "dweller").Status);
    }

    [Fact]
    public void Barred_is_its_own_status_and_not_usable()
    {
        var (bus, tracker) = NewTracker();
        Publish(bus, Snapshot("""{ "Engineer":"The Dweller", "Progress":"Barred" }"""));

        var dweller = Standing(tracker, "dweller");
        Assert.Equal(EngineerStatus.Barred, dweller.Status);
        Assert.Equal("BARRED", dweller.StatusLabel);
        Assert.False(dweller.IsUnlocked);
        Assert.Contains("Barred", dweller.NextStep);
    }

    // --- Referrals and requirements ---

    [Theory]
    [InlineData("qwent")]
    [InlineData("nemo")]
    [InlineData("brandon")]
    public void Engineers_referred_by_Martuuk_are_blocked_until_she_is_unlocked(string id)
    {
        var (_, tracker) = NewTracker();
        Assert.Equal("Elvira Martuuk", Standing(tracker, id).BlockedBy?.Name);
    }

    [Theory]
    [InlineData("ishmaak", "50 combat bonds")]
    [InlineData("selene", "500 tonnes of ore")]
    [InlineData("ryder", "Friendly")]
    public void Referral_engineers_state_their_own_invitation_requirement(string id, string expected)
        => Assert.Contains(expected, EngineeringCatalog.Default.Engineer(id)!.Invite);

    // --- Module grades ---

    [Theory]
    [InlineData("farseer", "Frame Shift Drive", 5)]
    [InlineData("farseer", "Thrusters", 3)]
    [InlineData("farseer", "Shield Booster", 1)]
    [InlineData("ramtah", "Chaff Launcher", 5)]
    [InlineData("ryder", "Hull Reinforcement", 1)]
    [InlineData("ryder", "Missile Rack", 5)]
    [InlineData("bris_dekker", "Frame Shift Drive", 3)]
    public void Engineers_know_the_grade_they_take_each_module_to(string id, string module, int grade)
        => Assert.Equal(grade, EngineeringCatalog.Default.Engineer(id)!.MaxGrade(module));

    [Fact]
    public void An_engineer_who_does_not_touch_a_module_has_grade_zero_for_it()
        => Assert.Equal(0, EngineeringCatalog.Default.Engineer("selene")!.MaxGrade("Frame Shift Drive"));

    [Fact]
    public void Blueprint_engineers_come_from_the_module_grades()
    {
        var hrp = EngineeringCatalog.Default.Blueprint("hullreinforcement_heavyduty")!;
        Assert.Equal(new[] { "olmanova", "selene" }, hrp.Grade(5)!.EngineerIds.OrderBy(x => x));
        Assert.Contains("ryder", hrp.Grade(1)!.EngineerIds);

        var fastboot = EngineeringCatalog.Default.Blueprint("fsd_fastboot")!;
        Assert.DoesNotContain("bris_dekker", fastboot.Grade(5)!.EngineerIds);
        Assert.DoesNotContain("palin", fastboot.Grade(5)!.EngineerIds);
        Assert.Contains("bris_dekker", fastboot.Grade(3)!.EngineerIds);
    }

    [Fact]
    public void Every_specific_module_blueprint_has_an_engineer_at_every_grade()
    {
        // "Weapon" and "Wake Scanner" blueprints apply to several module types, so their engineers
        // depend on which weapon or scanner is picked; everything else must resolve.
        foreach (var bp in EngineeringCatalog.Default.Blueprints.Where(b => b.Module is not ("Weapon" or "Wake Scanner")))
        foreach (var g in bp.Grades)
            Assert.True(g.EngineerIds.Count > 0, $"{bp.Id} G{g.GradeValue} ({bp.Module}) has no engineer.");
    }

    [Fact]
    public void EngineersFor_lists_everyone_who_reaches_the_grade()
    {
        var ids = EngineeringCatalog.Default.EngineersFor("Pulse Laser", 5).Select(e => e.Id).OrderBy(x => x);
        Assert.Equal(new[] { "brandon", "tarquin" }, ids);
    }

    [Fact]
    public void A_bubble_engineer_is_offered_before_a_Colonia_one()
    {
        // BuildPlan falls back to the first engineer listed, so a fresh commander must not be sent
        // 22,000 ly to Colonia for a roll a bubble engineer can do.
        var colonia = new HashSet<string> { "sedesi", "brandon", "olmanova", "dorn", "hicks" };
        foreach (var bp in EngineeringCatalog.Default.Blueprints)
        foreach (var g in bp.Grades.Where(g => g.EngineerIds.Any(id => !colonia.Contains(id))))
            Assert.False(colonia.Contains(g.EngineerIds[0]),
                $"{bp.Id} G{g.GradeValue} lists Colonia engineer {g.EngineerIds[0]} first.");
    }
}
