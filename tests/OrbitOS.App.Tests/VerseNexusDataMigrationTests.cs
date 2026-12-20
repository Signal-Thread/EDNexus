using OrbitOS.App.Settings;

namespace OrbitOS.App.Tests;

/// <summary>
/// The first-run copy of the VerseNexus pre-release's data folder (the app's working name, shipped as
/// v1.0.0-rc) into the OrbitOS folder, and how it comes before the EDNexus import (#408).
/// </summary>
public sealed class VerseNexusDataMigrationTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("orbitos-migrate-");

    private string LegacyDir => Path.Combine(_dir.FullName, "VerseNexus");
    private string OrbitOSDir => Path.Combine(_dir.FullName, "OrbitOS");
    private string EdNexusFile => Path.Combine(_dir.FullName, "EDNexus", "settings.json");
    private string OrbitOSFile => Path.Combine(OrbitOSDir, "settings.json");

    public void Dispose() => _dir.Delete(recursive: true);

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private void WriteEdNexus(int port)
        => Write(EdNexusFile, $$"""{ "StarCitizen": { "Enabled": true, "TelemetryPort": {{port}} } }""");

    /// <summary>What Program.Main does: migrate, then load with the EDNexus importer.</summary>
    private OrbitOSSettings Launch()
    {
        VerseNexusDataMigration.Run(LegacyDir, OrbitOSDir);
        return new OrbitOSSettingsStore(OrbitOSFile).LoadOrImport([new EdNexusSettingsImporter([EdNexusFile])]);
    }

    [Fact]
    public void Copies_the_VerseNexus_folder_and_skips_the_EDNexus_import()
    {
        Write(Path.Combine(LegacyDir, "settings.json"), """{ "TelemetryPort": 3100 }""");
        Write(Path.Combine(LegacyDir, "settings.json.bak"), """{ "TelemetryPort": 3099 }""");
        Write(Path.Combine(LegacyDir, "logs", "versenexus-20261220.log"), "log");
        Write(Path.Combine(LegacyDir, "updates", "VerseNexus-1.0.0-rc-setup.exe"), "installer");
        WriteEdNexus(4000);

        var s = Launch();

        Assert.Equal(3100, s.TelemetryPort);
        Assert.Null(s.ImportedFromEDNexus);
        Assert.True(File.Exists(Path.Combine(OrbitOSDir, "settings.json.bak")));
        Assert.True(File.Exists(Path.Combine(OrbitOSDir, "logs", "versenexus-20261220.log")));
        Assert.False(Directory.Exists(Path.Combine(OrbitOSDir, "updates")));
        // Copied, not moved: the VerseNexus folder is unchanged.
        Assert.Equal("""{ "TelemetryPort": 3100 }""", File.ReadAllText(Path.Combine(LegacyDir, "settings.json")));
        Assert.True(File.Exists(Path.Combine(LegacyDir, "updates", "VerseNexus-1.0.0-rc-setup.exe")));
    }

    [Fact]
    public void Copies_from_the_backup_alone()
    {
        Write(Path.Combine(LegacyDir, "settings.json.bak"), """{ "TelemetryPort": 3099 }""");

        Assert.True(VerseNexusDataMigration.Run(LegacyDir, OrbitOSDir));
        Assert.True(File.Exists(Path.Combine(OrbitOSDir, "settings.json.bak")));
    }

    [Fact]
    public void Leaves_existing_OrbitOS_settings_untouched()
    {
        Write(Path.Combine(LegacyDir, "settings.json"), """{ "TelemetryPort": 3100 }""");
        Write(Path.Combine(LegacyDir, "other.json"), "{}");
        Write(OrbitOSFile, """{ "TelemetryPort": 3200 }""");

        Assert.False(VerseNexusDataMigration.Run(LegacyDir, OrbitOSDir));
        Assert.Equal("""{ "TelemetryPort": 3200 }""", File.ReadAllText(OrbitOSFile));
        Assert.False(File.Exists(Path.Combine(OrbitOSDir, "other.json")));
        Assert.Equal(3200, Launch().TelemetryPort);
    }

    [Fact]
    public void Never_overwrites_a_file_already_in_the_OrbitOS_folder()
    {
        Write(Path.Combine(LegacyDir, "settings.json"), """{ "TelemetryPort": 3100 }""");
        Write(Path.Combine(LegacyDir, "logs", "a.log"), "old");
        Write(Path.Combine(OrbitOSDir, "logs", "a.log"), "new");

        Assert.True(VerseNexusDataMigration.Run(LegacyDir, OrbitOSDir));
        Assert.Equal("new", File.ReadAllText(Path.Combine(OrbitOSDir, "logs", "a.log")));
    }

    [Fact]
    public void Without_a_VerseNexus_folder_the_EDNexus_import_runs()
    {
        WriteEdNexus(4000);

        var s = Launch();

        Assert.Equal(4000, s.TelemetryPort);
        Assert.NotNull(s.ImportedFromEDNexus);
    }

    [Fact]
    public void A_VerseNexus_folder_without_settings_is_not_copied()
    {
        Write(Path.Combine(LegacyDir, "logs", "a.log"), "log");
        WriteEdNexus(4000);

        var s = Launch();

        Assert.False(Directory.Exists(Path.Combine(OrbitOSDir, "logs")));
        Assert.Equal(4000, s.TelemetryPort);
    }

    [Fact]
    public void Neither_folder_starts_fresh()
    {
        Assert.False(VerseNexusDataMigration.Run(LegacyDir, OrbitOSDir));

        var s = Launch();

        Assert.Equal(2942, s.TelemetryPort);
        Assert.Null(s.ImportedFromEDNexus);
    }

    [Fact]
    public void The_legacy_folder_is_VerseNexus_next_to_OrbitOS()
    {
        Assert.Equal("VerseNexus", VerseNexusDataMigration.LegacyIdentity.DataFolderName);
        Assert.Equal(
            Path.GetDirectoryName(OrbitOSApp.Identity.DataDirectory()),
            Path.GetDirectoryName(VerseNexusDataMigration.LegacyIdentity.DataDirectory()));
    }
}
