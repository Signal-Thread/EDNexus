using Nexus.Core.Dashboard;
using Nexus.UI.Dashboard;

namespace Nexus.UI.Tests;

public class DashboardCardTests
{
    private sealed class Card(string id = "a", double width = DashboardCard.NarrowWidth) : DashboardCard(id, "A", width);

    private sealed class SummaryCard : DashboardCard
    {
        public SummaryCard() : base("s", "S", NarrowWidth) { }
        public string Text { get; set; } = "";
        protected override string BuildCollapsedSummary() => Text;
        public static string Join(params string?[] parts) => JoinSummary(parts);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \r\n ")]
    public void A_card_with_nothing_to_say_still_has_a_summary(string text)
    {
        Assert.Equal("No data yet", new Card().CollapsedSummary);
        Assert.Equal("No data yet", new SummaryCard { Text = text }.CollapsedSummary);
    }

    [Fact]
    public void The_summary_is_always_one_line_and_raises_only_real_changes()
    {
        var card = new SummaryCard { Text = "Sol\r\n  12 ly" };
        Assert.Equal("Sol 12 ly", card.CollapsedSummary);
        var raised = 0;
        card.PropertyChanged += (_, e) => raised += e.PropertyName == nameof(DashboardCard.CollapsedSummary) ? 1 : 0;

        card.RefreshCollapsedSummary();
        Assert.Equal(0, raised);

        card.Text = "Maia";
        card.ToggleCollapseCommand.Execute(null); // collapsing reads it again
        Assert.Equal("Maia", card.CollapsedSummary);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void Joining_leaves_out_blank_parts_and_placeholders()
        => Assert.Equal("a · b", SummaryCard.Join("a", null, " ", "—", "b"));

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

    [Fact]
    public void Compact_widths_apply_to_cards_put_on_a_tab_and_never_to_cards_already_there()
    {
        WorkspaceCard[] cards = [new("a", "A", DashboardCard.WideWidth), new("b", "B", DashboardCard.WideWidth)];
        var session = new WorkspaceSession(cards.Select(c => c.Defaults), null);
        IReadOnlyList<CardLayout> shown = session.Active.Cards;
        var tabs = new WorkspaceTabs(session, cards, () => shown, l => shown = l, () => { }) { CompactWidths = true };
        Assert.All(shown, c => Assert.Equal(DashboardCard.WideWidth, c.Width));

        var main = session.ActiveId;
        var added = tabs.Add();
        tabs.CardPicker(added.Id).Single(c => c.CardId == "b").IsMember = true;

        Assert.Equal(DashboardCard.NarrowWidth, Assert.Single(session.Find(added.Id)!.Cards).Width);
        Assert.All(session.Find(main)!.Cards, c => Assert.Equal(DashboardCard.WideWidth, c.Width));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_card_moved_by_a_reset_gets_the_width_the_density_gives(bool otherTab)
    {
        WorkspaceCard[] cards = [new("a", "A", DashboardCard.WideWidth), new("b", "B", DashboardCard.WideWidth)];
        var session = new WorkspaceSession(cards.Select(c => c.Defaults), null);
        IReadOnlyList<CardLayout> shown = session.Active.Cards;
        var tabs = new WorkspaceTabs(session, cards, () => shown, l => shown = l, () => { }) { CompactWidths = true };
        var main = session.ActiveId;
        var home = main;
        if (otherTab)
        {
            home = tabs.Add().Id;   // empty, so the reset below moves "b" here
            tabs.CardPicker(home).Single(c => c.CardId == "a").IsMember = true;
        }

        Assert.True(tabs.ResetCards(main, [cards[0].Defaults]));

        Assert.Equal(DashboardCard.NarrowWidth, session.Find(home)!.Cards.Single(c => c.Id == "b").Width);
    }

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
