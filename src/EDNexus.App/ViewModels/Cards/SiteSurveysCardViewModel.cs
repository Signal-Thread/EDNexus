using System.Collections.ObjectModel;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDNexus.Core.SiteSurveys;
using EDNexus.Core.State;
using EDNexus.Core.Surface;
using Nexus.Core.Telemetry;
using Nexus.UI.Views;
using Strings = EDNexus.App.Resources.SiteSurveysStrings;

namespace EDNexus.App.ViewModels;

/// <summary>A file the commander picked, opened for reading or writing.</summary>
public sealed record PickedFile(string Name, Stream Stream);

/// <summary>
/// Site Surveys: the sites the commander has visited, a map of the points they marked at each, and export and
/// import of one survey as a file. All state lives in <see cref="SiteSurveyService"/>. The point rows are
/// rebuilt only when it changes; the commander moving only updates the map and the distances.
/// </summary>
public sealed partial class SiteSurveysCardViewModel : CardViewModel
{
    private SiteSurveyService? _service;   // the host's, re-read when a rebuild swaps it
    private int _seenVersion = -1;
    private SurfacePosition? _seenPosition;
    private SiteSurvey? _site;
    private bool _syncing;
    private (string SiteId, SitePoint Point, int Index)? _deleted;

    public SiteSurveysCardViewModel(DashboardContext context) : base(context, "site-surveys", Strings.Title, 452) { }

    /// <summary>Asks where to export to, given a suggested name; null when cancelled. Replaced in tests.</summary>
    public Func<string, Task<PickedFile?>> PickExport { get; set; } = PickExportFile;

    /// <summary>Asks which file to import; null when cancelled. Replaced in tests.</summary>
    public Func<Task<PickedFile?>> PickImport { get; set; } = PickImportFile;

    /// <summary>Asks a yes/no question. Replaced in tests.</summary>
    public Func<string, Task<bool>> Confirm { get; set; } =
        async message => MainWindow is { } window && await Dialogs.ConfirmAsync(window, message);

    /// <summary>The settlement approached last, if nothing is recorded there yet, then every survey, most recently visited first.</summary>
    public ObservableCollection<SiteChoice> Sites { get; } = new();

    /// <summary>The selected survey's points, numbered as on the map.</summary>
    public ObservableCollection<SitePointRow> Points { get; } = new();

    /// <summary>The point kinds the selected site offers.</summary>
    public ObservableCollection<SiteKindChoice> Kinds { get; } = new();

    [ObservableProperty] private SiteChoice? _selected;
    [ObservableProperty] private bool _hasSite;
    [ObservableProperty] private bool _hasPoints;

    /// <summary>Whether the site shown is a saved survey, not a settlement where nothing has been recorded.</summary>
    [ObservableProperty] private bool _isKept;

    /// <summary>What to do about the place approached last when the game did not say what it is; empty otherwise.</summary>
    [ObservableProperty] private string _offerHint = "";

    [ObservableProperty] private string _siteDetail = "";
    [ObservableProperty] private string _siteNote = "";
    [ObservableProperty] private SiteMap? _map;

    /// <summary>Whether the map has anything on it: a point, or the commander at the site.</summary>
    [ObservableProperty] private bool _showMap;

    [ObservableProperty] private SiteKindChoice? _newKind;
    [ObservableProperty] private string _newName = "";
    [ObservableProperty] private string _newNote = "";

    /// <summary>Whether a point can be recorded right now; <see cref="PositionText"/> says why not.</summary>
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(AddPointCommand))] private bool _canAddPoint;

    /// <summary>Where the commander is relative to the site, or why a point cannot be added.</summary>
    [ObservableProperty] private string _positionText = "";

    [ObservableProperty] private string _status = "";

    /// <summary>"Deleted {name}" while a deleted point can be put back, else empty.</summary>
    [ObservableProperty] private string _deletedText = "";
    [ObservableProperty] private string _saveWarning = "";

    partial void OnSelectedChanged(SiteChoice? value)
    {
        if (_syncing || value is null || _service is null) return;
        _service.SelectedId = value.Id;
        ForgetDeleted();
        Status = "";
        Refresh(Context.Host.State.Position);
    }

    partial void OnSiteNoteChanged(string value)
    {
        if (!_syncing && _site is { } site) _service?.SetNote(site.Id, value);
    }

    public override void Update(CommanderState s) => Refresh(s.Position);

    protected override string BuildCollapsedSummary()
        => _site is { } site ? Strings.Summary($"{site.Name} · {site.Body}", site.Points.Count) : Strings.SummaryNone;

    public override void Reset()
    {
        _seenVersion = -1;
        Status = "";
        ForgetDeleted();
    }

    private void Refresh(SurfacePosition? position)
    {
        var service = Context.Host.SiteSurveys;
        SaveWarning = service.IsSuppressed ? Strings.DevNotSaved : service.SaveFailed ? Strings.SaveFailed : "";

        var version = service.Version;
        var changed = !ReferenceEquals(service, _service) || version != _seenVersion;
        if (!changed && position == _seenPosition) return;
        _service = service;
        _seenVersion = version;
        _seenPosition = position;

        if (changed)
        {
            _syncing = true;
            try { ShowSites(service); }
            finally { _syncing = false; }
        }
        ShowPosition(position);
    }

    private void ShowSites(SiteSurveyService service)
    {
        var sites = service.Sites.OrderByDescending(s => s.LastVisited ?? DateTimeOffset.MinValue).ToList();
        OfferHint = service.Offer is { } offer ? Strings.OfferHint(offer.Name) : "";
        var draft = service.Draft;
        if (draft is not null) sites.Insert(0, draft);
        var choices = sites.Select(s => new SiteChoice(s.Id, $"{s.Name} · {s.Body}")).ToList();
        if (!choices.SequenceEqual(Sites))
        {
            Sites.Clear();
            foreach (var c in choices) Sites.Add(c);
        }

        var selectedId = service.SelectedId;
        var site = sites.FirstOrDefault(s => s.Id == selectedId) ?? sites.FirstOrDefault();
        Selected = Sites.FirstOrDefault(c => c.Id == site?.Id);
        var sameSite = site?.Id == _site?.Id;
        var samePoints = sameSite && ReferenceEquals(site?.Points, _site?.Points);
        _site = site;
        HasSite = site is not null;
        IsKept = site is not null && site.Id != draft?.Id;
        if (site is null)
        {
            Points.Clear();
            HasPoints = false;
            Map = null;
            ShowMap = false;
            return;
        }

        SiteDetail = string.Join(" · ", new[]
        {
            site.Kind == SiteKind.Settlement ? Strings.Settlement(site.Economy) : "",
            SurfaceCoordinates.Format(site.Latitude, site.Longitude),
            IsKept ? Strings.Visited(site.LastVisited) : Strings.NotKept,
        }.Where(t => t.Length > 0));
        SiteNote = site.Note;
        if (!sameSite || Kinds.Count == 0)
        {
            var previous = NewKind?.Kind;
            Kinds.Clear();
            foreach (var kind in SiteRules.PointKinds(site.Kind)) Kinds.Add(new SiteKindChoice(kind, Strings.Kind(kind)));
            NewKind = Kinds.FirstOrDefault(k => k.Kind == previous) ?? Kinds[0];
        }
        if (samePoints) return;

        Points.Clear();
        foreach (var (p, i) in site.Points.Select((p, i) => (p, i)))
            Points.Add(new SitePointRow(p, i + 1, () => DeletePoint(site.Id, p.Id)));
        HasPoints = Points.Count > 0;
    }

    private void ShowPosition(SurfacePosition? position)
    {
        if (_site is not { } site)
        {
            CanAddPoint = false;
            return;
        }

        Map = SiteMap.For(site, position);
        ShowMap = Map.Points.Count > 0 || Map.Commander is { Outside: false };
        var problem = SiteRules.Check(site, position);
        CanAddPoint = problem == SitePositionProblem.None;
        var distance = position?.DistanceTo(site.Latitude, site.Longitude);
        PositionText = problem != SitePositionProblem.None ? Strings.Problem(problem, site.Body, distance)
            : distance is double d ? Strings.Here(d, GreatCircle.InitialBearing(site.Latitude, site.Longitude, position!.Latitude, position.Longitude))
            : "";

        var here = problem is SitePositionProblem.NoPosition or SitePositionProblem.OtherBody ? null : position;
        foreach (var row in Points)
            row.Range = here?.DistanceTo(row.Point.Latitude, row.Point.Longitude) is double m
                ? $"{Strings.Distance(m)} · {Strings.Bearing(here.BearingTo(row.Point.Latitude, row.Point.Longitude))}"
                : "";
    }

    [RelayCommand(CanExecute = nameof(CanAddPoint))]
    private void AddPoint()
    {
        if (_service is not { } service || _site is not { } site || NewKind is not { } kind) return;
        var problem = service.AddPoint(site.Id, kind.Kind, NewName, NewNote);
        if (problem == SitePositionProblem.None)
        {
            ForgetDeleted();
            NewName = "";
            NewNote = "";
            Refresh(Context.Host.State.Position);
            Status = Strings.PointAdded(Points.Count);
        }
        else Status = Strings.Problem(problem, site.Body, Context.Host.State.Position?.DistanceTo(site.Latitude, site.Longitude));
    }

    private void DeletePoint(string siteId, string pointId)
    {
        if (Points.FirstOrDefault(r => r.Point.Id == pointId) is not { } row) return;
        if (_service?.RemovePoint(siteId, pointId) != true) return;
        _deleted = (siteId, row.Point, row.Number - 1);
        DeletedText = Strings.PointDeleted(row.Title);
        Status = "";
        Refresh(Context.Host.State.Position);
    }

    [RelayCommand]
    private void UndoDelete()
    {
        if (_deleted is { } d) _service?.RestorePoint(d.SiteId, d.Point, d.Index);
        ForgetDeleted();
        Refresh(Context.Host.State.Position);
    }

    private void ForgetDeleted()
    {
        _deleted = null;
        DeletedText = "";
    }

    [RelayCommand]
    private void StartOffered()
    {
        if (_service?.StartOffered() != true) return;
        Status = "";
        Refresh(Context.Host.State.Position);
    }

    [RelayCommand]
    private async Task DeleteSite()
    {
        if (_service is not { } service || _site is not { } site) return;
        if (!await Confirm(Strings.ConfirmDelete(site.Name, site.Points.Count))) return;
        service.Remove(site.Id);
        ForgetDeleted();
        Status = "";
        Refresh(Context.Host.State.Position);
    }

    [RelayCommand]
    private async Task Export()
    {
        if (_site is not { } site) return;
        try
        {
            if (await PickExport(FileName(site)) is not { } file) return;   // cancelled
            await using (file.Stream) await file.Stream.WriteAsync(SiteSurveyFile.Write(site));
            Status = Strings.Exported(file.Name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Failures.Report("Site surveys: export", ex);
            Status = Strings.ExportFailed(ex.Message);
        }
    }

    [RelayCommand]
    private async Task Import()
    {
        try
        {
            if (await PickImport() is not { } file) return;   // cancelled
            ForgetDeleted();
            var service = Context.Host.SiteSurveys;
            SiteImportResult result;
            await using (file.Stream) result = await service.ImportAsync(file.Stream);
            Refresh(Context.Host.State.Position);
            Status = Strings.ImportResult(result, service.Sites.FirstOrDefault(s => s.Id == result.SiteId)?.Name ?? "");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Failures.Report("Site surveys: import", ex);
            Status = Strings.ImportFailed(ex.Message);
        }
    }

    /// <summary>A file name from the site and body, with anything a file system might refuse replaced.</summary>
    private static string FileName(SiteSurvey site)
        => string.Concat($"{site.Name} {site.Body}".Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' ? c : '-')) + ".ednexus-site.json";

    private static Window? MainWindow => AppWindows.CardOwner;

    private static FilePickerFileType FileType => new("EDNexus site survey") { Patterns = ["*.json"] };

    private static async Task<PickedFile?> PickExportFile(string suggestedName)
    {
        if (MainWindow is not { } window) return null;
        var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Strings.Export, SuggestedFileName = suggestedName, DefaultExtension = "json", FileTypeChoices = [FileType],
        });
        return file is null ? null : new PickedFile(file.Name, await file.OpenWriteAsync());
    }

    private static async Task<PickedFile?> PickImportFile()
    {
        if (MainWindow is not { } window) return null;
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.Import, AllowMultiple = false, FileTypeFilter = [FileType],
        });
        return files.Count == 0 ? null : new PickedFile(files[0].Name, await files[0].OpenReadAsync());
    }
}

/// <summary>One survey in the picker.</summary>
public sealed record SiteChoice(string Id, string Text)
{
    /// <inheritdoc />
    public override string ToString() => Text;
}

/// <summary>One point kind in the add form.</summary>
public sealed record SiteKindChoice(SitePointKind Kind, string Text)
{
    /// <inheritdoc />
    public override string ToString() => Text;
}

/// <summary>One recorded point in the card's list.</summary>
public sealed partial class SitePointRow(SitePoint point, int number, Action delete) : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    /// <summary>The point.</summary>
    public SitePoint Point { get; } = point;

    /// <summary>Its number on the map.</summary>
    public int Number { get; } = number;

    /// <summary>The commander's name for it, or its kind when unnamed.</summary>
    public string Title => Point.Name.Length > 0 ? Point.Name : Strings.Kind(Point.Kind);

    /// <summary>The kind (when the title is a name) and the note.</summary>
    public string Detail => string.Join(" · ", new[] { Point.Name.Length > 0 ? Strings.Kind(Point.Kind) : "", Point.Note }.Where(t => t.Length > 0));

    /// <summary>True when it came from a file.</summary>
    public bool Imported => Point.Imported;

    /// <summary>Distance and bearing from the commander, or empty.</summary>
    [ObservableProperty] private string _range = "";

    [RelayCommand]
    private void Delete() => delete();
}
