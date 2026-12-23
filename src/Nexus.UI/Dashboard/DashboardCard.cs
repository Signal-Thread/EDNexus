using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexus.Core.Dashboard;
using Nexus.UI.Resources;

namespace Nexus.UI.Dashboard;

/// <summary>
/// What every dashboard card has whatever game it shows: identity, the persisted arrangement (width, collapse,
/// column, visibility) and the commands the collapsible card chrome binds to. An app derives its own card base
/// from this and adds the content; the masonry panel, drag-and-drop and workspace tabs only need this much.
/// </summary>
public abstract partial class DashboardCard : ObservableObject
{
    /// <summary>Nominal width of a one-column card. Only the ratio to <see cref="WideWidth"/> shows on screen.</summary>
    public const double NarrowWidth = 452;

    /// <summary>Nominal width of a two-column card.</summary>
    public const double WideWidth = 920;

    private bool _applyingLayout;

    /// <summary>Creates a card.</summary>
    /// <param name="id">Stable key, persisted in the layout (e.g. "market", "sc.flight").</param>
    /// <param name="title">Header text, already localized.</param>
    /// <param name="width">Default width (<see cref="NarrowWidth"/> or <see cref="WideWidth"/>).</param>
    protected DashboardCard(string id, string title, double width)
    {
        Id = id;
        BaseTitle = title;
        DefaultWidth = width;
        _width = width;
    }

    /// <summary>Stable key, persisted in the layout.</summary>
    public string Id { get; }

    /// <summary>The header text the card was created with.</summary>
    protected string BaseTitle { get; }

    /// <summary>Header text shown on the card. A subclass may decorate it (and raise its change).</summary>
    public virtual string Title => BaseTitle;

    /// <summary>The width this card ships with, so "reset layout" can restore it.</summary>
    public double DefaultWidth { get; }

    /// <summary>
    /// Raised when the user changes something the layout persists. The shell subscribes and saves; the card
    /// itself has no idea a settings store exists.
    /// </summary>
    public event Action<DashboardCard>? LayoutChanged;

    [ObservableProperty] private double _width;
    [ObservableProperty] private bool _isVisible = true;
    [ObservableProperty] private bool _isCollapsed;

    /// <summary>
    /// Dashboard column this card was dropped into, or <see cref="CardLayout.AutoColumn"/> while it is still
    /// packed automatically. Set through <see cref="ApplyLayout"/> by the shell, never by the card itself.
    /// </summary>
    [ObservableProperty] private int _column = CardLayout.AutoColumn;

    /// <summary>
    /// False while the card has nothing to say right now (set by the card itself and never persisted, unlike
    /// <see cref="IsVisible"/>, which is the user's own show/hide choice).
    /// </summary>
    [ObservableProperty] private bool _isApplicable = true;

    /// <summary>Whether the dashboard shows the card: the user wants it, and it applies.</summary>
    public bool IsShown => IsVisible && IsApplicable;

    /// <summary>
    /// How the card's frame is lit right now. Set for all cards together by <see cref="CardAlerts.Apply"/>, never
    /// persisted.
    /// </summary>
    [ObservableProperty] private CardAlert _alert;

    private string? _collapsedSummary;

    /// <summary>
    /// The one line shown in place of the card's content while it is collapsed. Never empty: a card with nothing
    /// to say yet reads "No data yet" unless it supplies its own wording.
    /// </summary>
    public string CollapsedSummary => _collapsedSummary ??= ComposeSummary();

    /// <summary>The card's own one-line summary of what it shows right now; blank falls back to "No data yet".</summary>
    protected virtual string BuildCollapsedSummary() => "";

    /// <summary>Re-read the summary, raising a change only when the text differs. Call after the card's data moved.</summary>
    public void RefreshCollapsedSummary() => SetProperty(ref _collapsedSummary, ComposeSummary(), nameof(CollapsedSummary));

    private string ComposeSummary()
    {
        // One line whatever the source text holds, so the line can never grow the card.
        var line = string.Join(' ', BuildCollapsedSummary().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length > 0 ? line : SharedStrings.NoCardData;
    }

    /// <summary>Joins the parts of a summary with " · ", leaving out blank ones and "—" placeholders.</summary>
    protected static string JoinSummary(params string?[] parts)
        => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p) && p != "—"));

    private bool _dockedCollapsed;

    /// <summary>
    /// True while the card is shown in its own window instead of on the dashboard. Set through
    /// <see cref="PopOut"/> and <see cref="DockBack"/>.
    /// </summary>
    [ObservableProperty] private bool _isPoppedOut;

    /// <summary>
    /// Whether the card is collapsed in the dashboard layout: what a layout saves. The same as
    /// <see cref="IsCollapsed"/> except while the card is popped out, when it is always open in its window and this
    /// is what it goes back to.
    /// </summary>
    public bool LayoutCollapsed => IsPoppedOut ? _dockedCollapsed : IsCollapsed;

    /// <summary>Raised when the user asks to pop the card out, or to dock it back. <see cref="PopOuts"/> does it.</summary>
    public event Action<DashboardCard>? PopOutToggleRequested;

    /// <summary>Pop the card out into its own window, or dock it back.</summary>
    [RelayCommand]
    private void TogglePopOut() => PopOutToggleRequested?.Invoke(this);

    /// <summary>Mark the card as out, open whatever its state on the dashboard. Its layout is not changed.</summary>
    internal void PopOut()
    {
        if (IsPoppedOut) return;
        _dockedCollapsed = IsCollapsed;
        IsPoppedOut = true;
        ApplyCollapsed(false);
    }

    /// <summary>Mark the card as back on the dashboard, collapsed or not as the layout has it.</summary>
    internal void DockBack()
    {
        if (!IsPoppedOut) return;
        IsPoppedOut = false;
        ApplyCollapsed(_dockedCollapsed);
    }

    private void ApplyCollapsed(bool collapsed)
    {
        _applyingLayout = true;
        try { IsCollapsed = collapsed; }
        finally { _applyingLayout = false; }
    }

    /// <summary>Glyph for the collapse toggle, so the header needs no bool-to-text converter.</summary>
    public string CollapseGlyph => IsCollapsed ? "▸" : "▾";

    /// <summary>True when the card is at its wide size.</summary>
    public bool IsWide => Width >= WideWidth;

    /// <summary>Glyph for the width toggle: shrink when wide, expand when narrow.</summary>
    public string WidthGlyph => IsWide ? "▭" : "▬";

    /// <summary>
    /// How many dashboard columns the card claims. The dashboard packs cards into as many columns as the window
    /// fits rather than at a fixed pixel width, but <see cref="Width"/> stays the persisted form of the choice
    /// so saved and exported layouts keep working unchanged.
    /// </summary>
    public int ColumnSpan => IsWide ? 2 : 1;

    /// <summary>Apply a saved arrangement without raising <see cref="LayoutChanged"/>.</summary>
    public void ApplyLayout(bool visible, double width, bool collapsed, int column = CardLayout.AutoColumn)
    {
        _applyingLayout = true;
        try
        {
            IsVisible = visible;
            Width = width > 0 ? width : DefaultWidth;
            // A card in its own window stays open there, whatever the page being shown says.
            if (IsPoppedOut) _dockedCollapsed = collapsed;
            else IsCollapsed = collapsed;
            Column = column;
        }
        finally
        {
            _applyingLayout = false;
        }
    }

    private void RaiseLayoutChanged()
    {
        if (!_applyingLayout) LayoutChanged?.Invoke(this);
    }

    partial void OnIsCollapsedChanged(bool value)
    {
        // An app may skip refreshing the line while it is hidden, so read it again as it appears.
        if (value) RefreshCollapsedSummary();
        OnPropertyChanged(nameof(CollapseGlyph));
        RaiseLayoutChanged();
    }

    partial void OnIsVisibleChanged(bool value)
    {
        OnPropertyChanged(nameof(IsShown));
        RaiseLayoutChanged();
    }

    partial void OnIsApplicableChanged(bool value) => OnPropertyChanged(nameof(IsShown));

    partial void OnWidthChanged(double value)
    {
        OnPropertyChanged(nameof(IsWide));
        OnPropertyChanged(nameof(WidthGlyph));
        OnPropertyChanged(nameof(ColumnSpan));
        RaiseLayoutChanged();
    }

    /// <summary>Collapse the card to its header, or expand it.</summary>
    [RelayCommand]
    private void ToggleCollapse() => IsCollapsed = !IsCollapsed;

    /// <summary>Swap between the one- and two-column size.</summary>
    [RelayCommand]
    private void ToggleWidth() => Width = IsWide ? NarrowWidth : WideWidth;

    /// <summary>Hide the card. It comes back from the app's settings.</summary>
    [RelayCommand]
    private void Hide() => IsVisible = false;
}
