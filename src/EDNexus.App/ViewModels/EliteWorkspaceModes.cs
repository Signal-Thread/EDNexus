using EDNexus.App.Resources;
using EDNexus.Core.Modes;
using Nexus.UI.Dashboard;

namespace EDNexus.App.ViewModels;

/// <summary>The Elite activity modes (<see cref="ModeCatalog"/>) as the shared workspace tab strip needs them.</summary>
public sealed class EliteWorkspaceModes : IWorkspaceModes
{
    /// <summary>The one instance; it holds no state.</summary>
    public static EliteWorkspaceModes Instance { get; } = new();

    private EliteWorkspaceModes() { }

    /// <inheritdoc />
    public IReadOnlyList<string> ModeIds { get; } = ModeCatalog.All.Select(m => m.Id).ToList();

    /// <inheritdoc />
    public IReadOnlyList<string> DefaultCards(string modeId) => ModeCatalog.Find(modeId)?.DefaultCards ?? [];

    /// <inheritdoc />
    public string DisplayName(string modeId) => WorkspaceStrings.ModeName(modeId);
}

/// <summary>The Elite mode settings applied to the shared workspace tab strip.</summary>
public static class EliteWorkspaceTabs
{
    /// <summary>
    /// When modes are on, make sure every mode that is turned on has a tab (appended after the commander's own
    /// tabs, which are never renamed or moved). Never removes a tab.
    /// </summary>
    public static void ApplyModes(this WorkspaceTabs tabs, ModeSettings settings)
    {
        if (!settings.Enabled) return;
        tabs.ApplyModes(ModesOn(settings));
    }

    /// <summary>Reset every mode tab of a mode that is turned on, re-creating any that are missing.</summary>
    public static void ResetAllModeTabs(this WorkspaceTabs tabs, ModeSettings settings)
        => tabs.ResetAllModeTabs(ModesOn(settings));

    private static List<string> ModesOn(ModeSettings settings)
        => ModeCatalog.All.Where(m => settings.IsModeOn(m.Id)).Select(m => m.Id).ToList();
}
