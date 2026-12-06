namespace EDNexus.Core.Ship;

/// <summary>
/// Builds a shareable coriolis.io build link straight from the journal's <c>Loadout</c> event — no
/// module catalog of our own is needed. Coriolis's importer recognises this shape directly (it detects
/// a raw journal loadout by the presence of a non-empty <c>Modules</c> array) and its desktop-app
/// integrations (e.g. EDMarketConnector) pass the event through unmodified: gzip the compact JSON, then
/// URL-safe base64 it into <c>coriolis.io/import?data=</c>.
/// </summary>
/// <seealso cref="EdsyShareLink"/>
public static class CoriolisShareLink
{
    /// <summary>The import endpoint; the encoded loadout follows it directly.</summary>
    public const string ImportUrl = "https://coriolis.io/import?data=";

    /// <summary>
    /// Build the share link from the raw text of a <c>Loadout</c> event, or null if it isn't a Loadout
    /// event or doesn't carry a module list Coriolis could import.
    /// </summary>
    public static string? Build(string? loadoutJson)
        => LoadoutLinkEncoding.ImportableLoadout(loadoutJson) is { } json
            ? ImportUrl + LoadoutLinkEncoding.Encode(json)
            : null;
}
