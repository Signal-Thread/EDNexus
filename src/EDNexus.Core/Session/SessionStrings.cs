using System.Globalization;
using System.Resources;

namespace EDNexus.Core.Session;

/// <summary>
/// Every player-facing string the session ledger produces, read from <c>SessionStrings.resx</c> so it can
/// be translated by adding a satellite <c>SessionStrings.&lt;culture&gt;.resx</c>. Look-ups use
/// <see cref="CultureInfo.CurrentUICulture"/>; numbers are formatted with <see cref="CultureInfo.CurrentCulture"/>.
/// </summary>
public static class SessionStrings
{
    private static readonly ResourceManager Resources =
        new("EDNexus.Core.Session.SessionStrings", typeof(SessionStrings).Assembly);

    /// <summary>The string for <paramref name="key"/> in the UI culture, or the key itself when it is missing.</summary>
    public static string Get(string key)
    {
        try { return Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key; }
        catch (MissingManifestResourceException) { return key; }
    }

    /// <summary>The string for <paramref name="key"/>, composite-formatted in the current culture.</summary>
    public static string Format(string key, params object?[] args)
        => string.Format(CultureInfo.CurrentCulture, Get(key), args);

    /// <summary>A category's display name.</summary>
    public static string Category(LedgerCategory category) => Get("Category_" + category);

    // Static properties so a view can bind them with {x:Static}.

    /// <summary>Card header.</summary>
    public static string CardTitle => Get(nameof(CardTitle));
    /// <summary>"Net".</summary>
    public static string Net => Get(nameof(Net));
    /// <summary>"Per hour".</summary>
    public static string PerHour => Get(nameof(PerHour));
    /// <summary>"Earned".</summary>
    public static string Earned => Get(nameof(Earned));
    /// <summary>"Spent".</summary>
    public static string Spent => Get(nameof(Spent));
    /// <summary>"Invested".</summary>
    public static string Invested => Get(nameof(Invested));
    /// <summary>"Duration".</summary>
    public static string Duration => Get(nameof(Duration));
    /// <summary>"Active time".</summary>
    public static string ActiveTime => Get(nameof(ActiveTime));
    /// <summary>"Top activity".</summary>
    public static string TopActivity => Get(nameof(TopActivity));
    /// <summary>"Biggest payout".</summary>
    public static string BiggestPayout => Get(nameof(BiggestPayout));
    /// <summary>"By activity".</summary>
    public static string Breakdown => Get(nameof(Breakdown));
    /// <summary>"Copy summary".</summary>
    public static string CopySummary => Get(nameof(CopySummary));
    /// <summary>"Dismiss".</summary>
    public static string Dismiss => Get(nameof(Dismiss));
    /// <summary>Header of the pinned end-of-session summary.</summary>
    public static string SummaryHeading => Get(nameof(SummaryHeading));
    /// <summary>"Copy as text" (the live ledger).</summary>
    public static string CopyLedger => Get(nameof(CopyLedger));
    /// <summary>Settings → Twitch: the session-earnings section toggle.</summary>
    public static string Setting_TwitchSessionEarnings => Get(nameof(Setting_TwitchSessionEarnings));
    /// <summary>Settings → Discord: the session-earnings toggle.</summary>
    public static string Setting_DiscordSessionEarnings => Get(nameof(Setting_DiscordSessionEarnings));
    /// <summary>Settings → Overlay: the credits-per-hour line toggle.</summary>
    public static string Setting_OverlayCreditsPerHour => Get(nameof(Setting_OverlayCreditsPerHour));
    /// <summary>The privacy note under each of those toggles.</summary>
    public static string Setting_SessionEarningsHint => Get(nameof(Setting_SessionEarningsHint));
}

/// <summary>Culture-aware formatting of ledger figures, shared by the card, the overlay, Discord and the CLI.</summary>
public static class SessionFormat
{
    /// <summary>Full credits with group separators: "1,234,567 cr" (or the culture's equivalent).</summary>
    public static string Credits(long credits)
        => SessionStrings.Format("CreditsFormat", credits.ToString("N0", CultureInfo.CurrentCulture));

    /// <summary>A short figure: 950, 12.4k, 12.4M, 1.25B, in the current culture.</summary>
    public static string Compact(double credits, bool signed = false)
    {
        var abs = Math.Abs(credits);
        var body = abs >= 1e9 ? SessionStrings.Format("CompactBillions", abs / 1e9)
                 : abs >= 1e6 ? SessionStrings.Format("CompactMillions", abs / 1e6)
                 : abs >= 1e4 ? SessionStrings.Format("CompactThousands", abs / 1e3)
                 : Math.Round(abs).ToString("N0", CultureInfo.CurrentCulture);
        var nf = NumberFormatInfo.CurrentInfo;
        return credits < 0 ? nf.NegativeSign + body : signed ? nf.PositiveSign + body : body;
    }

    /// <summary>"12.4M cr/h", or null when there is no rate yet.</summary>
    public static string? PerHour(double? perHour, bool signed = false)
        => perHour is double r ? SessionStrings.Format(signed ? "SignedPerHourFormat" : "PerHourFormat", Compact(r, signed)) : null;

    /// <summary>"2 h 05 min" or "42 min".</summary>
    public static string Duration(TimeSpan t)
    {
        var minutes = (long)Math.Round(Math.Max(0, t.TotalMinutes));
        return minutes >= 60
            ? SessionStrings.Format("DurationHoursMinutes", minutes / 60, minutes % 60)
            : SessionStrings.Format("DurationMinutes", minutes);
    }

    /// <summary>
    /// The end-of-session summary as plain text, ready to paste into Discord or Reddit: net, duration,
    /// per hour, top activity, biggest payout, and the per-activity breakdown.
    /// </summary>
    public static string SummaryText(LedgerSnapshot ledger) => string.Join(Environment.NewLine, SummaryLines(ledger));

    /// <summary>The lines of <see cref="SummaryText"/>.</summary>
    public static IReadOnlyList<string> SummaryLines(LedgerSnapshot ledger)
    {
        var lines = new List<string>
        {
            SessionStrings.Get("SummaryTitle"),
            SessionStrings.Format("SummaryLineNet",
                Credits(ledger.Net),
                Duration(ledger.Session?.Duration ?? TimeSpan.Zero),
                Duration(ledger.ActiveTime)),
            SessionStrings.Format("SummaryLinePerHour", PerHour(ledger.NetPerHour) ?? SessionStrings.Get("NoRateYet")),
        };
        if (ledger.TopActivity is { } top)
            lines.Add(SessionStrings.Format("SummaryLineTop", top.Category.DisplayName(), Credits(top.Total)));
        if (ledger.BiggestPayout is { } big)
            lines.Add(SessionStrings.Format("SummaryLineBiggest", Credits(big.Amount), big.Detail ?? big.Category.DisplayName()));
        lines.Add(SessionStrings.Format("SummaryLineEarned", Credits(ledger.Earned), Credits(ledger.Spent), Credits(ledger.Invested)));
        foreach (var c in ledger.Categories.Where(c => c.Category.IsEarning()))
            lines.Add(SessionStrings.Format("SummaryLineCategory", c.Category.DisplayName(), CategoryValue(c)));
        lines.Add(SessionStrings.Get("SummaryFooter"));
        return lines;
    }

    /// <summary>A category's total, with its own rate when it has one: "4,407,681 cr · 1.2M cr/h".</summary>
    public static string CategoryValue(LedgerCategoryTotal c)
        => PerHour(c.PerHour) is { } rate
            ? SessionStrings.Format("CategoryRateFormat", Credits(c.Total), rate)
            : Credits(c.Total);
}
