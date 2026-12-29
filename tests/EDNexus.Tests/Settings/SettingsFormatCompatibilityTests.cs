using System.Text.Json;
using System.Text.Json.Nodes;
using EDNexus.Core.Settings;
using Nexus.Core.Settings;
using Nexus.Core.Voice;

namespace EDNexus.Tests.Settings;

/// <summary>
/// The shared sections of <see cref="AppSettings"/> moved into <see cref="NexusSettings"/> (Nexus.Core,
/// #404). An Elite user's existing settings.json must still load with every value, and saving it again
/// must write the same document. The fixture was written by <see cref="SettingsStore"/> as it was
/// before the split (main at 3923d62), with non-default values in the moved sections.
/// </summary>
public class SettingsFormatCompatibilityTests : IDisposable
{
    private static readonly string Fixture =
        Path.Combine(AppContext.BaseDirectory, "Settings", "Fixtures", "settings-before-nexus-core.json");

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"ednexus-format-{Guid.NewGuid():N}");

    public SettingsFormatCompatibilityTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private string CopyFixture()
    {
        var path = Path.Combine(_dir, "settings.json");
        File.Copy(Fixture, path);
        return path;
    }

    [Fact]
    public void A_file_from_before_the_split_loads_every_shared_and_elite_value()
    {
        var settings = new SettingsStore(CopyFixture()).Load();

        // Shared (now NexusSettings).
        Assert.True(settings.CrashReportingEnabled);
        Assert.False(settings.UsageStatsEnabled);
        Assert.True(settings.AutoDownloadUpdates);
        Assert.True(settings.CloseWhenGameExits);
        Assert.Equal("0123456789abcdef0123456789abcdef", settings.InstallId);
        Assert.True(settings.Overlay.Enabled);
        Assert.False(settings.Overlay.OnlyWhenGameFocused);
        Assert.True(settings.Overlay.ShowCreditsPerHour);
        var compass = settings.Overlay.Widget("compass");
        Assert.Equal((120, 40, 1.5), (compass.X, compass.Y, compass.Scale));
        Assert.True(settings.Voice.Enabled);
        Assert.Equal("Microsoft Zira", settings.Voice.VoiceName);
        Assert.Equal(70, settings.Voice.Volume);
        Assert.Contains("FuelLow", settings.Voice.DisabledCallouts);
        Assert.True(settings.Radio.RadioEnabled);
        Assert.Equal("radio-sidewinder", settings.Radio.RadioLastStation);
        Assert.Equal(35, settings.Radio.RadioVolume);
        Assert.True(settings.Radio.RadioMute);
        Assert.True(settings.Radio.RadioWasPlaying);
        Assert.True(settings.KeybindBackup.Enabled);
        Assert.Equal("D:/Backups/Keybinds", settings.KeybindBackup.Folder);
        Assert.Equal(7, settings.KeybindBackup.KeepSnapshots);

        // Elite-only (still AppSettings), including the SC section that #406 moves later.
        Assert.Equal("inara-key", settings.Reporting.Inara.ApiKey);
        Assert.True(settings.Discord.Enabled);
        Assert.False(settings.Discord.ShowSystem);
        Assert.Equal("ebs-token", settings.Twitch.Token);
        // Star Citizen moved to OrbitOS: the section is kept verbatim for its import (#408), not read.
        Assert.True(settings.LegacyStarCitizen?.GetProperty("Enabled").GetBoolean());
        Assert.True(settings.Modes.Enabled);
        Assert.Equal(6, settings.Carrier.LowBalanceWeeks);
        Assert.Equal(250000, settings.Mining.MinValueThreshold);
        Assert.Contains("com.example.off", settings.Plugins.DisabledIds);
    }

    [Fact]
    public void Saving_a_file_from_before_the_split_writes_the_same_document()
    {
        var path = CopyFixture();
        var store = new SettingsStore(path);
        Assert.True(store.TrySave(store.Load()));

        var before = JsonNode.Parse(File.ReadAllText(Fixture))!;
        var after = JsonNode.Parse(File.ReadAllText(path))!;

        // Sections added since the fixture was written are new in the output, with their defaults.
        Assert.True(after.AsObject().Remove("GroundTargets"));
        foreach (var key in new[] { "TotalsFrontierId", "TotalsCommander", "OtherCommanders" })
            Assert.True(after["Mining"]!.AsObject().Remove(key), key);
        foreach (var key in new[] { "AlwaysVisible", "ShowSeconds", "BackgroundOpacity", "X", "Y" })
            Assert.True(after["Overlay"]!.AsObject().Remove(key), key);
        // An old file stays on the system's voice.
        Assert.Equal((int)VoiceEngine.System, after["Voice"]!["Engine"]!.GetValue<int>());
        foreach (var key in new[] { "Engine", "PhononVoice" })
            Assert.True(after["Voice"]!.AsObject().Remove(key), key);

        // Same keys and values at every level; only the order of top-level keys may differ, since the
        // shared ones now come from the base class.
        Assert.True(JsonNode.DeepEquals(before, after),
            $"Round-tripped settings differ.\nBefore:\n{before.ToJsonString()}\nAfter:\n{after.ToJsonString()}");
    }

    [Fact]
    public void The_shared_sections_still_sit_at_the_top_level()
    {
        var json = JsonSerializer.SerializeToNode(new AppSettings())!.AsObject();

        foreach (var key in new[] { "CrashReportingEnabled", "UsageStatsEnabled", "AutoDownloadUpdates", "CloseWhenGameExits",
                     "InstallId", "Overlay", "Voice", "Radio", "KeybindBackup" })
            Assert.True(json.ContainsKey(key), key);
    }

    [Fact]
    public void The_settings_file_lives_in_the_EDNexus_folder_under_the_app_data_folder()
    {
        var appData = AppDataPaths.AppDataDirectory();

        Assert.NotNull(appData);
        Assert.Equal(Path.Combine(appData, "EDNexus", "settings.json"), SettingsStore.DefaultPath());
    }
}
