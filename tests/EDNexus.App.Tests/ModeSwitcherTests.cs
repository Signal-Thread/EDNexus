using System.Collections.Generic;
using EDNexus.App.Services.Modes;
using EDNexus.Core.Modes;
using Xunit;

namespace EDNexus.App.Tests;

public class ModeSwitcherTests
{
    private sealed class Target : IModeSwitchTarget
    {
        public string ActiveWorkspaceId { get; set; } = "main";
        public readonly Dictionary<string, string> ModeTabs = new() { [ModeIds.Combat] = "tab-combat", [ModeIds.Trading] = "tab-trade" };
        public readonly HashSet<string> Tabs = new() { "main", "other", "tab-combat", "tab-trade" };
        public bool IsInteracting { get; set; }
        public readonly List<string> AutoSelected = new();

        public string? FindModeTab(string modeId) => ModeTabs.TryGetValue(modeId, out var id) ? id : null;
        public bool Exists(string workspaceId) => Tabs.Contains(workspaceId);
        public void AutoSelect(string workspaceId) { AutoSelected.Add(workspaceId); ActiveWorkspaceId = workspaceId; }

        /// <summary>The commander clicks a tab: the target changes and the switcher is told.</summary>
        public void Click(ModeSwitcher s, string id) { ActiveWorkspaceId = id; s.OnUserSelected(id); }
    }

    private static (Target, ModeSwitcher, ModeSettings) Rig()
    {
        var t = new Target();
        var settings = new ModeSettings { Enabled = true };
        return (t, new ModeSwitcher(t, () => settings), settings);
    }

    private static readonly string[] None = System.Array.Empty<string>();
    private static string[] M(params string[] ids) => ids;

    [Fact]
    public void Switches_to_mode_tab_and_returns_when_inactive()
    {
        var (t, s, _) = Rig();
        s.OnActiveModesChanged(M(ModeIds.Combat));
        Assert.Equal("tab-combat", t.ActiveWorkspaceId);

        s.OnActiveModesChanged(None);
        Assert.Equal("main", t.ActiveWorkspaceId);
        Assert.Equal(new[] { "tab-combat", "main" }, t.AutoSelected);
    }

    [Fact]
    public void Already_on_mode_tab_records_no_return()
    {
        var (t, s, _) = Rig();
        t.ActiveWorkspaceId = "tab-combat";
        s.OnActiveModesChanged(M(ModeIds.Combat));
        s.OnActiveModesChanged(None);
        Assert.Empty(t.AutoSelected);
        Assert.Equal("tab-combat", t.ActiveWorkspaceId);
    }

    [Fact]
    public void Manual_click_cancels_return_and_snoozes_mode()
    {
        var (t, s, _) = Rig();
        s.OnActiveModesChanged(M(ModeIds.Combat));
        t.Click(s, "other");

        s.OnActiveModesChanged(M(ModeIds.Combat));   // more combat signals: stay where the commander went
        Assert.Equal("other", t.ActiveWorkspaceId);

        s.OnActiveModesChanged(None);                // combat over: no auto-return either
        Assert.Equal("other", t.ActiveWorkspaceId);
        Assert.Equal(new[] { "tab-combat" }, t.AutoSelected);
    }

    [Fact]
    public void Snoozed_mode_reactivates_after_going_inactive()
    {
        var (t, s, _) = Rig();
        s.OnActiveModesChanged(M(ModeIds.Combat));
        t.Click(s, "other");
        s.OnActiveModesChanged(None);

        s.OnActiveModesChanged(M(ModeIds.Combat));
        Assert.Equal("tab-combat", t.ActiveWorkspaceId);
        s.OnActiveModesChanged(None);
        Assert.Equal("other", t.ActiveWorkspaceId);
    }

    [Fact]
    public void Different_mode_overrides_snooze()
    {
        var (t, s, _) = Rig();
        s.OnActiveModesChanged(M(ModeIds.Trading));
        t.Click(s, "other");

        s.OnActiveModesChanged(M(ModeIds.Combat, ModeIds.Trading));
        Assert.Equal("tab-combat", t.ActiveWorkspaceId);

        s.OnActiveModesChanged(M(ModeIds.Trading));   // combat over; trading still snoozed
        Assert.Equal("other", t.ActiveWorkspaceId);
    }

    [Fact]
    public void Mode_to_mode_keeps_original_return_tab()
    {
        var (t, s, _) = Rig();
        s.OnActiveModesChanged(M(ModeIds.Trading));
        s.OnActiveModesChanged(M(ModeIds.Combat, ModeIds.Trading));
        Assert.Equal("tab-combat", t.ActiveWorkspaceId);
        s.OnActiveModesChanged(M(ModeIds.Trading));
        Assert.Equal("tab-trade", t.ActiveWorkspaceId);
        s.OnActiveModesChanged(None);
        Assert.Equal("main", t.ActiveWorkspaceId);
    }

    [Fact]
    public void Disabled_top_mode_falls_to_next()
    {
        var (t, s, settings) = Rig();
        settings.DisabledModes.Add(ModeIds.Combat);
        s.OnActiveModesChanged(M(ModeIds.Combat, ModeIds.Trading));
        Assert.Equal("tab-trade", t.ActiveWorkspaceId);
    }

    [Fact]
    public void Mode_without_tab_is_skipped()
    {
        var (t, s, _) = Rig();
        s.OnActiveModesChanged(M(ModeIds.Mining));
        Assert.Empty(t.AutoSelected);
    }

    [Fact]
    public void Deferred_while_interacting()
    {
        var (t, s, _) = Rig();
        t.IsInteracting = true;
        s.OnActiveModesChanged(M(ModeIds.Combat));
        Assert.Empty(t.AutoSelected);

        t.IsInteracting = false;
        s.OnInteractionEnded();
        Assert.Equal("tab-combat", t.ActiveWorkspaceId);
    }

    [Fact]
    public void Return_tab_deleted_stays_put()
    {
        var (t, s, _) = Rig();
        t.ActiveWorkspaceId = "other";
        s.OnActiveModesChanged(M(ModeIds.Combat));
        t.Tabs.Remove("other");
        s.OnActiveModesChanged(None);
        Assert.Equal("tab-combat", t.ActiveWorkspaceId);
    }

    [Fact]
    public void Auto_switch_off_does_nothing()
    {
        var (t, s, settings) = Rig();
        settings.AutoSwitch = false;
        s.OnActiveModesChanged(M(ModeIds.Combat));
        Assert.Empty(t.AutoSelected);

        settings.AutoSwitch = true;
        settings.Enabled = false;
        s.OnActiveModesChanged(M(ModeIds.Combat));
        Assert.Empty(t.AutoSelected);
    }

    [Fact]
    public void Clicking_the_auto_selected_tab_is_not_a_snooze()
    {
        var (t, s, _) = Rig();
        s.OnActiveModesChanged(M(ModeIds.Combat));
        t.Click(s, "tab-combat");         // commander clicks the tab they are already on
        s.OnActiveModesChanged(None);
        Assert.Equal("tab-combat", t.ActiveWorkspaceId);   // their choice now: no auto-return
    }

    [Fact]
    public void Manual_click_snoozes_every_active_mode_not_just_the_shown_one()
    {
        var (t, s, _) = Rig();
        s.OnActiveModesChanged(M(ModeIds.Combat, ModeIds.Trading));
        t.Click(s, "other");

        s.OnActiveModesChanged(M(ModeIds.Trading));   // combat over; trading was already going when they clicked
        Assert.Equal("other", t.ActiveWorkspaceId);
        Assert.Equal(new[] { "tab-combat" }, t.AutoSelected);
    }

    [Fact]
    public void Deleting_the_shown_mode_tab_forgets_the_return()
    {
        var (t, s, settings) = Rig();
        s.OnActiveModesChanged(M(ModeIds.Combat));
        t.ModeTabs.Remove(ModeIds.Combat);
        t.Tabs.Remove("tab-combat");
        settings.DisabledModes.Add(ModeIds.Combat);
        t.ActiveWorkspaceId = "other";          // the app showed another tab after the delete
        s.OnTabDeleted();

        s.OnActiveModesChanged(None);
        Assert.Equal("other", t.ActiveWorkspaceId);
    }
}
