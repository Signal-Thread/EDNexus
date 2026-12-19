namespace EDNexus.Core.Settings;

/// <summary>
/// Copies the game's keybind files (Elite Dangerous <c>.binds</c>, Star Citizen <c>actionmaps.xml</c> and
/// exported mappings) into a backup folder, by default in OneDrive. See <c>EDNexus.Core.Backup.KeybindBackupService</c>.
/// </summary>
public sealed class KeybindBackupSettings
{
    /// <summary>Back keybinds up on start and whenever they change. Off until the commander turns it on.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Where the backups go. Null or blank: <c>&lt;OneDrive&gt;\Backups\EDNexus\Keybinds</c>
    /// (see <c>EDNexus.Core.Backup.OneDrivePaths</c>).
    /// </summary>
    public string? Folder { get; set; }

    /// <summary>How many snapshots to keep per game; older ones are deleted. At least 1.</summary>
    public int KeepSnapshots { get; set; } = 20;
}
