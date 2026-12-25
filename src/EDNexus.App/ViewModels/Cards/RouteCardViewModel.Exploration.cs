using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDNexus.App.Resources;
using EDNexus.Core.Dev;
using EDNexus.Core.Routes;
using EDNexus.Core.Settings;
using EDNexus.Core.Ship;
using Nexus.Core.Telemetry;

namespace EDNexus.App.ViewModels;

// The Route card's exploration side: the Road to Riches, exobiology and tourist modes (they plot through the
// same IRoutePlotter, cache, stepper and hop list as the other modes) and the nearest-body finder.
public sealed partial class RouteCardViewModel
{
    /// <summary>The jump-range field's starting text; while it still holds this (or the last ship figure) it follows the ship.</summary>
    private const string DefaultJumpRange = "50";

    private string _autoFrom = "";
    private string _autoRange = DefaultJumpRange;

    private SampleBodyFinder? _sampleBodies;
    private IBodyFinder BodyFinder => Context.DevEnabled ? _sampleBodies ??= new SampleBodyFinder(Context.Rng) : Context.Host.BodyFinder;

    [ObservableProperty] private bool _modeRiches;
    [ObservableProperty] private bool _modeExobio;
    [ObservableProperty] private bool _modeTourist;

    partial void OnModeRichesChanged(bool value) => RefreshMode();
    partial void OnModeExobioChanged(bool value) => RefreshMode();
    partial void OnModeTouristChanged(bool value) => RefreshMode();

    /// <summary>The destination field is hidden for a tourist route, which lists its targets instead.</summary>
    [ObservableProperty] private bool _showTo = true;

    /// <summary>"TO", or "TO (OPTIONAL)" for the survey modes.</summary>
    [ObservableProperty] private string _toLabel = "TO";

    [ObservableProperty] private bool _showTargets;
    [ObservableProperty] private bool _showSurveyOptions;
    [ObservableProperty] private bool _showMappingOption;

    /// <summary>A tourist route's targets, one system per line.</summary>
    [ObservableProperty] private string _routeTargets = "";

    [ObservableProperty] private string _surveyRadius = "25";
    [ObservableProperty] private string _surveyMaxSystems = "25";
    [ObservableProperty] private string _surveyMinValue = "100000";
    [ObservableProperty] private bool _surveyLoop;
    [ObservableProperty] private bool _surveyUseMapping = true;
    [ObservableProperty] private bool _surveyAvoidThargoids = true;

    // --- Nearest-body finder ---

    /// <summary>The body types the finder offers, labelled for the UI.</summary>
    public IReadOnlyList<BodyKindOption> BodyKinds { get; } =
        System.Enum.GetValues<BodySearchKind>().Select(k => new BodyKindOption(k, RouteCardStrings.Kind(k))).ToList();

    [ObservableProperty] private BodyKindOption? _selectedBodyKind;
    [ObservableProperty] private bool _bodyLandableOnly;
    [ObservableProperty] private bool _bodyBusy;
    [ObservableProperty] private string _bodyStatus = "";
    [ObservableProperty] private bool _hasBodyHits;

    public ObservableCollection<BodyHitLine> BodyHits { get; } = new();

    private void RefreshExplorationMode(RouteMode mode)
    {
        ShowTo = mode != RouteMode.Tourist;
        ToLabel = mode.IsSurvey() ? RouteCardStrings.ToOptional : "TO";
        ShowTargets = mode == RouteMode.Tourist;
        ShowSurveyOptions = mode.IsSurvey();
        ShowMappingOption = mode == RouteMode.RoadToRiches;
    }

    /// <summary>Keep the jump-range field on the ship's laden range until the commander types their own figure.</summary>
    private void FollowShipRange(ShipFsdProfile? fsd, double cargoTons)
    {
        var range = LadenRange(fsd, cargoTons);
        if (range <= 0) return;
        var text = range.ToString("0.0", CultureInfo.InvariantCulture);
        if (RouteJumpRange.Trim().Length == 0 || RouteJumpRange == _autoRange) RouteJumpRange = text;
        _autoRange = text;
    }

    /// <summary>The range for a plot (see <see cref="ShipFsdProfile.PlanningRange"/>); 0 without a ship.</summary>
    internal static double LadenRange(ShipFsdProfile? f, double cargoTons) => f?.PlanningRange(cargoTons) ?? 0;

    /// <summary>Build a Road to Riches, exobiology or tourist request from the fields, or say what to fix.</summary>
    private bool TryBuildExplorationRequest(RouteMode mode, string from, string to, bool hasRange, double range,
        out RoutePlotRequest request, out string error)
    {
        request = null!;
        error = "";
        if (!hasRange)
        {
            error = RouteCardStrings.NeedJumpRange;
            return false;
        }

        if (mode == RouteMode.Tourist)
        {
            var targets = ParseTargets(RouteTargets);
            if (targets.Count == 0)
            {
                error = RouteCardStrings.NeedTargets;
                return false;
            }
            // The router takes the names comma-joined, so a comma inside one would split it in two.
            if (targets.FirstOrDefault(t => t.Contains(',')) is { } bad)
            {
                error = RouteCardStrings.TargetComma(bad);
                return false;
            }
            request = new RoutePlotRequest(from, "", range, Mode: mode) { Targets = targets };
            return true;
        }

        if (!TryParseCount(SurveyRadius, out var radius) || radius <= 0
            || !TryParseCount(SurveyMaxSystems, out var maxSystems) || maxSystems <= 0
            || !TryParseCount(SurveyMinValue, out var minValue))
        {
            error = RouteCardStrings.NeedSurveyNumbers;
            return false;
        }

        request = new RoutePlotRequest(from, to, range, Mode: mode)
        {
            Survey = new SurveyRouteOptions(radius, maxSystems, minValue, SurveyLoop, SurveyUseMapping, SurveyAvoidThargoids),
        };
        return true;
    }

    /// <summary>A whole number from 0 to <see cref="int.MaxValue"/>, with or without group separators.</summary>
    private static bool TryParseCount(string text, out int value)
    {
        value = 0;
        if (!TradeCardViewModel.TryParseWhole(text ?? "", out var n) || n < 0 || n > int.MaxValue) return false;
        value = (int)n;
        return true;
    }

    /// <summary>The target list typed one per line (semicolons also separate), trimmed, blanks and repeats dropped.</summary>
    internal static List<string> ParseTargets(string text) => (text ?? "")
        .Split(new[] { '\r', '\n', ';' }, System.StringSplitOptions.RemoveEmptyEntries | System.StringSplitOptions.TrimEntries)
        .Distinct(System.StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>The status line while a plot runs.</summary>
    private static string PlottingText(RoutePlotRequest r) => r.Mode switch
    {
        RouteMode.RoadToRiches => RouteCardStrings.PlottingSurvey(RouteCardStrings.ModeRiches, r.From),
        RouteMode.Exobiology => RouteCardStrings.PlottingSurvey(RouteCardStrings.ModeExobio, r.From),
        RouteMode.Tourist => RouteCardStrings.PlottingTourist(r.Targets?.Count ?? 0, r.From),
        _ => $"Plotting {r.From} → {r.To} …",
    };

    /// <summary>The per-stop body rows: what each body is, how far in, what it pays, and (exobiology) its landmarks.</summary>
    private static IReadOnlyList<RouteBodyLine> BodyLines(RouteHop h, RouteMode mode)
    {
        if (h.Bodies is not { Count: > 0 } bodies) return System.Array.Empty<RouteBodyLine>();
        return bodies
            .OrderByDescending(b => b.ValueFor(mode))
            .Select(b => new RouteBodyLine(
                ShortBodyName(b.Name, h.System),
                RouteCardStrings.BodyDetail(b.SubType.Length > 0 ? b.SubType : "?", b.DistanceToArrivalLs)
                    + (b.IsTerraformable ? " · " + RouteCardStrings.Terraformable : ""),
                RouteCardStrings.Credits(b.ValueFor(mode)),
                (b.Landmarks ?? System.Array.Empty<RouteLandmark>())
                    .Select(l => RouteCardStrings.Landmark(l.Count, l.Subtype.Length > 0 ? l.Subtype : l.Type, l.Value))
                    .ToList()))
            .ToList();
    }

    /// <summary>"A 2 a" rather than "Synuefe XR-H d11-102 A 2 a" when the body is named after its system.</summary>
    private static string ShortBodyName(string body, string system)
        => body.Length > system.Length + 1 && body.StartsWith(system + " ", System.StringComparison.OrdinalIgnoreCase)
            ? body[(system.Length + 1)..]
            : body;

    private static IReadOnlyList<RouteBody>? RestoreBodies(List<SavedRouteBody>? saved) => saved?.Select(b => new RouteBody(
        b.Name, b.SubType, b.DistanceToArrivalLs, b.ScanValue, b.MappingValue, b.IsTerraformable,
        b.Landmarks?.Select(l => new RouteLandmark(l.Type, l.Subtype, l.Count, l.Value)).ToList())).ToList();

    private static List<SavedRouteBody>? SaveBodies(IReadOnlyList<RouteBody>? bodies) => bodies?.Select(b => new SavedRouteBody
    {
        Name = b.Name,
        SubType = b.SubType,
        DistanceToArrivalLs = b.DistanceToArrivalLs,
        ScanValue = b.ScanValue,
        MappingValue = b.MappingValue,
        IsTerraformable = b.IsTerraformable,
        Landmarks = b.Landmarks?.Select(l => new SavedRouteLandmark { Type = l.Type, Subtype = l.Subtype, Count = l.Count, Value = l.Value }).ToList(),
    }).ToList();

    /// <summary>Look up the nearest bodies of the chosen type to the start system (or the current one).</summary>
    [RelayCommand]
    private async Task FindBodies()
    {
        var reference = RouteFrom.Trim().Length > 0 ? RouteFrom.Trim() : _currentSystem;
        if (reference.Length == 0)
        {
            BodyStatus = RouteCardStrings.FinderNeedSystem;
            return;
        }

        var kind = (SelectedBodyKind ?? BodyKinds[0]).Kind;
        BodyBusy = true;
        BodyHits.Clear();
        HasBodyHits = false;
        BodyStatus = RouteCardStrings.FinderSearching(kind, reference);
        try
        {
            var finder = BodyFinder;
            var result = await finder.FindAsync(new BodySearchRequest(reference, kind, BodyLandableOnly), CancellationToken.None);
            if (!result.IsOk)
            {
                BodyStatus = RouteCardStrings.FinderFailed(result.Error ?? "");
                return;
            }
            if (result.Hits!.Count == 0)
            {
                BodyStatus = RouteCardStrings.FinderNone;
                return;
            }

            foreach (var hit in result.Hits)
                BodyHits.Add(new BodyHitLine(hit.Name, hit.System,
                    RouteCardStrings.HitDetail(hit.DistanceLy, hit.DistanceToArrivalLs)
                        + (hit.IsLandable ? " · " + RouteCardStrings.Landable : "")));
            HasBodyHits = true;
            BodyStatus = RouteCardStrings.FinderVia(reference, finder.SourceName);
        }
        catch (System.Exception ex)
        {
            Failures.Report("Route: find bodies", ex);
            BodyStatus = RouteCardStrings.FinderFailed(ex.Message);
        }
        finally
        {
            BodyBusy = false;
        }
    }

    [RelayCommand]
    private async Task CopyBodySystem(string? system)
    {
        if (string.IsNullOrWhiteSpace(system)) return;
        await CopyToClipboardAsync(system);
        BodyStatus = RouteCardStrings.Copied(system);
    }
}

/// <summary>A body under a survey-route stop: its short name, type and distance, value, and predicted landmarks.</summary>
public sealed record RouteBodyLine(string Name, string Detail, string Value, IReadOnlyList<string> Landmarks)
{
    public bool HasLandmarks => Landmarks.Count > 0;
}

/// <summary>A body type in the finder's picker.</summary>
public sealed record BodyKindOption(BodySearchKind Kind, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One row of the nearest-body finder's results.</summary>
public sealed record BodyHitLine(string Name, string System, string Detail);
