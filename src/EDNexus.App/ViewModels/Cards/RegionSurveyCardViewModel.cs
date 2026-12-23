using System.Collections.ObjectModel;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDNexus.Core.State;
using EDNexus.Core.Survey;
using Strings = EDNexus.App.Resources.RegionSurveyStrings;

namespace EDNexus.App.ViewModels;

/// <summary>
/// Region Survey: define a sphere (centre + radius) or a boxel, list its systems through the shared Spansh
/// client, then follow progress as the commander jumps and scans, with the nearest unfinished system
/// suggested next. All state lives in <see cref="RegionSurveyService"/>; the card only reads it, and only
/// when its version changes, so a survey of thousands of systems costs nothing per tick.
/// </summary>
public sealed partial class RegionSurveyCardViewModel : CardViewModel
{
    /// <summary>How many unfinished systems the card lists; the rest are counted, not shown.</summary>
    public const int ListedSystems = 25;

    private RegionSurveyService? _service;   // the host's, re-read when a rebuild swaps it
    private int _seenVersion = -1;
    private CancellationTokenSource? _createCts;
    private bool _syncingSelection;

    public RegionSurveyCardViewModel(DashboardContext context) : base(context, "survey", Strings.Title, 452) { }

    // ---- create form ----

    [ObservableProperty] private bool _modeSphere = true;
    [ObservableProperty] private bool _modeBoxel;
    [ObservableProperty] private string _centre = "";
    [ObservableProperty] private string _radius = "20";
    [ObservableProperty] private string _boxel = "";
    [ObservableProperty] private bool _scanGoal;
    [ObservableProperty] private string _label = "";
    [ObservableProperty] private bool _busy;
    [ObservableProperty] private string _status = "";

    /// <summary>The boxel the field currently names, e.g. "d-boxel, 80 ly cube", or empty.</summary>
    [ObservableProperty] private string _boxelHint = "";

    partial void OnModeSphereChanged(bool value) { if (value) ModeBoxel = false; }
    partial void OnModeBoxelChanged(bool value) { if (value) ModeSphere = false; }
    partial void OnBoxelChanged(string value)
        => BoxelHint = BoxelName.TryParseBoxel(value, out var b) ? Strings.BoxelSize(b.Id, b.EdgeLy) : "";

    // ---- surveys ----

    /// <summary>Every survey, for the picker.</summary>
    public ObservableCollection<SurveyChoice> Surveys { get; } = new();

    [ObservableProperty] private SurveyChoice? _selected;
    [ObservableProperty] private bool _hasSurvey;
    [ObservableProperty] private string _regionText = "";
    [ObservableProperty] private string _progressText = "";
    [ObservableProperty] private double _progressFraction;
    [ObservableProperty] private string _totalText = "";
    [ObservableProperty] private string _visitedText = "";
    [ObservableProperty] private string _scannedText = "";
    [ObservableProperty] private string _remainingText = "";
    [ObservableProperty] private bool _hasNext;
    [ObservableProperty] private string _nextName = "";
    [ObservableProperty] private string _nextDetail = "";
    [ObservableProperty] private bool _isComplete;
    [ObservableProperty] private string _footnote = "";
    [ObservableProperty] private bool _surveyScanGoal;

    /// <summary>The nearest unfinished systems (at most <see cref="ListedSystems"/>).</summary>
    public ObservableCollection<SurveySystemLine> Remaining { get; } = new();

    [ObservableProperty] private string _remainingHeader = "";

    /// <summary>True when the route plotter can be handed the next system.</summary>
    public bool CanPlot => Context.PlotRouteTo is not null;

    partial void OnSelectedChanged(SurveyChoice? value)
    {
        if (_syncingSelection || value is null || _service is null) return;
        _service.SelectedId = value.Id;
        Refresh(force: true);
    }

    partial void OnSurveyScanGoalChanged(bool value)
    {
        if (_syncingSelection || Selected is null || _service is null) return;
        _service.SetGoal(Selected.Id, value ? SurveyGoal.Scan : SurveyGoal.Visit);
    }

    // ---- text the view binds to ----

    public string Intro => Strings.Intro;
    public string Empty => Strings.Empty;

    public override bool CanRandomize => true;

    /// <inheritdoc />
    protected override string BuildCollapsedSummary()
        => HasSurvey ? JoinSummary(ProgressText, HasNext ? NextName : null, RegionText) : "No survey defined yet";

    public override void Update(CommanderState s)
    {
        if (Centre.Length == 0 && s.StarSystem is { Length: > 0 } sys) Centre = sys;
        Refresh(force: false);
    }

    public override void Reset()
    {
        _seenVersion = -1;
        Remaining.Clear();
        Surveys.Clear();
        Status = "";
    }

    /// <summary>Re-read the service when it (or its version) changed since the last tick.</summary>
    private void Refresh(bool force)
    {
        var service = Context.Host.Surveys;
        if (!ReferenceEquals(service, _service))
        {
            _service = service;
            force = true;
        }
        var version = service.Version;
        if (!force && version == _seenVersion) return;
        _seenVersion = version;

        var all = service.Surveys;
        var selectedId = service.SelectedId;
        _syncingSelection = true;
        try
        {
            Surveys.Clear();
            foreach (var x in all) Surveys.Add(new SurveyChoice(x.Id, Describe(x)));
            Selected = Surveys.FirstOrDefault(c => c.Id == selectedId) ?? Surveys.LastOrDefault();
            var current = all.FirstOrDefault(x => x.Id == Selected?.Id);
            SurveyScanGoal = current?.Goal == SurveyGoal.Scan;
            Show(service, current);
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    private void Show(RegionSurveyService service, RegionSurveySummary? s)
    {
        HasSurvey = s is not null;
        Remaining.Clear();
        if (s is null)
        {
            HasNext = false;
            return;
        }

        RegionText = RegionDescription(s);
        TotalText = Strings.Count(s.Total);
        VisitedText = Strings.Count(s.Visited);
        ScannedText = Strings.Count(s.Scanned);
        RemainingText = Strings.Count(s.Remaining);
        var done = s.Total - s.Remaining;
        ProgressFraction = s.Total > 0 ? (double)done / s.Total : 0;
        ProgressText = Strings.Progress(done, s.Total, s.Goal == SurveyGoal.Scan);
        IsComplete = s.IsComplete;

        HasNext = s.Next is not null;
        NextName = s.Next?.Name ?? "";
        NextDetail = s.Next is { } n ? TargetDetail(n, s.DistancesFromCentre) : "";

        foreach (var t in service.Remaining(s.Id, ListedSystems))
            Remaining.Add(new SurveySystemLine(t.Name, Strings.LightYears(t.DistanceLy), t.BodyCount is { } b ? Strings.Bodies(b) : "", t.Visited is not null));
        RemainingHeader = s.Remaining > Remaining.Count
            ? Strings.NearestOf(Remaining.Count, s.Remaining)
            : Strings.RemainingHeader;

        Footnote = Strings.Source(s.Source, s.Truncated);
    }

    private static string Describe(RegionSurveySummary s)
    {
        var region = RegionDescription(s);
        return s.Label.Length > 0 ? $"{s.Label} · {region}" : region;
    }

    private static string RegionDescription(RegionSurveySummary s)
        => s.Region.Kind == SurveyRegionKind.Sphere
            ? Strings.Sphere(s.Region.Centre, s.Region.RadiusLy)
            : s.Region.Boxel is { } b ? Strings.BoxelSize(b.Id, b.EdgeLy) : s.Region.Centre;

    private static string TargetDetail(SurveyTarget t, bool fromCentre)
    {
        var distance = fromCentre ? Strings.FromCentre(t.DistanceLy) : Strings.LightYears(t.DistanceLy);
        return t.BodyCount is { } b ? $"{distance} · {Strings.Bodies(b)}" : distance;
    }

    // ---- commands ----

    [RelayCommand]
    private void UseCurrentBoxel()
    {
        var system = Context.Host.State.StarSystem;
        if (BoxelName.TryParseSystem(system, out var b))
        {
            Boxel = b.Id;
            Status = "";
        }
        else Status = Strings.NotProcedural(system ?? "");
    }

    [RelayCommand]
    private async Task Create()
    {
        var service = Context.Host.Surveys;
        SurveyRegion? region;
        if (ModeBoxel)
        {
            if (!BoxelName.TryParseBoxel(Boxel, out var b))
            {
                Status = Strings.NeedBoxel;
                return;
            }
            region = SurveyRegion.ForBoxel(b);
        }
        else
        {
            if (Centre.Trim().Length == 0)
            {
                Status = Strings.NeedCentre;
                return;
            }
            if (!double.TryParse(Radius, NumberStyles.Float, CultureInfo.CurrentCulture, out var r) &&
                !double.TryParse(Radius, NumberStyles.Float, CultureInfo.InvariantCulture, out r) ||
                SurveyRegion.Sphere(Centre, r) is not { } sphere)
            {
                Status = Strings.NeedRadius(SurveyRegion.MaxRadiusLy);
                return;
            }
            region = sphere;
        }

        _createCts?.Cancel();
        var cts = _createCts = new CancellationTokenSource();
        Busy = true;
        Status = Strings.Listing(service.SourceName);
        try
        {
            // The listing is network-bound and the service never touches the UI thread, so this await
            // keeps the window responsive however many pages a large region takes.
            var result = await service.CreateAsync(region, ScanGoal ? SurveyGoal.Scan : SurveyGoal.Visit, Label, cts.Token);
            if (cts.IsCancellationRequested) return;
            Status = result.Error switch
            {
                SurveyCreateError.None => Strings.Created(result.Survey!.Total),
                SurveyCreateError.NoSource => Strings.NoSource,
                SurveyCreateError.NoSystems => Strings.NoSystems,
                _ => Strings.Failed(result.Detail ?? ""),
            };
            if (result.IsOk) Label = "";
            Refresh(force: true);
        }
        catch (OperationCanceledException)
        {
            Status = Strings.Cancelled;
        }
        finally
        {
            if (ReferenceEquals(_createCts, cts))
            {
                Busy = false;
                _createCts = null;
            }
            cts.Dispose();
        }
    }

    [RelayCommand]
    private void CancelCreate() => _createCts?.Cancel();

    [RelayCommand]
    private void RemoveSurvey()
    {
        if (Selected is { } s && _service?.Remove(s.Id) == true)
        {
            Status = Strings.Removed;
            Refresh(force: true);
        }
    }

    [RelayCommand]
    private async Task CopyNext()
    {
        if (NextName.Length == 0) return;
        await CopyToClipboardAsync(NextName);
        Status = Strings.Copied(NextName);
    }

    [RelayCommand]
    private async Task CopySystem(string? system)
    {
        if (string.IsNullOrEmpty(system)) return;
        await CopyToClipboardAsync(system);
        Status = Strings.Copied(system);
    }

    /// <summary>Hand the next system to the Route plotter as its destination, from the current system.</summary>
    [RelayCommand]
    private void PlotNext()
    {
        if (NextName.Length == 0 || Context.PlotRouteTo is not { } plot) return;
        plot(Context.Host.State.StarSystem ?? "", NextName);
        Status = Strings.SentToRoute(NextName);
    }
}

/// <summary>One survey in the picker.</summary>
public sealed record SurveyChoice(string Id, string Text)
{
    /// <inheritdoc />
    public override string ToString() => Text;
}

/// <summary>One unfinished system in the card's list.</summary>
/// <param name="Name">System name.</param>
/// <param name="Distance">Formatted distance from the commander.</param>
/// <param name="Bodies">Formatted body count, or empty.</param>
/// <param name="Visited">True when visited but not yet scanned (scan goal).</param>
public sealed record SurveySystemLine(string Name, string Distance, string Bodies, bool Visited);
