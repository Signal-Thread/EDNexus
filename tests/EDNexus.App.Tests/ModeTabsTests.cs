using System.Collections.Generic;
using System.Linq;
using EDNexus.App.ViewModels;
using EDNexus.Core.Modes;
using EDNexus.Core.Settings;
using Xunit;
using Nexus.UI.Dashboard;
using Nexus.Core.Dashboard;

namespace EDNexus.App.Tests;

public class ModeTabsTests
{
    private static readonly WorkspaceCard[] Cards =
        new[] { "ship", "bounties", "missions", "session", "market", "trade", "cargo", "route", "colonisation", "shopping",
                "carrier", "exploration-session", "exobio", "mining", "materials", "engineers", "survey" }
        .Select(id => new WorkspaceCard(id, id.ToUpperInvariant(), 452)).ToArray();

    private static (WorkspaceSession, WorkspaceTabs) Rig(params Workspace[] pages)
    {
        var session = new WorkspaceSession(Cards.Select(c => c.Defaults), new DashboardSettings { Workspaces = pages.ToList() });
        IReadOnlyList<CardLayout> shown = session.Active.Cards;
        return (session, new WorkspaceTabs(session, Cards, () => shown, l => shown = l, () => { }, EliteWorkspaceModes.Instance));
    }

    private static Workspace Page(string id, string name, params string[] cards) => new()
    {
        Id = id, Name = name,
        Cards = cards.Select((c, i) => new CardLayout { Id = c, Order = i, Width = 452 }).ToList(),
    };

    [Fact]
    public void Enabling_adds_mode_tabs_after_existing_tabs_without_renaming()
    {
        var (session, tabs) = Rig(Page("main", "Main", "ship"), Page("t", "Trading", "market"));
        var settings = new ModeSettings { Enabled = true };

        tabs.ApplyModes(settings);

        Assert.Equal(new[] { "main", "t" }, session.Workspaces.Take(2).Select(w => w.Id));
        Assert.Equal("Trading", session.Workspaces[1].Name);
        Assert.Null(session.Workspaces[1].ModeId);
        Assert.Equal(ModeCatalog.All.Count + 2, session.Workspaces.Count);
        Assert.All(ModeCatalog.All, m => Assert.NotNull(session.FindMode(m.Id)));
    }

    [Fact]
    public void Mode_tabs_open_their_secondary_cards()
    {
        var (session, tabs) = Rig();
        tabs.ApplyModes(new ModeSettings { Enabled = true });

        var cards = ModeCatalog.All.SelectMany(m => session.FindMode(m.Id)!.Cards).ToList();
        Assert.Contains(cards, c => EliteDashboard.SecondaryCards.Contains(c.Id));
        Assert.All(cards, c => Assert.False(c.Collapsed));
    }

    [Fact]
    public void Disabled_master_switch_adds_nothing()
    {
        var (session, tabs) = Rig(Page("main", "Main", "ship"));
        tabs.ApplyModes(new ModeSettings());
        Assert.Single(session.Workspaces);
    }

    [Fact]
    public void Reenabling_reuses_tabs_with_their_cards()
    {
        var (session, tabs) = Rig(Page("main", "Main", "ship"));
        var settings = new ModeSettings { Enabled = true };
        tabs.ApplyModes(settings);
        var combat = session.FindMode(ModeIds.Combat)!;
        tabs.CardPicker(combat.Id).Single(p => p.CardId == "cargo").IsMember = true;

        settings.Enabled = false;
        tabs.ApplyModes(settings);
        settings.Enabled = true;
        tabs.ApplyModes(settings);

        Assert.Same(combat, session.FindMode(ModeIds.Combat));
        Assert.Contains(combat.Cards, c => c.Id == "cargo");
        Assert.Equal(ModeCatalog.All.Count + 1, session.Workspaces.Count);
    }

    [Fact]
    public void Modes_turned_off_get_no_tab()
    {
        var (session, tabs) = Rig(Page("main", "Main", "ship"));
        var settings = new ModeSettings { Enabled = true, DisabledModes = { ModeIds.Mining } };

        tabs.ApplyModes(settings);

        Assert.Null(session.FindMode(ModeIds.Mining));
    }

    [Fact]
    public void Reset_all_skips_disabled_modes_and_recreates_missing()
    {
        var (session, tabs) = Rig(Page("main", "Main", "ship"));
        var settings = new ModeSettings { Enabled = true };
        tabs.ApplyModes(settings);
        var combat = session.FindMode(ModeIds.Combat)!;
        tabs.CardPicker(combat.Id).Single(p => p.CardId == "cargo").IsMember = true;
        var mining = session.FindMode(ModeIds.Mining)!;
        tabs.CardPicker(mining.Id).Single(p => p.CardId == "ship").IsMember = true;
        tabs.Delete(session.FindMode(ModeIds.Trading)!.Id);
        settings.DisabledModes.Add(ModeIds.Mining);

        tabs.ResetAllModeTabs(settings);

        Assert.DoesNotContain(combat.Cards, c => c.Id == "cargo");          // reset
        Assert.Contains(mining.Cards, c => c.Id == "ship");                // disabled: left alone
        Assert.NotNull(session.FindMode(ModeIds.Trading));                 // re-created
    }
}
