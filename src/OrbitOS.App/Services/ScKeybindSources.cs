using Nexus.Core.Backup;
using Nexus.Core.Telemetry;
using Nexus.UI.Services;
using SignalThread.Orbit.GameLog;
using OrbitOS.App.Settings;

namespace OrbitOS.App.Services;

/// <summary>Finds Star Citizen's keybind files, the one game OrbitOS backs up.</summary>
public static class ScKeybindSources
{
    /// <summary>Snapshot folder name for Star Citizen.</summary>
    public const string StarCitizen = "Star Citizen";

    // Bindings are a few hundred KB at most; anything bigger in these folders is not a keybind file.
    private const long MaxFileBytes = 8 * 1024 * 1024;

    /// <summary>The backup sources, reading the Game.log location from <paramref name="settings"/> at each run.</summary>
    public static IReadOnlyList<KeybindBackupSource> For(OrbitOSSettings settings) =>
    [
        new(StarCitizen, () => StarCitizenFiles(ChannelFolders(settings.GameLogPath))),
    ];

    /// <summary>
    /// Star Citizen channel folders (LIVE, PTU, ...) that exist: those beside <paramref name="configuredGameLog"/>,
    /// and every channel the Game.log finder knows about (launcher log, common install folders).
    /// </summary>
    internal static IEnumerable<string> ChannelFolders(string? configuredGameLog)
    {
        var dirs = new List<string>();
        if (!string.IsNullOrWhiteSpace(configuredGameLog) && Path.GetDirectoryName(configuredGameLog) is { } channel)
        {
            // Its siblings too: a Game.log under LIVE means PTU may sit next to it.
            dirs.Add(channel);
            if (Path.GetDirectoryName(channel) is { } root)
                dirs.AddRange(GameLogPaths.Channels.Select(c => Path.Combine(root, c)));
        }
        dirs.AddRange(GameLogPaths.Candidates().Select(Path.GetDirectoryName).OfType<string>());
        return dirs.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists);
    }

    /// <summary>
    /// Star Citizen's bindings in each channel folder (<c>...\StarCitizen\LIVE</c>, <c>PTU</c>, ...): the active
    /// profile <c>user\client\0\Profiles\default\actionmaps.xml</c> and the layouts exported from the game's
    /// options to <c>user\client\0\Controls\Mappings</c>. Stored as <c>&lt;channel&gt;/Profiles/...</c> and
    /// <c>&lt;channel&gt;/Mappings/...</c>.
    /// </summary>
    public static IReadOnlyList<KeybindFile> StarCitizenFiles(IEnumerable<string> channelFolders)
    {
        var files = new List<KeybindFile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var channelDir in channelFolders)
        {
            var full = channelDir.TrimEnd('\\', '/');
            var channel = Path.GetFileName(full);
            if (string.IsNullOrEmpty(channel) || !seen.Add(channel) || !Directory.Exists(full)) continue;

            var client = Path.Combine(full, "user", "client", "0");
            var actionmaps = Path.Combine(client, "Profiles", "default", "actionmaps.xml");
            if (File.Exists(actionmaps) && Small(actionmaps))
                files.Add(new KeybindFile(actionmaps, $"{channel}/Profiles/default/actionmaps.xml"));

            var mappings = Path.Combine(client, "Controls", "Mappings");
            if (Directory.Exists(mappings))
                foreach (var f in SafeFiles(mappings, "*.xml", SearchOption.TopDirectoryOnly))
                    files.Add(new KeybindFile(f, $"{channel}/Mappings/{Path.GetFileName(f)}"));
        }
        return files;
    }

    private static IEnumerable<string> SafeFiles(string folder, string pattern, SearchOption option)
    {
        try
        {
            return Directory.EnumerateFiles(folder, pattern, option).Where(Small).ToList();
        }
        catch (IOException ex) { Failures.Report("Keybind backup: list files", ex); return []; }
        catch (UnauthorizedAccessException ex) { Failures.Report("Keybind backup: list files", ex); return []; }
    }

    private static bool Small(string file)
    {
        try { return new FileInfo(file).Length <= MaxFileBytes; }
        catch (IOException ex) { Failures.Report("Keybind backup: list files", ex); return false; }
        catch (UnauthorizedAccessException ex) { Failures.Report("Keybind backup: list files", ex); return false; }
    }
}
