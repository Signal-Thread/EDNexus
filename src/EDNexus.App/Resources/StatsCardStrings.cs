using System.Globalization;
using System.Resources;
using EDNexus.Core.Session;
using EDNexus.Core.Statistics;

namespace EDNexus.App.Resources;

/// <summary>
/// Typed access to <c>StatsCardStrings.resx</c>: every player-facing string on the Stats card. Looked
/// up per call against <see cref="CultureInfo.CurrentUICulture"/>, so adding a translated <c>.resx</c>
/// is all a new language needs. Formats use named placeholders so a translation can reorder them.
/// </summary>
public static class StatsCardStrings
{
    private static readonly ResourceManager Resources =
        new("EDNexus.App.Resources.StatsCardStrings", typeof(StatsCardStrings).Assembly);

    /// <summary>Card title, "STATS".</summary>
    public static string Title => Get(nameof(Title));

    /// <summary>Shown before the first <c>Statistics</c> event.</summary>
    public static string NoSnapshot => Get(nameof(NoSnapshot));

    /// <summary>"Total wealth"</summary>
    public static string TotalWealth => Get(nameof(TotalWealth));

    /// <summary>"Time played"</summary>
    public static string TimePlayed => Get(nameof(TimePlayed));

    /// <summary>"EARNINGS BY ACTIVITY"</summary>
    public static string EarningsHeader => Get(nameof(EarningsHeader));

    /// <summary>Shown when the snapshot reports no earnings at all.</summary>
    public static string NoEarnings => Get(nameof(NoEarnings));

    /// <summary>"HIGHLIGHTS"</summary>
    public static string HighlightsHeader => Get(nameof(HighlightsHeader));

    /// <summary>"{hours} h", whole hours with group separators.</summary>
    public static string Hours(TimeSpan played)
        => Format(nameof(HoursFormat), ("hours", Math.Floor(played.TotalHours).ToString("N0", CultureInfo.CurrentCulture)));

    /// <summary>"As of {time}"</summary>
    public static string SnapshotAt(DateTimeOffset at)
        => Format(nameof(SnapshotAt), ("time", at.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)));

    /// <summary>"{credits} cr" with the full, grouped figure.</summary>
    public static string CreditsFull(long credits)
        => Format(nameof(CreditsFormat), ("credits", credits.ToString("N0", CultureInfo.CurrentCulture)));

    /// <summary>"{credits} cr" with a short figure such as 12.4M.</summary>
    public static string CreditsCompact(long credits)
        => Format(nameof(CreditsFormat), ("credits", SessionFormat.Compact(credits)));

    /// <summary>"{ly} ly", whole light years.</summary>
    public static string LightYears(double ly)
        => Format(nameof(LightYearsFormat), ("ly", Math.Round(ly).ToString("N0", CultureInfo.CurrentCulture)));

    /// <summary>A plain count with group separators.</summary>
    public static string Count(long value) => value.ToString("N0", CultureInfo.CurrentCulture);

    /// <summary>The name shown for an earnings activity.</summary>
    public static string Activity(StatisticsActivity activity) => Get("Activity_" + activity);

    /// <summary>A highlights group heading, by key (Combat, Exploration, Trade, Exobiology, Fleet).</summary>
    public static string Group(string key) => Get("Group_" + key);

    /// <summary>A highlights row label, by resource key.</summary>
    public static string Label(string key) => Get(key);

    // Keys used only through Format, kept as members so nameof() catches a rename.
    private const string HoursFormat = nameof(HoursFormat);
    private const string CreditsFormat = nameof(CreditsFormat);
    private const string LightYearsFormat = nameof(LightYearsFormat);

    private static string Get(string key)
        => Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    private static string Format(string key, params (string Name, object? Value)[] args)
        => ShipCardStrings.Fill(Get(key), args);
}
