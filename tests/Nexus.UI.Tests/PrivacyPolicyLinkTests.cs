using Nexus.Core;

namespace Nexus.UI.Tests;

/// <summary>The privacy policy is reachable from every place an app is installed or used (#348), always at the same address.</summary>
public class PrivacyPolicyLinkTests
{
    private static string Read(string path) => File.ReadAllText(Path.Combine(ArchitectureTests.RepoRoot(), path));

    [Fact]
    public void The_address_is_the_published_page()
        => Assert.Contains($"<link rel=\"canonical\" href=\"{AppIdentity.PrivacyPolicyUrl}\">", Read("docs/privacy.html"));

    [Theory]
    [InlineData("ednexus")]
    [InlineData("orbitos")]
    public void Each_installer_shows_a_summary_with_the_address(string app)
    {
        Assert.Contains($"\nInfoBeforeFile={app}-privacy.txt", Read($"installer/windows/{app}.iss"));
        var summary = Read($"installer/windows/{app}-privacy.txt");
        Assert.Contains(AppIdentity.PrivacyPolicyUrl, summary);
        Assert.True(summary.All(char.IsAscii), "Inno reads a .txt without a BOM in the system code page: keep it ASCII.");
    }

    [Theory]
    [InlineData("EDNexus")]
    [InlineData("OrbitOS")]
    public void Each_winget_listing_has_the_address(string app)
        => Assert.Contains($"\nPrivacyUrl: {AppIdentity.PrivacyPolicyUrl}",
            Read($"packaging/winget/SignalThread.{app}/SignalThread.{app}.locale.en-US.yaml"));

    [Theory]
    [InlineData("src/Nexus.UI/Views/ConsentWindow.axaml")]
    [InlineData("src/EDNexus.App/Views/SettingsWindow.axaml")]
    [InlineData("src/OrbitOS.App/Views/SettingsWindow.axaml")]
    public void Settings_and_the_consent_prompt_link_to_it(string view)
        => Assert.Contains("Click=\"OnOpenPrivacyPolicy\"", Read(view));
}
