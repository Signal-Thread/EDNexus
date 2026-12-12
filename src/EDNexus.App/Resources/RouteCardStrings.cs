using System.Globalization;
using System.Resources;
using EDNexus.Core.Routes;
using EDNexus.Core.Session;

namespace EDNexus.App.Resources;

/// <summary>
/// Typed access to <c>RouteCardStrings.resx</c>: the Route card's Road to Riches, exobiology and tourist
/// modes and its nearest-body finder. Looked up per call against <see cref="CultureInfo.CurrentUICulture"/>,
/// so adding a translated <c>.resx</c> is all a new language needs. Bind from XAML with
/// <c>{x:Static res:RouteCardStrings.ModeRiches}</c>.
/// </summary>
public static class RouteCardStrings
{
    private static readonly ResourceManager Resources =
        new("EDNexus.App.Resources.RouteCardStrings", typeof(RouteCardStrings).Assembly);

    public static string ModeRiches => Get(nameof(ModeRiches));
    public static string ModeExobio => Get(nameof(ModeExobio));
    public static string ModeTourist => Get(nameof(ModeTourist));
    public static string HintRiches => Get(nameof(HintRiches));
    public static string HintExobio => Get(nameof(HintExobio));
    public static string HintTourist => Get(nameof(HintTourist));
    public static string ToOptional => Get(nameof(ToOptional));
    public static string Targets => Get(nameof(Targets));
    public static string TargetsPlaceholder => Get(nameof(TargetsPlaceholder));
    public static string Radius => Get(nameof(Radius));
    public static string RadiusTip => Get(nameof(RadiusTip));
    public static string MaxSystems => Get(nameof(MaxSystems));
    public static string MinValue => Get(nameof(MinValue));
    public static string MinValueTip => Get(nameof(MinValueTip));
    public static string Loop => Get(nameof(Loop));
    public static string UseMapping => Get(nameof(UseMapping));
    public static string UseMappingTip => Get(nameof(UseMappingTip));
    public static string AvoidThargoids => Get(nameof(AvoidThargoids));
    public static string JumpRangeTip => Get(nameof(JumpRangeTip));
    public static string NeedJumpRange => Get(nameof(NeedJumpRange));
    public static string NeedStart => Get(nameof(NeedStart));
    public static string NeedTargets => Get(nameof(NeedTargets));
    public static string NeedSurveyNumbers => Get(nameof(NeedSurveyNumbers));
    public static string NoSurveyRoute => Get(nameof(NoSurveyRoute));
    public static string NoTouristRoute => Get(nameof(NoTouristRoute));
    public static string Terraformable => Get(nameof(Terraformable));
    public static string FinderHeader => Get(nameof(FinderHeader));
    public static string FinderIntro => Get(nameof(FinderIntro));
    public static string LandableOnly => Get(nameof(LandableOnly));
    public static string Find => Get(nameof(Find));
    public static string FinderNone => Get(nameof(FinderNone));
    public static string FinderNeedSystem => Get(nameof(FinderNeedSystem));
    public static string Landable => Get(nameof(Landable));
    public static string CopySystemTip => Get(nameof(CopySystemTip));

    /// <summary>The finder's label for a body kind.</summary>
    public static string Kind(BodySearchKind kind) => Get("Kind" + kind);

    /// <summary>"A system name can't contain a comma: “{name}”."</summary>
    public static string TargetComma(string name) => Format(nameof(TargetComma), ("name", name));

    /// <summary>"Plotting {mode} from {from} …"</summary>
    public static string PlottingSurvey(string mode, string from) => Format(nameof(PlottingSurvey), ("mode", mode), ("from", from));

    /// <summary>"Plotting a tour of {count} systems from {from} …"</summary>
    public static string PlottingTourist(int count, string from) => Format(nameof(PlottingTourist), ("count", N(count)), ("from", from));

    /// <summary>"{systems} systems · {bodies} bodies worth {value} · {jumps} jumps"</summary>
    public static string SurveySummary(int systems, int bodies, long value, int jumps)
        => Format(nameof(SurveySummary), ("systems", N(systems)), ("bodies", N(bodies)), ("value", Credits(value)), ("jumps", N(jumps)));

    /// <summary>"{stops} stops · {jumps} jumps"</summary>
    public static string TouristSummary(int stops, int jumps) => Format(nameof(TouristSummary), ("stops", N(stops)), ("jumps", N(jumps)));

    /// <summary>"1 jump" / "{n} jumps"</summary>
    public static string Jumps(int n) => n == 1 ? Get("JumpsOne") : Format("JumpsMany", ("n", N(n)));

    /// <summary>"{credits} cr" with a short figure such as 12.4M.</summary>
    public static string Credits(long credits) => Format("CreditsCompact", ("credits", SessionFormat.Compact(credits)));

    /// <summary>"{type} · {distance} ls"</summary>
    public static string BodyDetail(string type, double distanceLs)
        => Format(nameof(BodyDetail), ("type", type), ("distance", distanceLs.ToString("N0", CultureInfo.CurrentCulture)));

    /// <summary>"{count}× {name} · {value}"</summary>
    public static string Landmark(int count, string name, long value)
        => Format(nameof(Landmark), ("count", N(Math.Max(1, count))), ("name", name), ("value", Credits(value)));

    /// <summary>"Looking for the nearest {kind} to {system} …"</summary>
    public static string FinderSearching(BodySearchKind kind, string system) => Format(nameof(FinderSearching), ("kind", Kind(kind)), ("system", system));

    /// <summary>"Body search failed: {error}"</summary>
    public static string FinderFailed(string error) => Format(nameof(FinderFailed), ("error", error));

    /// <summary>"Nearest to {system} via {source}"</summary>
    public static string FinderVia(string system, string source) => Format(nameof(FinderVia), ("system", system), ("source", source));

    /// <summary>"{distance} ly · {arrival} ls from arrival"</summary>
    public static string HitDetail(double distanceLy, double arrivalLs)
        => Format(nameof(HitDetail), ("distance", distanceLy.ToString("0.0", CultureInfo.CurrentCulture)),
            ("arrival", arrivalLs.ToString("N0", CultureInfo.CurrentCulture)));

    /// <summary>"Copied “{system}”. Paste it into the galaxy map."</summary>
    public static string Copied(string system) => Format(nameof(Copied), ("system", system));

    private static string N(int n) => n.ToString("N0", CultureInfo.CurrentCulture);

    private static string Get(string key) => Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    private static string Format(string key, params (string Name, object? Value)[] args)
        => ShipCardStrings.Fill(Get(key), args);
}
