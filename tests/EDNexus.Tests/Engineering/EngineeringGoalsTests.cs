using System;
using System.Collections.Generic;
using System.Linq;
using EDNexus.Core.Engineering;
using SignalThread.Elite.Journal;
using EDNexus.Core.Settings;
using EDNexus.Core.State;
using Xunit;

namespace EDNexus.Tests.Engineering;

public class EngineeringGoalsTests
{
    private static readonly DateTimeOffset Created = new(2026, 12, 2, 8, 0, 0, TimeSpan.Zero);

    private static EngineeringGoal Goal(string blueprint, int target = 5, int done = 0, int rolls = 1, string? module = null)
        => new() { Id = blueprint, BlueprintId = blueprint, TargetGrade = target, DoneGrade = done, RollsPerGrade = rolls, Module = module, CreatedAt = Created };

    private static int Needed(EngineeringPlan plan, string symbol) => plan.Materials.SingleOrDefault(m => m.Symbol == symbol)?.Needed ?? 0;

    // --- Costing ---

    [Fact]
    public void A_goal_costs_every_grade_from_the_next_one_up_to_the_target()
    {
        var plan = EngineeringGoals.Plan(new[] { Goal("thrusters_dirty", target: 5, rolls: 2) }, new CommanderState());
        var expected = EngineeringPlanner.Plan(
            Enumerable.Range(1, 5).Select(g => new PlannedRoll("thrusters_dirty", g, 2)), new CommanderState());

        Assert.Equal(expected.Materials.Select(m => (m.Symbol, m.Needed)), plan.Materials.Select(m => (m.Symbol, m.Needed)));
    }

    [Fact]
    public void Grades_already_done_are_not_costed_again()
    {
        var plan = EngineeringGoals.Plan(new[] { Goal("thrusters_dirty", target: 5, done: 3) }, new CommanderState());
        var expected = EngineeringPlanner.Plan(new[] { new PlannedRoll("thrusters_dirty", 4), new PlannedRoll("thrusters_dirty", 5) }, new CommanderState());

        Assert.Equal(expected.Materials.Select(m => (m.Symbol, m.Needed)), plan.Materials.Select(m => (m.Symbol, m.Needed)));
    }

    [Fact]
    public void Several_goals_combine_into_one_list()
    {
        var a = EngineeringGoals.Plan(new[] { Goal("thrusters_dirty") }, new CommanderState());
        var b = EngineeringGoals.Plan(new[] { Goal("fsd_increased_range") }, new CommanderState());
        var both = EngineeringGoals.Plan(new[] { Goal("thrusters_dirty"), Goal("fsd_increased_range") }, new CommanderState());

        foreach (var m in both.Materials)
            Assert.Equal(Needed(a, m.Symbol) + Needed(b, m.Symbol), m.Needed);
    }

    [Fact]
    public void The_plan_accounts_for_materials_already_held()
    {
        var state = new CommanderState();
        var plan = EngineeringGoals.Plan(new[] { Goal("fsd_increased_range", target: 1) }, state);
        var first = plan.Materials[0];
        state.Materials.Raw[first.Symbol] = 999;
        state.Materials.Manufactured[first.Symbol] = 999;
        state.Materials.Encoded[first.Symbol] = 999;

        var after = EngineeringGoals.Plan(new[] { Goal("fsd_increased_range", target: 1) }, state);
        Assert.True(after.Materials.Single(m => m.Symbol == first.Symbol).Satisfied);
    }

    // --- Which module, which engineers ---

    [Fact]
    public void A_specific_module_blueprint_needs_no_module_choice()
    {
        Assert.Equal("Thrusters", EngineeringGoals.ModuleOf(Goal("thrusters_dirty")));
        Assert.False(EngineeringGoals.NeedsModule(Goal("thrusters_dirty")));
    }

    [Fact]
    public void A_weapon_blueprint_needs_a_module_and_uses_it_for_engineers()
    {
        Assert.True(EngineeringGoals.NeedsModule(Goal("weapon_overcharged")));
        Assert.Null(EngineeringGoals.ModuleOf(Goal("weapon_overcharged")));

        var tracker = new EngineeringTracker(new JournalEventBus());
        var ids = EngineeringGoals.Engineers(Goal("weapon_overcharged", module: "Pulse Laser"), tracker)
            .Select(s => s.Engineer.Id).OrderBy(x => x);
        Assert.Equal(new[] { "brandon", "tarquin" }, ids);
    }

    [Fact]
    public void A_module_the_blueprint_does_not_apply_to_is_rejected()
        => Assert.Null(EngineeringGoals.ModuleOf(Goal("weapon_overcharged", module: "Rail Gun")));

    [Fact]
    public void Engineers_who_cannot_reach_the_target_grade_are_left_out()
    {
        var tracker = new EngineeringTracker(new JournalEventBus());
        var ids = EngineeringGoals.Engineers(Goal("fsd_increased_range", target: 5), tracker).Select(s => s.Engineer.Id).ToList();

        Assert.Contains("farseer", ids);
        Assert.DoesNotContain("palin", ids);         // Palin takes FSDs to grade 3 only
    }

    // --- Following crafts in the journal ---

    private static JournalEntry Craft(string blueprint, int level, double quality, DateTimeOffset at, string module = "int_engine_size5_class5")
    {
        var json = $$"""{ "timestamp":"{{at:yyyy-MM-ddTHH:mm:ssZ}}", "event":"EngineerCraft", "Slot":"MainEngines", "Module":"{{module}}", "BlueprintName":"{{blueprint}}", "Level":{{level}}, "Quality":{{quality.ToString(System.Globalization.CultureInfo.InvariantCulture)}}, "Engineer":"Professor Palin" }""";
        Assert.True(JournalEntry.TryParse(json, historical: false, out var e));
        return e;
    }

    [Fact]
    public void A_completed_grade_moves_the_goal_on()
    {
        var goals = EngineeringGoals.ApplyCraft(new[] { Goal("thrusters_dirty") }, Craft("Engine_Dirty", 3, 1.0, Created.AddMinutes(5)));
        Assert.Equal(3, Assert.Single(goals).DoneGrade);
    }

    [Fact]
    public void A_partial_grade_counts_the_one_below_it_as_done()
    {
        var goals = EngineeringGoals.ApplyCraft(new[] { Goal("thrusters_dirty") }, Craft("ENGINE_DIRTY", 3, 0.4, Created.AddMinutes(5)));
        Assert.Equal(2, Assert.Single(goals).DoneGrade);
    }

    [Fact]
    public void Reaching_the_target_grade_clears_the_goal()
        => Assert.Empty(EngineeringGoals.ApplyCraft(new[] { Goal("thrusters_dirty", target: 3) }, Craft("Engine_Dirty", 3, 0.2, Created.AddMinutes(5))));

    [Fact]
    public void Crafts_from_before_the_goal_was_added_are_ignored()
    {
        var goals = EngineeringGoals.ApplyCraft(new[] { Goal("thrusters_dirty") }, Craft("Engine_Dirty", 5, 1.0, Created.AddDays(-1)));
        Assert.Equal(0, Assert.Single(goals).DoneGrade);
    }

    [Fact]
    public void Crafts_of_another_blueprint_are_ignored()
    {
        var goals = EngineeringGoals.ApplyCraft(new[] { Goal("thrusters_dirty") }, Craft("Engine_Tuned", 5, 1.0, Created.AddMinutes(5)));
        Assert.Equal(0, Assert.Single(goals).DoneGrade);
    }

    [Fact]
    public void A_shared_blueprint_rolled_on_another_module_leaves_the_goal_alone()
    {
        var goal = Goal("weapon_overcharged", module: "Pulse Laser");
        var after = EngineeringGoals.ApplyCraft(new[] { goal }, Craft("Weapon_Overcharged", 5, 1.0, Created.AddMinutes(5), "hpt_beamlaser_fixed_medium"));
        Assert.Equal(0, Assert.Single(after).DoneGrade);

        // A burst laser is not a pulse laser, though its symbol starts the same way.
        after = EngineeringGoals.ApplyCraft(new[] { goal }, Craft("Weapon_Overcharged", 5, 1.0, Created.AddMinutes(5), "hpt_pulselaserburst_gimbal_small"));
        Assert.Single(after);
    }

    [Fact]
    public void A_roll_on_an_fsd_destabiliser_mine_launcher_leaves_a_mine_launcher_goal_alone()
    {
        var goal = Goal("weapon_highcapacity", module: "Mine Launcher");
        var after = EngineeringGoals.ApplyCraft(new[] { goal },
            Craft("Weapon_HighCapacity", 5, 1.0, Created.AddMinutes(5), "hpt_fsddestabiliserminelauncher_fixed_small"));
        Assert.Equal(0, Assert.Single(after).DoneGrade);
    }

    [Fact]
    public void A_shared_blueprint_rolled_on_the_goals_module_moves_it_on()
        => Assert.Empty(EngineeringGoals.ApplyCraft(new[] { Goal("weapon_overcharged", module: "Pulse Laser") },
            Craft("Weapon_Overcharged", 5, 1.0, Created.AddMinutes(5), "hpt_pulselaser_gimbal_medium")));

    [Theory]
    [InlineData("hpt_multicannon_fixed_small", "Multi-cannon")]
    [InlineData("hpt_cannon_gimbal_large", "Cannon")]
    [InlineData("hpt_slugshot_turret_medium", "Fragment Cannon")]
    [InlineData("hpt_dumbfiremissilerack_fixed_medium", "Missile Rack")]
    [InlineData("hpt_crimescanner_size0_class5", "Kill Warrant Scanner")]
    [InlineData("hpt_plasmapointdefence_turret_tiny", "Point Defence")]
    // 4.5's FSD destabiliser mine launcher shares the "minelauncher" fragment with the plain one.
    [InlineData("hpt_fsddestabiliserminelauncher_fixed_small", "FSD Destabiliser Mine Launcher")]
    [InlineData("Hpt_FsdDestabiliserMineLauncher_Fixed_Large", "FSD Destabiliser Mine Launcher")]
    [InlineData("hpt_minelauncher_fixed_small", "Mine Launcher")]
    [InlineData("int_engine_size5_class5", null)]
    public void Module_symbols_map_to_module_names(string symbol, string? expected)
        => Assert.Equal(expected, EngineeringGoals.ModuleFromSymbol(symbol));

    [Fact]
    public void Every_blueprint_has_a_journal_name()
        => Assert.All(EngineeringCatalog.Default.Blueprints, b => Assert.False(string.IsNullOrWhiteSpace(b.JournalName), b.Id));

    // --- Carrying over the old single pin ---

    [Fact]
    public void An_old_pinned_blueprint_becomes_the_first_goal()
    {
        var settings = new EngineeringSettings { PinnedBlueprintId = "fsd_increased_range", PinnedGrade = 4 };
        var goals = EngineeringGoals.Migrate(settings, Created);

        var goal = Assert.Single(goals);
        Assert.Equal("fsd_increased_range", goal.BlueprintId);
        Assert.Equal(4, goal.TargetGrade);
        Assert.Equal(3, goal.DoneGrade);        // the old pin costed its own grade only; keep that
        Assert.Equal(Created, goal.CreatedAt);
    }

    [Fact]
    public void Migration_clamps_the_grade_to_what_the_blueprint_has()
    {
        var settings = new EngineeringSettings { PinnedBlueprintId = "misc_chaffcapacity", PinnedGrade = 5 };
        Assert.Equal(1, Assert.Single(EngineeringGoals.Migrate(settings, Created)).TargetGrade);
    }

    [Fact]
    public void Settings_with_a_null_goals_list_do_not_throw()
    {
        var settings = new EngineeringSettings { Goals = null! };
        Assert.Empty(EngineeringGoals.Migrate(settings, Created));
    }

    [Fact]
    public void Existing_goals_are_left_alone_by_migration()
    {
        var settings = new EngineeringSettings { PinnedBlueprintId = "fsd_increased_range", Goals = new List<EngineeringGoal> { Goal("thrusters_dirty") } };
        Assert.Equal("thrusters_dirty", Assert.Single(EngineeringGoals.Migrate(settings, Created)).BlueprintId);
    }
}

public class EngineeringTrackerCraftTests
{
    [Fact]
    public void The_tracker_keeps_crafts_for_goals_to_catch_up_on()
    {
        var bus = new JournalEventBus();
        var tracker = new EngineeringTracker(bus);
        Assert.Equal(0, tracker.CraftCount);

        Assert.True(JournalEntry.TryParse("""{ "timestamp":"2026-12-02T09:00:00Z", "event":"EngineerCraft", "BlueprintName":"Engine_Dirty", "Level":2, "Quality":1 }""", false, out var e));
        bus.Publish(e);

        Assert.Equal(1, tracker.CraftCount);
        Assert.Equal("Engine_Dirty", Assert.Single(tracker.CraftsSince(0)).GetString("BlueprintName"));
        Assert.Empty(tracker.CraftsSince(1));
    }
}
