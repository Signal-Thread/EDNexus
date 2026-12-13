using System.Globalization;
using System.Resources;

namespace EDNexus.App.Resources;

/// <summary>
/// Typed access to <c>WorkspaceStrings.resx</c>: the workspace tab strip, its menus and dialogs, and the
/// activity-mode names and settings. Looked up per call against <see cref="CultureInfo.CurrentUICulture"/>,
/// so a translated <c>.resx</c> is all a new language needs. Formats use named placeholders.
/// </summary>
public static class WorkspaceStrings
{
    private static readonly ResourceManager Resources =
        new("EDNexus.App.Resources.WorkspaceStrings", typeof(WorkspaceStrings).Assembly);

    /// <summary>The mode's display name ("Combat"), or the id itself for an unknown mode.</summary>
    public static string ModeName(string modeId) => Resources.GetString("Mode_" + modeId, CultureInfo.CurrentUICulture) ?? modeId;

    /// <summary>One line on what triggers the mode, for Settings.</summary>
    public static string ModeHint(string modeId) => Resources.GetString("ModeHint_" + modeId, CultureInfo.CurrentUICulture) ?? "";

    /// <summary>"{name} workspace": the screen-reader name of a tab.</summary>
    public static string TabAccessibleName(string name) => Format(nameof(TabAccessibleNameFormat), ("name", name));

    /// <summary>"{name} workspace, activity mode".</summary>
    public static string TabModeAccessibleName(string name) => Format(nameof(TabModeAccessibleNameFormat), ("name", name));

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
    /// <summary>Tab menu: reset a mode tab's cards.</summary>
    public static string MenuResetModeCards => Get(nameof(MenuResetModeCards));
    /// <summary>Tab menu: delete.</summary>
    public static string MenuDelete => Get(nameof(MenuDelete));
    /// <summary>Rename dialog: confirm button.</summary>
    public static string RenameOk => Get(nameof(RenameOk));
    /// <summary>Dialogs: cancel button.</summary>
    public static string Cancel => Get(nameof(Cancel));
    /// <summary>Dialogs: confirm button.</summary>
    public static string Confirm => Get(nameof(Confirm));
    /// <summary>Card picker heading.</summary>
    public static string CardsHeader => Get(nameof(CardsHeader));

    /// <summary>Card picker window title for a tab.</summary>
    public static string CardsTitle(string name) => Format(nameof(CardsTitleFormat), ("name", name));

    /// <summary>Confirmation before deleting an ordinary tab.</summary>
    public static string ConfirmDelete(string name) => Format(nameof(ConfirmDeleteFormat), ("name", name));
    /// <summary>Confirmation before deleting a mode tab.</summary>
    public static string ConfirmDeleteMode(string name) => Format(nameof(ConfirmDeleteModeFormat), ("name", name));
    /// <summary>Confirmation before resetting a mode tab's cards.</summary>
    public static string ConfirmReset(string name) => Format(nameof(ConfirmResetFormat), ("name", name));
    /// <summary>Confirmation before resetting every mode tab.</summary>
    public static string ConfirmResetAll => Get(nameof(ConfirmResetAll));

    /// <summary>Settings section heading.</summary>
    public static string SettingsHeader => Get(nameof(SettingsHeader));
    /// <summary>Settings section intro.</summary>
    public static string SettingsIntro => Get(nameof(SettingsIntro));
    /// <summary>Master switch label.</summary>
    public static string SettingsEnabled => Get(nameof(SettingsEnabled));
    /// <summary>Auto-switch label.</summary>
    public static string SettingsAutoSwitch => Get(nameof(SettingsAutoSwitch));
    /// <summary>"Reset all mode tabs" button.</summary>
    public static string SettingsResetAll => Get(nameof(SettingsResetAll));
    /// <summary>Status line after resetting all mode tabs.</summary>
    public static string SettingsResetDone => Get(nameof(SettingsResetDone));

    // Keys used only through Format, kept as members so nameof() catches a rename.
    private const string TabAccessibleNameFormat = nameof(TabAccessibleNameFormat);
    private const string TabModeAccessibleNameFormat = nameof(TabModeAccessibleNameFormat);
    private const string ConfirmDeleteFormat = nameof(ConfirmDeleteFormat);
    private const string ConfirmDeleteModeFormat = nameof(ConfirmDeleteModeFormat);
    private const string ConfirmResetFormat = nameof(ConfirmResetFormat);
    private const string CardsTitleFormat = nameof(CardsTitleFormat);

    private static string Get(string key)
        => Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    private static string Format(string key, params (string Name, object? Value)[] args)
        => ShipCardStrings.Fill(Get(key), args);
}
