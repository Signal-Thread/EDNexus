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
}
