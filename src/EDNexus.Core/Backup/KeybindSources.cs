using EDNexus.Core.Journal;

namespace EDNexus.Core.Backup;

/// <summary>One file to back up: where it is, and where it goes inside the game's snapshot folder.</summary>
/// <param name="FullPath">The file on disk.</param>
/// <param name="RelativePath">Its path inside a snapshot, with <c>/</c> separators.</param>
public sealed record KeybindFile(string FullPath, string RelativePath);

/// <summary>Finds the keybind files of Elite Dangerous and Star Citizen.</summary>
public static class KeybindSources
{
    /// <summary>Snapshot folder name for Elite Dangerous.</summary>
    public const string EliteDangerous = "Elite Dangerous";

    /// <summary>Snapshot folder name for Star Citizen.</summary>
    public const string StarCitizen = "Star Citizen";

    // Bindings are a few hundred KB at most; anything bigger in these folders is not a keybind file.
    private const long MaxFileBytes = 8 * 1024 * 1024;

    private static readonly string BindingsRelative =
        Path.Combine("Frontier Developments", "Elite Dangerous", "Options", "Bindings");

    /// <summary>
    /// Folders Elite Dangerous may keep its bindings in, best first: <c>%LOCALAPPDATA%\Frontier Developments\
    /// Elite Dangerous\Options\Bindings</c> on Windows, and the same folder inside the Steam Proton prefix on Linux.
    /// </summary>
    public static IEnumerable<string> EliteBindingFolders()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (OperatingSystem.IsWindows() && !string.IsNullOrEmpty(local))
            yield return Path.Combine(local, BindingsRelative);
        foreach (var user in JournalPaths.ProtonUserFolders())
            yield return Path.Combine(user, "AppData", "Local", BindingsRelative);
    }

    /// <summary>
    /// Elite Dangerous's bindings: every <c>.binds</c> and <c>.start</c> file (custom presets and the
    /// <c>StartPreset*.start</c> files that pick them) in the first folder of <paramref name="folders"/> that exists.
    /// </summary>
    public static IReadOnlyList<KeybindFile> EliteFiles(IEnumerable<string> folders)
    {
        foreach (var folder in folders)
        {
            if (!Directory.Exists(folder)) continue;
            return SafeFiles(folder, "*", SearchOption.TopDirectoryOnly)
                .Where(f => f.EndsWith(".binds", StringComparison.OrdinalIgnoreCase)
                         || f.EndsWith(".start", StringComparison.OrdinalIgnoreCase))
                .Select(f => new KeybindFile(f, Path.GetFileName(f)))
                .ToList();
        }
        return [];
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
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }

    private static bool Small(string file)
    {
        try { return new FileInfo(file).Length <= MaxFileBytes; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
