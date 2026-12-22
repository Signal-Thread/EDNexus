using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDNexus.Core.Engineering;
using EDNexus.Core.State;

namespace EDNexus.App.ViewModels;

/// <summary>
/// Every ship engineer on one line each: where the commander stands with them, and a search box that
/// answers "who can do this module (or blueprint) for me?" with each engineer's grade for it, unlocked
/// engineers first. Clicking a row opens its base, next step and full module list.
/// </summary>
public sealed partial class EngineersCardViewModel : CardViewModel
{
    private string _signature = "";

    // Rows are rebuilt on every change; remember which ones the commander opened.
    private readonly HashSet<string> _expanded = new(StringComparer.OrdinalIgnoreCase);

    public EngineersCardViewModel(DashboardContext context) : base(context, "engineers", "ENGINEERS", 452) { }

    /// <summary>Driven entirely by <c>EngineerProgress</c>; no sample source of its own.</summary>
    public override bool CanRandomize => false;

    [ObservableProperty] private string _summary = "—";
    [ObservableProperty] private bool _hideFinished = true;

    /// <summary>Free-text filter: a module, blueprint, engineer or system, optionally with "g5".</summary>
    [ObservableProperty] private string _query = "";

    /// <summary>A search is active; "Hide done" doesn't apply while it is.</summary>
    [ObservableProperty] private bool _isSearching;

    /// <summary>A search is active but nobody matches it.</summary>
    [ObservableProperty] private bool _noMatches;

    /// <summary>Engineers to show, most actionable first (or best match first while searching).</summary>
    public ObservableCollection<EngineerRow> Engineers { get; } = new();

    partial void OnHideFinishedChanged(bool value) => Render();
    partial void OnQueryChanged(string value) => Render();

    [RelayCommand]
    private void ToggleFinished() => HideFinished = !HideFinished;

    [RelayCommand]
    private void ClearQuery() => Query = "";

    /// <inheritdoc />
    protected override string BuildCollapsedSummary()
        => Summary == "—" ? "No engineers read yet" : Summary;

    public override void Update(CommanderState s) => Render();

    private void Render()
    {
        var standings = Context.Host.Engineering.Standings();
        var searching = !string.IsNullOrWhiteSpace(Query);
        IsSearching = searching;

        var matches = EngineerSearch.Find(standings, Query);
        // A search wants every engineer who can do the job, grade 5 ones most of all.
        var shown = searching || !HideFinished ? matches : matches.Where(m => !m.Standing.IsMaxed).ToList();

        var unlocked = standings.Count(x => x.IsUnlocked);
        var maxed = standings.Count(x => x.IsMaxed);
        Summary = searching
            ? $"{shown.Count} can help · {unlocked} of {standings.Count} unlocked"
            : $"{unlocked} of {standings.Count} unlocked · {maxed} at grade 5";
        NoMatches = searching && shown.Count == 0;

        var signature = HideFinished + "|" + Query + "|" + string.Join("|",
            shown.Select(m => $"{m.Standing.Engineer.Id}:{m.Standing.Status}:{m.Standing.Rank}:{m.Standing.RankProgress:0.##}"));
        if (signature == _signature) return;
        _signature = signature;

        Engineers.Clear();
        foreach (var m in shown)
            Engineers.Add(EngineerRow.From(m, _expanded.Contains(m.Standing.Engineer.Id), ToggleExpanded, CopyToClipboardAsync));
    }

    private void ToggleExpanded(string id)
    {
        if (!_expanded.Remove(id)) _expanded.Add(id);
    }

    public override void Reset()
    {
        _signature = "";
        Engineers.Clear();
    }
}

/// <summary>
/// One engineer row: name, system, a coloured status pill (with rank progress once unlocked), the
/// modules a search matched, and — when opened — base, next step and every module with its grade.
/// </summary>
public sealed partial class EngineerRow : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    private readonly Action<string> _onToggle;
    private readonly Func<string, Task> _copy;

    private EngineerRow(Action<string> onToggle, Func<string, Task> copy)
    {
        _onToggle = onToggle;
        _copy = copy;
    }

    public string Id { get; private init; } = "";
    public string Name { get; private init; } = "";
    public string System { get; private init; } = "";
    public string Base { get; private init; } = "";
    public string NextStep { get; private init; } = "";

    /// <summary>"G3 40%" once unlocked below grade 5; otherwise the status label.</summary>
    public string Status { get; private init; } = "";

    /// <summary>Unlocked (any rank): the pill reads as usable.</summary>
    public bool IsGood { get; private init; }

    /// <summary>Reachable only once another engineer is unlocked.</summary>
    public bool IsBlocked { get; private init; }

    public bool IsBarred { get; private init; }

    /// <summary>The modules a search matched, with grades ("Thrusters G5"). Empty when not searching.</summary>
    public string Matched { get; private init; } = "";

    /// <summary>Every module this engineer works on, highest grade first.</summary>
    public string Modules { get; private init; } = "";

    [ObservableProperty] private bool _isExpanded;

    [RelayCommand]
    private void Toggle()
    {
        IsExpanded = !IsExpanded;
        _onToggle(Id);
    }

    [RelayCommand]
    private Task CopySystem() => _copy(System);

    internal static EngineerRow From(EngineerMatch match, bool expanded, Action<string> onToggle, Func<string, Task> copy)
    {
        var s = match.Standing;
        var e = s.Engineer;
        var status = s.IsUnlocked && !s.IsMaxed && s.RankProgress > 0
            ? $"{s.StatusLabel} {s.RankProgress * 100:0}%"
            : s.StatusLabel;

        return new EngineerRow(onToggle, copy)
        {
            Id = e.Id,
            Name = e.Name,
            System = e.System,
            Base = e.Base,
            NextStep = s.NextStep,
            Status = status,
            IsGood = s.IsUnlocked,
            IsBlocked = s.BlockedBy is not null,
            IsBarred = s.Status == EngineerStatus.Barred,
            Matched = string.Join(" · ", match.Modules.Select(m => $"{m.Module} G{m.Grade}")),
            Modules = string.Join(" · ", e.Modules.OrderByDescending(m => m.Value).ThenBy(m => m.Key).Select(m => $"{m.Key} G{m.Value}")),
            IsExpanded = expanded,
        };
    }
}
