using System.Globalization;

namespace SignalThread.Elite.RavenColonial;

/// <summary>
/// Reads the id of a Raven Colonial project out of what a commander pastes: either the bare build id
/// (a GUID, e.g. <c>098d851d-883a-4e01-9979-810bcc1f51d2</c>) or the share link the site copies,
/// <c>https://ravencolonial.com/#build=098d851d-883a-4e01-9979-810bcc1f51d2</c>.
/// </summary>
/// <remarks>
/// The site's own "copy link" writes <c>https://ravencolonial.com/#build={buildId}</c>, and the project
/// API is <c>GET /api/project/{buildId}</c>. Parsing is pure and offline; whether the id names a real
/// project is for <see cref="RavenColonialClient.GetProjectAsync"/> to say.
/// </remarks>
public static class RavenBuildId
{
    /// <summary>The public site a share link points at.</summary>
    public const string SiteHost = "ravencolonial.com";

    /// <summary>
    /// The build id in <paramref name="input"/>, normalised to lower-case hyphenated form, or false when
    /// it is neither a GUID nor a Raven Colonial link carrying one.
    /// </summary>
    public static bool TryParse(string? input, out string buildId)
    {
        buildId = "";
        if (string.IsNullOrWhiteSpace(input)) return false;

        // Pasted text often arrives wrapped in quotes or angle brackets (chat clients, markdown).
        var text = input.Trim().Trim('"', '\'', '<', '>', '(', ')').Trim();
        if (text.Length == 0 || text.Length > 2048) return false;

        if (TryGuid(text, out buildId)) return true;
        return TryFromLink(text, out buildId);
    }

    /// <summary>The share link for a build id, as the site itself writes it.</summary>
    public static string ToLink(string buildId) => $"https://{SiteHost}/#build={Uri.EscapeDataString(buildId.Trim())}";

    private static bool TryFromLink(string text, out string buildId)
    {
        buildId = "";

        // "ravencolonial.com/#build=..." without a scheme is still a link.
        if (!text.Contains("://", StringComparison.Ordinal)) text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) return false;

        // Only the site's own links: an id lifted from some other host is more likely a mistake.
        var host = uri.Host.ToLowerInvariant();
        if (host != SiteHost && !host.EndsWith("." + SiteHost, StringComparison.Ordinal)) return false;

        // The SPA keeps its route in the fragment ("#build=<id>"); accept a query form too.
        return TryBuildParameter(uri.Fragment, out buildId) || TryBuildParameter(uri.Query, out buildId);
    }

    private static bool TryBuildParameter(string part, out string buildId)
    {
        buildId = "";
        if (string.IsNullOrEmpty(part)) return false;

        foreach (var pair in part.TrimStart('#', '?', '/').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            if (eq <= 0) continue;
            if (!pair[..eq].Equals("build", StringComparison.OrdinalIgnoreCase)) continue;
            return TryGuid(Uri.UnescapeDataString(pair[(eq + 1)..]), out buildId);
        }
        return false;
    }

    private static bool TryGuid(string text, out string buildId)
    {
        buildId = "";
        // "D" (hyphenated), "B" (braced) and "N" (32 digits) are all unambiguous spellings of a GUID.
        foreach (var format in new[] { "D", "B", "N" })
            if (Guid.TryParseExact(text.Trim(), format, out var guid))
            {
                if (guid == Guid.Empty) return false;
                buildId = guid.ToString("D", CultureInfo.InvariantCulture);
                return true;
            }
        return false;
    }
}
