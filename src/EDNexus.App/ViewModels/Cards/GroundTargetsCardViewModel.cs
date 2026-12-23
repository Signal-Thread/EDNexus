using System.Collections.ObjectModel;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDNexus.Core.Dev;
using EDNexus.Core.Overlay.Widgets;
using EDNexus.Core.State;
using EDNexus.Core.Surface;
using Text = EDNexus.App.ViewModels.GroundTargetsText;

namespace EDNexus.App.ViewModels;

/// <summary>
/// Ground Targets: named coordinates on a body, with live distance and bearing to each one on the body the
/// commander is on, and a readout for the tracked one. All state lives in <see cref="GroundTargetTracker"/>.
/// </summary>
public sealed partial class GroundTargetsCardViewModel : CardViewModel
{
    private GroundTargetTracker? _tracker;   // the host's, re-read when a rebuild swaps it
    private int _seenVersion = -1;
    private string? _seenPlace;
    private string? _editingId;

    public GroundTargetsCardViewModel(DashboardContext context) : base(context, "ground-targets", Text.Title, 452) { }

    /// <summary>The targets: those on the current body first, then the rest by body.</summary>
    public ObservableCollection<GroundTargetRow> Rows { get; } = new();

    [ObservableProperty] private bool _hasTargets;
    [ObservableProperty] private bool _saveFailed;

    /// <summary>"Deleted {name}" while that can be undone, else empty.</summary>
    [ObservableProperty] private string _deletedText = "";

    // ---- the tracked target's readout ----

    [ObservableProperty] private bool _hasActive;
    [ObservableProperty] private string _activeName = "";
    [ObservableProperty] private string _activeDistance = "";
    [ObservableProperty] private string _activeDetail = "";
    [ObservableProperty] private bool _isReached;

    // ---- the add/edit form ----

    [ObservableProperty] private bool _isFormOpen;
    [ObservableProperty] private string _formCoordinates = "";
    [ObservableProperty] private string _formName = "";
    [ObservableProperty] private string _formBody = "";
    [ObservableProperty] private string _formError = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MarkHereCommand))]
    private bool _canMark;

    public override void Update(CommanderState s)
    {
        var tracker = Context.Host.GroundTargets;
        if (Context.DevEnabled) GroundTargetsSampleSource.Seed(tracker, s.Position);
        CanMark = s.Position?.BodyName is { Length: > 0 };
        SaveFailed = tracker.SaveFailed;

        // Rebuild the rows only when a target or the body changed; a tick in between just moves the ranges.
        var version = tracker.Version;
        var place = s.StarSystem + "|" + s.Position?.BodyName;
        if (!ReferenceEquals(tracker, _tracker) || version != _seenVersion || place != _seenPlace)
        {
            _tracker = tracker;
            _seenVersion = version;
            _seenPlace = place;
            var active = tracker.Active;
            Rows.Clear();
            foreach (var t in tracker.Targets
                         .OrderByDescending(t => t.IsOn(s.StarSystem, s.Position?.BodyName))
                         .ThenBy(t => t.Body, StringComparer.OrdinalIgnoreCase))
                Rows.Add(new GroundTargetRow(this, t, isActive: t.Id == active?.Id));
            HasTargets = Rows.Count > 0;
            DeletedText = tracker.LastRemoved is { } gone ? string.Format(CultureInfo.CurrentCulture, Text.DeletedFormat, gone.Name) : "";
        }

        foreach (var row in Rows) row.Show(tracker.Fix(row.Target));
        ShowActive(tracker, Rows.FirstOrDefault(r => r.IsActive)?.Target);
    }

    private void ShowActive(GroundTargetTracker tracker, GroundTarget? target)
    {
        HasActive = target is not null;
        if (target is null) return;
        ActiveName = target.Name;
        if (tracker.Fix(target) is not { } fix)
        {
            IsReached = false;
            ActiveDistance = "";
            ActiveDetail = string.Format(CultureInfo.CurrentCulture, Text.OnBodyFormat, target.Body);
            return;
        }

        IsReached = fix.DistanceMeters <= tracker.ArrivalRadius;
        ActiveDistance = fix.DistanceMeters is double d ? CompassStrip.FormatDistance(d) : "";
        var detail = string.Format(CultureInfo.CurrentCulture, Text.BearingFormat, CompassStrip.FormatHeading(fix.Bearing));
        if (fix.RelativeBearing is double turn) detail += " · " + TurnText(turn);
        if (fix.DistanceMeters is null) detail += " · " + Text.NoRadius;
        ActiveDetail = detail;
    }

    protected override string BuildCollapsedSummary()
    {
        if (HasActive) return JoinSummary(ActiveName, IsReached ? Text.Reached : null, ActiveDistance, ActiveDetail);
        return HasTargets ? string.Format(CultureInfo.CurrentCulture, Text.SummaryFormat, Rows.Count) : Text.SummaryNone;
    }

    /// <summary>Which way to turn: "12° to the right", "straight ahead" or "behind you".</summary>
    internal static string TurnText(double relativeBearing) => Math.Abs(relativeBearing) switch
    {
        < 2.5 => Text.Ahead,
        > 177.5 => Text.Behind,
        var degrees => string.Format(CultureInfo.CurrentCulture, relativeBearing < 0 ? Text.LeftFormat : Text.RightFormat, degrees),
    };

    public override void Reset()
    {
        _tracker = null;
        _seenVersion = -1;
        Rows.Clear();
        CloseForm();
    }

    [RelayCommand(CanExecute = nameof(CanMark))]
    private void MarkHere()
    {
        Context.Host.GroundTargets.MarkCurrentPosition();
        Update(Context.Host.State);
    }

    [RelayCommand]
    private void OpenAdd()
    {
        var s = Context.Host.State;
        OpenForm(null, "", "", s.Position?.BodyName ?? s.Body ?? "");
    }

    internal void OpenEdit(GroundTarget t)
        => OpenForm(t.Id, string.Create(CultureInfo.InvariantCulture, $"{t.Latitude:0.######}, {t.Longitude:0.######}"), t.Name, t.Body);

    private void OpenForm(string? id, string coordinates, string name, string body)
    {
        _editingId = id;
        FormCoordinates = coordinates;
        FormName = name;
        FormBody = body;
        FormError = "";
        IsFormOpen = true;
    }

    [RelayCommand]
    private void CloseForm()
    {
        IsFormOpen = false;
        _editingId = null;
    }

    [RelayCommand]
    private void SaveForm()
    {
        if (!SurfaceCoordinates.TryParsePair(FormCoordinates, out var lat, out var lon))
        {
            FormError = Text.BadCoordinates;
            return;
        }
        if (string.IsNullOrWhiteSpace(FormBody))
        {
            FormError = Text.NeedBody;
            return;
        }

        var tracker = Context.Host.GroundTargets;
        // An edited target deleted meanwhile is simply added again.
        if (_editingId is null || !tracker.Edit(_editingId, FormName, lat, lon, FormBody))
            tracker.Add(FormName, lat, lon, FormBody);
        CloseForm();
        Update(Context.Host.State);
    }

    internal void Track(GroundTarget target, bool on)
    {
        Context.Host.GroundTargets.Track(on ? target.Id : null);
        Update(Context.Host.State);
    }

    internal void Remove(GroundTarget target)
    {
        if (_editingId == target.Id) CloseForm();
        Context.Host.GroundTargets.Remove(target.Id);
        Update(Context.Host.State);
    }

    [RelayCommand]
    private void UndoDelete()
    {
        Context.Host.GroundTargets.UndoRemove();
        Update(Context.Host.State);
    }

    internal static Task CopyAsync(GroundTarget t)
        => CopyToClipboardAsync(string.Create(CultureInfo.InvariantCulture, $"{t.Latitude:0.######}, {t.Longitude:0.######}"));
}

/// <summary>One target in the list.</summary>
public sealed partial class GroundTargetRow : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    private readonly GroundTargetsCardViewModel _owner;

    internal GroundTargetRow(GroundTargetsCardViewModel owner, GroundTarget target, bool isActive)
    {
        _owner = owner;
        Target = target;
        IsActive = isActive;
    }

    /// <summary>The target shown.</summary>
    public GroundTarget Target { get; }

    /// <summary>Whether this is the tracked one.</summary>
    public bool IsActive { get; }

    public string Name => Target.Name;
    public string Glyph => IsActive ? "◉" : "○";
    public string TrackTip => IsActive ? GroundTargetsText.TrackedTip : GroundTargetsText.TrackTip;

    /// <summary>The coordinates, and the body when the commander is not on it.</summary>
    [ObservableProperty] private string _where = "";

    /// <summary>"1.2 km · 045°", or blank off the body.</summary>
    [ObservableProperty] private string _range = "";

    internal void Show(GroundTargetFix? fix)
    {
        var at = SurfaceCoordinates.Format(Target.Latitude, Target.Longitude);
        Where = fix is null ? $"{Target.Body} · {at}" : at;
        var bearing = fix is null ? "" : CompassStrip.FormatHeading(fix.Bearing) + "°";
        Range = fix?.DistanceMeters is double d ? $"{CompassStrip.FormatDistance(d)} · {bearing}" : bearing;
    }

    [RelayCommand] private void Track() { if (!IsActive) _owner.Track(Target, true); }
    [RelayCommand] private void StopTracking() => _owner.Track(Target, false);
    [RelayCommand] private void Edit() => _owner.OpenEdit(Target);
    [RelayCommand] private Task Copy() => GroundTargetsCardViewModel.CopyAsync(Target);
    [RelayCommand] private void Delete() => _owner.Remove(Target);
}
