using Nexus.Core.Dashboard;
using OrbitOS.App.Settings;
using OrbitOS.App.ViewModels;

namespace OrbitOS.App.Tests;

/// <summary>The tab menu's "Reset cards" and the "Reset all tabs" action (tab menu and Settings).</summary>
public sealed class ResetTabsTests
{
    private static (StarCitizenViewModel Vm, OrbitOSSettings Settings) Create()
    {
        var settings = new OrbitOSSettings();
        return (new StarCitizenViewModel(() => settings, saveSettings: () => { }), settings);
    }

    private static string[] DefaultCards(string tabId)
        => StarCitizenViewModel.DefaultDashboard().Workspaces.Single(w => w.Id == tabId).Cards.Select(c => c.Id).ToArray();

    [Fact]
    public void Reset_cards_gives_a_built_in_tab_its_default_cards_back()
    {
        var (vm, _) = Create();
        vm.SelectTabCommand.Execute(StarCitizenViewModel.FlightTab);
        foreach (var item in vm.WorkspaceTabs.CardPicker(StarCitizenViewModel.FlightTab).Where(i => i.CardId is "sc.combat" or "sc.vitals"))
            item.IsMember = false;
        vm.WorkspaceTabs.CardPicker(StarCitizenViewModel.FlightTab).Single(i => i.CardId == "sc.trade").IsMember = true;
        Assert.DoesNotContain(vm.Cards, c => c.Id == "sc.combat");

        Assert.True(vm.ResetTabCards(StarCitizenViewModel.FlightTab));

        Assert.Equal(DefaultCards(StarCitizenViewModel.FlightTab), vm.Cards.Select(c => c.Id));
    }

    [Fact]
    public void Reset_cards_on_a_tab_the_player_made_keeps_its_cards()
    {
        var (vm, _) = Create();
        var tab = vm.WorkspaceTabs.Add();
        foreach (var item in vm.WorkspaceTabs.CardPicker(tab.Id).Where(i => i.CardId is "sc.trade" or "sc.pilot"))
            item.IsMember = true;
        vm.SelectTabCommand.Execute(tab.Id);
        var before = vm.Cards.Select(c => c.Id).OrderBy(x => x).ToList();

        Assert.True(vm.ResetTabCards(tab.Id));

        Assert.Equal(before, vm.Cards.Select(c => c.Id).OrderBy(x => x));
    }

    [Fact]
    public void Reset_cards_on_an_unknown_tab_does_nothing()
        => Assert.False(Create().Vm.ResetTabCards("no-such-tab"));

    [Fact]
    public void Reset_all_tabs_restores_the_built_in_layout_and_saves_it()
    {
        var (vm, settings) = Create();
        vm.WorkspaceTabs.Add();
        vm.WorkspaceTabs.Delete(StarCitizenViewModel.CombatTab);
        vm.WorkspaceTabs.Rename(StarCitizenViewModel.FlightTab, "Ship");
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.ResetAllTabs();

        var expected = StarCitizenViewModel.DefaultDashboard().Workspaces.Select(w => w.Id).ToList();
        Assert.Equal(expected, vm.WorkspaceTabs.Tabs.Select(t => t.Id));
        Assert.Equal(expected, settings.Dashboard!.Workspaces.Select(w => w.Id));
        Assert.DoesNotContain(vm.WorkspaceTabs.Tabs, t => t.Name == "Ship");
        Assert.Contains(nameof(StarCitizenViewModel.WorkspaceTabs), raised);
        Assert.Equal(vm.AllCards.Count, vm.Cards.Count);
    }

    [Fact]
    public void Reset_cards_moves_every_card_only_on_that_tab_to_the_active_first_tab()
    {
        var (vm, _) = Create();
        // Overview stays active; trade and health end up only on Flight.
        foreach (var item in vm.WorkspaceTabs.CardPicker(StarCitizenViewModel.FlightTab).Where(i => i.CardId is "sc.trade" or "sc.health"))
            item.IsMember = true;
        foreach (var tab in vm.WorkspaceTabs.Tabs.Select(t => t.Id).Where(t => t != StarCitizenViewModel.FlightTab).ToList())
            foreach (var item in vm.WorkspaceTabs.CardPicker(tab).Where(i => i.CardId is "sc.trade" or "sc.health" && i.IsMember))
                item.IsMember = false;
        Assert.DoesNotContain(vm.Cards, c => c.Id is "sc.trade" or "sc.health");

        Assert.True(vm.ResetTabCards(StarCitizenViewModel.FlightTab));

        Assert.Contains(vm.Cards, c => c.Id == "sc.trade");
        Assert.Contains(vm.Cards, c => c.Id == "sc.health");
    }

    [Fact]
    public void Reset_cards_on_the_only_tab_keeps_cards_that_have_nowhere_else_to_go()
    {
        var (vm, _) = Create();
        foreach (var tab in vm.WorkspaceTabs.Tabs.Select(t => t.Id).Where(t => t != StarCitizenViewModel.FlightTab).ToList())
            vm.WorkspaceTabs.Delete(tab);
        vm.SelectTabCommand.Execute(StarCitizenViewModel.FlightTab);
        var before = vm.Cards.Select(c => c.Id).OrderBy(x => x).ToList();

        Assert.True(vm.ResetTabCards(StarCitizenViewModel.FlightTab));

        Assert.Equal(before, vm.Cards.Select(c => c.Id).OrderBy(x => x));
        Assert.Equal(DefaultCards(StarCitizenViewModel.FlightTab), vm.Cards.Take(DefaultCards(StarCitizenViewModel.FlightTab).Length).Select(c => c.Id));
    }

    [Fact]
    public void Reset_cards_on_a_tab_the_player_made_uses_the_default_card_order()
    {
        var (vm, settings) = Create();
        var tab = vm.WorkspaceTabs.Add();
        foreach (var item in vm.WorkspaceTabs.CardPicker(tab.Id).Where(i => i.CardId is "sc.trade" or "sc.pilot"))
            item.IsMember = true;
        vm.SelectTabCommand.Execute(tab.Id);

        vm.ResetTabCards(tab.Id);

        var expected = vm.AllCards.Select(c => c.Id).Where(vm.Cards.Select(c => c.Id).Contains).ToList();
        Assert.Equal(expected, vm.Cards.Select(c => c.Id));
    }

    [Fact]
    public void A_saved_layout_with_a_null_tab_still_loads()
    {
        var settings = new OrbitOSSettings
        {
            Dashboard = new DashboardSettings
            {
                Workspaces = [null!, new Workspace { Id = StarCitizenViewModel.OverviewTab, Name = "Overview" }],
            },
        };

        var vm = new StarCitizenViewModel(() => settings, saveSettings: () => { });

        Assert.Contains(vm.WorkspaceTabs.Tabs, t => t.Id == StarCitizenViewModel.CombatTab);
    }
}
