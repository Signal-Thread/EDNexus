using System.Xml.Linq;
using EDNexus.App.ViewModels;
using EDNexus.Plugins.Abstractions;

namespace EDNexus.App.Tests;

/// <summary>
/// What Settings → Plugins says approving a plugin means (#484): permissions gate the EDNexus API, not
/// the operating system. What approving does is covered by <see cref="PluginsViewModelTests"/>.
/// </summary>
public class PluginTrustTextTests
{
    private static readonly XElement Section = LoadSection();

    private static XElement LoadSection()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var path = Path.Combine(ArchitectureTests.RepoRoot(), "src/EDNexus.App/Views/SettingsWindow.axaml");
        return XDocument.Load(path).Descendants().Single(e => (string?)e.Attribute(x + "Name") == "PluginsSection");
    }

    private static string Static(string name) => $"{{x:Static vm:PluginTrustText.{name}}}";

    private static XElement Showing(string name) => Section.Descendants().Single(e => (string?)e.Attribute("Text") == Static(name));

    private static bool InARow(XElement e) => e.Ancestors().Any(a => a.Name.LocalName == "DataTemplate");

    [Fact]
    public void The_summary_says_an_allowed_plugin_reaches_what_the_app_can_whatever_is_ticked()
    {
        Assert.Contains("runs inside EDNexus", PluginTrustText.Summary);
        Assert.Contains("not sandboxed", PluginTrustText.Summary);
        Assert.Contains("files and the network", PluginTrustText.Summary);
        Assert.Contains("only control what EDNexus itself gives", PluginTrustText.Summary);
        Assert.Contains("unticked does not stop", PluginTrustText.Summary);
        Assert.Contains("trust its author", PluginTrustText.Summary);
    }

    [Fact]
    public void No_text_presents_ticked_permissions_or_signing_as_protection()
    {
        string[] texts =
        [
            PluginTrustText.Summary, PluginTrustText.Approval, PluginTrustText.PermissionsHeading,
            PluginTrustText.ApproveNote, PluginTrustText.ApproveTip,
            .. Section.DescendantsAndSelf().Attributes().Select(a => a.Value),
        ];
        foreach (var text in texts)
        {
            Assert.DoesNotContain("only with the permissions", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("signed", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("signature", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void The_page_shows_the_summary_and_the_approval_rules_above_the_list()
    {
        Assert.False(InARow(Showing(nameof(PluginTrustText.Summary))));
        Assert.False(InARow(Showing(nameof(PluginTrustText.Approval))));
    }

    [Fact]
    public void Every_plugin_that_can_be_approved_shows_the_note_beside_its_approve_button()
    {
        var note = Showing(nameof(PluginTrustText.ApproveNote));
        var approve = Section.Descendants().Single(e => (string?)e.Attribute("Command") == "{Binding ApproveCommand}");

        Assert.True(InARow(note));
        // Shown exactly when the button is, so a plugin that asks for no permission still carries it.
        Assert.Equal((string?)approve.Attribute("IsVisible"), (string?)note.Attribute("IsVisible"));
        Assert.Equal(Static(nameof(PluginTrustText.ApproveTip)), (string?)approve.Attribute("ToolTip.Tip"));
        Assert.Contains("not what its code can do on your computer", PluginTrustText.ApproveNote);
    }

    [Fact]
    public void Each_capability_label_is_still_worded_and_only_network_is_fixed()
    {
        foreach (var name in new[]
                 {
                     PluginCapabilities.Events, PluginCapabilities.State, PluginCapabilities.Storage,
                     PluginCapabilities.UiDashboard, PluginCapabilities.UiOverlay, PluginCapabilities.Network,
                 })
        {
            var row = new PluginCapabilityViewModel(name, granted: false);
            Assert.NotEqual(name, row.Label);
            Assert.Equal(name != PluginCapabilities.Network, row.CanChange);
            Assert.Equal(name == PluginCapabilities.Network, row.IsGranted);
        }
    }

    [Theory]
    [InlineData("docs/PLUGINS.md")]
    [InlineData("README.md")]
    [InlineData("src/EDNexus.Plugins.Hosting/PLUGIN_FORMAT.md")]
    public void The_docs_say_the_same(string path)
    {
        var text = File.ReadAllText(Path.Combine(ArchitectureTests.RepoRoot(), path));
        Assert.Contains("sandbox", text);
        Assert.Contains("reach what the", text);
    }
}
