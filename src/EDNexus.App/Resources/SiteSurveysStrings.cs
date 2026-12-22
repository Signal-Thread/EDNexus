using System.Globalization;
using System.Resources;
using EDNexus.Core.SiteSurveys;

namespace EDNexus.App.Resources;

/// <summary>
/// Typed access to <c>SiteSurveysStrings.resx</c>: every player-facing string on the Site Surveys card.
/// Works as <see cref="RegionSurveyStrings"/> does: looked up per call, with named placeholders.
/// </summary>
public static class SiteSurveysStrings
{
    private static readonly ResourceManager Resources =
        new("EDNexus.App.Resources.SiteSurveysStrings", typeof(SiteSurveysStrings).Assembly);

    public static string Title => Get(nameof(Title));
    public static string Empty => Get(nameof(Empty));
    public static string Import => Get(nameof(Import));
    public static string Export => Get(nameof(Export));
    public static string DeleteSite => Get(nameof(DeleteSite));
    public static string MoreActions => Get(nameof(MoreActions));
    public static string SurveyPicker => Get(nameof(SurveyPicker));
    public static string KindTip => Get(nameof(KindTip));
    public static string NamePlaceholder => Get(nameof(NamePlaceholder));
    public static string NotePlaceholder => Get(nameof(NotePlaceholder));
    public static string AddPoint => Get(nameof(AddPoint));
    public static string AddPointTip => Get(nameof(AddPointTip));
    public static string PointsHeader => Get(nameof(PointsHeader));
    public static string NoPoints => Get(nameof(NoPoints));
    public static string ImportedMark => Get(nameof(ImportedMark));
    public static string ImportedMarkTip => Get(nameof(ImportedMarkTip));
    public static string MorePointActions => Get(nameof(MorePointActions));
    public static string DeletePoint => Get(nameof(DeletePoint));
    public static string SiteNoteLabel => Get(nameof(SiteNoteLabel));
    public static string SiteNotePlaceholder => Get(nameof(SiteNotePlaceholder));
    public static string MapName => Get(nameof(MapName));
    public static string MapNorth => Get(nameof(MapNorth));
    public static string MapNoScale => Get(nameof(MapNoScale));
    public static string NoPosition => Get(nameof(NoPosition));
    public static string NotVisited => Get(nameof(NotVisited));
    public static string SaveFailed => Get(nameof(SaveFailed));
    public static string DevNotSaved => Get(nameof(DevNotSaved));

    public static string Undo => Get(nameof(Undo));
    public static string StartOffered => Get(nameof(StartOffered));
    public static string NotKept => Get(nameof(NotKept));


    public static string SummaryNone => Get(nameof(SummaryNone));

    /// <summary>"{site} · points: {count}": the collapsed card.</summary>
    public static string Summary(string site, int count) => Format(nameof(Summary), ("site", site), ("count", Count(count)));

    /// <summary>"Settlement, {economy}", or without the economy when the game did not say.</summary>
    public static string Settlement(string? economy)
        => economy is null ? Get(nameof(Settlement)) : Format("SettlementEconomy", ("economy", economy));

    /// <summary>That the game did not say what {name} is, and how to survey it anyway.</summary>
    public static string OfferHint(string name) => Format(nameof(OfferHint), ("name", name));

    /// <summary>The name of a point kind.</summary>
    public static string Kind(SitePointKind kind) => Get("Kind" + kind);

    /// <summary>Why no point can be added at the current position; empty when one can.</summary>
    public static string Problem(SitePositionProblem problem, string body, double? distance) => problem switch
    {
        SitePositionProblem.None => "",
        SitePositionProblem.OtherBody => Format("OtherBody", ("body", body)),
        SitePositionProblem.TooFar => Format("TooFar", ("distance", Distance(distance ?? 0)), ("limit", Distance(SiteRules.MaxDistanceMeters))),
        SitePositionProblem.Full => Format("Full", ("max", Count(SiteRules.MaxPoints))),
        _ => Get("NoPosition"),
    };

    /// <summary>"{distance} from the site's logged position, bearing {bearing}"</summary>
    public static string Here(double distance, double bearing)
        => Format(nameof(Here), ("distance", Distance(distance)), ("bearing", Bearing(bearing)));

    /// <summary>"Rings: {inner}, {outer}", the map's scale.</summary>
    public static string MapRings(double inner, double outer)
        => Format(nameof(MapRings), ("inner", Distance(inner)), ("outer", Distance(outer)));

    /// <summary>"Last visited {date}", or that an imported site has not been.</summary>
    public static string Visited(DateTimeOffset? last)
        => last is { } d ? Format("VisitedOn", ("date", d.ToLocalTime().ToString("d", CultureInfo.CurrentCulture))) : Get("NotVisited");

    /// <summary>"Point {number} recorded."</summary>
    public static string PointAdded(int number) => Format(nameof(PointAdded), ("number", Count(number)));

    /// <summary>"Deleted {name}"</summary>
    public static string PointDeleted(string name) => Format(nameof(PointDeleted), ("name", name));

    /// <summary>"Exported to {file}."</summary>
    public static string Exported(string file) => Format(nameof(Exported), ("file", file));

    /// <summary>"Could not export: {error}"</summary>
    public static string ExportFailed(string error) => Format(nameof(ExportFailed), ("error", error));

    /// <summary>"Could not read the file: {error}"</summary>
    public static string ImportFailed(string error) => Format(nameof(ImportFailed), ("error", error));

    /// <summary>What an import did, or why it was refused.</summary>
    public static string ImportResult(SiteImportResult r, string name) => r.Error == SiteImportError.None
        ? Format(r.Skipped > 0 ? "ImportedSome" : "Imported", ("name", name), ("count", Count(r.Added)), ("skipped", Count(r.Skipped)))
        : Format("Err" + r.Error,
            ("number", Count(r.PointNumber)),
            ("max", Count(r.Error == SiteImportError.TooManySites ? SiteSurveyService.MaxSitesForImport : SiteRules.MaxPoints)),
            ("limit", r.Error == SiteImportError.TooLarge ? Count(SiteSurveyFile.MaxBytes / (1024 * 1024)) : Distance(SiteRules.MaxDistanceMeters)));

    /// <summary>"Delete the survey of {name} and its recorded points ({count})?"</summary>
    public static string ConfirmDelete(string name, int points) => Format(nameof(ConfirmDelete), ("name", name), ("count", Count(points)));

    /// <summary>"340 m" or "1.2 km".</summary>
    public static string Distance(double metres) => metres >= 1000
        ? (metres / 1000).ToString("0.#", CultureInfo.CurrentCulture) + " km"
        : metres.ToString("0", CultureInfo.CurrentCulture) + " m";

    /// <summary>"045°"</summary>
    public static string Bearing(double degrees) => (Math.Round(degrees) % 360).ToString("000", CultureInfo.CurrentCulture) + "°";

    private static string Count(int value) => value.ToString("N0", CultureInfo.CurrentCulture);

    private static string Get(string key) => Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    private static string Format(string key, params (string Name, object? Value)[] args) => ShipCardStrings.Fill(Get(key), args);
}
