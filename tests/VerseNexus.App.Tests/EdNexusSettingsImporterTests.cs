using System.Security.Cryptography;
using VerseNexus.App.Settings;

namespace VerseNexus.App.Tests;

/// <summary>
/// The first-run import of EDNexus's Star Citizen setup (#408), against a settings file shaped like the ones
/// EDNexus wrote before the split (<c>Fixtures/ednexus-settings-with-star-citizen.json</c>).
/// </summary>
public sealed class EdNexusSettingsImporterTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("vn-import-");

    private string EdNexusFile => Path.Combine(_dir.FullName, "EDNexus", "settings.json");
    private string VerseNexusFile => Path.Combine(_dir.FullName, "VerseNexus", "settings.json");

    public void Dispose() => _dir.Delete(recursive: true);

    private static string Fixture()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ednexus-settings-with-star-citizen.json"));

    private void WriteEdNexus(string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(EdNexusFile)!);
        File.WriteAllText(EdNexusFile, json);
    }

    private EdNexusSettingsImporter Importer() => new([EdNexusFile, EdNexusFile + ".bak"]);

    private VerseNexusSettings FirstRun() => new VerseNexusSettingsStore(VerseNexusFile).LoadOrImport([Importer()]);

    [Fact]
    public void Imports_the_Star_Citizen_section_and_the_shared_preferences()
    {
        WriteEdNexus(Fixture());

        var s = FirstRun();

        Assert.NotNull(s.ImportedFromEDNexus);
        Assert.Equal(3001, s.TelemetryPort);
        Assert.False(s.ReadPassphraseFromGame);
        Assert.Equal("hunter2-passphrase", s.TelemetryPassphrase);
        Assert.Equal(@"C:\Games\StarCitizen\LIVE\Game.log", s.GameLogPath);
        Assert.False(s.SpeakAlerts);
        Assert.True(s.UseCommunityData);
        Assert.True(s.CommunityDataPrompted);
        Assert.True(s.ShieldAdvice);
        Assert.Equal(["mining", "scan"], s.TabFollowOff);
        Assert.Equal(5, s.TabFollowDelaySeconds);
        Assert.True(s.OverlayShowsNetwork);
        Assert.True(s.GameActionsEnabled);
        Assert.Equal(["v_lights", "v_toggle_landing_system"], s.ActionPad);

        // The SC dashboard, not the Elite one.
        Assert.Equal("ws-mine", s.Dashboard.ActiveWorkspaceId);
        Assert.Equal(["sc-overview", "ws-mine"], s.Dashboard.Workspaces.Select(w => w.Id));
        Assert.True(s.Dashboard.Workspaces[1].CustomName);
        Assert.Equal("sc.trade", Assert.Single(s.Dashboard.Workspaces[1].Cards).Id);
        Assert.Equal(360, s.Dashboard.Cards[0].Width);
        Assert.DoesNotContain(s.Dashboard.Cards, c => c.Id == "market");

        // Discord: on, because both EDNexus's switch and the SC opt-in were; privacy toggles mapped; the
        // default EDNexus application id is not carried.
        Assert.True(s.Discord.Enabled);
        Assert.False(s.Discord.ShowLocation);
        Assert.True(s.Discord.ShowHandle);
        Assert.Null(s.Discord.ApplicationId);

        Assert.True(s.Overlay.Enabled);
        Assert.False(s.Overlay.OnlyWhenGameFocused);
        Assert.Empty(s.Overlay.Widgets);

        Assert.True(s.Voice.Enabled);
        Assert.Equal("Microsoft Zira Desktop", s.Voice.VoiceName);
        Assert.Equal(70, s.Voice.Volume);
        Assert.Contains("SC.OXYGEN", s.Voice.DisabledCallouts); // case-insensitive set

        Assert.True(s.KeybindBackup.Enabled);
        Assert.Equal(@"D:\OneDrive\Games\Binds", s.KeybindBackup.Folder);
        Assert.Equal(7, s.KeybindBackup.KeepSnapshots);

        // Not carried: consent (VerseNexus asks its own), the install id, update/close prefs, the radio.
        Assert.Null(s.CrashReportingEnabled);
        Assert.Null(s.UsageStatsEnabled);
        Assert.NotEqual("0123456789abcdef0123456789abcdef", s.InstallId);
        Assert.False(s.AutoDownloadUpdates);
        Assert.False(s.CloseWhenGameExits);
        Assert.False(s.Radio.RadioEnabled);

        // Saved, so the next launch has it.
        var reloaded = new VerseNexusSettingsStore(VerseNexusFile).Load();
        Assert.Equal(3001, reloaded.TelemetryPort);
        Assert.Equal(s.ImportedFromEDNexus, reloaded.ImportedFromEDNexus);
        Assert.Equal("ws-mine", reloaded.Dashboard.ActiveWorkspaceId);
        // Elite secrets never reach VerseNexus's file.
        var saved = File.ReadAllText(VerseNexusFile);
        Assert.DoesNotContain("inara-secret", saved, StringComparison.Ordinal);
        Assert.DoesNotContain("twitch-secret", saved, StringComparison.Ordinal);
    }

    [Fact]
    public void Discord_stays_off_unless_the_Star_Citizen_opt_in_was_on()
    {
        WriteEdNexus(Fixture().Replace("\"DiscordPresence\": true", "\"DiscordPresence\": false", StringComparison.Ordinal));
        Assert.False(FirstRun().Discord.Enabled);
    }

    [Fact]
    public void A_custom_Discord_application_id_is_carried()
    {
        WriteEdNexus(Fixture().Replace("1557985945393827911", "42", StringComparison.Ordinal));
        Assert.Equal("42", FirstRun().Discord.ApplicationId);
    }

    [Fact]
    public void Missing_file_imports_nothing()
    {
        var s = FirstRun();

        Assert.Null(s.ImportedFromEDNexus);
        Assert.Equal(2942, s.TelemetryPort);
        Assert.False(Directory.Exists(Path.GetDirectoryName(EdNexusFile)));
    }

    [Fact]
    public void Corrupt_file_imports_nothing_and_does_not_throw()
    {
        WriteEdNexus("{ \"StarCitizen\": { \"TelemetryPort\": 30");

        var s = FirstRun();

        Assert.Null(s.ImportedFromEDNexus);
        Assert.Equal(2942, s.TelemetryPort);
        Assert.Equal("{ \"StarCitizen\": { \"TelemetryPort\": 30", File.ReadAllText(EdNexusFile));
    }

    [Fact]
    public void Corrupt_file_falls_back_to_EDNexus_backup()
    {
        WriteEdNexus("not json");
        File.WriteAllText(EdNexusFile + ".bak", Fixture());

        Assert.Equal(3001, FirstRun().TelemetryPort);
    }

    [Fact]
    public void Section_of_the_wrong_shape_imports_nothing()
    {
        WriteEdNexus("""{ "StarCitizen": { "TelemetryPort": "not a number" } }""");
        Assert.Null(FirstRun().ImportedFromEDNexus);
    }

    [Fact]
    public void File_without_a_Star_Citizen_section_imports_nothing()
    {
        WriteEdNexus("""{ "InstallId": "x", "Voice": { "Enabled": true }, "Overlay": { "Enabled": true } }""");

        var s = FirstRun();

        Assert.Null(s.ImportedFromEDNexus);
        Assert.False(s.Voice.Enabled);
        Assert.False(s.Overlay.Enabled);
    }

    [Fact]
    public void Marker_prevents_a_second_import()
    {
        WriteEdNexus(Fixture());
        var target = new VerseNexusSettings();
        Assert.True(Importer().TryImport(target));
        var marker = target.ImportedFromEDNexus;

        target.TelemetryPort = 1234;
        Assert.False(Importer().TryImport(target));
        Assert.Equal(1234, target.TelemetryPort);
        Assert.Equal(marker, target.ImportedFromEDNexus);
    }

    [Fact]
    public void Existing_VerseNexus_settings_are_never_overwritten()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(VerseNexusFile)!);
        new VerseNexusSettingsStore(VerseNexusFile).Save(new VerseNexusSettings { TelemetryPort = 4444 });
        WriteEdNexus(Fixture());

        var s = FirstRun();

        Assert.Equal(4444, s.TelemetryPort);
        Assert.Null(s.ImportedFromEDNexus);
    }

    [Fact]
    public void EDNexus_file_is_left_untouched()
    {
        WriteEdNexus(Fixture());
        var before = SHA256.HashData(File.ReadAllBytes(EdNexusFile));
        var written = File.GetLastWriteTimeUtc(EdNexusFile);
        var siblings = Directory.GetFiles(Path.GetDirectoryName(EdNexusFile)!);

        FirstRun();

        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(EdNexusFile)));
        Assert.Equal(written, File.GetLastWriteTimeUtc(EdNexusFile));
        Assert.Equal(siblings, Directory.GetFiles(Path.GetDirectoryName(EdNexusFile)!));
    }

    [Fact]
    public void Default_candidates_are_EDNexus_settings_beside_VerseNexus()
    {
        var candidates = EdNexusSettingsImporter.DefaultCandidates();
        var vnDir = Path.GetDirectoryName(VerseNexusSettingsStore.DefaultPath())!;
        var expected = Path.Combine(Path.GetDirectoryName(vnDir)!, "EDNexus", "settings.json");

        Assert.Equal(expected, candidates[0]);
        Assert.Equal(expected + ".bak", candidates[1]);
    }

    [Fact]
    public void Program_registers_the_importer()
        => Assert.Contains(Program.FirstRunImporters, i => i is EdNexusSettingsImporter);
}
