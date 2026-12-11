using System.Globalization;

namespace EDNexus.App.ViewModels;

/// <summary>
/// Every player-facing string on the Bounties card, in one place so it can be translated without
/// touching the card's logic. Formats use positional placeholders (documented on each) and are
/// applied with the current culture, so numbers follow the commander's locale.
/// </summary>
/// <remarks>
/// The app has no resource pipeline yet; when one arrives these become resource lookups. Faction
/// names come from the game and are shown as the journal writes them.
/// </remarks>
internal static class BountiesText
{
    public const string Title = "BOUNTIES";

    public const string BountyLabel = "BOUNTY";
    public const string FinesLabel = "FINES";
    public const string SessionLabel = "THIS SESSION";
    public const string TopHeader = "BIGGEST BY FACTION";

    public const string CleanRecord = "No bounties or fines on record.";

    /// <summary>{0} = credits.</summary>
    public const string CreditsFormat = "{0:N0} cr";

    /// <summary>{0} = number of factions.</summary>
    public const string FactionsOneFormat = "Wanted by {0} faction";

    /// <summary>{0} = number of factions.</summary>
    public const string FactionsManyFormat = "Wanted by {0:N0} factions";

    /// <summary>{0} = bounty in credits, {1} = fines in credits.</summary>
    public const string RowDetailFormat = "Bounty {0:N0} cr · fines {1:N0} cr";

    /// <summary>{0} = credits not yet confirmed by an authority scan.</summary>
    public const string UnconfirmedFormat = "{0:N0} cr unconfirmed";

    /// <summary>{0} = crimes, {1} = bounty in credits, {2} = fines in credits.</summary>
    public const string SessionFormat = "{0:N0} crimes · {1:N0} cr bounty · {2:N0} cr fines";

    public const string SessionNone = "No crimes yet";

    /// <summary>{0} = how many more factions are not listed.</summary>
    public const string MoreFormat = "+{0:N0} more";

    public static string Format(string format, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, format, args);
}
