using EDNexus.App.ViewModels;

namespace EDNexus.App.Tests;

public class ScWorkspaceTests
{
    private static ScWorkspace Make(string? tab = null, IEnumerable<string>? collapsed = null, List<string>? savedTabs = null, List<IReadOnlyList<string>>? savedCollapsed = null)
        => new(tab, collapsed, t => savedTabs?.Add(t), c => savedCollapsed?.Add(c));

    [Fact]
    public void Overview_shows_every_card_and_is_the_default()
    {
        var w = Make();
        Assert.Equal("overview", w.ActiveTab!.Id);
        Assert.All(ScWorkspace.CardDefinitions, d => Assert.True(w[d.Id].IsShown));
    }

    [Fact]
    public void Selecting_a_tab_filters_cards_and_saves()
    {
        var saved = new List<string>();
        var w = Make(savedTabs: saved);
        w.SelectTabCommand.Execute("trading");
        Assert.True(w["trade"].IsShown);
        Assert.False(w["vitals"].IsShown);
        Assert.Equal(["trading"], saved);
        Assert.Single(w.Tabs, t => t.IsActive);
    }

    [Fact]
    public void Restores_saved_tab_and_collapsed_cards_and_saves_collapse_changes()
    {
        var saved = new List<IReadOnlyList<string>>();
        var w = Make("session", ["party"], savedCollapsed: saved);
        Assert.Equal("session", w.ActiveTab!.Id);
        Assert.True(w["party"].IsCollapsed);
        w["timeline"].ToggleCollapseCommand.Execute(null);
        Assert.Equal(["party", "timeline"], saved.Single().OrderBy(x => x));
        Assert.Equal("▸", w["timeline"].CollapseGlyph);
    }

    [Fact]
    public void Activity_tabs_follow_the_player_but_a_hand_picked_tab_stays()
    {
        var w = Make("foot");
        w.FollowActivity("ship");
        Assert.Equal("flight", w.ActiveTab!.Id);
        w.FollowActivity("foot");
        Assert.Equal("foot", w.ActiveTab!.Id);
        w.SelectTabCommand.Execute("trading");
        w.FollowActivity("ship");
        Assert.Equal("trading", w.ActiveTab!.Id);
        Make("unknown-tab").FollowActivity(null);
    }
}
