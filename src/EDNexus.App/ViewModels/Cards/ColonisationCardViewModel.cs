using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDNexus.App.Resources;
using EDNexus.Core.Colonisation;
using EDNexus.Core.Dev;
using EDNexus.Core.State;
using Nexus.Core.Telemetry;
using SignalThread.Elite.RavenColonial;

namespace EDNexus.App.ViewModels;

/// <summary>
/// Colonisation projects: pick one to see its progress and outstanding shopping list (and, when it is
/// registered on a shared tracker, what the whole squadron still owes), or pick "All projects" for one
/// combined list of everything still needed to finish every open build. A shared project can also be
/// adopted by pasting its Raven Colonial link or build id, without docking at its depot first.
/// </summary>
public sealed partial class ColonisationCardViewModel : CardViewModel
{
    private string _signature = "";
    private string _pickerSignature = "";
    private string _combinedSignature = "";
    private bool _syncing;

    // What the shared totals were fetched for ("m:<market id>" for a depot match, "b:<build id>" for an
    // adopted project), so a lookup runs once per project rather than per tick.
    private string _sharedKey = "";

    // The last shared answer for an adopted project with no local depot, which is all that view has to show.
    private string? _adoptedFor;
    private SharedProject? _adoptedShared;
    private string? _adoptedProblem;

    public ColonisationCardViewModel(DashboardContext context) : base(context, "colonisation", "COLONISATION", 920) { }

    [ObservableProperty] private bool _hasColonisation;
    [ObservableProperty] private string _colonisationTitle = "—";
    [ObservableProperty] private string _colonisationStatus = "—";
    [ObservableProperty] private string _colonisationSummary = "";
    [ObservableProperty] private double _colonisationProgress;

    // --- Shared project (Raven Colonial) ---

    /// <summary>True once a shared project has been matched to this depot (or loaded for an adopted one).</summary>
    [ObservableProperty] private bool _hasShared;

    [ObservableProperty] private bool _sharedBusy;

    /// <summary>Name the build carries on the shared tracker, plus who started it.</summary>
    [ObservableProperty] private string _sharedTitle = "";

    /// <summary>What the squadron still owes, which is what the local depot snapshot cannot say.</summary>
    [ObservableProperty] private string _sharedSummary = "";

    /// <summary>Who else is working the build, and where the figures came from.</summary>
    [ObservableProperty] private string _sharedContributors = "";

    public ObservableCollection<ShoppingLine> ShoppingList { get; } = new();

    // --- Adopting a shared project by id ---

    /// <summary>What the commander pasted: a Raven Colonial link or a bare build id.</summary>
    [ObservableProperty] private string _adoptInput = "";

    /// <summary>Why the last adopt did not work; empty when it did (or none was tried).</summary>
    [ObservableProperty] private string _adoptError = "";

    /// <summary>Confirmation of the last successful adopt.</summary>
    [ObservableProperty] private string _adoptInfo = "";

    [ObservableProperty] private bool _adoptBusy;

    /// <summary>True while an adopted project with no local depot is showing on its own.</summary>
    [ObservableProperty] private bool _isAdoptedOnly;

    /// <summary>True when the project showing is an adopted one that can be let go.</summary>
    [ObservableProperty] private bool _canUnadopt;

    /// <summary>Developer mode: offers a link the offline sample tracker knows.</summary>
    [ObservableProperty] private bool _devTools;

    // --- Project picker and combined view ---

    /// <summary>The picker's entries: "All projects" first, then each known project, newest first, then adopted ones.</summary>
    public ObservableCollection<ProjectChoice> Choices { get; } = new();

    [ObservableProperty] private ProjectChoice? _selectedChoice;

    /// <summary>When off (the default), finished and failed projects are hidden from the picker.</summary>
    [ObservableProperty] private bool _showCompleted;

    /// <summary>True while the combined all-projects list is showing instead of a single project.</summary>
    [ObservableProperty] private bool _showCombined;

    [ObservableProperty] private string _combinedSummary = "";

    /// <summary>True when the selected project can be dropped from the remembered list.</summary>
    [ObservableProperty] private bool _canForget;

    public ObservableCollection<CombinedLine> CombinedList { get; } = new();

    /// <summary>Inverse of <see cref="ShowCombined"/>, for the single-project block's visibility.</summary>
    public bool ShowSingle => !ShowCombined;

    partial void OnShowCombinedChanged(bool value) => OnPropertyChanged(nameof(ShowSingle));

    partial void OnShowCompletedChanged(bool value) => _pickerSignature = "";

    partial void OnAdoptInputChanged(string value)
    {
        // Typing again clears the last verdict, so a stale error never sits under a new link.
        AdoptError = "";
        AdoptInfo = "";
    }

    partial void OnSelectedChoiceChanged(ProjectChoice? value)
    {
        if (_syncing || value is null) return;
        var tracker = Context.Host.Colonisation;
        if (value.BuildId is { } buildId) tracker.SelectAdopted(buildId);
        else if (value.MarketId is long id) tracker.Select(id);
        else tracker.SetShowAll(true);
        _signature = "";
        _combinedSignature = "";
    }

    /// <summary>Inverse of <see cref="HasColonisation"/>, for the empty-state hint's visibility.</summary>
    public bool NoColonisation => !HasColonisation;

    partial void OnHasColonisationChanged(bool value) => OnPropertyChanged(nameof(NoColonisation));

    /// <inheritdoc />
    protected override string BuildCollapsedSummary()
        => !HasColonisation ? "No construction site seen yet"
            : ShowCombined ? CombinedSummary
            : JoinSummary(ColonisationTitle, ColonisationStatus, ColonisationSummary);

    public override void Update(CommanderState s)
    {
        DevTools = FeatureFlags.DeveloperTools && Context.DevEnabled;

        var tracker = Context.Host.Colonisation;
        var sites = tracker.Sites;
        var adopted = tracker.AdoptedProjects;
        var site = tracker.SelectedSite;
        var adoptedOnly = tracker.SelectedAdopted;
        if (site is null && adoptedOnly is null && (adopted.Count == 0 || !tracker.ShowAll))
        {
            if (HasColonisation)
            {
                HasColonisation = false;
                ShowCombined = false;
                IsAdoptedOnly = false;
                CanUnadopt = false;
                Choices.Clear();
                ShoppingList.Clear();
                CombinedList.Clear();
                _signature = _pickerSignature = _combinedSignature = "";
                _sharedKey = "";   // docking at the same depot again must look it up again
                ClearShared();
            }
            return;
        }

        HasColonisation = true;
        SyncPicker(tracker, sites, adopted, site, adoptedOnly);

        if (tracker.ShowAll)
        {
            ShowCombined = true;
            IsAdoptedOnly = false;
            CanUnadopt = false;
            UpdateCombined(sites);
            return;
        }
        ShowCombined = false;

        if (adoptedOnly is not null)
        {
            UpdateAdopted(s, adoptedOnly, sites);
            return;
        }
        IsAdoptedOnly = false;
        if (site is null) return;   // not reached: with no adopted project showing, a local one is

        // A depot the commander adopted is read by its id; any other is matched on the tracker by market.
        var linked = tracker.AdoptedForMarket(site.MarketId);
        CanUnadopt = linked is not null;

        // Docking at a different depot means different shared totals — look them up once, not per tick.
        // While a lookup for the previous depot is still in flight the new one has to wait: the key is
        // only claimed once its own lookup actually starts, so a later tick picks it up instead of the
        // new depot's shared load being dropped for good.
        var key = SharedKey(site.MarketId, linked?.BuildId);
        if (key != _sharedKey && !SharedBusy)
        {
            _sharedKey = key;
            ClearShared();
            LoadSharedAsync(site.StarSystem, site.MarketId, linked?.BuildId).Forget("Colonisation: shared project lookup");
        }

        ColonisationTitle = site.StarSystem is { Length: > 0 } sys && sys != site.DisplayName
            ? $"{site.DisplayName} · {sys}" : site.DisplayName;
        ColonisationProgress = Math.Clamp(site.Progress, 0, 1);
        ColonisationStatus = site.Complete ? "Complete"
            : site.Failed ? "Failed"
            : $"{site.Progress * 100:0.#}%";
        ColonisationSummary =
            $"{site.CompletedCount}/{site.Resources.Count} commodities · {site.TotalRemaining:N0} t remaining";

        CanForget = true;
        FillShoppingList(site.MarketId.ToString(CultureInfo.InvariantCulture) + "|" + site.Progress.ToString("0.####", CultureInfo.InvariantCulture),
            site.BuildShoppingList(s.Cargo, Context.Host.CarrierCargo.Stock));
    }

    /// <summary>
    /// An adopted project with no local depot: everything shown comes from the shared tracker, so the
    /// shopping list is what the squadron still owes, cross-referenced with the hold and the carrier.
    /// </summary>
    private void UpdateAdopted(CommanderState s, AdoptedProject project, IReadOnlyList<ColonisationSite> sites)
    {
        IsAdoptedOnly = true;
        CanForget = false;
        CanUnadopt = true;

        var key = SharedKey(0, project.BuildId);
        if (key != _sharedKey && !SharedBusy)
        {
            _sharedKey = key;
            ClearShared();
            if (_adoptedFor != project.BuildId)
            {
                _adoptedFor = project.BuildId;
                _adoptedShared = null;
                _adoptedProblem = null;
            }
            LoadSharedAsync(null, 0, project.BuildId).Forget("Colonisation: adopted project lookup");
        }

        var shared = _adoptedFor == project.BuildId ? _adoptedShared : null;
        ColonisationTitle = ColonisationCardStrings.AdoptedTitle(shared?.BuildName is { Length: > 0 } n ? n : project.DisplayName,
            shared?.SystemName is { Length: > 0 } sys ? sys : project.SystemName);

        if (shared is null)
        {
            ColonisationProgress = 0;
            ColonisationStatus = "—";
            ColonisationSummary = _adoptedFor == project.BuildId && _adoptedProblem is { } problem
                ? problem : ColonisationCardStrings.AdoptedLoading;
            FillShoppingList("adopted:" + project.BuildId + ":none", Array.Empty<ShoppingListItem>());
            return;
        }

        var delivered = Math.Max(0, shared.MaxNeed - shared.SumRemaining);
        var fraction = shared.Complete ? 1 : shared.MaxNeed > 0 ? Math.Clamp((double)delivered / shared.MaxNeed, 0, 1) : 0;
        ColonisationProgress = fraction;
        ColonisationStatus = shared.Complete ? ColonisationCardStrings.StatusComplete : ColonisationCardStrings.StatusPercent(fraction);

        var owed = shared.ToOwedSite(sites);
        ColonisationSummary = ColonisationCardStrings.AdoptedSummary(owed.Resources.Count, owed.TotalRemaining);
        FillShoppingList("adopted:" + project.BuildId, owed.BuildShoppingList(s.Cargo, Context.Host.CarrierCargo.Stock));
    }

    private void FillShoppingList(string prefix, IReadOnlyList<ShoppingListItem> list)
    {
        var signature = prefix + "|" + string.Join("|", list.Select(i => $"{i.Name}:{i.Remaining}:{i.InHold}:{i.OnCarrier}"));
        if (signature == _signature) return;
        _signature = signature;

        ShoppingList.Clear();
        foreach (var i in list)
        {
            var parts = new List<string>(2);
            if (i.InHold > 0) parts.Add($"{i.Carrying:N0} in hold");
            if (i.OnCarrier > 0) parts.Add($"{i.OnCarrier:N0} on carrier");
            var hold = parts.Count == 0 ? ""
                : (i.CoveredByStock ? "✓ " : "") + string.Join(" · ", parts);
            ShoppingList.Add(new ShoppingLine(
                i.Name, i.Remaining.ToString("N0"), i.StillNeeded.ToString("N0"), hold,
                i.InHold > 0 || i.OnCarrier > 0, i.Fraction));
        }
    }

    public override void Reset()
    {
        _signature = _pickerSignature = _combinedSignature = "";
        _sharedKey = "";
        _adoptedFor = null;
        _adoptedShared = null;
        _adoptedProblem = null;
        ShoppingList.Clear();
        CombinedList.Clear();
        Choices.Clear();
        ClearShared();
    }

    /// <summary>Drop the selected project from the remembered list (it returns if its depot is seen again).</summary>
    [RelayCommand]
    private void ForgetSelected()
    {
        var tracker = Context.Host.Colonisation;
        if (!tracker.ShowAll && tracker.SelectedSite is { } site) tracker.Forget(site.MarketId);
        _signature = _pickerSignature = "";
    }

    /// <summary>
    /// Adopt the Raven Colonial project the commander pasted (a link or a bare build id): parse it,
    /// confirm the tracker knows it, then remember and show it.
    /// </summary>
    [RelayCommand]
    private async Task Adopt()
    {
        AdoptError = "";
        AdoptInfo = "";
        if (AdoptBusy) return;

        if (!RavenBuildId.TryParse(AdoptInput, out var buildId))
        {
            AdoptError = ColonisationCardStrings.AdoptInvalid;
            return;
        }
        // Asking the tracker sends the id to a third party, so the Settings opt-out applies here too.
        if (!Context.SharedProjectLookupEnabled)
        {
            AdoptError = ColonisationCardStrings.AdoptLookupOff;
            return;
        }

        AdoptBusy = true;
        try
        {
            var lookup = Context.Host.SharedProjects;
            var result = await lookup.GetByIdAsync(buildId, CancellationToken.None);
            if (result.Error is { } error)
            {
                AdoptError = ColonisationCardStrings.AdoptFailed(error);
                return;
            }
            if (result.Project is not { } project)
            {
                AdoptError = ColonisationCardStrings.AdoptUnknown(buildId);
                return;
            }

            var adopted = AdoptedProject.From(project, buildId, DateTimeOffset.UtcNow);
            Context.Host.Colonisation.Adopt(adopted);

            // The answer is already in hand: show it rather than asking again on the next tick.
            _adoptedFor = buildId;
            _adoptedShared = project;
            _adoptedProblem = null;
            _sharedKey = SharedKey(0, buildId);
            ShowShared(project);
            _signature = _pickerSignature = "";

            // Assigning the input clears the message, so the confirmation is set after it.
            AdoptInput = "";
            AdoptInfo = ColonisationCardStrings.AdoptedOk(adopted.DisplayName);
        }
        catch (Exception ex)
        {
            Failures.Report("Colonisation: adopt project", ex);
            AdoptError = ColonisationCardStrings.AdoptFailed(ex.Message);
        }
        finally
        {
            AdoptBusy = false;
        }
    }

    /// <summary>Stop following the adopted project that is showing (a local depot for it stays).</summary>
    [RelayCommand]
    private void Unadopt()
    {
        var tracker = Context.Host.Colonisation;
        var target = tracker.SelectedAdopted
            ?? (tracker.SelectedSite is { } site ? tracker.AdoptedForMarket(site.MarketId) : null);
        if (target is null) return;

        tracker.Unadopt(target.BuildId);
        if (_adoptedFor == target.BuildId)
        {
            _adoptedFor = null;
            _adoptedShared = null;
            _adoptedProblem = null;
        }
        _sharedKey = "";
        _signature = _pickerSignature = "";
        AdoptInfo = "";
        ClearShared();
    }

    /// <summary>Developer mode: fill in a link the offline sample tracker resolves.</summary>
    [RelayCommand]
    private void UseSampleLink()
    {
        if (!FeatureFlags.DeveloperTools) return;
        var ids = SampleSharedProjectLookup.ExampleBuildIds;
        AdoptInput = RavenBuildId.ToLink(ids[Context.Rng.Next(ids.Count)]);
    }

    /// <summary>Rebuild the picker only when the set of projects or the selection changed.</summary>
    private void SyncPicker(
        ColonisationTracker tracker, IReadOnlyList<ColonisationSite> sites, IReadOnlyList<AdoptedProject> adopted,
        ColonisationSite? selected, AdoptedProject? selectedAdopted)
    {
        var visible = sites.Where(p => ShowCompleted || p.IsOpen || p.MarketId == selected?.MarketId).ToList();
        // An adopted project whose depot is tracked locally is that project; only the rest get their own entry.
        var local = sites.Select(p => p.MarketId).ToHashSet();
        var adoptedOnly = adopted.Where(a => a.MarketId is not long m || !local.Contains(m)).ToList();

        var selection = tracker.ShowAll ? "all"
            : selectedAdopted is not null ? "b:" + selectedAdopted.BuildId
            : selected?.MarketId.ToString(CultureInfo.InvariantCulture) ?? "";
        var signature = selection
            + "|" + ShowCompleted + "|" + string.Join("|", visible.Select(p => $"{p.MarketId}:{p.DisplayName}:{p.Progress:0.###}:{p.IsOpen}"))
            + "|" + string.Join("|", adoptedOnly.Select(a => $"{a.BuildId}:{a.DisplayName}:{a.SystemName}"));
        if (signature == _pickerSignature) return;
        _pickerSignature = signature;

        _syncing = true;
        try
        {
            Choices.Clear();
            Choices.Add(new ProjectChoice(null, $"All projects ({sites.Count(p => p.IsOpen)} open)"));
            foreach (var p in visible)
            {
                var state = p.Complete ? " — complete" : p.Failed ? " — failed" : !p.IsOpen ? " — supplied"
                    : $" — {p.Progress * 100:0}%";
                Choices.Add(new ProjectChoice(p.MarketId, p.DisplayName + state));
            }
            foreach (var a in adoptedOnly)
                Choices.Add(new ProjectChoice(null, ColonisationCardStrings.AdoptedChoice(a.DisplayName, a.SystemName), a.BuildId));

            SelectedChoice = tracker.ShowAll ? Choices[0]
                : selectedAdopted is not null ? Choices.FirstOrDefault(c => c.BuildId == selectedAdopted.BuildId)
                : Choices.FirstOrDefault(c => c.BuildId is null && c.MarketId == selected?.MarketId);
        }
        finally { _syncing = false; }
    }

    private void UpdateCombined(IReadOnlyList<ColonisationSite> sites)
    {
        ClearShared();
        _sharedKey = "";   // returning to a single project must look its shared totals up again
        CanForget = false;
        var open = sites.Count(p => p.IsOpen);
        var combined = ColonisationAggregator.Combine(sites);
        var remaining = combined.Sum(c => (long)c.Remaining);
        CombinedSummary = open == 0
            ? "No open projects — everything known is complete."
            : $"{open} open project{(open == 1 ? "" : "s")} · {combined.Count} commodities · {remaining:N0} t remaining";

        var signature = string.Join("|", combined.Select(c =>
            $"{c.Symbol}:{c.Remaining}:" + string.Join(",", c.Projects.Select(p => $"{p.MarketId}={p.Remaining}"))));
        if (signature == _combinedSignature) return;
        _combinedSignature = signature;

        CombinedList.Clear();
        foreach (var c in combined)
        {
            // One project owing it needs no breakdown line; several get "Name 120 · Name 40".
            var breakdown = c.Projects.Count <= 1 ? ""
                : string.Join(" · ", c.Projects.Select(p => $"{p.ProjectName} {p.Remaining:N0}"));
            CombinedList.Add(new CombinedLine(c.Name, c.Remaining.ToString("N0"), breakdown, c.Fraction));
        }
    }

    /// <summary>Re-read the shared totals — squadmates deliver while the commander is flying.</summary>
    [RelayCommand]
    private Task RefreshShared()
    {
        var tracker = Context.Host.Colonisation;
        if (tracker.SelectedAdopted is { } adopted)
        {
            _sharedKey = SharedKey(0, adopted.BuildId);   // a manual refresh claims the project too
            return LoadSharedAsync(null, 0, adopted.BuildId);
        }

        var site = tracker.SelectedSite;
        if (site is null) return Task.CompletedTask;
        var linked = tracker.AdoptedForMarket(site.MarketId);
        _sharedKey = SharedKey(site.MarketId, linked?.BuildId);
        return LoadSharedAsync(site.StarSystem, site.MarketId, linked?.BuildId);
    }

    private static string SharedKey(long marketId, string? buildId)
        => buildId is not null ? "b:" + buildId : "m:" + marketId.ToString(CultureInfo.InvariantCulture);

    /// <summary>The key of whatever the card is showing on its own now, or null for the combined list / nothing.</summary>
    private string? CurrentSharedKey()
    {
        var tracker = Context.Host.Colonisation;
        if (tracker.ShowAll) return null;
        if (tracker.SelectedAdopted is { } adopted) return SharedKey(0, adopted.BuildId);
        if (tracker.SelectedSite is not { } site) return null;
        return SharedKey(site.MarketId, tracker.AdoptedForMarket(site.MarketId)?.BuildId);
    }

    private void ClearShared()
    {
        HasShared = false;
        SharedTitle = "";
        SharedSummary = "";
        SharedContributors = "";
    }

    private void ShowShared(SharedProject shared)
    {
        SharedTitle = ColonisationCardStrings.SharedTitle(shared.BuildName, shared.Architect);
        var delivered = Math.Max(0, shared.MaxNeed - shared.SumRemaining);
        SharedSummary = shared.Complete
            ? ColonisationCardStrings.SharedComplete
            : ColonisationCardStrings.SharedSquadron(shared.SumRemaining, delivered, shared.MaxNeed);
        SharedContributors = ColonisationCardStrings.SharedContributors(shared.Contributors, shared.SourceName);
        HasShared = true;
    }

    /// <summary>
    /// Pull the squadron-wide totals: by id for an adopted project, else by matching this depot. Most
    /// builds are solo and never registered, so finding nothing for a depot is the ordinary outcome and
    /// simply leaves the shared block hidden; for an adopted project it is worth saying.
    /// </summary>
    private async Task LoadSharedAsync(string? systemName, long marketId, string? buildId)
    {
        // Sends the depot's system name and market id (or the adopted id) to a third party, so it is opt-out in Settings.
        if (!Context.SharedProjectLookupEnabled)
        {
            ClearShared();
            if (buildId is not null) RecordAdopted(buildId, null, ColonisationCardStrings.AdoptedLookupOff);
            return;
        }
        if (SharedBusy) return;
        if (buildId is null && (string.IsNullOrWhiteSpace(systemName) || marketId <= 0)) return;

        var key = SharedKey(marketId, buildId);
        SharedBusy = true;
        try
        {
            var lookup = Context.Host.SharedProjects;
            SharedProject? shared;
            string? error = null;
            if (buildId is not null)
            {
                var result = await lookup.GetByIdAsync(buildId, CancellationToken.None);
                shared = result.Project;
                error = result.Error;
            }
            else
            {
                shared = await lookup.GetForDepotAsync(systemName!, marketId, CancellationToken.None);
            }

            // Undocked, docked somewhere else, or picked another project while the lookup was in flight:
            // these totals belong to something the card is no longer showing.
            if (CurrentSharedKey() != key) return;

            if (buildId is not null)
            {
                RecordAdopted(buildId, shared,
                    error is not null ? ColonisationCardStrings.AdoptedUnavailable(error)
                    : shared is null ? ColonisationCardStrings.AdoptedGone : null);
                if (shared is not null) KeepAdoptedLabelCurrent(buildId, shared);
            }
            if (shared is null) return;
            ShowShared(shared);
        }
        catch (Exception ex)
        {
            // The local depot snapshot is authoritative for this commander's own deliveries, so a
            // shared lookup that fails simply leaves the extra block off the card.
            Failures.Report("Colonisation: shared project lookup", ex);
            ClearShared();
            if (buildId is not null) RecordAdopted(buildId, null, ColonisationCardStrings.AdoptedUnavailable(ex.Message));
        }
        finally
        {
            SharedBusy = false;
        }
    }

    private void RecordAdopted(string buildId, SharedProject? shared, string? problem)
    {
        // A failed refresh keeps the last good figures; "gone" and "lookup off" replace them.
        if (_adoptedFor == buildId && shared is null && _adoptedShared is not null && problem is not null
            && problem != ColonisationCardStrings.AdoptedGone && problem != ColonisationCardStrings.AdoptedLookupOff)
            return;
        _adoptedFor = buildId;
        _adoptedShared = shared;
        _adoptedProblem = problem;
        _signature = "";
    }

    /// <summary>
    /// The tracker is the source of truth for a project's name and depot: when they change (a depot is
    /// linked later, say), update the remembered entry so the picker and depot matching follow.
    /// </summary>
    private void KeepAdoptedLabelCurrent(string buildId, SharedProject shared)
    {
        var tracker = Context.Host.Colonisation;
        var known = tracker.AdoptedProjects.FirstOrDefault(a => a.BuildId == buildId);
        if (known is null) return;
        var fresh = AdoptedProject.From(shared, buildId, known.Adopted);
        if (fresh.BuildName == known.BuildName && fresh.SystemName == known.SystemName && fresh.MarketId == known.MarketId) return;
        // Re-adopting also re-selects it, which is right: it is the project on screen.
        tracker.Adopt(fresh);
        _pickerSignature = "";
    }
}

/// <summary>
/// A picker entry: one local project (<see cref="MarketId"/>), one adopted shared project with no local
/// depot (<see cref="BuildId"/>), or the combined list when both are null.
/// </summary>
public sealed record ProjectChoice(long? MarketId, string Label, string? BuildId = null)
{
    public override string ToString() => Label;
}

/// <param name="Breakdown">Per-project shares ("Born's Pride 120 · New Horizon 40"), empty when one project owes it.</param>
public sealed record CombinedLine(string Name, string Remaining, string Breakdown, double Fraction)
{
    public bool HasBreakdown => Breakdown.Length > 0;
}

/// <param name="HoldNote">"✓ 648 in hold" / "648 in hold" / "" — highlights what's already aboard.</param>
/// <param name="Fraction">Delivery progress for this commodity (0..1), for the per-row bar.</param>
public sealed record ShoppingLine(
    string Name, string Remaining, string ToBuy, string HoldNote, bool Carrying, double Fraction);
