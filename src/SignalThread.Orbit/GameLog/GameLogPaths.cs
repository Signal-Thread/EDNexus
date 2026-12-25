using System.Text.RegularExpressions;
using SignalThread.Internal;

namespace SignalThread.Orbit.GameLog;

/// <summary>
/// Finds Star Citizen's Game.log. Order: the <see cref="OverrideEnvVar"/> variable (a file or a channel folder),
/// then install folders named in the RSI Launcher's own log, then common install locations on every fixed drive.
/// When several channels exist (LIVE, PTU, ...) the most recently written Game.log wins.
/// </summary>
public static class GameLogPaths
{
    /// <summary>Set to a Game.log path or the folder holding it to skip detection.</summary>
    public const string OverrideEnvVar = "STARCITIZEN_GAMELOG";

    /// <summary>Channel folders the launcher installs side by side.</summary>
    public static readonly IReadOnlyList<string> Channels = ["LIVE", "PTU", "EPTU", "TECH-PREVIEW", "HOTFIX"];

    private static readonly string[] CommonRoots =
    [
        @"Program Files\Roberts Space Industries\StarCitizen",
        @"Roberts Space Industries\StarCitizen",
        @"Games\Roberts Space Industries\StarCitizen",
        @"StarCitizen",
        @"Games\StarCitizen",
    ];

    private static readonly Regex LauncherPath = new(
        @"(?<p>[A-Za-z]:[\\/][^""'\r\n]*?StarCitizen)(?=[\\/](?:LIVE|PTU|EPTU|TECH-PREVIEW|HOTFIX)\b|[""'\s,)\]]|$)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The Game.log to follow, or null when none was found.</summary>
    public static string? Resolve() => Candidates().Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();

    /// <summary>Every place a Game.log might be, best guesses first. Paths may not exist.</summary>
    public static IEnumerable<string> Candidates()
    {
        var env = Environment.GetEnvironmentVariable(OverrideEnvVar);
        if (!string.IsNullOrWhiteSpace(env))
        {
            yield return Directory.Exists(env) ? Path.Combine(env, "Game.log") : env;
            yield break;
        }

        foreach (var root in LauncherInstallRoots().Concat(DriveRoots()).Distinct(StringComparer.OrdinalIgnoreCase))
            foreach (var ch in Channels)
                yield return Path.Combine(root, ch, "Game.log");
    }

    /// <summary>StarCitizen folders mentioned in <c>%APPDATA%\rsilauncher\logs\log.log</c>.</summary>
    internal static IEnumerable<string> LauncherInstallRoots()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrEmpty(appData)) return [];
        var log = Path.Combine(appData, "rsilauncher", "logs", "log.log");
        try
        {
            return File.Exists(log) ? ParseLauncherLog(File.ReadAllText(log)) : [];
        }
        catch (IOException ex) { LibraryFaults.Report("Game.log: find the game", ex); return []; }
        catch (UnauthorizedAccessException ex) { LibraryFaults.Report("Game.log: find the game", ex); return []; }
    }

    /// <summary>Pulls <c>X:\...\StarCitizen</c> folders out of the launcher log's text, newest mention first.</summary>
    internal static IReadOnlyList<string> ParseLauncherLog(string text)
        => LauncherPath.Matches(text).Select(m => m.Groups["p"].Value.Replace("\\\\", "\\").TrimEnd('\\', '/'))
            .Reverse().Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static IEnumerable<string> DriveRoots()
    {
        if (!OperatingSystem.IsWindows()) yield break;
        DriveInfo[] drives;
        try { drives = DriveInfo.GetDrives(); } catch (IOException ex) { LibraryFaults.Report("Game.log: find the game", ex); yield break; }
        foreach (var d in drives)
        {
            if (d.DriveType != DriveType.Fixed) continue;
            foreach (var r in CommonRoots) yield return Path.Combine(d.RootDirectory.FullName, r);
        }
    }
}
