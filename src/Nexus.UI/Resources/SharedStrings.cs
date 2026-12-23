using System.Globalization;
using System.Resources;

namespace Nexus.UI.Resources;

/// <summary>
/// Typed access to <c>SharedStrings.resx</c>: the text of the shared UI pieces. Looked up per call against
/// <see cref="CultureInfo.CurrentUICulture"/>, so a translated <c>.resx</c> is all a new language needs.
/// </summary>
public static class SharedStrings
{
    private static readonly ResourceManager Resources =
        new("Nexus.UI.Resources.SharedStrings", typeof(SharedStrings).Assembly);

    /// <summary>Dialogs: cancel button.</summary>
    public static string Cancel => Get(nameof(Cancel));

    /// <summary>Dialogs: confirm button.</summary>
    public static string Confirm => Get(nameof(Confirm));

    /// <summary>A collapsed card's summary when the card has nothing to say yet.</summary>
    public static string NoCardData => Get(nameof(NoCardData));

    /// <summary>"{name} workspace": the screen-reader name of a tab.</summary>
    public static string TabAccessibleName(string name) => Get(nameof(TabAccessibleNameFormat)).Replace("{name}", name, StringComparison.Ordinal);

    /// <summary>"{name} workspace, activity mode".</summary>
    public static string TabModeAccessibleName(string name) => Get(nameof(TabModeAccessibleNameFormat)).Replace("{name}", name, StringComparison.Ordinal);

    // Keys used only through a format, kept as members so nameof() catches a rename.
    private const string TabAccessibleNameFormat = nameof(TabAccessibleNameFormat);
    private const string TabModeAccessibleNameFormat = nameof(TabModeAccessibleNameFormat);

    private static string Get(string key) => Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;
}
