using EDNexus.App.ViewModels;
using EDNexus.Core.Engineering;
using SignalThread.Elite.Journal;
using EDNexus.Core.Settings;

namespace EDNexus.App.Tests;

public sealed class EngineeringGoalsCardTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);

    private EngineeringSettings _settings = new();
    private readonly List<IReadOnlyList<EngineeringGoal>> _saves = [];

    // Only the engineering delegates are used; the host is never touched because Update is not called.
    private DashboardContext Context() => new(
        null!, () => false, new Random(1), () => _settings, goals => _saves.Add(goals), _ => { }, (_, _, _) => { },
        null!, null!, null!, null!, null!, null!, null!, null!);

    private EngineeringCardViewModel Card() => new(Context(), () => Now);

    [Fact]
    public void Adding_a_goal_saves_it_from_grade_one_up_to_the_target()
    {
        var card = Card();
        card.SelectedBlueprint = card.Blueprints.Single(b => b.Id == "thrusters_dirty");
        card.SelectedGrade = 4;

        card.AddGoalCommand.Execute(null);

        var goal = Assert.Single(Assert.Single(_saves));
        Assert.Equal("thrusters_dirty", goal.BlueprintId);
        Assert.Equal(4, goal.TargetGrade);
        Assert.Equal(0, goal.DoneGrade);
        Assert.Null(goal.Module);
        Assert.Equal(Now, goal.CreatedAt);
    }

    [Fact]
    public void A_weapon_blueprint_cannot_be_added_until_a_module_is_picked()
    {
        var card = Card();
        card.SelectedBlueprint = card.Blueprints.Single(b => b.Id == "weapon_overcharged");

        Assert.True(card.NeedsModule);
        Assert.Contains("Pulse Laser", card.ModuleChoices);
        Assert.False(card.AddGoalCommand.CanExecute(null));

        card.SelectedModule = "Pulse Laser";
        card.AddGoalCommand.Execute(null);

        Assert.Equal("Pulse Laser", Assert.Single(Assert.Single(_saves)).Module);
    }

    [Fact]
    public void Goals_add_to_what_is_already_there()
    {
        _settings = new EngineeringSettings { PinnedBlueprintId = "fsd_increased_range", PinnedGrade = 5 };
        var card = Card();
        card.SelectedBlueprint = card.Blueprints.Single(b => b.Id == "thrusters_dirty");

        card.AddGoalCommand.Execute(null);

        // The old pin was carried over as the first goal.
        Assert.Equal(new[] { "fsd_increased_range", "thrusters_dirty" }, _saves.Last().Select(g => g.BlueprintId));
    }

    [Fact]
    public void An_old_pin_is_saved_as_a_goal_once_so_it_keeps_its_id()
    {
        _settings = new EngineeringSettings { PinnedBlueprintId = "fsd_increased_range", PinnedGrade = 5 };
        _ = Card();

        var goal = Assert.Single(Assert.Single(_saves));
        Assert.Equal("fsd_increased_range", goal.BlueprintId);
    }

    [Fact]
    public void A_card_with_goals_already_saved_writes_nothing_on_open()
    {
        _settings = new EngineeringSettings { Goals = [new EngineeringGoal { Id = "g", BlueprintId = "thrusters_dirty" }] };
        _ = Card();
        Assert.Empty(_saves);
    }

    // --- Goal rows ---

    private static EngineeringTracker Tracker(string? entry = null)
    {
        var bus = new JournalEventBus();
        var tracker = new EngineeringTracker(bus);
        if (entry is not null)
        {
            Assert.True(JournalEntry.TryParse(
                $$"""{ "timestamp":"2026-12-02T00:00:00Z", "event":"EngineerProgress", "Engineers":[{{entry}}] }""", false, out var e));
            bus.Publish(e);
        }
        return tracker;
    }

    private static EngineeringGoalRow Row(EngineeringGoal goal, EngineeringTracker tracker)
        => EngineeringGoalRow.From(goal, tracker, EngineeringCatalog.Default, _ => { }, (_, _) => { }, _ => Task.CompletedTask);

    [Fact]
    public void A_row_shows_the_grades_left_and_the_blueprint()
    {
        var row = Row(new EngineeringGoal { Id = "g", BlueprintId = "thrusters_dirty", TargetGrade = 5, DoneGrade = 2 }, Tracker());

        Assert.Equal("Thrusters — Dirty Drive Tuning", row.Title);
        Assert.Equal("G3 → G5", row.Grades);
        Assert.Equal("1 roll per grade", row.Rolls);
    }

    [Fact]
    public void A_row_names_an_unlocked_engineer_first()
    {
        var row = Row(new EngineeringGoal { Id = "g", BlueprintId = "thrusters_dirty", TargetGrade = 5 },
            Tracker("""{ "Engineer":"Professor Palin", "Progress":"Unlocked", "Rank":4 }"""));

        Assert.Equal("Professor Palin · Arque", row.Engineer);
        Assert.Equal("G4", row.EngineerStatus);
        Assert.True(row.EngineerUnlocked);
        Assert.Contains("Mel Brandon", row.OtherEngineers);
    }

    [Fact]
    public void A_row_with_no_unlocked_engineer_says_locked_and_how_to_unlock()
    {
        var row = Row(new EngineeringGoal { Id = "g", BlueprintId = "fsd_increased_range", TargetGrade = 5 }, Tracker());

        Assert.Equal("LOCKED", row.EngineerStatus);
        Assert.False(row.EngineerUnlocked);
        Assert.False(string.IsNullOrEmpty(row.NextStep));
    }

    [Fact]
    public void A_weapon_goal_uses_its_module_for_the_title_and_engineers()
    {
        var row = Row(new EngineeringGoal { Id = "g", BlueprintId = "weapon_overcharged", Module = "Pulse Laser", TargetGrade = 5 }, Tracker());

        Assert.Equal("Pulse Laser — Overcharged", row.Title);
        Assert.Contains("Tarquin", row.Engineer + row.OtherEngineers);
    }

    [Fact]
    public void Row_commands_report_the_goal()
    {
        string? removed = null;
        (string Id, int Delta)? rolls = null;
        var row = EngineeringGoalRow.From(new EngineeringGoal { Id = "g", BlueprintId = "thrusters_dirty", TargetGrade = 5 },
            Tracker(), EngineeringCatalog.Default, id => removed = id, (id, d) => rolls = (id, d), _ => Task.CompletedTask);

        row.MoreRollsCommand.Execute(null);
        Assert.Equal(("g", 1), rolls);
        row.FewerRollsCommand.Execute(null);
        Assert.Equal(("g", -1), rolls);
        row.RemoveCommand.Execute(null);
        Assert.Equal("g", removed);
    }

    [Fact]
    public void The_done_stepper_reports_the_goal_and_shows_the_grade()
    {
        (string Id, int Delta)? done = null;
        var row = EngineeringGoalRow.From(new EngineeringGoal { Id = "g", BlueprintId = "thrusters_dirty", TargetGrade = 5, DoneGrade = 2 },
            Tracker(), EngineeringCatalog.Default, _ => { }, (_, _) => { }, _ => Task.CompletedTask, (id, d) => done = (id, d));

        Assert.Equal("done up to G2", row.Done);
        row.MoreDoneCommand.Execute(null);
        Assert.Equal(("g", 1), done);
        row.LessDoneCommand.Execute(null);
        Assert.Equal(("g", -1), done);
    }
}
