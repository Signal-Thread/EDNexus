using EDNexus.Core.Journal;
using EDNexus.Core.Settings;
using EDNexus.Core.State;

namespace EDNexus.Core.Engineering;

/// <summary>
/// The engineering goals list as a to-do list: each goal is a blueprint taken to a grade on a module,
/// costed from the next grade not yet done up to the target, all goals combined into one material list
/// against the commander's inventory. Goals move on, and drop off, as <c>EngineerCraft</c> reports the
/// rolls. Pure functions over the catalog and state; the Engineering card owns and saves the list.
/// </summary>
public static class EngineeringGoals
{
    /// <summary>Every remaining roll of every goal, costed together against what is held.</summary>
    public static EngineeringPlan Plan(IEnumerable<EngineeringGoal> goals, CommanderState state, EngineeringCatalog? catalog = null)
        => EngineeringPlanner.Plan(goals.SelectMany(Queue), state, catalog);

    /// <summary>The rolls still to make for one goal: each grade after the last done one, up to the target.</summary>
    public static IEnumerable<PlannedRoll> Queue(EngineeringGoal goal)
    {
        var rolls = Math.Max(1, goal.RollsPerGrade);
        for (var grade = Math.Max(0, goal.DoneGrade) + 1; grade <= goal.TargetGrade; grade++)
            yield return new PlannedRoll(goal.BlueprintId, grade, rolls);
    }

    /// <summary>
    /// The module the goal is for: the blueprint's own module, or the one the commander picked when the
    /// blueprint goes on several. Null when a pick is needed and missing or not one the blueprint fits.
    /// </summary>
    public static string? ModuleOf(EngineeringGoal goal, EngineeringCatalog? catalog = null)
    {
        var blueprint = (catalog ?? EngineeringCatalog.Default).Blueprint(goal.BlueprintId);
        if (blueprint is null) return null;
        if (blueprint.Modules.Count == 1) return blueprint.Modules[0];
        return blueprint.Modules.FirstOrDefault(m => string.Equals(m, goal.Module, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>True when the blueprint goes on several modules, so the goal has to say which.</summary>
    public static bool NeedsModule(EngineeringGoal goal, EngineeringCatalog? catalog = null)
        => (catalog ?? EngineeringCatalog.Default).Blueprint(goal.BlueprintId)?.Modules.Count > 1;

    /// <summary>
    /// Engineers who take the goal's module to its target grade, with the commander's standing:
    /// unlocked first, then highest reputation rank.
    /// </summary>
    public static IReadOnlyList<EngineerStanding> Engineers(EngineeringGoal goal, EngineeringTracker tracker)
    {
        if (ModuleOf(goal, tracker.Catalog) is not { } module) return Array.Empty<EngineerStanding>();

        return tracker.Catalog.EngineersFor(module, goal.TargetGrade)
            .Select(tracker.Standing)
            .OrderByDescending(s => s.IsUnlocked)
            .ThenByDescending(s => s.Rank)
            .ThenBy(s => s.Engineer.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Moves goals on for one <c>EngineerCraft</c>: a completed grade (quality 1) counts as done, a
    /// partial one counts the grade below it, and reaching the target grade clears the goal. Only
    /// crafts after the goal was added count, so replaying old journals never ticks off a new goal.
    /// </summary>
    public static IReadOnlyList<EngineeringGoal> ApplyCraft(
        IReadOnlyList<EngineeringGoal> goals, JournalEntry craft, EngineeringCatalog? catalog = null)
    {
        var name = craft.GetString("BlueprintName");
        if (string.IsNullOrEmpty(name) || craft.GetInt64("Level") is not { } level) return goals;
        var quality = craft.GetDouble("Quality") ?? 0;
        var done = quality >= 1 ? (int)level : (int)level - 1;

        var cat = catalog ?? EngineeringCatalog.Default;
        var result = new List<EngineeringGoal>(goals.Count);
        foreach (var goal in goals)
        {
            var matches = craft.Timestamp > goal.CreatedAt
                          && string.Equals(cat.Blueprint(goal.BlueprintId)?.JournalName, name, StringComparison.OrdinalIgnoreCase);
            if (!matches) { result.Add(goal); continue; }
            if (level >= goal.TargetGrade) continue;

            result.Add(new EngineeringGoal
            {
                Id = goal.Id,
                BlueprintId = goal.BlueprintId,
                Module = goal.Module,
                TargetGrade = goal.TargetGrade,
                DoneGrade = Math.Max(goal.DoneGrade, done),
                RollsPerGrade = goal.RollsPerGrade,
                CreatedAt = goal.CreatedAt,
            });
        }
        return result;
    }

    /// <summary>
    /// The goals list to use: the saved one, or — for settings from before goals existed — the old
    /// single pinned blueprint as the first goal.
    /// </summary>
    public static IReadOnlyList<EngineeringGoal> Migrate(EngineeringSettings settings, DateTimeOffset now)
    {
        if (settings.Goals.Count > 0 || string.IsNullOrWhiteSpace(settings.PinnedBlueprintId)) return settings.Goals;

        return new[]
        {
            new EngineeringGoal
            {
                Id = Guid.NewGuid().ToString("N"),
                BlueprintId = settings.PinnedBlueprintId,
                TargetGrade = settings.PinnedGrade is >= 1 and <= 5 ? settings.PinnedGrade : 5,
                CreatedAt = now,
            },
        };
    }
}
