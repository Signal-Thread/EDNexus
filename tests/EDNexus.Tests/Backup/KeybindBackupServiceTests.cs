using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EDNexus.Core.Backup;
using Xunit;

namespace EDNexus.Tests.Backup;

public class KeybindBackupServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ednexus-keybinds-" + Guid.NewGuid().ToString("N"));
    private DateTime _now = new(2026, 12, 15, 7, 30, 0);

    private string Source => Path.Combine(_dir, "source");
    private string Backups => Path.Combine(_dir, "backup");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private KeybindBackupService NewService() => new(() => _now);

    private string Write(string relative, string text)
    {
        var path = Path.Combine(Source, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private IReadOnlyList<KeybindFile> EliteFiles() => KeybindSources.EliteFiles([Path.Combine(Source, "Bindings")]);

    [Fact]
    public void First_run_writes_a_dated_snapshot_of_the_binds_and_start_files()
    {
        Write("Bindings/Custom.4.2.binds", "<Root/>");
        Write("Bindings/StartPreset.4.start", "Custom");
        Write("Bindings/notes.txt", "ignored");

        var result = NewService().Backup(Backups, KeybindSources.EliteDangerous, EliteFiles(), keep: 5);

        Assert.Equal(KeybindBackupOutcome.Saved, result.Outcome);
        Assert.Equal(2, result.FileCount);
        Assert.Equal(Path.Combine(Backups, "Elite Dangerous", "2026-12-15_073000"), result.SnapshotFolder);
        Assert.Equal("<Root/>", File.ReadAllText(Path.Combine(result.SnapshotFolder!, "Custom.4.2.binds")));
        Assert.True(File.Exists(Path.Combine(result.SnapshotFolder!, "StartPreset.4.start")));
        Assert.False(File.Exists(Path.Combine(result.SnapshotFolder!, "notes.txt")));
    }

    [Fact]
    public void Unchanged_files_make_no_new_snapshot_and_a_change_does()
    {
        var binds = Write("Bindings/Custom.4.2.binds", "<Root/>");
        var service = NewService();
        service.Backup(Backups, KeybindSources.EliteDangerous, EliteFiles(), 5);

        _now = _now.AddMinutes(2);
        var again = service.Backup(Backups, KeybindSources.EliteDangerous, EliteFiles(), 5);
        Assert.Equal(KeybindBackupOutcome.Unchanged, again.Outcome);

        File.WriteAllText(binds, "<Root changed='1'/>");
        _now = _now.AddMinutes(2);
        var changed = service.Backup(Backups, KeybindSources.EliteDangerous, EliteFiles(), 5);
        Assert.Equal(KeybindBackupOutcome.Saved, changed.Outcome);
        Assert.Equal(2, KeybindBackupService.Snapshots(Path.Combine(Backups, "Elite Dangerous")).Count);
    }

    [Fact]
    public void Old_snapshots_past_the_limit_are_deleted_newest_kept()
    {
        var binds = Write("Bindings/Custom.4.2.binds", "0");
        var service = NewService();
        for (var i = 1; i <= 4; i++)
        {
            File.WriteAllText(binds, i.ToString());
            _now = _now.AddMinutes(1);
            service.Backup(Backups, KeybindSources.EliteDangerous, EliteFiles(), keep: 2);
        }

        var snapshots = KeybindBackupService.Snapshots(Path.Combine(Backups, "Elite Dangerous"));
        Assert.Equal(2, snapshots.Count);
        Assert.Equal("4", File.ReadAllText(Path.Combine(snapshots[0], "Custom.4.2.binds")));
        Assert.Equal("3", File.ReadAllText(Path.Combine(snapshots[1], "Custom.4.2.binds")));
    }

    [Fact]
    public void Two_changes_in_the_same_second_get_separate_snapshots()
    {
        var binds = Write("Bindings/Custom.4.2.binds", "a");
        var service = NewService();
        service.Backup(Backups, KeybindSources.EliteDangerous, EliteFiles(), 5);
        File.WriteAllText(binds, "b");
        var second = service.Backup(Backups, KeybindSources.EliteDangerous, EliteFiles(), 5);

        Assert.EndsWith("2026-12-15_073000-2", second.SnapshotFolder);
        Assert.Equal(2, KeybindBackupService.Snapshots(Path.Combine(Backups, "Elite Dangerous")).Count);
    }

    [Fact]
    public void No_files_means_nothing_is_written()
    {
        var result = NewService().Backup(Backups, KeybindSources.StarCitizen, [], 5);
        Assert.Equal(KeybindBackupOutcome.NothingFound, result.Outcome);
        Assert.False(Directory.Exists(Backups));
    }

    [Fact]
    public void Star_Citizen_actionmaps_and_exported_layouts_are_found_per_channel()
    {
        Write("StarCitizen/LIVE/user/client/0/Profiles/default/actionmaps.xml", "<ActionMaps/>");
        Write("StarCitizen/LIVE/user/client/0/Controls/Mappings/hotas.xml", "<x/>");
        Write("StarCitizen/PTU/user/client/0/Profiles/default/actionmaps.xml", "<ActionMaps ptu='1'/>");
        Write("StarCitizen/LIVE/user/client/0/Profiles/default/attributes.xml", "<graphics/>");

        var files = KeybindSources.StarCitizenFiles([
            Path.Combine(Source, "StarCitizen", "LIVE"),
            Path.Combine(Source, "StarCitizen", "PTU"),
            Path.Combine(Source, "StarCitizen", "EPTU"),
        ]);

        Assert.Equal(
            ["LIVE/Mappings/hotas.xml", "LIVE/Profiles/default/actionmaps.xml", "PTU/Profiles/default/actionmaps.xml"],
            files.Select(f => f.RelativePath).Order(StringComparer.Ordinal));

        var result = NewService().Backup(Backups, KeybindSources.StarCitizen, files, 5);
        Assert.Equal("<ActionMaps ptu='1'/>",
            File.ReadAllText(Path.Combine(result.SnapshotFolder!, "PTU", "Profiles", "default", "actionmaps.xml")));
    }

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
        Assert.Equal(Path.Combine(oneDrive!, "Backups", "EDNexus", "Keybinds"), OneDrivePaths.BackupFolder(null, oneDrive));
        Assert.Equal("/elsewhere", OneDrivePaths.BackupFolder(" /elsewhere ", oneDrive));
    }

    [Fact]
    public void No_OneDrive_and_no_folder_means_no_backup_folder()
    {
        Assert.Null(OneDrivePaths.Resolve(_ => null, "/home/cmdr", _ => false));
        Assert.Null(OneDrivePaths.BackupFolder("  ", null));
    }
}
