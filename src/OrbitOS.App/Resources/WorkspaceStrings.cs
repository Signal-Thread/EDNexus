using System.Globalization;
using System.Resources;

namespace OrbitOS.App.Resources;

/// <summary>
/// Typed access to <c>WorkspaceStrings.resx</c>: the dashboard's workspace tab menus and dialogs (the shared tab
/// names and dialog buttons are in <c>Nexus.UI.Resources.SharedStrings</c>). OrbitOS has no activity modes, so
/// unlike EDNexus's copy there are no mode names here. Looked up per call against
/// <see cref="CultureInfo.CurrentUICulture"/>; formats use named placeholders.
/// </summary>
public static class WorkspaceStrings
{
    private static readonly ResourceManager Resources =
        new("OrbitOS.App.Resources.WorkspaceStrings", typeof(WorkspaceStrings).Assembly);

    /// <summary>Tooltip on the "+" button.</summary>
    public static string AddTabTip => Get(nameof(AddTabTip));
    /// <summary>Tab menu: rename.</summary>
    public static string MenuRename => Get(nameof(MenuRename));
    /// <summary>Tab menu: card picker.</summary>
    public static string MenuCards => Get(nameof(MenuCards));
    /// <summary>Tab menu: move left.</summary>
    public static string MenuMoveLeft => Get(nameof(MenuMoveLeft));
    /// <summary>Tab menu: move right.</summary>
    public static string MenuMoveRight => Get(nameof(MenuMoveRight));
    /// <summary>Tab menu: delete.</summary>
    public static string MenuDelete => Get(nameof(MenuDelete));
    /// <summary>Tab menu: put the tab's cards back to their defaults.</summary>
    public static string MenuResetCards => Get(nameof(MenuResetCards));
    /// <summary>Tab menu and Settings: put every tab back to the built-in layout.</summary>
    public static string MenuResetAll => Get(nameof(MenuResetAll));
    /// <summary>Confirmation before resetting every tab.</summary>
    public static string ConfirmResetAll => Get(nameof(ConfirmResetAll));
    /// <summary>Rename dialog: confirm button.</summary>
    public static string RenameOk => Get(nameof(RenameOk));

    /// <summary>Card picker window title for a tab.</summary>
    public static string CardsTitle(string name) => Format(nameof(CardsTitleFormat), ("name", name));

    /// <summary>Confirmation before deleting a tab.</summary>
    public static string ConfirmDelete(string name) => Format(nameof(ConfirmDeleteFormat), ("name", name));

    // Keys used only through Format, kept as members so nameof() catches a rename.
    private const string ConfirmDeleteFormat = nameof(ConfirmDeleteFormat);
    private const string CardsTitleFormat = nameof(CardsTitleFormat);

    private static string Get(string key)
        => Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    private static string Format(string key, params (string Name, object? Value)[] args)
    {
        var text = Get(key);
        foreach (var (name, value) in args)
            text = text.Replace("{" + name + "}", Convert.ToString(value, CultureInfo.CurrentCulture), StringComparison.Ordinal);
        return text;
    }
}
