namespace EDNexus.Core.Backup;

/// <summary>Finds the signed-in user's OneDrive folder and the default keybind backup folder inside it.</summary>
public static class OneDrivePaths
{
    /// <summary>The backup folder under OneDrive when the settings name none.</summary>
    public static readonly string DefaultRelativeFolder = Path.Combine("Backups", "EDNexus", "Keybinds");

    /// <summary>
    /// The OneDrive folder, or null when there is none. The OneDrive client sets <c>%OneDrive%</c> (and
    /// <c>%OneDriveConsumer%</c> / <c>%OneDriveCommercial%</c> for personal and work accounts); the personal
    /// account wins when both exist. Falls back to <c>%USERPROFILE%\OneDrive</c> when it exists.
    /// </summary>
    public static string? Resolve() => Resolve(Environment.GetEnvironmentVariable,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Directory.Exists);

    /// <summary>As <see cref="Resolve()"/>, with the environment and file system injectable for tests.</summary>
    internal static string? Resolve(Func<string, string?> getEnv, string? home, Func<string, bool> dirExists)
    {
        foreach (var name in new[] { "OneDriveConsumer", "OneDrive", "OneDriveCommercial" })
        {
            var value = getEnv(name);
            if (!string.IsNullOrWhiteSpace(value) && dirExists(value)) return value;
        }
        if (string.IsNullOrEmpty(home)) return null;
        var guess = Path.Combine(home, "OneDrive");
        return dirExists(guess) ? guess : null;
    }

    /// <summary>
    /// The folder backups go to: <paramref name="configured"/> when set, else the default folder under
    /// OneDrive, else null (no OneDrive and nothing configured).
    /// </summary>
    public static string? BackupFolder(string? configured) => BackupFolder(configured, Resolve());

    internal static string? BackupFolder(string? configured, string? oneDrive)
    {
        if (!string.IsNullOrWhiteSpace(configured)) return Environment.ExpandEnvironmentVariables(configured.Trim());
        return oneDrive is null ? null : Path.Combine(oneDrive, DefaultRelativeFolder);
    }
}
