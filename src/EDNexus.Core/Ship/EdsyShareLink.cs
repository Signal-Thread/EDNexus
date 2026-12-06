namespace EDNexus.Core.Ship;

/// <summary>
/// Builds an edsy.org link that opens a journal <c>Loadout</c> in EDSY, engineering and experimental
/// effects included (EDSY reads them straight from the event's <c>Engineering</c> blocks).
/// </summary>
/// <remarks>
/// <para>
/// Format: <c>https://edsy.org/#/I=</c> followed by the <c>Loadout</c> JSON, gzipped and base64-encoded
/// with the URL-safe alphabet and <c>=</c> written as <c>%3D</c> (the same packing as
/// <see cref="CoriolisShareLink"/>; both share <c>LoadoutLinkEncoding</c>).
/// </para>
/// <para>
/// Sources, checked December 2026:
/// <list type="bullet">
/// <item>EDSY's own client (<c>https://edsy.org/edsy.js</c>): <c>processURLHash</c> routes an
/// <c>I=</c> hash block to <c>importData</c>, which URI-decodes the text, base64-decodes it (either
/// alphabet, padding optional), inflates it with pako, and accepts a journal object whose
/// <c>event</c> is <c>Loadout</c>.</item>
/// <item>EDMarketConnector's core EDSY plugin (<c>plugins/edsy.py</c> with
/// <c>plugins/common_coreutils.py</c>, github.com/EDCD/EDMarketConnector), the integration most
/// players use: it builds links on the same <c>https://edsy.org/#/I=</c> base with gzip + URL-safe
/// base64 and <c>%3D</c> padding.</item>
/// </list>
/// This is a clean-room implementation from that description; no code was copied.
/// </para>
/// </remarks>
public static class EdsyShareLink
{
    /// <summary>The import entry point; the encoded loadout follows it directly in the URL fragment.</summary>
    public const string ImportUrl = "https://edsy.org/#/I=";

    /// <summary>
    /// Build the EDSY link from the raw text of a <c>Loadout</c> event, or null if it isn't a Loadout
    /// event or doesn't carry a module list EDSY could import.
    /// </summary>
    public static string? Build(string? loadoutJson)
        => LoadoutLinkEncoding.ImportableLoadout(loadoutJson) is { } json
            ? ImportUrl + LoadoutLinkEncoding.Encode(json)
            : null;
}
