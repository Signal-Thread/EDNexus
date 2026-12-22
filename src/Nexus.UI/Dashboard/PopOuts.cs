using Nexus.Core.Dashboard;

namespace Nexus.UI.Dashboard;

/// <summary>
/// Which cards are shown in their own windows, and what is remembered about those windows. Holds no window itself,
/// so it can be tested; <see cref="Views.PopOutWindows"/> opens and closes them as this changes. UI thread only.
/// </summary>
public sealed class PopOuts
{
    private readonly IReadOnlyList<DashboardCard> _cards;
    private readonly DashboardSettings _settings;
    private readonly Action _save;

    /// <summary>Pops out at once the cards that were out when the app last closed.</summary>
    /// <param name="cards">Every card the dashboard has, its saved layout already applied.</param>
    /// <param name="settings">The saved dashboard, read here and updated as cards come and go.</param>
    /// <param name="save">Persists <paramref name="settings"/>.</param>
    public PopOuts(IReadOnlyList<DashboardCard> cards, DashboardSettings settings, Action save)
    {
        _cards = cards;
        _settings = settings;
        _save = save;
        foreach (var card in cards)
        {
            card.PopOutToggleRequested += Toggle;
            if (Find(card) is { Open: true }) card.PopOut();
        }
    }

    /// <summary>Raised after a card was popped out or docked back (see <see cref="DashboardCard.IsPoppedOut"/>).</summary>
    public event Action<DashboardCard>? Changed;

    /// <summary>Raised when a popped-out card's window should come to the front.</summary>
    public event Action<DashboardCard>? ActivateRequested;

    /// <summary>The cards that are out.</summary>
    public IEnumerable<DashboardCard> Open => _cards.Where(c => c.IsPoppedOut);

    /// <summary>Pop a card out, or dock it back.</summary>
    public void Toggle(DashboardCard card)
    {
        if (card.IsPoppedOut) Dock(card);
        else PopOut(card);
    }

    /// <summary>Show a card in its own window instead of on the dashboard.</summary>
    public void PopOut(DashboardCard card)
    {
        if (card.IsPoppedOut) return;
        card.PopOut();
        Placement(card).Open = true;
        _save();
        Changed?.Invoke(card);
    }

    /// <summary>Put a card back on the dashboard, with the place, width and collapse state it has in the layout.</summary>
    public void Dock(DashboardCard card)
    {
        if (!card.IsPoppedOut) return;
        card.DockBack();
        Placement(card).Open = false;
        _save();
        Changed?.Invoke(card);
    }

    /// <summary>Bring a popped-out card's window to the front.</summary>
    public void Activate(DashboardCard card) => ActivateRequested?.Invoke(card);

    /// <summary>Dock every card back and forget where the windows were. The caller saves the layout.</summary>
    public void Reset()
    {
        foreach (var card in Open.ToList()) Dock(card);
        _settings.PopOuts = null;
    }

    /// <summary>What is saved about a card's window; an empty entry is added for a card never popped out before.</summary>
    public PopOutCard Placement(DashboardCard card)
    {
        if (Find(card) is { } saved) return saved;
        var entry = new PopOutCard { Id = card.Id };
        (_settings.PopOuts ??= []).Add(entry);
        return entry;
    }

    /// <summary>Persist placements changed through <see cref="Placement"/>.</summary>
    public void Save() => _save();

    // Null entries can only come from a hand-edited file.
    private PopOutCard? Find(DashboardCard card)
        => _settings.PopOuts?.FirstOrDefault(p => string.Equals(p?.Id, card.Id, StringComparison.OrdinalIgnoreCase));
}
