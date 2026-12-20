using EDNexus.Core.Settings;
using Nexus.UI.Dashboard;

namespace EDNexus.App.ViewModels;

/// <summary>
/// One card on the EXPERIMENTAL Star Citizen dashboard. The layout hooks (identity, width, collapse, column,
/// visibility) come from the shared <see cref="DashboardCard"/>, as on the Elite dashboard, so the two
/// dashboards share the masonry panel, drag-and-drop and workspace tabs. The card's contents bind to
/// <see cref="Sc"/>, which owns all the Star Citizen state; the subclass only picks the body template.
/// </summary>
/// <remarks>
/// Not derived from <see cref="CardViewModel"/>: that type is built around the Elite engine (a
/// <see cref="DashboardContext"/> and a per-tick <c>CommanderState</c>), which Star Citizen mode does not run.
/// </remarks>
public abstract class ScCardViewModel : DashboardCard
{
    private readonly Func<StarCitizenViewModel, bool>? _applies;

    /// <summary>Creates a card.</summary>
    /// <param name="sc">The dashboard state the card's body binds to.</param>
    /// <param name="id">Stable key, persisted in the layout (e.g. "sc.flight").</param>
    /// <param name="title">Header text, already localized.</param>
    /// <param name="width">Default width (<see cref="DashboardCard.NarrowWidth"/> or <see cref="DashboardCard.WideWidth"/>).</param>
    /// <param name="applies">Whether the card has anything to show right now; null means always.</param>
    protected ScCardViewModel(StarCitizenViewModel sc, string id, string title, double width = NarrowWidth,
        Func<StarCitizenViewModel, bool>? applies = null)
        : base(id, title, width)
    {
        Sc = sc;
        _applies = applies;
    }

    /// <summary>The Star Citizen state the card's body binds to.</summary>
    public StarCitizenViewModel Sc { get; }

    /// <summary>Re-evaluate <see cref="DashboardCard.IsApplicable"/> from the dashboard state.</summary>
    public void RefreshApplicable() => IsApplicable = _applies?.Invoke(Sc) ?? true;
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
