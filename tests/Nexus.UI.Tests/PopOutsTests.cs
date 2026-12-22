using Nexus.Core.Dashboard;
using Nexus.UI.Dashboard;

namespace Nexus.UI.Tests;

public class PopOutsTests
{
    private sealed class Card(string id) : DashboardCard(id, id.ToUpperInvariant(), NarrowWidth);

    /// <summary>A dashboard shell without a window: two tabs over cards a, b and c.</summary>
    private sealed class Shell
    {
        public readonly List<Card> All = [new("a"), new("b"), new("c")];
        public readonly DashboardSettings Settings;
        public readonly PopOuts PopOuts;
        public readonly WorkspaceTabs Tabs;
        public readonly List<string> Changes = [];
        public int Saves;
        private readonly WorkspaceSession _session;
        private List<Card> _shown = [];

        public Shell(DashboardSettings? settings = null)
        {
            Settings = settings ?? new DashboardSettings
            {
                Workspaces =
                [
                    new Workspace { Id = "one", Name = "One", Cards = [Entry("a", 0, column: 1, collapsed: true, width: DashboardCard.WideWidth), Entry("b", 1)] },
                    new Workspace { Id = "two", Name = "Two", Cards = [Entry("c", 0), Entry("a", 1)] },
                ],
            };
            _session = new WorkspaceSession(All.Select(c => new CardDefaults(c.Id, c.DefaultWidth)), Settings);
            Show(_session.Active.Cards);
            Tabs = new WorkspaceTabs(_session, All.Select(c => new WorkspaceCard(c.Id, c.Title, c.DefaultWidth)).ToList(), Current, Show, SaveLayout);
            foreach (var card in All) card.LayoutChanged += _ => SaveLayout();
            PopOuts = new PopOuts(All, Settings, () => Saves++);
            PopOuts.Changed += c => Changes.Add($"{c.Id}:{c.IsPoppedOut}");
        }

        public Card this[string id] => All.Single(c => c.Id == id);

        public CardLayout Saved(string tab, string id) => Settings.Workspaces.Single(w => w.Id == tab).Cards.Single(c => c.Id == id);

        public void SaveLayout()
        {
            _session.WriteTo(Settings, Current());
            Saves++;
        }

        private static CardLayout Entry(string id, int order, int column = -1, bool collapsed = false, double width = 452)
            => new() { Id = id, Order = order, Column = column, Collapsed = collapsed, Width = width };

        private void Show(IReadOnlyList<CardLayout> layout)
        {
            _shown = layout.OrderBy(l => l.Order).Select(l => this[l.Id]).ToList();
            foreach (var l in layout) this[l.Id].ApplyLayout(l.Visible, l.Width, l.Collapsed, l.Column);
        }

        private List<CardLayout> Current() => _shown.Select((c, i) => new CardLayout
        {
            Id = c.Id, Order = i, Visible = c.IsVisible, Width = c.Width, Collapsed = c.LayoutCollapsed, Column = c.Column,
        }).ToList();
    }

    [Fact]
    public void A_popped_out_card_is_open_and_goes_back_as_it_was()
    {
        var shell = new Shell();
        var a = shell["a"];

        a.TogglePopOutCommand.Execute(null);

        Assert.True(a.IsPoppedOut);
        Assert.False(a.IsCollapsed);
        shell.SaveLayout();
        var saved = shell.Saved("one", "a");
        Assert.Equal((0, 1, true, DashboardCard.WideWidth), (saved.Order, saved.Column, saved.Collapsed, saved.Width));

        a.TogglePopOutCommand.Execute(null);

        Assert.False(a.IsPoppedOut);
        Assert.True(a.IsCollapsed);
        Assert.True(a.IsWide);
        Assert.Equal(1, a.Column);
        Assert.Equal(["a:True", "a:False"], shell.Changes);
    }

    [Fact]
    public void Switching_tabs_leaves_the_window_alone_and_docking_follows_the_tab_shown()
    {
        var shell = new Shell();
        var a = shell["a"];
        shell.PopOuts.PopOut(a);

        shell.Tabs.Select("two", remember: false);
        Assert.True(a.IsPoppedOut);
        Assert.False(a.IsCollapsed);
        shell.Tabs.Select("one", remember: false);
        Assert.False(a.IsCollapsed);
        Assert.True(shell.Saved("one", "a").Collapsed);
        Assert.False(shell.Saved("two", "a").Collapsed);

        shell.Tabs.Select("two", remember: false);
        shell.PopOuts.Dock(a);
        Assert.False(a.IsCollapsed);
        shell.Tabs.Select("one", remember: false);
        Assert.True(a.IsCollapsed);
    }

    [Fact]
    public void Cards_left_out_come_back_out_at_the_next_start()
    {
        var first = new Shell();
        first.PopOuts.PopOut(first["a"]);
        first.PopOuts.Placement(first["a"]).Width = 600;
        first.PopOuts.PopOut(first["b"]);
        first.PopOuts.Dock(first["b"]);

        var second = new Shell(first.Settings);

        Assert.Equal(["a"], second.PopOuts.Open.Select(c => c.Id));
        Assert.False(second["a"].IsCollapsed);
        Assert.Equal(600, second.PopOuts.Placement(second["a"]).Width);
        second.PopOuts.Dock(second["a"]);
        Assert.True(second["a"].IsCollapsed);
        Assert.Equal(600, second.PopOuts.Placement(second["a"]).Width);
    }

    [Fact]
    public void Reset_docks_every_card_and_forgets_the_windows()
    {
        var shell = new Shell();
        shell.PopOuts.PopOut(shell["a"]);
        shell.PopOuts.PopOut(shell["c"]);

        shell.PopOuts.Reset();

        Assert.Empty(shell.PopOuts.Open);
        Assert.Null(shell.Settings.PopOuts);
    }

    [Fact]
    public void Entries_for_unknown_cards_or_damaged_ones_are_ignored()
    {
        var settings = new Shell().Settings;
        settings.PopOuts = [null!, new PopOutCard { Id = "gone", Open = true }, new PopOutCard { Id = "B", Open = true }];

        Assert.Equal(["b"], new Shell(settings).PopOuts.Open.Select(c => c.Id));
    }

    [Fact]
    public void Starting_with_nothing_out_changes_and_saves_nothing()
    {
        var shell = new Shell();
        Assert.Null(shell.Settings.PopOuts);
        Assert.Equal(0, shell.Saves);
    }
}
