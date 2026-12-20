using EDNexus.Core.Backup;
using EDNexus.Core.Settings;
using Nexus.UI.Services;
using StarCitizen.GameLog;

namespace EDNexus.App.Services;

/// <summary>The games whose keybinds EDNexus backs up: Elite Dangerous and (while it is still here) Star Citizen.</summary>
public static class AppKeybindSources
{
    /// <summary>The backup sources, reading the Star Citizen Game.log location from <paramref name="settings"/> at each run.</summary>
    public static IReadOnlyList<KeybindBackupSource> For(AppSettings settings) =>
    [
        new(KeybindSources.EliteDangerous, () => KeybindSources.EliteFiles(KeybindSources.EliteBindingFolders())),
        new(KeybindSources.StarCitizen, () => KeybindSources.StarCitizenFiles(StarCitizenChannelFolders(settings))),
    ];

    /// <summary>
    /// Star Citizen channel folders (LIVE, PTU, ...) that exist: those beside the Game.log chosen in settings,
    /// and every channel the Game.log finder knows about (launcher log, common install folders).
    /// </summary>
    private static IEnumerable<string> StarCitizenChannelFolders(AppSettings settings)
    {
        var dirs = new List<string>();
        var configured = settings.StarCitizen.GameLogPath;
        if (!string.IsNullOrWhiteSpace(configured) && Path.GetDirectoryName(configured) is { } channel)
        {
            // Its siblings too: a Game.log under LIVE means PTU may sit next to it.
            dirs.Add(channel);
            if (Path.GetDirectoryName(channel) is { } root)
                dirs.AddRange(GameLogPaths.Channels.Select(c => Path.Combine(root, c)));
        }
        dirs.AddRange(GameLogPaths.Candidates().Select(Path.GetDirectoryName).OfType<string>());
        return dirs.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists);
    }
}
