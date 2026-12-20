using EDNexus.Core.Settings;
using Nexus.Core.Dashboard;
using Xunit;

namespace EDNexus.Tests.Settings;

/// <summary>The Elite settings file's dashboard section (the layout code itself is tested in Nexus.Core.Tests).</summary>
public class DashboardSettingsTests
{
    [Fact]
    public void A_settings_file_written_before_the_dashboard_existed_still_loads()
    {
        // Upgrading must not wipe anyone's settings just because a new section appeared.
        const string legacy = """
        { "CrashReportingEnabled": true, "InstallId": "abc",
          "Engineering": { "PinnedBlueprintId": "fsd_increased_range", "PinnedGrade": 5 } }
        """;

        var settings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(legacy);

        Assert.NotNull(settings);
        Assert.Equal("fsd_increased_range", settings!.Engineering.PinnedBlueprintId);
        Assert.NotNull(settings.Dashboard);
        Assert.Empty(settings.Dashboard.Cards);   // no arrangement saved yet — ship defaults apply
    }

    [Fact]
    public void A_null_Dashboard_in_the_settings_file_reads_as_defaults()
    {
        var settings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("""{"Dashboard":null}""")!;

        Assert.NotNull(settings.Dashboard);
        new WorkspaceSession(new[] { new CardDefaults("a", 452) }, settings.Dashboard).WriteTo(settings.Dashboard, new[] { new CardLayout { Id = "a" } });
        Assert.Single(settings.Dashboard.Workspaces);
    }

    [Fact]
    public void Elite_retires_Location_into_Exploration_and_exports_its_own_layout_kind()
    {
        Assert.Equal(new[] { new RetiredCard("location", "exobio") }, EliteDashboard.RetiredCards);
        Assert.Equal("ednexus.dashboard-layout", EliteDashboard.LayoutFile.KindMarker);
        Assert.Equal("ednexus-dashboard-layout.json", EliteDashboard.LayoutFile.DefaultFileName);
    }
}
