using Nexus.Core.Backup;

namespace Nexus.Core.Tests.Backup;

/// <summary>Where keybind backups go by default: the signed-in user's OneDrive (moved from KeybindBackupServiceTests).</summary>
public class OneDrivePathsTests
{
    [Fact]
    public void OneDrive_personal_account_wins_and_the_default_folder_is_under_it()
    {
        var env = new Dictionary<string, string?>
        {
            ["OneDrive"] = @"C:\Users\cmdr\OneDrive - Work",
            ["OneDriveConsumer"] = @"C:\Users\cmdr\OneDrive",
        };
        var oneDrive = OneDrivePaths.Resolve(n => env.GetValueOrDefault(n), @"C:\Users\cmdr", _ => true);
        Assert.Equal(@"C:\Users\cmdr\OneDrive", oneDrive);
        Assert.Equal(Path.Combine(oneDrive!, "Backups", "EDNexus", "Keybinds"), OneDrivePaths.BackupFolder(null, new Nexus.Core.AppIdentity("EDNexus"), oneDrive));
        Assert.Equal("/elsewhere", OneDrivePaths.BackupFolder(" /elsewhere ", new Nexus.Core.AppIdentity("EDNexus"), oneDrive));
    }

    [Fact]
    public void No_OneDrive_and_no_folder_means_no_backup_folder()
    {
        Assert.Null(OneDrivePaths.Resolve(_ => null, "/home/cmdr", _ => false));
        Assert.Null(OneDrivePaths.BackupFolder("  ", new Nexus.Core.AppIdentity("EDNexus"), null));
    }
}
