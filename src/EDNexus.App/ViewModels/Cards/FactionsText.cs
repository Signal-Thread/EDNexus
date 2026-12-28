using EDNexus.Core.Factions;

namespace EDNexus.App.ViewModels;

/// <summary>
/// Every player-facing string on the Factions card, in one place so it can be translated without
/// touching the card's logic. Formats use positional placeholders (documented on each) and are applied
/// with the current culture.
/// </summary>
/// <remarks>
/// The app has no resource pipeline for cards like this yet; when one arrives these become resource
/// lookups. Faction names come from the game and are shown as the journal writes them.
/// </remarks>
internal static class FactionsText
{
    public const string Title = "FACTIONS";

    public const string NoSystem = "No system yet. Jump or log in to see its factions.";
    public const string NoFactions = "No factions reported here (an unpopulated system, or no arrival in this journal yet).";
    public const string ControllingLabel = "Controlled by";
    public const string ControllingMark = "★";
    public const string ConflictsHeader = "CONFLICTS";
    public const string Retry = "Retry";

    /// <summary>{0} = how long ago, e.g. "3h".</summary>
    public const string JournalAgoFormat = "From your journal, {0} ago";
    public const string JournalNow = "From your journal";

    /// <summary>{0} = how long ago, e.g. "3h".</summary>
    public const string TrendSinceFormat = "Change since {0} ago";

    public const string BgsOff = "EliteBGS enrichment is off (Settings → Online & privacy).";
    public const string BgsPending = "Checking EliteBGS…";

    /// <summary>{0} = how long ago EliteBGS last updated the system, e.g. "6h".</summary>
    public const string BgsFoundFormat = "EliteBGS: updated {0} ago";
    public const string BgsFound = "EliteBGS: checked";
    public const string BgsNotFound = "EliteBGS does not know this system.";
    public const string BgsUnavailable = "EliteBGS unavailable. Showing journal data only.";

    public const string PendingPrefix = "Pending: ";
    public const string RecoveringPrefix = "Recovering: ";
    public const string StateSeparator = ", ";
    public const string GroupSeparator = "  ·  ";

    /// <summary>{0} = faction 1, {1} = its days won, {2} = faction 2, {3} = its days won.</summary>
    public const string ConflictFormat = "{0} ({1}) vs {2} ({3})";

    /// <summary>The display name of a canonical state key (see <see cref="FactionStateEntry"/>).</summary>
    public static string State(string key) => key switch
    {
        "boom" => "Boom",
        "bust" => "Bust",
        "war" => "War",
        "civilwar" => "Civil war",
        "civilunrest" => "Civil unrest",
        "civilliberty" => "Civil liberty",
        "election" => "Election",
        "expansion" => "Expansion",
        "retreat" => "Retreat",
        "investment" => "Investment",
        "publicholiday" => "Public holiday",
        "outbreak" => "Outbreak",
        "lockdown" => "Lockdown",
        "famine" => "Famine",
        "pirateattack" => "Pirate attack",
        "terrorism" => "Terrorism",
        "terroristattack" => "Terrorist attack",
        "infrastructurefailure" => "Infrastructure failure",
        "naturaldisaster" => "Natural disaster",
        "drought" => "Drought",
        "blight" => "Blight",
        "coldwar" => "Cold war",
        "colonisation" => "Colonisation",
        "historicevent" => "Historic event",
        "tradewar" => "Trade war",
        _ => key.Length > 0 ? char.ToUpperInvariant(key[0]) + key[1..] : key,
    };
}
