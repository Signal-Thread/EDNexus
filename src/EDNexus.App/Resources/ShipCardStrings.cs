using System.Globalization;
using System.Resources;
using System.Text;

namespace EDNexus.App.Resources;

/// <summary>
/// Typed access to <c>ShipCardStrings.resx</c>: the Ship card's export and fleet text. Looked up per
/// call against <see cref="CultureInfo.CurrentUICulture"/>, so adding a translated <c>.resx</c> is all a
/// new language needs. Bind from XAML with <c>{x:Static res:ShipCardStrings.OpenInEdsy}</c>.
/// </summary>
public static class ShipCardStrings
{
    private static readonly ResourceManager Resources =
        new("EDNexus.App.Resources.ShipCardStrings", typeof(ShipCardStrings).Assembly);

    /// <summary>"Open in Coriolis"</summary>
    public static string OpenInCoriolis => Get(nameof(OpenInCoriolis));

    /// <summary>"Open in EDSY"</summary>
    public static string OpenInEdsy => Get(nameof(OpenInEdsy));

    /// <summary>"Copy Coriolis link"</summary>
    public static string CopyCoriolisLink => Get(nameof(CopyCoriolisLink));

    /// <summary>"Export build ▾": the one button that holds the planner links and copies.</summary>
    public static string ExportBuild => Get(nameof(ExportBuild));

    /// <summary>"Copy JSON"</summary>
    public static string CopyJson => Get(nameof(CopyJson));

    /// <summary>Tooltip for the Copy JSON buttons.</summary>
    public static string CopyJsonTip => Get(nameof(CopyJsonTip));

    /// <summary>Planner name, for the per-ship buttons.</summary>
    public static string Coriolis => Get(nameof(Coriolis));

    /// <summary>Planner name, for the per-ship buttons.</summary>
    public static string Edsy => Get(nameof(Edsy));

    /// <summary>"No ship loadout seen yet."</summary>
    public static string NoLoadoutYet => Get(nameof(NoLoadoutYet));

    /// <summary>"Fleet · {ships} ships, {exportable} exportable"</summary>
    public static string FleetHeader(int ships, int exportable)
        => Format(nameof(FleetHeader), ("ships", ships), ("exportable", exportable));

    /// <summary>Shown when no ship has been seen at all.</summary>
    public static string FleetEmpty => Get(nameof(FleetEmpty));

    /// <summary>Tooltip for the fleet section's expand/collapse toggle.</summary>
    public static string FleetToggleTip => Get(nameof(FleetToggleTip));

    /// <summary>"Current ship"</summary>
    public static string FleetCurrentShip => Get(nameof(FleetCurrentShip));

    /// <summary>"In transit"</summary>
    public static string FleetInTransit => Get(nameof(FleetInTransit));

    /// <summary>"Location unknown"</summary>
    public static string FleetLocationUnknown => Get(nameof(FleetLocationUnknown));

    /// <summary>"Fly it once to export"</summary>
    public static string FleetFlyOnce => Get(nameof(FleetFlyOnce));

    /// <summary>Tooltip explaining why a ship can't be exported yet.</summary>
    public static string FleetFlyOnceTip => Get(nameof(FleetFlyOnceTip));

    /// <summary>"Opened {ship} in Coriolis."</summary>
    public static string OpenedInCoriolis(string ship) => Format(nameof(OpenedInCoriolis), ("ship", ship));

    /// <summary>"Opened {ship} in EDSY."</summary>
    public static string OpenedInEdsy(string ship) => Format(nameof(OpenedInEdsy), ("ship", ship));

    /// <summary>"Coriolis link for {ship} copied."</summary>
    public static string CoriolisLinkCopied(string ship) => Format(nameof(CoriolisLinkCopied), ("ship", ship));

    /// <summary>"Loadout JSON for {ship} copied."</summary>
    public static string LoadoutJsonCopied(string ship) => Format(nameof(LoadoutJsonCopied), ("ship", ship));

    /// <summary>"{station}, {system}"</summary>
    public static string FleetAtStation(string station, string? system)
        => Format(nameof(FleetAtStation), ("station", station), ("system", system ?? ""));

    /// <summary>"Arriving at {station}, {system} at {time}"</summary>
    public static string FleetArriving(string station, string? system, DateTimeOffset at)
        => Format(nameof(FleetArriving), ("station", station), ("system", system ?? ""), ("time", at.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)));

    /// <summary>"Loadout from {date}"</summary>
    public static string FleetLoadoutSeen(DateTimeOffset at)
        => Format(nameof(FleetLoadoutSeen), ("date", at.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)));

    /// <summary>"Ship #{id}", for a ship the journal never named or typed.</summary>
    public static string ShipFallbackName(long id) => Format(nameof(ShipFallbackName), ("id", id));

    private static string Get(string key)
        => Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    /// <summary>
    /// Fill <c>{name}</c> placeholders in the resource <paramref name="key"/>. Named rather than
    /// positional so a translation can reorder them; an unknown placeholder is left as written.
    /// </summary>
    internal static string Format(string key, params (string Name, object? Value)[] args)
        => Fill(Get(key), args);

    internal static string Fill(string template, params (string Name, object? Value)[] args)
    {
        var sb = new StringBuilder(template.Length + 32);
        var i = 0;
        while (i < template.Length)
        {
            var open = template.IndexOf('{', i);
            var close = open < 0 ? -1 : template.IndexOf('}', open + 1);
            if (open < 0 || close < 0)
            {
                sb.Append(template, i, template.Length - i);
                break;
            }

            sb.Append(template, i, open - i);
            var name = template.Substring(open + 1, close - open - 1);
            var match = Array.FindIndex(args, a => a.Name == name);
            if (match >= 0) sb.Append(Convert.ToString(args[match].Value, CultureInfo.CurrentCulture));
            else sb.Append(template, open, close - open + 1);
            i = close + 1;
        }
        return sb.ToString();
    }
}
