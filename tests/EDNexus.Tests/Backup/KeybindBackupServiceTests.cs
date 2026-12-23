using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EDNexus.Core.Backup;
using Xunit;
using Nexus.Core.Backup;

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
    public void A_file_the_game_has_open_for_writing_is_still_backed_up()
    {
        // Sharing is mutual: a read that tolerates an open writer also lets the game open the file to write.
        // Only Windows refuses this when the reader's share flags do.
        var binds = Write("Bindings/Custom.4.2.binds", "<Root/>");
        using var game = new FileStream(binds, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);

        var result = NewService().Backup(Backups, KeybindSources.EliteDangerous, EliteFiles(), 5);

        Assert.Null(result.Error);
        Assert.Equal(KeybindBackupOutcome.Saved, result.Outcome);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<Root><Forward")]
    public void A_half_saved_file_neither_becomes_a_snapshot_nor_pushes_out_a_good_one(string soFar)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows can tell that another program has the file open.");
        var binds = Write("Bindings/Custom.4.2.binds", "<Root/>");
        var service = NewService();
        var good = service.Backup(Backups, KeybindSources.EliteDangerous, EliteFiles(), keep: 1);
        _now = _now.AddMinutes(2);

        KeybindBackupResult during;
        using (var game = new FileStream(binds, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
        {
            game.Write(System.Text.Encoding.UTF8.GetBytes(soFar));
            game.Flush();
            during = service.Backup(Backups, KeybindSources.EliteDangerous, EliteFiles(), keep: 1);
        }

        Assert.Equal(KeybindBackupOutcome.Failed, during.Outcome);
        Assert.Equal("<Root/>", File.ReadAllText(Path.Combine(good.SnapshotFolder!, "Custom.4.2.binds")));

        File.WriteAllText(binds, "<Root><Forward/></Root>");
        Assert.Equal(KeybindBackupOutcome.Saved, service.Backup(Backups, KeybindSources.EliteDangerous, EliteFiles(), keep: 1).Outcome);
    }

    [Fact]
    public void A_broken_file_nobody_is_writing_does_not_stop_the_backup()
    {
        Write("Bindings/Old.3.0.binds", "<Root><Forward");
        Write("Bindings/Custom.4.2.binds", "<Root/>");

        var result = NewService().Backup(Backups, KeybindSources.EliteDangerous, EliteFiles(), 5);

        Assert.Equal(KeybindBackupOutcome.Saved, result.Outcome);
        Assert.Equal(2, result.FileCount);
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
        var result = NewService().Backup(Backups, KeybindSources.EliteDangerous, [], 5);
        Assert.Equal(KeybindBackupOutcome.NothingFound, result.Outcome);
        Assert.False(Directory.Exists(Backups));
    }
}
