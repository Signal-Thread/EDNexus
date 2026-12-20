using System.Collections.Generic;
using System.Linq;
using Xunit;
using Nexus.Core.Dashboard;

namespace Nexus.Core.Tests.Dashboard;

public class WorkspaceSessionModeTests
{
    private static readonly CardDefaults[] Known =
    {
        new("ship", 452), new("market", 452), new("cargo", 452), new("bounties", 452), new("route", 452),
    };

    private static DashboardSettings Saved(params Workspace[] workspaces) => new() { Workspaces = workspaces.ToList() };

    private static Workspace Page(string id, string name, params string[] cards) => new()
    {
        Id = id,
        Name = name,
        Cards = cards.Select((c, i) => new CardLayout { Id = c, Order = i, Width = 452 }).ToList(),
    };

    [Fact]
    public void Resolve_keeps_mode_fields()
    {
        var combat = Page("c1", "Fight", "ship", "bounties");
        combat.ModeId = "combat";
        combat.CustomName = true;

        var resolved = WorkspaceLayout.Resolve(Known, Saved(Page("main", "Main", "market"), combat));

        var page = resolved.Single(w => w.Id == "c1");
        Assert.Equal("combat", page.ModeId);
        Assert.True(page.CustomName);
    }

    [Fact]
    public void Legacy_workspaces_without_mode_fields_load_unchanged()
    {
        var resolved = WorkspaceLayout.Resolve(Known, Saved(Page("main", "Main", "market", "ship"), Page("b", "Second", "cargo")));

        Assert.Equal(new[] { "main", "b" }, resolved.Select(w => w.Id));
        Assert.Equal(new[] { "Main", "Second" }, resolved.Select(w => w.Name));
        Assert.All(resolved, w => Assert.Null(w.ModeId));
        Assert.All(resolved, w => Assert.False(w.CustomName));
    }

    [Fact]
    public void Select_without_remember_keeps_startup_id()
    {
        var session = new WorkspaceSession(Known, Saved(Page("main", "Main", "market"), Page("b", "B", "cargo")));

        session.Select("b", session.Active.Cards, remember: false);

        Assert.Equal("b", session.ActiveId);
        Assert.Equal("main", session.StartupId);
    }

    [Fact]
    public void WriteTo_stores_startup_id_not_shown_id()
    {
        var session = new WorkspaceSession(Known, Saved(Page("main", "Main", "market"), Page("b", "B", "cargo")));
        session.Select("b", session.Active.Cards, remember: false);

        var dashboard = new DashboardSettings();
        session.WriteTo(dashboard, session.Active.Cards);
        Assert.Equal("main", dashboard.ActiveWorkspaceId);

        session.Select("main", session.Active.Cards);
        session.Select("b", session.Active.Cards);
        session.WriteTo(dashboard, session.Active.Cards);
        Assert.Equal("b", dashboard.ActiveWorkspaceId);
    }

    [Fact]
    public void EnsureModeTab_is_idempotent_and_keeps_existing_names()
    {
        var session = new WorkspaceSession(Known, Saved(Page("main", "Main", "market"), Page("x", "combat", "cargo")));

        var tab = session.EnsureModeTab("combat", new[] { Known[0], Known[3] });
        var again = session.EnsureModeTab("combat", new[] { Known[0] });

        Assert.Same(tab, again);
        Assert.Equal(new[] { "main", "x", tab.Id }, session.Workspaces.Select(w => w.Id));
        Assert.Equal("combat", session.Workspaces[1].Name);          // the commander's own tab is untouched
        Assert.Equal("combat", tab.ModeId);
        Assert.False(tab.CustomName);
        Assert.Equal(new[] { "ship", "bounties" }, tab.Cards.OrderBy(c => c.Order).Select(c => c.Id));
        Assert.Same(tab, session.FindMode("combat"));
    }

    [Fact]
    public void Delete_active_returns_first_tab_cards()
    {
        var session = new WorkspaceSession(Known, Saved(Page("main", "Main", "market"), Page("b", "B", "cargo")));
        session.Select("b", session.Active.Cards);

        var shown = session.Delete("b", session.Active.Cards);

        Assert.NotNull(shown);
        Assert.Equal("main", session.ActiveId);
        Assert.Contains(shown!, c => c.Id == "cargo");   // a card on no page lands on the first
    }

    [Fact]
    public void Delete_last_tab_is_refused()
    {
        var session = new WorkspaceSession(Known, Saved(Page("main", "Main", "market")));

        Assert.Null(session.Delete("main", session.Active.Cards));
        Assert.Single(session.Workspaces);
    }

    [Fact]
    public void ResetCards_replaces_membership_with_defaults()
    {
        var session = new WorkspaceSession(Known, Saved(Page("main", "Main", "market")));
        var tab = session.EnsureModeTab("combat", new[] { Known[0] });
        session.SetMembership(tab.Id, Known[2], true, session.Active.Cards);
        tab.Cards[0].Collapsed = true;

        session.ResetCards(tab.Id, new[] { Known[0], Known[3] }, session.Active.Cards);

        Assert.Equal(new[] { "ship", "bounties" }, tab.Cards.OrderBy(c => c.Order).Select(c => c.Id));
        Assert.All(tab.Cards, c => Assert.False(c.Collapsed));
    }

    [Fact]
    public void Rename_mode_tab_sets_custom_name()
    {
        var session = new WorkspaceSession(Known, Saved(Page("main", "Main", "market")));
        var tab = session.EnsureModeTab("combat", new[] { Known[0] });

        Assert.True(session.Rename(tab.Id, "Pew pew"));

        Assert.Equal("Pew pew", tab.Name);
        Assert.True(tab.CustomName);
    }

    [Fact]
    public void Move_reorders_tabs()
    {
        var session = new WorkspaceSession(Known, Saved(Page("main", "Main", "market"), Page("b", "B", "cargo")));

        Assert.True(session.Move("b", 0));

        Assert.Equal(new[] { "b", "main" }, session.Workspaces.Select(w => w.Id));
    }
}
