using EDNexus.Core.Powerplay;

namespace EDNexus.App.ViewModels;

/// <summary>
/// Every player-facing string on the Powerplay card, in one place so it can be translated without
/// touching the card's logic. Formats use positional placeholders (documented on each) and are
/// applied with the current culture, so numbers and dates follow the commander's locale.
/// </summary>
/// <remarks>
/// The app has no resource pipeline yet; when one arrives these become resource lookups. Power names
/// and system states come from the game and are shown as the journal writes them.
/// </remarks>
internal static class PowerplayText
{
    public const string Title = "POWERPLAY";

    public const string NotPledged = "Not pledged to a Power.";

    /// <summary>{0} = rank number.</summary>
    public const string RankFormat = "Rank {0}";
    public const string RankUnknown = "Rank unknown";

    /// <summary>{0} = merit count.</summary>
    public const string MeritsFormat = "{0:N0} merits";

    /// <summary>{0} = merits still needed, {1} = the next rank.</summary>
    public const string NextRankFormat = "{0:N0} merits to rank {1}";
    public const string TopRank = "Top rank";

    /// <summary>{0} = a duration such as "722 days".</summary>
    public const string PledgedFormat = "Pledged for {0}";

    /// <summary>{0} = whole days.</summary>
    public const string DaysFormat = "{0:N0} days";

    /// <summary>{0} = time until the weekly tick, e.g. "2d 5h".</summary>
    public const string TickFormat = "Cycle ticks in {0}";

    public const string SessionLabel = "THIS SESSION";
    public const string CycleLabel = "THIS CYCLE";
    public const string ActivityHeader = "BY ACTIVITY";
    public const string NoMeritsNote = "No merits earned this cycle yet.";

    public const string SystemHeader = "CURRENT SYSTEM";
    public const string NoSystemData = "No Powerplay presence reported here.";
    public const string ControllingLabel = "Controlled by";
    public const string StateLabel = "State";
    public const string ControlLabel = "Control";
    public const string ReinforcementLabel = "Reinforcement";
    public const string UnderminingLabel = "Undermining";
    public const string PowersLabel = "Powers present";
    public const string ListSeparator = ", ";

    /// <summary>The name shown for an activity bucket.</summary>
    public static string Activity(PowerplayActivity activity) => activity switch
    {
        PowerplayActivity.Trade => "Trade",
        PowerplayActivity.Combat => "Combat",
        PowerplayActivity.Missions => "Missions",
        PowerplayActivity.Exploration => "Exploration data",
        PowerplayActivity.Exobiology => "Exobiology data",
        PowerplayActivity.PowerplayGoods => "Powerplay goods",
        PowerplayActivity.OnFoot => "On-foot data and goods",
        PowerplayActivity.Rescue => "Search and rescue",
        _ => "Other",
    };

    /// <summary>A system's Powerplay state as shown. Unknown states pass through as the journal writes them.</summary>
    public static string SystemState(string state) => state switch
    {
        "Exploited" => "Exploited",
        "Fortified" => "Fortified",
        "Stronghold" => "Stronghold",
        "Unoccupied" => "Unoccupied",
        "InPrepareRadius" => "In preparation range",
        "Prepared" => "Prepared",
        "Contested" => "Contested",
        _ => state,
    };
}
