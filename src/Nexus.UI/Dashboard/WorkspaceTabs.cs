using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexus.Core.Dashboard;
using Nexus.UI.Resources;

namespace Nexus.UI.Dashboard;

/// <summary>
/// An app's activity modes, as the workspace tab strip needs them: each mode can own a tab that starts with
/// the mode's cards and is named after the mode until the user renames it. An app without modes passes none.
/// </summary>
public interface IWorkspaceModes
{
    /// <summary>The ids of every mode the app has, in the order their tabs are created.</summary>
    IReadOnlyList<string> ModeIds { get; }

    /// <summary>The card ids a mode's tab starts with (cards the app lacks are skipped).</summary>
    IReadOnlyList<string> DefaultCards(string modeId);

    /// <summary>The mode's display name in the app's language.</summary>
    string DisplayName(string modeId);
}

/// <summary>A card the dashboard has, as the tab strip and card picker need it.</summary>
/// <param name="Id">Card key, matching <see cref="DashboardCard.Id"/>.</param>
/// <param name="Title">Display title (already localized by the card).</param>
/// <param name="DefaultWidth">Width the card ships with.</param>
public sealed record WorkspaceCard(string Id, string Title, double DefaultWidth)
{
    /// <summary>The card as the layout code wants it.</summary>
    public CardDefaults Defaults => new(Id, DefaultWidth);
}

/// <summary>One tab in the workspace strip.</summary>
public sealed partial class WorkspaceTabViewModel : ObservableObject
{
    /// <summary>Workspace id.</summary>
    public required string Id { get; init; }

    /// <summary>Mode id when this is an activity-mode tab, else null.</summary>
    public string? ModeId { get; init; }

    /// <summary>Whether this is an activity-mode tab.</summary>
    public bool IsMode => ModeId is not null;

    /// <summary>Name shown on the tab.</summary>
    [ObservableProperty] private string _name = "";

    /// <summary>Whether this tab is the one shown.</summary>
    [ObservableProperty] private bool _isActive;

    /// <summary>Name for screen readers.</summary>
    public string AccessibleName => IsMode ? SharedStrings.TabModeAccessibleName(Name) : SharedStrings.TabAccessibleName(Name);

    partial void OnNameChanged(string value) => OnPropertyChanged(nameof(AccessibleName));
}

/// <summary>One row in the "Cards on this tab" picker. Toggling <see cref="IsMember"/> applies at once.</summary>
public sealed partial class CardPickerItemViewModel : ObservableObject
{
    private readonly Func<bool, bool> _apply;
    private bool _reverting;

    /// <summary>Create a row; <paramref name="apply"/> runs when the user toggles it and returns false to refuse.</summary>
    public CardPickerItemViewModel(string cardId, string title, bool isMember, Func<bool, bool> apply)
    {
        CardId = cardId;
        Title = title;
        _isMember = isMember;
        _apply = apply;
    }

    /// <summary>Card key.</summary>
    public string CardId { get; }

    /// <summary>Card title.</summary>
    public string Title { get; }

    /// <summary>Whether the card is on the tab.</summary>
    [ObservableProperty] private bool _isMember;

    partial void OnIsMemberChanged(bool value)
    {
        if (_reverting || _apply(value)) return;
        _reverting = true;            // refused (the card's last tab): put the tick back
        IsMember = !value;
        _reverting = false;
    }
}

/// <summary>
/// The workspace tab strip's state and operations, kept free of UI types so it can be tested.
/// </summary>
/// <remarks>
/// Owns no layout itself: it edits the <see cref="WorkspaceSession"/>, puts a page's cards on screen
/// through <c>show</c>, reads the current on-screen arrangement through <c>onScreen</c>, and persists
/// through <c>save</c>. The dashboard view model supplies those three, so the card collection stays its own.
/// Use from the UI thread only, like the session.
/// </remarks>
public sealed class WorkspaceTabs
{
    private readonly WorkspaceSession _session;
    private readonly IReadOnlyList<WorkspaceCard> _cards;
    private readonly Func<IReadOnlyList<CardLayout>> _onScreen;
    private readonly Action<IReadOnlyList<CardLayout>> _show;
    private readonly Action _save;
    private readonly IWorkspaceModes? _modes;

    /// <summary>Wire the strip to a session and the dashboard's card collection.</summary>
    /// <param name="session">The workspaces and which one is shown.</param>
    /// <param name="cards">Every card the dashboard has.</param>
    /// <param name="onScreen">Reads the arrangement on screen.</param>
    /// <param name="show">Puts an arrangement on screen.</param>
    /// <param name="save">Persists the session.</param>
    /// <param name="modes">The app's activity modes, or null when it has none.</param>
    public WorkspaceTabs(WorkspaceSession session, IReadOnlyList<WorkspaceCard> cards,
        Func<IReadOnlyList<CardLayout>> onScreen, Action<IReadOnlyList<CardLayout>> show, Action save,
        IWorkspaceModes? modes = null)
    {
        _modes = modes;
        _session = session;
        _cards = cards;
        _onScreen = onScreen;
        _show = show;
        _save = save;
        Refresh();
    }

    /// <summary>The tabs in order. Rebuilt in place whenever the workspace list changes.</summary>
    public ObservableCollection<WorkspaceTabViewModel> Tabs { get; } = new();

    /// <summary>
    /// While true (compact density), cards newly put on a tab, and tabs reset to their defaults, start one column
    /// wide. Cards already on a tab keep the width they have.
    /// </summary>
    public bool CompactWidths { get; set; }

    private CardDefaults DefaultsOf(WorkspaceCard card)
        => CompactWidths ? card.Defaults with { DefaultWidth = DashboardCard.NarrowWidth } : card.Defaults;

    /// <summary>Id of the tab shown.</summary>
    public string ActiveId => _session.ActiveId;

    /// <summary>Raised after the user (not the app) picks a tab, with its id.</summary>
    public event Action<string>? UserSelected;

    /// <summary>Raised after the tab list or the active tab changed.</summary>
    public event Action? Changed;

    /// <summary>The tab name to show for a workspace: the translated mode name until a mode tab is renamed.</summary>
    public string DisplayName(Workspace w)
        => w.ModeId is { } mode && !w.CustomName && _modes is not null ? _modes.DisplayName(mode) : w.Name;

    /// <summary>Rebuild <see cref="Tabs"/> from the session.</summary>
    public void Refresh()
    {
        Tabs.Clear();
        foreach (var w in _session.Workspaces)
            Tabs.Add(new WorkspaceTabViewModel
            {
                Id = w.Id,
                ModeId = w.ModeId,
                Name = DisplayName(w),
                IsActive = string.Equals(w.Id, _session.ActiveId, StringComparison.OrdinalIgnoreCase),
            });
        Changed?.Invoke();
    }

    /// <summary>
    /// Show a tab. <paramref name="remember"/> is true for the user's own choice (it becomes the
    /// startup tab and raises <see cref="UserSelected"/>), false for an automatic mode switch.
    /// Returns false for an unknown id.
    /// </summary>
    public bool Select(string id, bool remember)
    {
        if (_session.Find(id) is null) return false;
        if (_session.Select(id, _onScreen(), remember) is { } layout) _show(layout);
        _save();
        Refresh();
        if (remember) UserSelected?.Invoke(id);
        return true;
    }

    /// <summary>Show the tab at a 1-based position (Ctrl+1..9). False when out of range.</summary>
    public bool SelectByIndex(int oneBased)
        => oneBased >= 1 && oneBased <= _session.Workspaces.Count && Select(_session.Workspaces[oneBased - 1].Id, remember: true);

    /// <summary>Add an empty tab at the end and show it.</summary>
    public Workspace Add()
    {
        var w = _session.Create(null);
        Select(w.Id, remember: true);
        return w;
    }

    /// <summary>Rename a tab. False for a blank or duplicate name.</summary>
    public bool Rename(string id, string? name)
    {
        if (!_session.Rename(id, name)) return false;
        _save();
        Refresh();
        return true;
    }

    /// <summary>Move a tab one place left. False when already first.</summary>
    public bool MoveLeft(string id) => MoveBy(id, -1);

    /// <summary>Move a tab one place right. False when already last.</summary>
    public bool MoveRight(string id) => MoveBy(id, +1);

    private bool MoveBy(string id, int delta)
    {
        var index = IndexOf(id);
        if (index < 0 || !_session.Move(id, index + delta)) return false;
        _save();
        Refresh();
        return true;
    }

    private int IndexOf(string id)
    {
        for (var i = 0; i < _session.Workspaces.Count; i++)
            if (string.Equals(_session.Workspaces[i].Id, id, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    /// <summary>Delete a tab (never the last). Cards only on it move to the first tab.</summary>
    public bool Delete(string id)
    {
        if (_session.Workspaces.Count <= 1 || _session.Find(id) is null) return false;
        if (_session.Delete(id, _onScreen()) is { } layout) _show(layout);
        _save();
        Refresh();
        return true;
    }

    /// <summary>A row for every card the app has, ticked when it is on <paramref name="workspaceId"/>.</summary>
    public IReadOnlyList<CardPickerItemViewModel> CardPicker(string workspaceId)
    {
        var w = _session.Find(workspaceId);
        if (w is null) return Array.Empty<CardPickerItemViewModel>();
        return _cards.Select(c => new CardPickerItemViewModel(
                c.Id, c.Title,
                w.Cards.Any(x => string.Equals(x.Id, c.Id, StringComparison.OrdinalIgnoreCase)),
                member => SetMembership(workspaceId, c, member)))
            .ToList();
    }

    private bool SetMembership(string workspaceId, WorkspaceCard card, bool member)
    {
        // A card is never taken off its last tab: it would be on none until a restart put it back.
        if (!member && !IsElsewhere(card.Id, workspaceId)) return false;
        if (!_session.SetMembership(workspaceId, DefaultsOf(card), member, _onScreen())) return true;
        if (string.Equals(workspaceId, _session.ActiveId, StringComparison.OrdinalIgnoreCase))
            _show(_session.Active.Cards);
        _save();
        return true;
    }

    private bool IsElsewhere(string cardId, string workspaceId)
        => _session.Workspaces.Any(w => !string.Equals(w.Id, workspaceId, StringComparison.OrdinalIgnoreCase)
                                        && w.Cards.Any(c => string.Equals(c.Id, cardId, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The cards a mode starts with, limited to cards this build has.</summary>
    public IReadOnlyList<CardDefaults> ModeCards(string modeId)
        => (_modes?.DefaultCards(modeId) ?? Array.Empty<string>())
            .Select(id => _cards.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase)))
            .Where(c => c is not null)
            .Select(c => DefaultsOf(c!))
            .ToList();

    /// <summary>The tab for <paramref name="modeId"/>, created at the end with its default cards if missing.</summary>
    public Workspace EnsureModeTab(string modeId)
    {
        var existed = _session.FindMode(modeId);
        var tab = _session.EnsureModeTab(modeId, ModeCards(modeId));
        if (existed is null)
        {
            _save();
            Refresh();
        }
        return tab;
    }

    /// <summary>
    /// Make sure every mode in <paramref name="modeIds"/> (the ones turned on) has a tab, appended after the
    /// user's own tabs, which are never renamed or moved. Never removes a tab.
    /// </summary>
    public void ApplyModes(IEnumerable<string> modeIds)
    {
        foreach (var mode in modeIds)
            EnsureModeTab(mode);
    }

    /// <summary>Reset the tab of every mode in <paramref name="modeIds"/>, re-creating any that are missing.</summary>
    public void ResetAllModeTabs(IEnumerable<string> modeIds)
    {
        foreach (var mode in modeIds)
            ResetModeCards(EnsureModeTab(mode).Id);
        Refresh();
    }

    /// <summary>The id of the tab for <paramref name="modeId"/>, or null.</summary>
    public string? FindModeTab(string modeId) => _session.FindMode(modeId)?.Id;

    /// <summary>Whether a tab with this id exists.</summary>
    public bool Exists(string id) => _session.Find(id) is not null;

    /// <summary>Reset a mode tab's cards to its defaults. False for an ordinary tab.</summary>
    public bool ResetModeCards(string id)
        => _session.Find(id) is { ModeId: { } mode } && ResetCards(id, ModeCards(mode));

    /// <summary>
    /// Put tab <paramref name="id"/> back to exactly <paramref name="defaults"/>, in that order and at their default
    /// sizes. A card that was only on this tab moves to the first other tab rather than vanishing. False when there
    /// is no such tab.
    /// </summary>
    public bool ResetCards(string id, IReadOnlyList<CardDefaults> defaults)
    {
        if (_session.Find(id) is not { } tab) return false;
        var orphans = tab.Cards
            .Where(c => !defaults.Any(d => string.Equals(d.Id, c.Id, StringComparison.OrdinalIgnoreCase)) && !IsElsewhere(c.Id, id))
            .Select(c => _cards.FirstOrDefault(k => string.Equals(k.Id, c.Id, StringComparison.OrdinalIgnoreCase)))
            .Where(c => c is not null).ToList();
        var home = _session.Workspaces.FirstOrDefault(w => !ReferenceEquals(w, tab));
        // With no other tab to move them to, the cards stay on this one, after the defaults.
        if (home is null) defaults = [.. defaults, .. orphans.Select(c => DefaultsOf(c!))];
        if (_session.ResetCards(id, defaults, _onScreen()) is { } layout) _show(layout);
        if (home is not null)
            foreach (var card in orphans)
            {
                _session.SetMembership(home.Id, DefaultsOf(card!), true, _onScreen());
                // Put the active tab's new card on screen before the next one reads the screen back.
                if (ReferenceEquals(_session.Active, home)) _show(home.Cards);
            }
        _save();
        return true;
    }
}
