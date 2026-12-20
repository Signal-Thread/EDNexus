using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDNexus.Core.Settings;
using Nexus.Core.Dashboard;

namespace EDNexus.App.ViewModels;

/// <summary>
/// One card on the EXPERIMENTAL Star Citizen dashboard. It holds only what the layout needs (identity,
/// width, collapse, column, visibility), the same hooks an Elite <see cref="CardViewModel"/> has, so the
/// two dashboards share the masonry panel, drag-and-drop and workspace tabs. The card's contents bind to
/// <see cref="Sc"/>, which owns all the Star Citizen state; the subclass only picks the body template.
/// </summary>
/// <remarks>
/// Not derived from <see cref="CardViewModel"/>: that type is built around the Elite engine (a
/// <see cref="DashboardContext"/> and a per-tick <c>CommanderState</c>), which Star Citizen mode does not run.
/// </remarks>
public abstract partial class ScCardViewModel : ObservableObject
{
    /// <summary>Nominal width of a one-column card (as on the Elite dashboard).</summary>
    public const double NarrowWidth = 452;

    /// <summary>Nominal width of a two-column card.</summary>
    public const double WideWidth = 920;

    private readonly Func<StarCitizenViewModel, bool>? _applies;
    private bool _applyingLayout;

    /// <summary>Creates a card.</summary>
    /// <param name="sc">The dashboard state the card's body binds to.</param>
    /// <param name="id">Stable key, persisted in the layout (e.g. "sc.flight").</param>
    /// <param name="title">Header text, already localized.</param>
    /// <param name="width">Default width (<see cref="NarrowWidth"/> or <see cref="WideWidth"/>).</param>
    /// <param name="applies">Whether the card has anything to show right now; null means always.</param>
    protected ScCardViewModel(StarCitizenViewModel sc, string id, string title, double width = NarrowWidth,
        Func<StarCitizenViewModel, bool>? applies = null)
    {
        Sc = sc;
        Id = id;
        Title = title;
        DefaultWidth = width;
        _width = width;
        _applies = applies;
    }

    /// <summary>The Star Citizen state the card's body binds to.</summary>
    public StarCitizenViewModel Sc { get; }

    /// <summary>Stable key, persisted in the layout.</summary>
    public string Id { get; }

    /// <summary>Header text.</summary>
    public string Title { get; }

    /// <summary>The width the card ships with.</summary>
    public double DefaultWidth { get; }

    /// <summary>Raised when the commander changes something the layout persists.</summary>
    public event Action<ScCardViewModel>? LayoutChanged;

    [ObservableProperty] private double _width;
    [ObservableProperty] private bool _isVisible = true;
    [ObservableProperty] private bool _isCollapsed;

    /// <summary>Column the card was dropped into, or <see cref="CardLayout.AutoColumn"/> while packed automatically.</summary>
    [ObservableProperty] private int _column = CardLayout.AutoColumn;

    /// <summary>False while the card has nothing to show (Combat outside a ship). Never persisted.</summary>
    [ObservableProperty] private bool _isApplicable = true;

    /// <summary>Whether the dashboard shows the card.</summary>
    public bool IsShown => IsVisible && IsApplicable;

    /// <summary>Glyph for the collapse toggle.</summary>
    public string CollapseGlyph => IsCollapsed ? "▸" : "▾";

    /// <summary>True when the card is two columns wide.</summary>
    public bool IsWide => Width >= WideWidth;

    /// <summary>Glyph for the width toggle: shrink when wide, widen when narrow.</summary>
    public string WidthGlyph => IsWide ? "▭" : "▬";

    /// <summary>How many dashboard columns the card claims.</summary>
    public int ColumnSpan => IsWide ? 2 : 1;

    /// <summary>Apply a saved arrangement without raising <see cref="LayoutChanged"/>.</summary>
    public void ApplyLayout(bool visible, double width, bool collapsed, int column)
    {
        _applyingLayout = true;
        try
        {
            IsVisible = visible;
            Width = width > 0 ? width : DefaultWidth;
            IsCollapsed = collapsed;
            Column = column;
        }
        finally
        {
            _applyingLayout = false;
        }
    }

    /// <summary>Re-evaluate <see cref="IsApplicable"/> from the dashboard state.</summary>
    public void RefreshApplicable() => IsApplicable = _applies?.Invoke(Sc) ?? true;

    [RelayCommand]
    private void ToggleCollapse() => IsCollapsed = !IsCollapsed;

    [RelayCommand]
    private void ToggleWidth() => Width = IsWide ? NarrowWidth : WideWidth;

    partial void OnIsCollapsedChanged(bool value)
    {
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

    private void RaiseLayoutChanged()
    {
        if (!_applyingLayout) LayoutChanged?.Invoke(this);
    }
}

// One type per card, so the dashboard picks each body template by type.

/// <summary>RSI handle, aUEC, activity and seat.</summary>
public sealed class ScPilotCard(StarCitizenViewModel sc) : ScCardViewModel(sc, "sc.pilot", Resources.StarCitizenStrings.CardPilot);

/// <summary>Health, oxygen, hunger, thirst, temperature and surroundings.</summary>
public sealed class ScVitalsCard(StarCitizenViewModel sc) : ScCardViewModel(sc, "sc.vitals", Resources.StarCitizenStrings.CardVitals);

/// <summary>The vehicle being flown.</summary>
public sealed class ScFlightCard(StarCitizenViewModel sc) : ScCardViewModel(sc, "sc.flight", Resources.StarCitizenStrings.CardFlight);

/// <summary>Weapons, countermeasures and warning lights; only while the telemetry reports them.</summary>
public sealed class ScCombatCard(StarCitizenViewModel sc)
    : ScCardViewModel(sc, "sc.combat", Resources.StarCitizenStrings.CardCombat, applies: s => s.HasCombat);

/// <summary>
/// The combat status display: shields by face and hull around the ship's outline, numbers first, plus the warning
/// panel; only while in a vehicle.
/// </summary>
public sealed class ScShipStatusCard(StarCitizenViewModel sc)
    : ScCardViewModel(sc, "sc.status", Resources.StarCitizenStrings.CardShipStatus, WideWidth, applies: s => s.HasShip);

/// <summary>Ship specs from the community wiki.</summary>
public sealed class ScSpecsCard(StarCitizenViewModel sc) : ScCardViewModel(sc, "sc.specs", Resources.StarCitizenStrings.CardSpecs);

/// <summary>Trade runs from community prices.</summary>
public sealed class ScTradeCard(StarCitizenViewModel sc) : ScCardViewModel(sc, "sc.trade", Resources.StarCitizenStrings.CardTrade);

/// <summary>aUEC earned this session, by activity.</summary>
public sealed class ScEarningsCard(StarCitizenViewModel sc) : ScCardViewModel(sc, "sc.earnings", Resources.StarCitizenStrings.CardEarnings);

/// <summary>Location, jurisdiction, zones, quantum and shard.</summary>
public sealed class ScLocationCard(StarCitizenViewModel sc) : ScCardViewModel(sc, "sc.location", Resources.StarCitizenStrings.CardLocation);

/// <summary>Active contracts with their objectives.</summary>
public sealed class ScContractsCard(StarCitizenViewModel sc) : ScCardViewModel(sc, "sc.contracts", Resources.StarCitizenStrings.CardContracts);

/// <summary>Injuries, crime, deaths and money flow.</summary>
public sealed class ScHealthCard(StarCitizenViewModel sc) : ScCardViewModel(sc, "sc.health", Resources.StarCitizenStrings.CardHealth);

/// <summary>Party members.</summary>
public sealed class ScPartyCard(StarCitizenViewModel sc) : ScCardViewModel(sc, "sc.party", Resources.StarCitizenStrings.CardParty);

/// <summary>Shard, ping, packet loss, server and client FPS, frame time and VRAM from the game's debug statistics.</summary>
public sealed class ScPerformanceCard(StarCitizenViewModel sc)
    : ScCardViewModel(sc, "sc.performance", Resources.StarCitizenStrings.CardPerformance);

/// <summary>Game.log and telemetry events, newest first. Two columns wide by default.</summary>
public sealed class ScTimelineCard(StarCitizenViewModel sc)
    : ScCardViewModel(sc, "sc.timeline", Resources.StarCitizenStrings.CardTimeline, WideWidth);
