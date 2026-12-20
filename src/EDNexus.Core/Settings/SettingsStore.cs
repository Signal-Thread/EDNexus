using Nexus.Core.Settings;

namespace EDNexus.Core.Settings;

/// <summary>
/// Loads and saves <see cref="AppSettings"/> as JSON under the per-user app-data folder. The file
/// handling (atomic save, backup, quarantine, owner-only permissions) is the shared
/// <see cref="SettingsFileStore"/>; this adds where the Elite app keeps its file.
/// </summary>
public sealed class SettingsStore : SettingsFileStore<AppSettings>
{
    /// <param name="path">
    /// The settings file, or null for <see cref="DefaultPath"/>. Only the default path migrates a file
    /// left at <see cref="LegacyDefaultPath"/>.
    /// </param>
    public SettingsStore(string? path = null)
        : base(path ?? DefaultPath(), path is null ? LegacyDefaultPath() : null)
    {
    }

    /// <summary>The settings file's default location.</summary>
    public static string DefaultPath()
    {
        // Settings live under the per-user data folder (LocalAppData\EDNexus on Windows;
        // $XDG_DATA_HOME/EDNexus, i.e. ~/.local/share/EDNexus by default, on Linux;
        // ~/Library/Application Support/EDNexus on macOS — see AppDataPaths), beside the plugins
        // folder — deliberately NOT the install directory (read-only for normal users) and NOT
        // Documents, which is commonly cloud-synced (OneDrive Known Folder Move): that would copy
        // the settings — including the Inara API key — off-machine and invite sync conflicts on a
        // frequently rewritten file.
        var dir = System.IO.Path.Combine(AppDataPaths.AppDataDirectory() ?? "", EDNexusApp.Identity.DataFolderName);
        return System.IO.Path.Combine(dir, "settings.json");
    }

    /// <summary>Where settings lived before moving out of Documents (see <see cref="DefaultPath"/>).</summary>
    public static string LegacyDefaultPath()
    {
        var dir = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "EDNexus");
        return System.IO.Path.Combine(dir, "settings.json");
    }
}
