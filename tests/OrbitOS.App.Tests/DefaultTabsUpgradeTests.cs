using Nexus.Core.Dashboard;
using OrbitOS.App.ViewModels;

namespace OrbitOS.App.Tests;

/// <summary>
/// A saved layout (or one imported from EDNexus) predating a built-in tab gains it once, in its default place;
/// a tab the player deleted after being given it stays gone.
/// </summary>
public class DefaultTabsUpgradeTests
{
    private static DashboardSettings OldLayout() => new()
    {
        Workspaces =
        [
            new Workspace { Id = "sc-overview", Name = "Overview" },
            new Workspace { Id = "sc-flight", Name = "Flight" },
            new Workspace { Id = "sc-foot", Name = "On foot" },
            new Workspace { Id = "mine", Name = "My tab" },
        ],
    };

    [Fact]
    public void Layout_without_the_combat_tab_gains_it_after_flight()
    {
        var saved = OldLayout();

        Assert.True(StarCitizenViewModel.AddNewDefaultTabs(saved, []));

        var ids = saved.Workspaces.Select(w => w.Id).ToList();
        Assert.Equal("sc-combat", ids[ids.IndexOf("sc-flight") + 1]);
        Assert.Contains("sc-mining", ids);
        Assert.Contains("sc-salvage", ids);
        Assert.Contains("mine", ids);
        Assert.NotEmpty(saved.Workspaces.Single(w => w.Id == "sc-combat").Cards);
    }

    [Fact]
    public void Tab_already_offered_is_not_brought_back()
    {
        var saved = OldLayout();
        var offered = StarCitizenViewModel.DefaultDashboard().Workspaces.Select(w => w.Id).ToList();

        Assert.False(StarCitizenViewModel.AddNewDefaultTabs(saved, offered));
        Assert.DoesNotContain(saved.Workspaces, w => w.Id == "sc-combat");
    }

    [Fact]
    public void Running_twice_adds_nothing_the_second_time()
    {
        var saved = OldLayout();
        StarCitizenViewModel.AddNewDefaultTabs(saved, []);
        var count = saved.Workspaces.Count;

        Assert.False(StarCitizenViewModel.AddNewDefaultTabs(saved, []));
        Assert.Equal(count, saved.Workspaces.Count);
    }

    [Fact]
    public void Layout_with_only_custom_tabs_is_left_alone()
    {
        var saved = new DashboardSettings { Workspaces = [new Workspace { Id = "mine", Name = "Mine" }] };

        Assert.False(StarCitizenViewModel.AddNewDefaultTabs(saved, []));
        Assert.Single(saved.Workspaces);
    }

    [Fact]
    public void Legacy_layout_without_workspaces_is_left_to_the_default_resolution()
    {
        var saved = new DashboardSettings { Cards = [new CardLayout { Id = "sc.pilot" }] };

        Assert.False(StarCitizenViewModel.AddNewDefaultTabs(saved, []));
        Assert.Empty(saved.Workspaces);
    }
}
