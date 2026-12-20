using Nexus.Core.Backup;
using VerseNexus.App.Services;

namespace VerseNexus.App.Tests;

/// <summary>Star Citizen's keybind files (moved from EDNexus.Tests' KeybindBackupServiceTests with the discovery code).</summary>
public sealed class ScKeybindSourcesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "versenexus-keybinds-" + Guid.NewGuid().ToString("N"));

    private string Source => Path.Combine(_dir, "source");
    private string Backups => Path.Combine(_dir, "backup");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private void Write(string relative, string text)
    {
        var path = Path.Combine(Source, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    [Fact]
    public void Star_Citizen_actionmaps_and_exported_layouts_are_found_per_channel()
    {
        Write("StarCitizen/LIVE/user/client/0/Profiles/default/actionmaps.xml", "<ActionMaps/>");
        Write("StarCitizen/LIVE/user/client/0/Controls/Mappings/hotas.xml", "<x/>");
        Write("StarCitizen/PTU/user/client/0/Profiles/default/actionmaps.xml", "<ActionMaps ptu='1'/>");
        Write("StarCitizen/LIVE/user/client/0/Profiles/default/attributes.xml", "<graphics/>");

        var files = ScKeybindSources.StarCitizenFiles([
            Path.Combine(Source, "StarCitizen", "LIVE"),
            Path.Combine(Source, "StarCitizen", "PTU"),
            Path.Combine(Source, "StarCitizen", "EPTU"),
        ]);

        Assert.Equal(
            ["LIVE/Mappings/hotas.xml", "LIVE/Profiles/default/actionmaps.xml", "PTU/Profiles/default/actionmaps.xml"],
            files.Select(f => f.RelativePath).Order(StringComparer.Ordinal));

        var result = new KeybindBackupService(() => new DateTime(2026, 12, 15, 7, 30, 0)).Backup(Backups, ScKeybindSources.StarCitizen, files, 5);
        Assert.Equal("<ActionMaps ptu='1'/>",
            File.ReadAllText(Path.Combine(result.SnapshotFolder!, "PTU", "Profiles", "default", "actionmaps.xml")));
    }

    [Fact]
    public void Channels_beside_a_configured_Game_log_are_included()
    {
        Write("StarCitizen/LIVE/Game.log", "");
        Write("StarCitizen/PTU/user/client/0/Profiles/default/actionmaps.xml", "<ActionMaps/>");

        var folders = ScKeybindSources.ChannelFolders(Path.Combine(Source, "StarCitizen", "LIVE", "Game.log")).ToList();

        Assert.Contains(Path.Combine(Source, "StarCitizen", "LIVE"), folders);
        Assert.Contains(Path.Combine(Source, "StarCitizen", "PTU"), folders);
    }
}
