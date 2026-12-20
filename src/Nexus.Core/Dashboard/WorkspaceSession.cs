namespace Nexus.Core.Dashboard;

/// <summary>
/// The live workspace list plus which page is active, and the rules for keeping them in step with
/// what is on screen. Pure (no UI types) so the ordering that matters - sync the page being left,
/// swap, show the new page, then save - can be tested without a window.
/// </summary>
/// <remarks>
/// The owner (the dashboard view model) passes its current on-screen arrangement into
/// <see cref="Select"/> and <see cref="WriteTo"/>; the session never reads the UI itself. Not
/// thread-safe: use it from the UI thread only, like the card collection it mirrors.
/// </remarks>
public sealed class WorkspaceSession
{
    private readonly List<Workspace> _workspaces;

    /// <summary>Resolve the saved layout against the cards the app has, and start on the saved active page.</summary>
    /// <param name="known">The cards the app has.</param>
    /// <param name="saved">The saved dashboard, or null.</param>
    /// <param name="retired">Cards the app has folded into others (see <see cref="DashboardLayout.Merge"/>).</param>
    public WorkspaceSession(IEnumerable<CardDefaults> known, DashboardSettings? saved, IEnumerable<RetiredCard>? retired = null)
    {
        _workspaces = WorkspaceLayout.Resolve(known, saved, retired).ToList();
        ActiveId = WorkspaceLayout.Active(_workspaces, saved?.ActiveWorkspaceId)!.Id;
        StartupId = ActiveId;
    }

    /// <summary>The workspaces in tab order. Never empty. Edit through the session so persistence stays in step.</summary>
    public IReadOnlyList<Workspace> Workspaces => _workspaces;

    /// <summary>Id of the page being shown.</summary>
    public string ActiveId { get; private set; }

    /// <summary>
    /// Id of the page the app opens on next time: the last page the commander chose. Differs from
    /// <see cref="ActiveId"/> while an activity mode has switched pages on its own, so an automatic
    /// switch never decides where the app starts.
    /// </summary>
    public string StartupId { get; private set; }

    /// <summary>The page being shown.</summary>
    public Workspace Active => WorkspaceLayout.Active(_workspaces, ActiveId)!;

    /// <summary>Record the on-screen arrangement as the active page's cards.</summary>
    public void SyncActive(IEnumerable<CardLayout> onScreen) => Active.Cards = onScreen.ToList();

    /// <summary>
    /// Leave the active page for <paramref name="id"/>: the page being left first takes
    /// <paramref name="onScreen"/>, then the active id moves. Returns the arrangement to show, or null
    /// when the id is unknown or already active (nothing changed).
    /// </summary>
    /// <param name="remember">
    /// False for a switch the app made by itself (an activity mode): the page is shown but does not
    /// become the page the app opens on.
    /// </param>
    public IReadOnlyList<CardLayout>? Select(string? id, IEnumerable<CardLayout> onScreen, bool remember = true)
    {
        var target = Find(id);
        if (target is null) return null;
        if (remember) StartupId = target.Id;
        if (string.Equals(target.Id, ActiveId, StringComparison.OrdinalIgnoreCase)) return null;

        SyncActive(onScreen);
        ActiveId = target.Id;
        return target.Cards;
    }

    /// <summary>The page with <paramref name="id"/>, or null.</summary>
    public Workspace? Find(string? id)
        => id is null ? null : _workspaces.FirstOrDefault(w => string.Equals(w.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>The page belonging to activity mode <paramref name="modeId"/>, or null.</summary>
    public Workspace? FindMode(string modeId)
        => _workspaces.FirstOrDefault(w => string.Equals(w.ModeId, modeId, StringComparison.OrdinalIgnoreCase));

    /// <summary>Add an empty page at the end, named <paramref name="name"/> (made unique) or "Workspace N".</summary>
    public Workspace Create(string? name) => WorkspaceLayout.Create(_workspaces, name);

    /// <summary>Rename a page. A renamed mode page keeps the commander's name from then on.</summary>
    public bool Rename(string id, string? name)
    {
        if (!WorkspaceLayout.Rename(_workspaces, id, name)) return false;
        Find(id)!.CustomName = true;
        return true;
    }

    /// <summary>Move a page to <paramref name="newIndex"/> in the tab order (clamped).</summary>
    public bool Move(string id, int newIndex) => WorkspaceLayout.MoveWorkspace(_workspaces, id, newIndex);

    /// <summary>
    /// Delete a page (never the last one). Cards that were only on it move to the first page. When the
    /// deleted page was being shown, the first page is shown instead and its cards are returned for
    /// the caller to put on screen; otherwise null.
    /// </summary>
    public IReadOnlyList<CardLayout>? Delete(string id, IEnumerable<CardLayout> onScreen)
    {
        var wasActive = string.Equals(id, ActiveId, StringComparison.OrdinalIgnoreCase);
        if (!wasActive) SyncActive(onScreen);
        else Active.Cards = onScreen.ToList();
        if (!WorkspaceLayout.Delete(_workspaces, id)) return null;

        if (Find(StartupId) is null) StartupId = _workspaces[0].Id;
        if (!wasActive) return null;
        ActiveId = _workspaces[0].Id;
        return Active.Cards;
    }

    /// <summary>
    /// Add or remove a card on a page. When the page is the one shown, sync it from the screen first so
    /// the change lands on the current arrangement.
    /// </summary>
    public bool SetMembership(string workspaceId, CardDefaults card, bool member, IEnumerable<CardLayout> onScreen)
    {
        var w = Find(workspaceId);
        if (w is null) return false;
        if (ReferenceEquals(w, Active)) SyncActive(onScreen);
        return WorkspaceLayout.SetMembership(w, card, member);
    }

    /// <summary>
    /// The page for activity mode <paramref name="modeId"/>: the existing one, or a new page appended
    /// with <paramref name="cards"/> in their default arrangement. A new page is named after the mode id
    /// (the UI shows the translated mode name until the commander renames it) and never renames the
    /// commander's own pages, even one with the same name.
    /// </summary>
    public Workspace EnsureModeTab(string modeId, IEnumerable<CardDefaults> cards)
    {
        if (FindMode(modeId) is { } existing) return existing;

        string id;
        do id = Guid.NewGuid().ToString("N")[..8];
        while (Find(id) is not null);

        var tab = new Workspace
        {
            Id = id,
            Name = modeId,
            ModeId = modeId,
            Cards = DashboardLayout.Defaults(cards).ToList(),
        };
        _workspaces.Add(tab);
        return tab;
    }

    /// <summary>
    /// Replace a page's cards with <paramref name="cards"/> in their default arrangement. Returns the new
    /// cards when that page is the one shown (for the caller to put on screen), otherwise null.
    /// </summary>
    public IReadOnlyList<CardLayout>? ResetCards(string workspaceId, IEnumerable<CardDefaults> cards, IEnumerable<CardLayout> onScreen)
    {
        var w = Find(workspaceId);
        if (w is null) return null;
        w.Cards = DashboardLayout.Defaults(cards).ToList();
        return ReferenceEquals(w, Active) ? w.Cards : null;
    }

    /// <summary>
    /// The page that holds <paramref name="cardId"/>, preferring the active one. Null when no page does.
    /// </summary>
    public Workspace? FindContaining(string cardId)
    {
        bool Has(Workspace w) => w.Cards.Any(c => string.Equals(c.Id, cardId, StringComparison.OrdinalIgnoreCase));
        return Has(Active) ? Active : _workspaces.FirstOrDefault(Has);
    }

    /// <summary>
    /// Write the session into <paramref name="dashboard"/>: the (synced) workspaces, the active id,
    /// and a copy of the first page into the legacy <see cref="DashboardSettings.Cards"/> list so an
    /// older build still finds a layout. It mirrors the first page, not the active one, so the legacy
    /// list does not jump around as the commander switches pages.
    /// </summary>
    public void WriteTo(DashboardSettings dashboard, IEnumerable<CardLayout> onScreen)
    {
        SyncActive(onScreen);
        dashboard.Workspaces = _workspaces.ToList();
        dashboard.ActiveWorkspaceId = StartupId;
        dashboard.Cards = _workspaces[0].Cards.ToList();
    }
}
