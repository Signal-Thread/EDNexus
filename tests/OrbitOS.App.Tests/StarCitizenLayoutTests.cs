using OrbitOS.App.ViewModels;
using OrbitOS.App.Settings;
using Nexus.UI.Dashboard;

namespace OrbitOS.App.Tests;

/// <summary>
/// The Star Citizen dashboard's layout: the same collapsible cards, masonry placement and workspace tabs as
/// the Elite dashboard, saved in their own settings.
/// </summary>
public sealed class StarCitizenLayoutTests
{
    private static (StarCitizenViewModel Vm, OrbitOSSettings Settings, Func<int> Saves) Create(OrbitOSSettings? settings = null)
    {
        settings ??= new OrbitOSSettings();
        var saves = 0;
        var vm = new StarCitizenViewModel(() => settings, saveSettings: () => saves++);
        return (vm, settings, () => saves);
    }

    [Fact]
    public void A_new_install_starts_on_Overview_with_every_card_and_seven_more_tabs()
    {
        var (vm, _, _) = Create();

        Assert.Equal(
            [StarCitizenViewModel.OverviewTab, StarCitizenViewModel.FlightTab, StarCitizenViewModel.CombatTab, StarCitizenViewModel.FootTab,
             StarCitizenViewModel.TradeTab, StarCitizenViewModel.SessionTab, StarCitizenViewModel.MiningTab,
             StarCitizenViewModel.SalvageTab],
            vm.WorkspaceTabs.Tabs.Select(t => t.Id));
        Assert.True(vm.WorkspaceTabs.Tabs[0].IsActive);
        Assert.Equal(vm.AllCards.Count, vm.Cards.Count);
        Assert.Equal(vm.AllCards.Select(c => c.Id).OrderBy(x => x), vm.Cards.Select(c => c.Id).OrderBy(x => x));
        Assert.Equal(15, vm.AllCards.Select(c => c.Id).Distinct().Count());
    }

    [Fact]
    public void Each_tab_shows_only_its_own_cards()
    {
        var (vm, _, _) = Create();

        vm.SelectTabCommand.Execute(StarCitizenViewModel.FlightTab);

        Assert.Equal(["sc.flight", "sc.combat", "sc.vitals", "sc.location", "sc.specs", "sc.contracts", "sc.timeline", "sc.actions"], vm.Cards.Select(c => c.Id));
        Assert.True(vm.WorkspaceTabs.Tabs.Single(t => t.Id == StarCitizenViewModel.FlightTab).IsActive);
    }

    [Fact]
    public void The_flight_line_drops_the_last_speed_once_out_of_a_vehicle()
    {
        var (vm, _, _) = Create();
        var card = vm.AllCards.Single(c => c.Id == "sc.flight");
        (vm.HasShip, vm.ShipName, vm.Speed, vm.FlightState) = (true, "Cutlass", "100 m/s", "Flying");
        card.RefreshCollapsedSummary();
        Assert.Equal("Cutlass · 100 m/s · Flying", card.CollapsedSummary);

        (vm.HasShip, vm.ShipName) = (false, "Not in a vehicle");
        card.RefreshCollapsedSummary();
        Assert.Equal("Not in a vehicle", card.CollapsedSummary);
    }

    [Fact]
    public void Every_card_has_a_one_line_summary_with_no_data_and_with_the_samples()
    {
        var (empty, _, _) = Create();
        Assert.All(empty.AllCards, c => Assert.False(string.IsNullOrWhiteSpace(c.CollapsedSummary), c.Id));

        var settings = new OrbitOSSettings();
        using var vm = new StarCitizenViewModel(() => settings, devMode: () => true, saveSettings: () => { });
        foreach (var card in vm.AllCards) card.IsCollapsed = true;
        var before = vm.AllCards.Single(c => c.Id == "sc.pilot").CollapsedSummary;
        vm.Start();
        vm.Refresh();

        Assert.All(vm.AllCards, c => Assert.False(string.IsNullOrWhiteSpace(c.CollapsedSummary), c.Id));
        Assert.NotEqual(before, vm.AllCards.Single(c => c.Id == "sc.pilot").CollapsedSummary);
    }

    [Fact]
    public void Collapsing_a_card_is_saved_and_restored_in_the_Star_Citizen_settings_only()
    {
        var (vm, settings, saves) = Create();
        var flight = vm.Cards.Single(c => c.Id == "sc.flight");

        flight.ToggleCollapseCommand.Execute(null);
        flight.ToggleWidthCommand.Execute(null);
        vm.SelectTabCommand.Execute(StarCitizenViewModel.TradeTab);

        Assert.True(saves() > 0);
        var overview = settings.Dashboard.Workspaces.Single(w => w.Id == StarCitizenViewModel.OverviewTab);
        var saved = overview.Cards.Single(c => c.Id == "sc.flight");
        Assert.True(saved.Collapsed);
        Assert.Equal(ScCardViewModel.WideWidth, saved.Width);
        Assert.Equal(StarCitizenViewModel.TradeTab, settings.Dashboard.ActiveWorkspaceId);

        // A restart opens on the last tab chosen, and Overview still has the card collapsed and wide.
        var (again, _, _) = Create(settings);
        Assert.True(again.WorkspaceTabs.Tabs.Single(t => t.Id == StarCitizenViewModel.TradeTab).IsActive);
        again.SelectTabCommand.Execute(StarCitizenViewModel.OverviewTab);
        var restored = again.Cards.Single(c => c.Id == "sc.flight");
        Assert.True(restored.IsCollapsed);
        Assert.Equal(2, restored.ColumnSpan);
    }

    [Fact]
    public void A_card_is_collapsed_per_tab()
    {
        var (vm, _, _) = Create();
        vm.Cards.Single(c => c.Id == "sc.vitals").ToggleCollapseCommand.Execute(null);

        vm.SelectTabCommand.Execute(StarCitizenViewModel.FootTab);

        Assert.False(vm.Cards.Single(c => c.Id == "sc.vitals").IsCollapsed);
    }

    [Fact]
    public void Dropping_a_card_places_it_in_that_column_above_the_target()
    {
        var (vm, settings, _) = Create();
        var rendered = vm.Cards.Select((c, i) => (c.Id, Column: i % 3)).ToDictionary(x => x.Id, x => x.Column);

        vm.PlaceCard("sc.timeline", 2, "sc.pilot", rendered);

        var cards = vm.Cards.Select(c => c.Id).ToList();
        Assert.True(cards.IndexOf("sc.timeline") < cards.IndexOf("sc.pilot"));
        Assert.Equal(2, vm.Cards.Single(c => c.Id == "sc.timeline").Column);
        Assert.Equal(2, settings.Dashboard.Workspaces[0].Cards.Single(c => c.Id == "sc.timeline").Column);
    }

    [Fact]
    public void The_combat_card_shows_only_while_there_is_combat_telemetry()
    {
        var (vm, _, _) = Create();
        var combat = vm.AllCards.Single(c => c.Id == "sc.combat");

        Assert.False(vm.HasCombat);
        Assert.False(combat.IsShown);

        vm.HasCombat = true;
        Assert.True(combat.IsShown);
    }

    [Fact]
    public void Tabs_can_be_added_renamed_and_deleted_like_Elite_tabs()
    {
        var (vm, settings, _) = Create();

        vm.AddTabCommand.Execute(null);
        var added = vm.WorkspaceTabs.Tabs.Last();
        Assert.True(added.IsActive);
        Assert.Empty(vm.Cards);

        Assert.True(vm.WorkspaceTabs.Rename(added.Id, "Bounties"));
        Assert.Equal("Bounties", settings.Dashboard.Workspaces.Single(w => w.Id == added.Id).Name);

        Assert.True(vm.WorkspaceTabs.Delete(added.Id));
        Assert.Equal(8, vm.WorkspaceTabs.Tabs.Count);
    }

    [Fact]
    public void Flight_and_on_foot_follow_the_player_but_a_hand_picked_tab_stays()
    {
        var (vm, settings, _) = Create();
        vm.SelectTabCommand.Execute(StarCitizenViewModel.FootTab);

        vm.FollowActivity("ship");
        Assert.True(vm.WorkspaceTabs.Tabs.Single(t => t.Id == StarCitizenViewModel.FlightTab).IsActive);
        Assert.Equal(StarCitizenViewModel.FootTab, settings.Dashboard.ActiveWorkspaceId); // not the startup tab
        vm.FollowActivity("foot");
        Assert.True(vm.WorkspaceTabs.Tabs.Single(t => t.Id == StarCitizenViewModel.FootTab).IsActive);

        vm.SelectTabCommand.Execute(StarCitizenViewModel.TradeTab);
        vm.FollowActivity("ship");
        vm.FollowActivity(null);
        Assert.True(vm.WorkspaceTabs.Tabs.Single(t => t.Id == StarCitizenViewModel.TradeTab).IsActive);
    }
}
