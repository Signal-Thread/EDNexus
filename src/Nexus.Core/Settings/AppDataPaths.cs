namespace Nexus.Core.Settings;

/// <summary>
/// The per-user data folder that holds each app's own folder (<c>EDNexus</c>: settings, caches,
/// plugins). One place decides it, so the Elite app's settings file (<c>EDNexus.Core.Settings.SettingsStore.DefaultPath</c>)
/// and the plugins root (<c>EDNexus.Plugins.Hosting.PluginPaths.DefaultRoot</c>) always sit side by side.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description><b>Windows:</b> <see cref="Environment.SpecialFolder.LocalApplicationData"/>, i.e. <c>%LOCALAPPDATA%</c>.</description></item>
/// <item><description><b>Linux:</b> <see cref="Environment.SpecialFolder.LocalApplicationData"/>, which .NET resolves to
/// <c>$XDG_DATA_HOME</c> when that is set to an absolute path, and to <c>~/.local/share</c> otherwise.</description></item>
/// <item><description><b>macOS:</b> <c>~/Library/Application Support</c>, chosen explicitly rather than left to .NET.
/// It is the same folder .NET 8 and later report for <see cref="Environment.SpecialFolder.LocalApplicationData"/>
/// there (before .NET 8 it was <c>~/.local/share</c>), and EDNexus has only ever targeted .NET 8 or later,
/// so spelling it out moves nobody's data. <c>$XDG_DATA_HOME</c> is not consulted on macOS.</description></item>
/// </list>
/// When the OS reports no such folder (some minimal Linux environments), <c>~/.local/share</c> under
/// the home folder is used; with no home folder either, there is none (<see langword="null"/>).
/// </remarks>
public static class AppDataPaths
{
    /// <summary>The per-user data folder for this OS (see the remarks), or <see langword="null"/> when none can be determined.</summary>
    public static string? AppDataDirectory() => AppDataDirectory(OperatingSystem.IsMacOS(), Environment.GetFolderPath);

    /// <summary>As <see cref="AppDataDirectory()"/>, with the OS check and folder lookup injectable for tests.</summary>
    internal static string? AppDataDirectory(bool isMacOS, Func<Environment.SpecialFolder, string> getFolderPath)
    {
        ArgumentNullException.ThrowIfNull(getFolderPath);
        var home = getFolderPath(Environment.SpecialFolder.UserProfile);
        if (isMacOS && !string.IsNullOrEmpty(home))
            return Path.Combine(home, "Library", "Application Support");

        var appData = getFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrEmpty(appData))
            return appData;

        return string.IsNullOrEmpty(home) ? null : Path.Combine(home, ".local", "share");
    }
}
