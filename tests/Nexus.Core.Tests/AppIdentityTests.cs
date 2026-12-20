namespace Nexus.Core.Tests;

public class AppIdentityTests
{
    [Fact]
    public void Defaults_follow_the_name()
    {
        var id = new AppIdentity("OrbitOS");
        Assert.Equal("OrbitOS", id.AssetPrefix);
        Assert.Equal("OrbitOS", id.DataFolderName);
        Assert.Equal("OrbitOS", id.SingleInstanceKey);
        Assert.Equal(AppIdentity.DefaultRepository, id.Repository);
        Assert.Equal("OrbitOS-Radio", id.UserAgent("Radio"));
        Assert.Equal(Path.Combine("Backups", "OrbitOS", "Keybinds"), id.KeybindBackupRelativeFolder);
    }

    [Theory]
    [InlineData("EDNexus", "EDNexus-0.0.12-setup.exe", true)]
    [InlineData("EDNexus", "ednexus-1.2.3-beta.1-setup.exe", true)]
    [InlineData("EDNexus", "OrbitOS-0.0.12-setup.exe", false)]
    [InlineData("OrbitOS", "EDNexus-0.0.12-setup.exe", false)]
    [InlineData("OrbitOS", "OrbitOS-0.0.12-setup.exe", true)]
    [InlineData("EDNexus", "EDNexus-0.0.12-setup.exe.sha256", false)]
    public void Installer_pattern_takes_only_the_apps_own_asset(string app, string asset, bool match)
        => Assert.Equal(match, new AppIdentity(app).InstallerAssetPattern().IsMatch(asset));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("ED Nexus")]
    [InlineData("../evil")]
    public void Unsafe_names_are_refused(string name)
        => Assert.ThrowsAny<ArgumentException>(() => new AppIdentity(name));

    [Fact]
    public void Data_directory_is_the_named_folder_under_the_app_data_root()
    {
        var root = Nexus.Core.Settings.AppDataPaths.AppDataDirectory();
        Assert.Equal(root is null ? null : Path.Combine(root, "EDNexus"), new AppIdentity("EDNexus").DataDirectory());
    }
}
