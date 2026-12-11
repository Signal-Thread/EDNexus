using System.Globalization;
using System.Resources;

namespace EDNexus.App.Resources;

/// <summary>
/// Typed access to <c>ColonisationCardStrings.resx</c>: the player-facing text of the Colonisation card's
/// shared-project block and its adopt-by-id panel. Looked up per call against
/// <see cref="CultureInfo.CurrentUICulture"/>, so adding a translated <c>.resx</c> is all a new language
/// needs. Formats use named placeholders so a translation can reorder them.
/// </summary>
public static class ColonisationCardStrings
{
    private static readonly ResourceManager Resources =
        new("EDNexus.App.Resources.ColonisationCardStrings", typeof(ColonisationCardStrings).Assembly);

    /// <summary>Placeholder of the adopt box.</summary>
    public static string AdoptPlaceholder => Get(nameof(AdoptPlaceholder));

    /// <summary>"Adopt"</summary>
    public static string AdoptButton => Get(nameof(AdoptButton));

    /// <summary>Tooltip of the adopt button.</summary>
    public static string AdoptTip => Get(nameof(AdoptTip));

    /// <summary>Developer mode: the button that fills in a sample link.</summary>
    public static string AdoptSampleButton => Get(nameof(AdoptSampleButton));

    /// <summary>Tooltip of <see cref="AdoptSampleButton"/>.</summary>
    public static string AdoptSampleTip => Get(nameof(AdoptSampleTip));

    /// <summary>The pasted text is neither a build id nor a Raven Colonial link.</summary>
    public static string AdoptInvalid => Get(nameof(AdoptInvalid));

    /// <summary>The id is well formed but Raven Colonial does not know it.</summary>
    public static string AdoptUnknown(string id) => Format(nameof(AdoptUnknown), ("id", id));

    /// <summary>The lookup itself failed.</summary>
    public static string AdoptFailed(string error) => Format(nameof(AdoptFailed), ("error", error));

    /// <summary>The commander has turned the shared-project lookup off.</summary>
    public static string AdoptLookupOff => Get(nameof(AdoptLookupOff));

    /// <summary>Confirmation after a successful adopt.</summary>
    public static string AdoptedOk(string name) => Format(nameof(AdoptedOk), ("name", name));

    /// <summary>"Unadopt"</summary>
    public static string Unadopt => Get(nameof(Unadopt));

    /// <summary>Tooltip of <see cref="Unadopt"/>.</summary>
    public static string UnadoptTip => Get(nameof(UnadoptTip));

    /// <summary>Picker entry for an adopted project with no local depot.</summary>
    public static string AdoptedChoice(string name, string? system) => string.IsNullOrWhiteSpace(system)
        ? Format(nameof(AdoptedChoiceNoSystem), ("name", name))
        : Format(nameof(AdoptedChoice), ("name", name), ("system", system));

    /// <summary>Heading of an adopted project shown on its own.</summary>
    public static string AdoptedTitle(string name, string? system) => string.IsNullOrWhiteSpace(system) || system == name
        ? name
        : Format(nameof(AdoptedTitle), ("name", name), ("system", system));

    /// <summary>Explains where an adopted project's figures come from.</summary>
    public static string AdoptedNote => Get(nameof(AdoptedNote));

    /// <summary>Shown while an adopted project's totals are being fetched.</summary>
    public static string AdoptedLoading => Get(nameof(AdoptedLoading));

    /// <summary>The adopted project has disappeared from Raven Colonial.</summary>
    public static string AdoptedGone => Get(nameof(AdoptedGone));

    /// <summary>Fetching an adopted project's totals failed.</summary>
    public static string AdoptedUnavailable(string error) => Format(nameof(AdoptedUnavailable), ("error", error));

    /// <summary>The lookup is off, so an adopted project cannot be shown.</summary>
    public static string AdoptedLookupOff => Get(nameof(AdoptedLookupOff));

    /// <summary>"{count} commodities · {remaining} t remaining"</summary>
    public static string AdoptedSummary(int count, long remaining) => Format(nameof(AdoptedSummary),
        ("count", count.ToString("N0", CultureInfo.CurrentCulture)),
        ("remaining", remaining.ToString("N0", CultureInfo.CurrentCulture)));

    /// <summary>"Complete"</summary>
    public static string StatusComplete => Get(nameof(StatusComplete));

    /// <summary>Delivery progress, 0..1, as a percentage with up to one decimal.</summary>
    public static string StatusPercent(double fraction) => Format(nameof(StatusPercent),
        ("percent", (fraction * 100).ToString("0.#", CultureInfo.CurrentCulture)));

    /// <summary>The shared block's heading: the project name, plus who started it when known.</summary>
    public static string SharedTitle(string name, string? architect) => string.IsNullOrWhiteSpace(architect)
        ? name
        : Format(nameof(SharedTitleWithArchitect), ("name", name), ("architect", architect));

    /// <summary>The shared tracker considers the build finished.</summary>
    public static string SharedComplete => Get(nameof(SharedComplete));

    /// <summary>"Squadron-wide: {remaining} t still needed · {delivered} of {total} t delivered"</summary>
    public static string SharedSquadron(int remaining, int delivered, int total) => Format(nameof(SharedSquadron),
        ("remaining", remaining.ToString("N0", CultureInfo.CurrentCulture)),
        ("delivered", delivered.ToString("N0", CultureInfo.CurrentCulture)),
        ("total", total.ToString("N0", CultureInfo.CurrentCulture)));

    /// <summary>Who is working the build, and where the figures came from.</summary>
    public static string SharedContributors(IReadOnlyList<string> contributors, string source) => contributors.Count switch
    {
        0 => source,
        1 => Format(nameof(SharedOneContributor), ("name", contributors[0]), ("source", source)),
        var n => Format(nameof(SharedManyContributors), ("count", n.ToString("N0", CultureInfo.CurrentCulture)), ("source", source)),
    };

    // Keys used only through Format, kept as members so nameof() catches a rename.
    private const string AdoptedChoiceNoSystem = nameof(AdoptedChoiceNoSystem);
    private const string SharedTitleWithArchitect = nameof(SharedTitleWithArchitect);
    private const string SharedOneContributor = nameof(SharedOneContributor);
    private const string SharedManyContributors = nameof(SharedManyContributors);

    private static string Get(string key)
        => Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    private static string Format(string key, params (string Name, object? Value)[] args)
        => ShipCardStrings.Fill(Get(key), args);
}
