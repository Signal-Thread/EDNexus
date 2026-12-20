using Nexus.Core.Dashboard;
using Nexus.UI.Dashboard;

namespace Nexus.UI.Tests;

public class DashboardCardTests
{
    private sealed class Card(string id = "a", double width = DashboardCard.NarrowWidth) : DashboardCard(id, "A", width);

    [Fact]
    public void A_saved_layout_applies_silently_and_falls_back_to_the_default_width()
    {
        var card = new Card();
        var raised = 0;
        card.LayoutChanged += _ => raised++;

        card.ApplyLayout(visible: false, width: 0, collapsed: true, column: 2);

        Assert.Equal(0, raised);
        Assert.False(card.IsVisible);
        Assert.Equal(DashboardCard.NarrowWidth, card.Width);
        Assert.True(card.IsCollapsed);
        Assert.Equal(2, card.Column);
    }

    [Fact]
    public void The_chrome_commands_change_the_layout_and_say_so()
    {
        var card = new Card();
        var raised = new List<DashboardCard>();
        card.LayoutChanged += raised.Add;

        card.ToggleCollapseCommand.Execute(null);
        card.ToggleWidthCommand.Execute(null);
        card.HideCommand.Execute(null);

        Assert.Equal(3, raised.Count);
        Assert.All(raised, c => Assert.Same(card, c));
        Assert.True(card.IsCollapsed);
        Assert.Equal("▸", card.CollapseGlyph);
        Assert.True(card.IsWide);
        Assert.Equal(2, card.ColumnSpan);
        Assert.False(card.IsShown);
    }

    [Fact]
    public void A_card_that_does_not_apply_is_not_shown_and_that_is_not_persisted()
    {
        var card = new Card();
        var raised = 0;
        card.LayoutChanged += _ => raised++;

        card.IsApplicable = false;

        Assert.False(card.IsShown);
        Assert.Equal(0, raised);
        Assert.Equal(CardLayout.AutoColumn, card.Column);
    }
}

public class WorkspaceTabsTests
{
    private sealed class Modes : IWorkspaceModes
    {
        public IReadOnlyList<string> ModeIds { get; } = ["combat"];
        public IReadOnlyList<string> DefaultCards(string modeId) => modeId == "combat" ? ["b", "missing"] : [];
        public string DisplayName(string modeId) => "Combat!";
    }

    private static readonly WorkspaceCard[] Cards = [new("a", "A", 452), new("b", "B", 452)];

    private static WorkspaceTabs Tabs(IWorkspaceModes? modes)
    {
        var session = new WorkspaceSession(Cards.Select(c => c.Defaults), null);
        IReadOnlyList<CardLayout> shown = session.Active.Cards;
        return new WorkspaceTabs(session, Cards, () => shown, l => shown = l, () => { }, modes);
    }

    [Fact]
    public void A_mode_tab_starts_with_the_modes_cards_this_app_has_and_shows_the_modes_name()
    {
        var tabs = Tabs(new Modes());
        tabs.ApplyModes(["combat"]);

        var tab = tabs.EnsureModeTab("combat");
        Assert.Equal(new[] { "b" }, tab.Cards.Select(c => c.Id));
        Assert.Equal("Combat!", tabs.DisplayName(tab));
        Assert.Contains(tabs.Tabs, t => t.IsMode && t.Name == "Combat!");
    }

    [Fact]
    public void Without_modes_a_mode_tab_is_just_a_named_empty_tab()
    {
        var tabs = Tabs(null);
        var tab = tabs.EnsureModeTab("combat");

        Assert.Empty(tab.Cards);
        Assert.Equal("combat", tabs.DisplayName(tab));
    }
}
