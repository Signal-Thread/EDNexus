using Nexus.Core.Telemetry;
using SignalThread.Elite.Journal;
using Nexus.Core.Backup;

namespace EDNexus.Core.Backup;

/// <summary>Finds the keybind files of Elite Dangerous.</summary>
public static class KeybindSources
{
    /// <summary>Snapshot folder name for Elite Dangerous.</summary>
    public const string EliteDangerous = "Elite Dangerous";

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
