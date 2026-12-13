using System.Globalization;
using System.Resources;

namespace EDNexus.App.Resources;

/// <summary>
/// Typed access to <c>RegionSurveyStrings.resx</c>: every player-facing string on the Region Survey card.
/// Looked up per call against <see cref="CultureInfo.CurrentUICulture"/>, so adding a translated
/// <c>.resx</c> is all a new language needs. Formats use named placeholders so a translation can reorder
/// them. Bind plain labels from XAML with <c>{x:Static res:RegionSurveyStrings.Create}</c>.
/// </summary>
public static class RegionSurveyStrings
{
    private static readonly ResourceManager Resources =
        new("EDNexus.App.Resources.RegionSurveyStrings", typeof(RegionSurveyStrings).Assembly);

    public static string Title => Get(nameof(Title));
    public static string Intro => Get(nameof(Intro));
    public static string Empty => Get(nameof(Empty));
    public static string ModeSphere => Get(nameof(ModeSphere));
    public static string ModeBoxel => Get(nameof(ModeBoxel));
    public static string CentreLabel => Get(nameof(CentreLabel));
    public static string RadiusLabel => Get(nameof(RadiusLabel));
    public static string BoxelLabel => Get(nameof(BoxelLabel));
    public static string BoxelPlaceholder => Get(nameof(BoxelPlaceholder));
    public static string BoxelTip => Get(nameof(BoxelTip));
    public static string UseCurrent => Get(nameof(UseCurrent));
    public static string LabelLabel => Get(nameof(LabelLabel));
    public static string LabelPlaceholder => Get(nameof(LabelPlaceholder));
    public static string ScanGoal => Get(nameof(ScanGoal));
    public static string ScanGoalTip => Get(nameof(ScanGoalTip));
    public static string Create => Get(nameof(Create));
    public static string Cancel => Get(nameof(Cancel));
    public static string SurveyLabel => Get(nameof(SurveyLabel));
    public static string Remove => Get(nameof(Remove));
    public static string RemoveTip => Get(nameof(RemoveTip));
    public static string Total => Get(nameof(Total));
    public static string Visited => Get(nameof(Visited));
    public static string Scanned => Get(nameof(Scanned));
    public static string RemainingLabel => Get(nameof(RemainingLabel));
    public static string NextLabel => Get(nameof(NextLabel));
    public static string Complete => Get(nameof(Complete));
    public static string Copy => Get(nameof(Copy));
    public static string CopyTip => Get(nameof(CopyTip));
    public static string Plot => Get(nameof(Plot));
    public static string PlotTip => Get(nameof(PlotTip));
    public static string RemainingHeader => Get(nameof(RemainingHeader));
    public static string VisitedMark => Get(nameof(VisitedMark));
    public static string VisitedMarkTip => Get(nameof(VisitedMarkTip));
    public static string NeedCentre => Get(nameof(NeedCentre));
    public static string NeedBoxel => Get(nameof(NeedBoxel));
    public static string NoSource => Get(nameof(NoSource));
    public static string NoSystems => Get(nameof(NoSystems));
    public static string Cancelled => Get(nameof(Cancelled));
    public static string Removed => Get(nameof(Removed));

    /// <summary>"Radius must be a number of light years from 1 to {max}."</summary>
    public static string NeedRadius(double max) => Format(nameof(NeedRadius), ("max", max.ToString("N0", CultureInfo.CurrentCulture)));

    /// <summary>"Listing systems on {source} …"</summary>
    public static string Listing(string source) => Format(nameof(Listing), ("source", source));

    /// <summary>"Survey created: {count} systems."</summary>
    public static string Created(int count) => Format(nameof(Created), ("count", Count(count)));

    /// <summary>"Couldn't list the region: {error}"</summary>
    public static string Failed(string error) => Format(nameof(Failed), ("error", error));

    /// <summary>"Copied “{system}”."</summary>
    public static string Copied(string system) => Format(nameof(Copied), ("system", system));

    /// <summary>"Sent {system} to the Route plotter."</summary>
    public static string SentToRoute(string system) => Format(nameof(SentToRoute), ("system", system));

    /// <summary>"{system} is not a procedurally named system, so it has no boxel."</summary>
    public static string NotProcedural(string system) => Format(nameof(NotProcedural), ("system", system));

    /// <summary>"{radius} ly around {centre}"</summary>
    public static string Sphere(string centre, double radiusLy)
        => Format(nameof(Sphere), ("centre", centre), ("radius", radiusLy.ToString("0.#", CultureInfo.CurrentCulture)));

    /// <summary>"Boxel {boxel} ({edge} ly cube)"</summary>
    public static string BoxelSize(string boxel, int edgeLy)
        => Format(nameof(BoxelSize), ("boxel", boxel), ("edge", edgeLy.ToString("N0", CultureInfo.CurrentCulture)));

    /// <summary>"{done} of {total} visited" or "… fully scanned".</summary>
    public static string Progress(int done, int total, bool scanGoal)
        => Format(scanGoal ? "ProgressScanned" : "ProgressVisited", ("done", Count(done)), ("total", Count(total)));

    /// <summary>"NEAREST {shown} OF {remaining} REMAINING"</summary>
    public static string NearestOf(int shown, int remaining)
        => Format(nameof(NearestOf), ("shown", Count(shown)), ("remaining", Count(remaining)));

    /// <summary>"12.3 ly"</summary>
    public static string LightYears(double ly) => Format(nameof(LightYears), ("ly", ly.ToString("N1", CultureInfo.CurrentCulture)));

    /// <summary>"12.3 ly from the centre"</summary>
    public static string FromCentre(double ly) => Format(nameof(FromCentre), ("ly", ly.ToString("N1", CultureInfo.CurrentCulture)));

    /// <summary>"{count} bodies"</summary>
    public static string Bodies(int count) => Format(nameof(Bodies), ("count", Count(count)));

    /// <summary>"Systems from {source}." plus a note when the region was cut short.</summary>
    public static string Source(string source, bool truncated)
        => Format(truncated ? "SourceTruncated" : nameof(Source), ("source", source));

    /// <summary>A plain count with group separators.</summary>
    public static string Count(long value) => value.ToString("N0", CultureInfo.CurrentCulture);

    private static string Get(string key) => Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    private static string Format(string key, params (string Name, object? Value)[] args)
        => ShipCardStrings.Fill(Get(key), args);
}
