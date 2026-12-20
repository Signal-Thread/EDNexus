using System.Collections.Generic;
using System.Linq;
using EDNexus.App.ViewModels;
using EDNexus.Core.Modes;
using EDNexus.Core.Settings;
using Xunit;
using Nexus.UI.Dashboard;
using Nexus.Core.Dashboard;

namespace EDNexus.App.Tests;

public class WorkspaceTabsTests
{
    private static readonly WorkspaceCard[] Cards =
    {
        new("ship", "SHIP", 452), new("market", "MARKET", 452), new("cargo", "CARGO HOLD", 452),
        new("bounties", "BOUNTIES", 452), new("missions", "MISSIONS", 452), new("session", "SESSION", 452),
    };

    private sealed class Rig
    {
        public readonly WorkspaceSession Session;
        public readonly WorkspaceTabs Tabs;
        public IReadOnlyList<CardLayout> Shown;
        public int Saves;
        public readonly List<string> UserSelections = new();

        public Rig(params Workspace[] pages)
        {
            Session = new WorkspaceSession(Cards.Select(c => c.Defaults),
                new DashboardSettings { Workspaces = pages.ToList() });
            Shown = Session.Active.Cards;
            Tabs = new WorkspaceTabs(Session, Cards, () => Shown, l => Shown = l, () => Saves++, EliteWorkspaceModes.Instance);
            Tabs.UserSelected += UserSelections.Add;
        }
    }

    private static Workspace Page(string id, string name, params string[] cards) => new()
    {
        Id = id, Name = name,
        Cards = cards.Select((c, i) => new CardLayout { Id = c, Order = i, Width = 452 }).ToList(),
    };

    [Fact]
    public void Tabs_reflect_session_and_active_flag()
    {
        var rig = new Rig(Page("main", "Main", "ship"), Page("b", "Trade", "market"));

        Assert.Equal(new[] { "Main", "Trade" }, rig.Tabs.Tabs.Select(t => t.Name));
        Assert.True(rig.Tabs.Tabs[0].IsActive);

        Assert.True(rig.Tabs.Select("b", remember: true));

        Assert.True(rig.Tabs.Tabs[1].IsActive);
        Assert.False(rig.Tabs.Tabs[0].IsActive);
        Assert.Contains(rig.Shown, c => c.Id == "market");
        Assert.Equal(new[] { "b" }, rig.UserSelections);
        Assert.Equal("Trade workspace", rig.Tabs.Tabs[1].AccessibleName);
    }

    [Fact]
    public void Mode_tab_name_follows_resource_until_renamed()
    {
        var rig = new Rig(Page("main", "Main", "ship"));
        var tab = rig.Tabs.EnsureModeTab(ModeIds.Combat);

        var vm = rig.Tabs.Tabs.Single(t => t.Id == tab.Id);
        Assert.Equal("Combat", vm.Name);
        Assert.True(vm.IsMode);
        Assert.Equal(new[] { "ship", "bounties", "missions" }, tab.Cards.OrderBy(c => c.Order).Select(c => c.Id));

        Assert.True(rig.Tabs.Rename(tab.Id, "Pew"));
        Assert.Equal("Pew", rig.Tabs.Tabs.Single(t => t.Id == tab.Id).Name);
    }

    [Fact]
    public void Mode_default_cards_the_app_lacks_are_skipped()
    {
        var rig = new Rig(Page("main", "Main", "ship"));
        var tab = rig.Tabs.EnsureModeTab(ModeIds.Trading);   // market, trade, cargo: only two exist here

        Assert.Equal(new[] { "market", "cargo" }, tab.Cards.OrderBy(c => c.Order).Select(c => c.Id));
    }

    [Fact]
    public void Delete_active_tab_shows_another()
    {
        var rig = new Rig(Page("main", "Main", "ship"), Page("b", "B", "market"));
        rig.Tabs.Select("b", remember: true);

        Assert.True(rig.Tabs.Delete("b"));

        Assert.Single(rig.Tabs.Tabs);
        Assert.True(rig.Tabs.Tabs[0].IsActive);
        Assert.Contains(rig.Shown, c => c.Id == "market");
    }

    [Fact]
    public void Card_picker_toggle_changes_membership()
    {
        // Every card is placed somewhere, so the first page gets no strays (Resolve's rule).
        var rig = new Rig(Page("main", "Main", "ship"), Page("b", "B", "ship", "market", "cargo", "bounties", "missions", "session"));

        var picker = rig.Tabs.CardPicker("main");
        Assert.Equal(Cards.Length, picker.Count);
        var cargo = picker.Single(p => p.CardId == "cargo");
        Assert.False(cargo.IsMember);

        cargo.IsMember = true;

        Assert.Contains(rig.Shown, c => c.Id == "cargo");                         // main is on screen
        Assert.Contains(rig.Session.Find("main")!.Cards, c => c.Id == "cargo");
        Assert.True(rig.Saves > 0);

        picker.Single(p => p.CardId == "ship").IsMember = false;
        Assert.DoesNotContain(rig.Shown, c => c.Id == "ship");
    }

    [Fact]
    public void Select_by_index_out_of_range_is_ignored()
    {
        var rig = new Rig(Page("main", "Main", "ship"), Page("b", "B", "market"));

        Assert.False(rig.Tabs.SelectByIndex(5));
        Assert.False(rig.Tabs.SelectByIndex(0));
        Assert.True(rig.Tabs.SelectByIndex(2));
        Assert.Equal("b", rig.Session.ActiveId);
    }

    [Fact]
    public void Auto_select_does_not_change_startup_tab_or_raise_user_selected()
    {
        var rig = new Rig(Page("main", "Main", "ship"), Page("b", "B", "market"));

        rig.Tabs.Select("b", remember: false);

        Assert.Equal("b", rig.Session.ActiveId);
        Assert.Equal("main", rig.Session.StartupId);
        Assert.Empty(rig.UserSelections);
    }

    [Fact]
    public void Move_left_and_right()
    {
        var rig = new Rig(Page("main", "Main", "ship"), Page("b", "B", "market"));

        Assert.True(rig.Tabs.MoveLeft("b"));
        Assert.Equal(new[] { "b", "main" }, rig.Tabs.Tabs.Select(t => t.Id));
        Assert.False(rig.Tabs.MoveLeft("b"));
        Assert.True(rig.Tabs.MoveRight("b"));
        Assert.Equal(new[] { "main", "b" }, rig.Tabs.Tabs.Select(t => t.Id));
    }

    [Fact]
    public void Add_creates_and_shows_a_new_empty_tab()
    {
        var rig = new Rig(Page("main", "Main", "ship"));

        var added = rig.Tabs.Add();

        Assert.Equal(2, rig.Tabs.Tabs.Count);
        Assert.Equal(added.Id, rig.Session.ActiveId);
        Assert.Empty(rig.Shown);
    }

    [Fact]
    public void ResetModeCards_restores_defaults_on_screen()
    {
        var rig = new Rig(Page("main", "Main", "ship"));
        var tab = rig.Tabs.EnsureModeTab(ModeIds.Combat);
        rig.Tabs.Select(tab.Id, remember: true);
        rig.Tabs.CardPicker(tab.Id).Single(p => p.CardId == "ship").IsMember = false;

        Assert.True(rig.Tabs.ResetModeCards(tab.Id));

        Assert.Equal(new[] { "ship", "bounties", "missions" }, rig.Shown.OrderBy(c => c.Order).Select(c => c.Id));
        Assert.False(rig.Tabs.ResetModeCards("main"));   // not a mode tab
    }

    [Fact]
    public void Card_picker_cannot_take_a_card_off_its_last_tab()
    {
        var rig = new Rig(Page("main", "Main", "ship"), Page("b", "B", "market", "cargo", "bounties", "missions", "session"));
        var ship = rig.Tabs.CardPicker("main").Single(p => p.CardId == "ship");

        ship.IsMember = false;

        Assert.True(ship.IsMember);                                    // snapped back
        Assert.Contains(rig.Session.Find("main")!.Cards, c => c.Id == "ship");
    }

    [Fact]
    public void Resetting_a_mode_tab_keeps_cards_that_were_only_there()
    {
        var rig = new Rig(Page("main", "Main", "ship"), Page("b", "B", "market", "bounties", "missions", "session"));
        var tab = rig.Tabs.EnsureModeTab(ModeIds.Combat);
        rig.Tabs.CardPicker(tab.Id).Single(p => p.CardId == "cargo").IsMember = true;
        rig.Tabs.CardPicker("main").Single(p => p.CardId == "cargo").IsMember = false;   // cargo now only on combat

        rig.Tabs.ResetModeCards(tab.Id);

        Assert.Contains(rig.Session.Workspaces, w => w.Cards.Any(c => c.Id == "cargo"));
    }

    [Fact]
    public void Card_picker_title_uses_a_format()
        => Assert.Equal("Cards on this tab: Combat", EDNexus.App.Resources.WorkspaceStrings.CardsTitle("Combat"));
}
