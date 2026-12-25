using Nexus.Core;

namespace EDNexus.App.Tests;

/// <summary>EDNexus's privacy policy is reachable from every place it is installed or used (#348), always at the same address.</summary>
public class PrivacyPolicyLinkTests
{
    private static readonly string Address = new AppIdentity("EDNexus").PrivacyPolicyUrl;

    private static string Read(string path) => File.ReadAllText(Path.Combine(ArchitectureTests.RepoRoot(), path));

    [Fact]
    public void The_address_is_the_published_page()
        => Assert.Contains($"<link rel=\"canonical\" href=\"{Address}\">", Read("docs/privacy.html"));

    [Fact]
    public void The_installer_shows_a_summary_with_the_address()
    {
        Assert.Contains("\nInfoBeforeFile=ednexus-privacy.txt", Read("installer/windows/ednexus.iss"));
        var summary = Read("installer/windows/ednexus-privacy.txt");
        Assert.Contains(Address, summary);
        Assert.True(summary.All(char.IsAscii), "Inno reads a .txt without a BOM in the system code page: keep it ASCII.");
    }

    [Fact]
    public void The_winget_listing_has_the_address()
        => Assert.Contains($"\nPrivacyUrl: {Address}",
            Read("packaging/winget/SignalThread.EDNexus/SignalThread.EDNexus.locale.en-US.yaml"));

    [Fact]
    public void Settings_links_to_it()
        => Assert.Contains("Click=\"OnOpenPrivacyPolicy\"", Read("src/EDNexus.App/Views/SettingsWindow.axaml"));

    [Theory]
    [InlineData("README.md")]
    [InlineData("docs/privacy.html")]
    [InlineData("installer/windows/ednexus-privacy.txt")]
    public void The_privacy_texts_mention_the_feedback_form(string path)
        => Assert.Contains("feedback form", Read(path), StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void Settings_offers_the_feedback_form()
        => Assert.Contains("Click=\"OnSendFeedback\"", Read("src/EDNexus.App/Views/SettingsWindow.axaml"));
}
