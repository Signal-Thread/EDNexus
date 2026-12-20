using EDNexus.Core.Backup;
using Nexus.UI.Services;

namespace EDNexus.App.Services;

/// <summary>The games whose keybinds EDNexus backs up: Elite Dangerous.</summary>
public static class AppKeybindSources
{
    /// <summary>The backup sources.</summary>
    public static IReadOnlyList<KeybindBackupSource> For() =>
    [
        new(KeybindSources.EliteDangerous, () => KeybindSources.EliteFiles(KeybindSources.EliteBindingFolders())),
    ];
}
