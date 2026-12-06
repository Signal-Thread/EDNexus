using System.Globalization;
using EDNexus.Core.Exploration;

namespace EDNexus.App.ViewModels;

/// <summary>
/// Player-facing text for the discovery lookahead, the pre-scan badges and the exploration session
/// tally, in one place so it can move to a resource file when the app is translated. Templates use
/// numbered placeholders formatted with the current culture, never string concatenation.
/// </summary>
public static class DiscoveryText
{
    public const string UndiscoveredBadge = "UNDISCOVERED SYSTEM";
    public const string UndiscoveredTip = "Nobody has reported any bodies here to Spansh, EDSM or EDDN: first discoveries are likely";
    public const string PartlyKnownBadge = "PARTLY EXPLORED";
    public const string PartlyKnownTip = "Spansh knows some of this system's bodies, but not all of them";
    public const string FootfallUnknownTag = "footfall unknown";
    public const string NavRouteHeader = "NEXT ON IN-GAME ROUTE";
    public const string LookupsOffNote = "Discovery lookahead off (Settings: online lookups)";

    private const string UnreportedTemplate = "{0} bodies nobody has reported";
    private const string UnreportedOneTemplate = "1 body nobody has reported";

    public static string Unreported(int count)
        => count == 1 ? UnreportedOneTemplate : string.Format(CultureInfo.CurrentCulture, UnreportedTemplate, count);

    /// <summary>The short mark shown beside a route system.</summary>
    public static string Mark(DiscoveryMark mark) => mark switch
    {
        DiscoveryMark.Unknown => "undiscovered",
        DiscoveryMark.PartlyKnown => "partly known",
        DiscoveryMark.Known => "known",
        DiscoveryMark.Pending => "checking…",
        DiscoveryMark.Failed => "lookup failed",
        _ => "",
    };

    /// <summary>The tooltip for a route system's mark.</summary>
    public static string MarkTip(RouteSystemMark m) => m.Mark switch
    {
        DiscoveryMark.Unknown => "Nobody has reported any bodies in this system: very likely undiscovered",
        DiscoveryMark.PartlyKnown when m.BodyCount is int n && m.KnownBodies is int k =>
            string.Format(CultureInfo.CurrentCulture, "{0} of {1} bodies reported: the rest are likely undiscovered", k, n),
        DiscoveryMark.PartlyKnown => "Some bodies reported, but nobody reported a full honk",
        DiscoveryMark.Known => "Every body has been reported",
        _ => "",
    };

    private const string TallyTemplate = "{0} first discoveries · {1} first mapped · {2} first footfalls";
    private const string TallyBonusTemplate = "+{0} bonus this session";
    private const string TallyBonusEndedTemplate = "+{0} bonus last session";

    public static string Tally(ExplorationSessionSummary t)
        => string.Format(CultureInfo.CurrentCulture, TallyTemplate, t.FirstDiscoveries, t.FirstMapped, t.FirstFootfalls);

    public static string TallyBonus(ExplorationSessionSummary t, string money)
        => string.Format(CultureInfo.CurrentCulture, t.Ended && t.StartedAt is not null ? TallyBonusEndedTemplate : TallyBonusTemplate, money);

    private const string TallyTipTemplate = "First discovery {0} · first mapped {1} · first-logged biology {2}. Paid when the data is sold.";

    public static string TallyTip(ExplorationSessionSummary t, Func<long, string> money)
        => string.Format(CultureInfo.CurrentCulture, TallyTipTemplate, money(t.FirstDiscoveryBonus), money(t.FirstMappedBonus), money(t.FirstFootfallBonus));
}
