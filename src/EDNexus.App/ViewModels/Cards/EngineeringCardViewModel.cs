using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDNexus.Core.Engineering;
using EDNexus.Core.Settings;
using EDNexus.Core.State;

namespace EDNexus.App.ViewModels;

/// <summary>
/// Engineering card. Ship side: a to-do list of engineering goals — "this blueprint to this grade on
/// this module" — each showing the engineer to visit, all of them combined into one material list
/// against what is held (and fed to the Shopping list). Goals move on, and drop off, as the journal
/// reports the rolls. On-foot side (the <see cref="OnFootMode"/> toggle): one pinned suit or weapon
/// grade upgrade.
/// </summary>
public sealed partial class EngineeringCardViewModel : CardViewModel
{
    private readonly EngineeringCatalog _catalog = EngineeringCatalog.Default;
    private readonly Func<DateTimeOffset> _now;
    private List<EngineeringGoal> _goals;
    private int _craftsSeen;
    private string _signature = "";

    public EngineeringCardViewModel(DashboardContext context, Func<DateTimeOffset>? now = null)
        : base(context, "engineering", "ENGINEERING", 452)
    {
        _now = now ?? (() => DateTimeOffset.UtcNow);
        foreach (var b in _catalog.Blueprints.OrderBy(b => b.Module).ThenBy(b => b.Name))
            Blueprints.Add(new BlueprintOption(b.Id, $"{b.Module} — {b.Name}", b.MaxGrade));

        var pin = context.GetEngineeringPin();
        var hadGoals = pin.Goals is { Count: > 0 };
        _goals = EngineeringGoals.Migrate(pin, _now()).ToList();
        // Save a carried-over pin once, so it keeps its id and start time across launches.
        if (!hadGoals && _goals.Count > 0) Context.SaveEngineeringGoals(_goals.ToList());
        _onFootMode = pin.OnFootMode;

        InitializeOnFoot(pin);
    }

    /// <summary>No dev-mode sample source of its own; held counts come from the Materials sampler.</summary>
    public override bool CanRandomize => false;

    [ObservableProperty] private bool _onFootMode;

    [RelayCommand]
    private void ToggleOnFootMode()
    {
        OnFootMode = !OnFootMode;
        Context.SaveEngineeringOnFootMode(OnFootMode);
    }

    // --- Adding a goal ---

    /// <summary>Every blueprint as "Module — Blueprint", for the type-to-filter picker.</summary>
    public ObservableCollection<BlueprintOption> Blueprints { get; } = new();
    public int[] GradeChoices { get; } = { 1, 2, 3, 4, 5 };

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddGoalCommand))]
    private BlueprintOption? _selectedBlueprint;

    [ObservableProperty] private int _selectedGrade = 5;

    /// <summary>The modules the selected blueprint fits, when it fits more than one (weapons, scanners, utilities).</summary>
    public ObservableCollection<string> ModuleChoices { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddGoalCommand))]
    private string? _selectedModule;

    /// <summary>The selected blueprint goes on several modules, so one has to be picked.</summary>
    [ObservableProperty] private bool _needsModule;

    partial void OnSelectedBlueprintChanged(BlueprintOption? value)
    {
        // Keep the requested grade within the blueprint's range.
        if (value is not null && SelectedGrade > value.MaxGrade) SelectedGrade = value.MaxGrade;

        ModuleChoices.Clear();
        var modules = value is null ? Array.Empty<string>() : _catalog.Blueprint(value.Id)?.Modules ?? Array.Empty<string>();
        NeedsModule = modules.Count > 1;
        if (NeedsModule)
            foreach (var m in modules) ModuleChoices.Add(m);
        SelectedModule = null;
    }

    private bool CanAddGoal() => SelectedBlueprint is not null && (!NeedsModule || SelectedModule is not null);

    [RelayCommand(CanExecute = nameof(CanAddGoal))]
    private void AddGoal()
    {
        if (SelectedBlueprint is not { } option) return;
        _goals.Add(new EngineeringGoal
        {
            Id = Guid.NewGuid().ToString("N"),
            BlueprintId = option.Id,
            Module = NeedsModule ? SelectedModule : null,
            TargetGrade = Math.Clamp(SelectedGrade, 1, option.MaxGrade),
            CreatedAt = _now(),
        });
        SaveGoals();
        SelectedBlueprint = null;
    }

    // --- The goals list and its combined materials ---

    public ObservableCollection<EngineeringGoalRow> Goals { get; } = new();
    public ObservableCollection<MaterialRow> Materials { get; } = new();

    [ObservableProperty] private bool _hasGoals;
    [ObservableProperty] private string _materialsSummary = "";

    /// <summary>Inverse of <see cref="HasGoals"/>, for the empty-state hint.</summary>
    public bool NoGoals => !HasGoals;

    partial void OnHasGoalsChanged(bool value) => OnPropertyChanged(nameof(NoGoals));

    /// <inheritdoc />
    protected override string BuildCollapsedSummary()
        => OnFootMode
            ? OnFootHasPin ? JoinSummary(OnFootPinnedTitle, OnFootMaterialsSummary) : "No suit or weapon pinned"
            : _goals.Count == 0 ? "No engineering goals"
            : JoinSummary(_goals.Count == 1 ? "1 goal" : $"{_goals.Count} goals", MaterialsSummary);

    public override void Update(CommanderState s)
    {
        UpdateOnFoot(s);

        var tracker = Context.Host.Engineering;
        CatchUpOnCrafts(tracker);

        var plan = EngineeringGoals.Plan(_goals, s, _catalog);
        var signature = string.Join(";", _goals.Select(g => $"{g.Id}:{g.DoneGrade}:{g.TargetGrade}:{g.RollsPerGrade}"))
            + "|" + string.Join(",", tracker.UnlockedRanks.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value}"))
            + "|" + string.Join(",", plan.Materials.Select(m => $"{m.Symbol}:{m.Needed}:{m.Held}"));
        if (signature == _signature) return;
        _signature = signature;

        HasGoals = _goals.Count > 0;
        Goals.Clear();
        foreach (var goal in _goals)
            Goals.Add(EngineeringGoalRow.From(goal, tracker, _catalog, RemoveGoal, ChangeRolls, CopyToClipboardAsync, ChangeDone));

        Materials.Clear();
        foreach (var m in plan.Materials)
            Materials.Add(new MaterialRow(
                m.Name,
                CategoryTag(m.Category),
                $"{m.Held:N0} / {m.Needed:N0}",
                m.Shortfall > 0 ? $"need {m.Shortfall:N0}" : "",
                m.Satisfied,
                m.Fraction,
                TradeHint(m, s),
                m.Source));

        var short_ = plan.Materials.Count(m => !m.Satisfied);
        MaterialsSummary = !HasGoals ? ""
            : plan.Ready ? $"All {plan.Materials.Count} materials aboard for every goal — ready to roll"
            : $"{short_} of {plan.Materials.Count} materials short ({plan.TotalShortfall:N0} units to find)";
    }

    /// <summary>Moves goals on for any rolls the journal has reported since the last refresh.</summary>
    private void CatchUpOnCrafts(EngineeringTracker tracker)
    {
        if (tracker.CraftCount < _craftsSeen) _craftsSeen = 0;   // the host was rebuilt
        var crafts = tracker.CraftsSince(_craftsSeen);
        _craftsSeen = tracker.CraftCount;
        if (crafts.Count == 0 || _goals.Count == 0) return;

        IReadOnlyList<EngineeringGoal> goals = _goals;
        foreach (var craft in crafts) goals = EngineeringGoals.ApplyCraft(goals, craft, _catalog);

        var changed = goals.Count != _goals.Count
                      || goals.Zip(_goals).Any(p => p.First.DoneGrade != p.Second.DoneGrade);
        if (!changed) return;
        _goals = goals.ToList();
        SaveGoals();
    }

    private void RemoveGoal(string id)
    {
        if (_goals.RemoveAll(g => g.Id == id) > 0) SaveGoals();
    }

    private void ChangeRolls(string id, int delta)
    {
        var goal = _goals.FirstOrDefault(g => g.Id == id);
        if (goal is null) return;
        goal.RollsPerGrade = Math.Clamp(goal.RollsPerGrade + delta, 1, 20);
        SaveGoals();
    }

    /// <summary>Marks grades already on the module, so only the rest are costed.</summary>
    private void ChangeDone(string id, int delta)
    {
        var goal = _goals.FirstOrDefault(g => g.Id == id);
        if (goal is null) return;
        goal.DoneGrade = Math.Clamp(goal.DoneGrade + delta, 0, Math.Max(0, goal.TargetGrade - 1));
        SaveGoals();
    }

    private void SaveGoals()
    {
        Context.SaveEngineeringGoals(_goals.ToList());
        _signature = "";   // recost on the next tick
    }

    /// <summary>
    /// The cheapest trader swap that would cover a shortfall, phrased as one line. Empty when the
    /// material is covered or nothing in the hold trades into it.
    /// </summary>
    private static string TradeHint(MaterialRequirement m, CommanderState s)
    {
        var best = EngineeringPlanner.TradeOptions(m, s, limit: 1);
        return best.Count == 0 ? "" : $"or trade {best[0].Cost:N0} × {best[0].Source.Name}";
    }

    public override void Reset()
    {
        _signature = "";
        _craftsSeen = 0;
        Goals.Clear();
        Materials.Clear();
        ResetOnFoot();
    }

    private static string CategoryTag(string category) => category.ToLowerInvariant() switch
    {
        "raw" => "RAW",
        "manufactured" => "MANU",
        "encoded" => "ENC",
        _ => "?",
    };
}

/// <summary>A pickable blueprint in the picker combo. <see cref="MaxGrade"/> clamps the grade selector.</summary>
public sealed record BlueprintOption(string Id, string Label, int MaxGrade);

/// <param name="CategoryTag">RAW / MANU / ENC badge.</param>
/// <param name="Held">"held / needed" across every goal.</param>
/// <param name="Short">"need N" when the hold does not cover it, otherwise empty.</param>
/// <param name="Satisfied">The hold already covers this material.</param>
/// <param name="Fraction">Progress towards the requirement, for the row bar.</param>
/// <param name="TradeHint">Cheapest material-trader swap to cover the shortfall, or empty.</param>
/// <param name="Source">Where to farm it — shown as the row tooltip.</param>
public sealed record MaterialRow(
    string Name, string CategoryTag, string Held, string Short, bool Satisfied,
    double Fraction, string TradeHint, string Source);

/// <summary>
/// One goal on the Engineering card: what it is, which grades are left, rolls per grade, and the best
/// engineer for it (unlocked first) with where to find them.
/// </summary>
public sealed partial class EngineeringGoalRow
{
    private readonly Action<string> _remove;
    private readonly Action<string, int> _changeRolls;
    private readonly Func<string, Task> _copy;
    private readonly Action<string, int> _changeDone;

    private EngineeringGoalRow(Action<string> remove, Action<string, int> changeRolls, Func<string, Task> copy, Action<string, int> changeDone)
    {
        _remove = remove;
        _changeRolls = changeRolls;
        _copy = copy;
        _changeDone = changeDone;
    }

    public string Id { get; private init; } = "";

    /// <summary>"Thrusters — Dirty Drive Tuning".</summary>
    public string Title { get; private init; } = "";

    /// <summary>"G1 → G5", or "G5" when only the last grade is left.</summary>
    public string Grades { get; private init; } = "";

    /// <summary>"done up to G2" — grades already on the module; "none done yet" at 0.</summary>
    public string Done { get; private init; } = "";

    /// <summary>"1 roll per grade" / "3 rolls per grade".</summary>
    public string Rolls { get; private init; } = "";

    /// <summary>"Professor Palin · Arque", or why there is none.</summary>
    public string Engineer { get; private init; } = "";

    /// <summary>"G3" / "LOCKED" — the commander's standing with that engineer.</summary>
    public string EngineerStatus { get; private init; } = "";

    public bool EngineerUnlocked { get; private init; }

    /// <summary>Everyone else who can do it, for the tooltip.</summary>
    public string OtherEngineers { get; private init; } = "";

    /// <summary>Tooltip on the engineer line, which copies the engineer's system when clicked.</summary>
    public string EngineerTip => string.IsNullOrEmpty(OtherEngineers)
        ? "Click to copy the engineer's system"
        : $"Click to copy the engineer's system. {OtherEngineers}";

    /// <summary>How to unlock the engineer when locked, for the tooltip.</summary>
    public string NextStep { get; private init; } = "";

    public string System { get; private init; } = "";

    [RelayCommand] private void Remove() => _remove(Id);
    [RelayCommand] private void MoreRolls() => _changeRolls(Id, +1);
    [RelayCommand] private void FewerRolls() => _changeRolls(Id, -1);
    [RelayCommand] private void MoreDone() => _changeDone(Id, +1);
    [RelayCommand] private void LessDone() => _changeDone(Id, -1);
    [RelayCommand] private Task CopySystem() => System.Length > 0 ? _copy(System) : Task.CompletedTask;

    internal static EngineeringGoalRow From(
        EngineeringGoal goal, EngineeringTracker tracker, EngineeringCatalog catalog,
        Action<string> remove, Action<string, int> changeRolls, Func<string, Task> copy,
        Action<string, int>? changeDone = null)
    {
        var blueprint = catalog.Blueprint(goal.BlueprintId);
        var module = EngineeringGoals.ModuleOf(goal, catalog) ?? goal.Module ?? blueprint?.Module ?? "?";
        var from = Math.Max(0, goal.DoneGrade) + 1;
        var engineers = EngineeringGoals.Engineers(goal, tracker);
        var best = engineers.FirstOrDefault();
        var rolls = Math.Max(1, goal.RollsPerGrade);

        return new EngineeringGoalRow(remove, changeRolls, copy, changeDone ?? ((_, _) => { }))
        {
            Done = goal.DoneGrade > 0 ? $"done up to G{goal.DoneGrade}" : "none done yet",
            Id = goal.Id,
            Title = $"{module} — {blueprint?.Name ?? goal.BlueprintId}",
            Grades = from >= goal.TargetGrade ? $"G{goal.TargetGrade}" : $"G{from} → G{goal.TargetGrade}",
            Rolls = rolls == 1 ? "1 roll per grade" : $"{rolls} rolls per grade",
            Engineer = best is null ? $"No engineer takes {module} to G{goal.TargetGrade}" : $"{best.Engineer.Name} · {best.Engineer.System}",
            EngineerStatus = best is null ? "" : best.IsUnlocked ? best.StatusLabel : "LOCKED",
            EngineerUnlocked = best?.IsUnlocked ?? false,
            NextStep = best is { IsUnlocked: false } ? best.NextStep : "",
            OtherEngineers = engineers.Count > 1
                ? "Also: " + string.Join(", ", engineers.Skip(1).Select(e => $"{e.Engineer.Name} ({e.Engineer.System})"))
                : "",
            System = best?.Engineer.System ?? "",
        };
    }
}
