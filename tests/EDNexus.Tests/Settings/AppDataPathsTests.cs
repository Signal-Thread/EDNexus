using EDNexus.Core.Settings;

namespace EDNexus.Tests.Settings;

/// <summary>
/// Where the per-user data folder (settings, plugins) is on each OS. The OS check is injected, so the
/// macOS and Linux rules are exercised on any machine; only the real lookup is OS-specific.
/// </summary>
public class AppDataPathsTests
{
    private static readonly string Home = Path.Combine(Path.GetTempPath(), "home", "cmdr");

    private static Func<Environment.SpecialFolder, string> Folders(string? localAppData, string? home = null) => folder => folder switch
    {
        Environment.SpecialFolder.LocalApplicationData => localAppData ?? "",
        Environment.SpecialFolder.UserProfile => home ?? "",
        _ => "",
    };

    [Fact]
    public void MacOS_UsesLibraryApplicationSupport_WhateverDotNetReportsForLocalAppData()
    {
        // Even a pre-.NET 8 style ~/.local/share answer (or an XDG-derived one) is not used on macOS.
        var dir = AppDataPaths.AppDataDirectory(isMacOS: true, Folders(Path.Combine(Home, ".local", "share"), Home));

        Assert.Equal(Path.Combine(Home, "Library", "Application Support"), dir);
    }

    [Fact]
    public void MacOS_WithoutAHomeFolder_FallsBackToWhatDotNetReports()
    {
        var reported = Path.Combine(Path.GetTempPath(), "reported");

        Assert.Equal(reported, AppDataPaths.AppDataDirectory(isMacOS: true, Folders(reported)));
    }

    [Fact]
    public void ElsewhereUsesLocalApplicationData_WhichOnLinuxIsXdgDataHome()
    {
        // .NET maps LocalApplicationData to $XDG_DATA_HOME (or ~/.local/share) on Linux and to
        // %LOCALAPPDATA% on Windows; the value is taken as reported.
        var xdg = Path.Combine(Path.GetTempPath(), "xdg-data");

        Assert.Equal(xdg, AppDataPaths.AppDataDirectory(isMacOS: false, Folders(xdg, Home)));
    }

    [Fact]
    public void NoReportedFolder_FallsBackToDotLocalShareUnderHome()
    {
        Assert.Equal(Path.Combine(Home, ".local", "share"), AppDataPaths.AppDataDirectory(isMacOS: false, Folders(null, Home)));
    }

    [Fact]
    public void NoFolderAndNoHome_IsNull()
    {
        Assert.Null(AppDataPaths.AppDataDirectory(isMacOS: false, Folders(null)));
        Assert.Null(AppDataPaths.AppDataDirectory(isMacOS: true, Folders(null)));
    }

    [Fact]
    public void TheSettingsFileLivesInTheEDNexusFolderUnderIt()
    {
        var appData = AppDataPaths.AppDataDirectory();

        Assert.NotNull(appData);
        Assert.Equal(Path.Combine(appData, "EDNexus", "settings.json"), SettingsStore.DefaultPath());
    }

    [Fact]
    public void OnTheRunningOs_MatchesWhatDotNetReports()
    {
        // On .NET 8+ the explicit macOS choice is the same folder .NET reports, so making it explicit
        // moved no one's data; on Windows and Linux the reported folder is used as is.
        var reported = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(reported)) return;

        Assert.Equal(Path.GetFullPath(reported), Path.GetFullPath(AppDataPaths.AppDataDirectory()!));
    }
}
