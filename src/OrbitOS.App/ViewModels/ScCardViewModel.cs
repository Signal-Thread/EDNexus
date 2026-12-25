using OrbitOS.App.Settings;
using Nexus.UI.Dashboard;

namespace OrbitOS.App.ViewModels;

/// <summary>
/// One card on the Star Citizen dashboard. The layout hooks (identity, width, collapse, column, visibility)
/// come from the shared <see cref="DashboardCard"/>, so the dashboard uses the shared masonry panel,
/// drag-and-drop and workspace tabs. The card's contents bind to <see cref="Sc"/>, which owns all the Star
/// Citizen state; the subclass only picks the body template.
/// </summary>
public abstract class ScCardViewModel : DashboardCard
{
    private readonly Func<StarCitizenViewModel, string?[]> _summary;
    private readonly Func<StarCitizenViewModel, bool>? _applies;

    /// <summary>Creates a card.</summary>
    /// <param name="sc">The dashboard state the card's body binds to.</param>
    /// <param name="id">Stable key, persisted in the layout (e.g. "sc.flight").</param>
    /// <param name="title">Header text, already localized.</param>
    /// <param name="summary">The parts of the line shown while the card is collapsed; "—" and blank ones are left out.</param>
    /// <param name="width">Default width (<see cref="DashboardCard.NarrowWidth"/> or <see cref="DashboardCard.WideWidth"/>).</param>
    /// <param name="applies">Whether the card has anything to show right now; null means always.</param>
    protected ScCardViewModel(StarCitizenViewModel sc, string id, string title,
        Func<StarCitizenViewModel, string?[]> summary, double width = NarrowWidth,
        Func<StarCitizenViewModel, bool>? applies = null)
        : base(id, title, width)
    {
        Sc = sc;
        _summary = summary;
        _applies = applies;
    }

    /// <summary>The Star Citizen state the card's body binds to.</summary>
    public StarCitizenViewModel Sc { get; }

    /// <summary>Re-evaluate <see cref="DashboardCard.IsApplicable"/> from the dashboard state.</summary>
    public void RefreshApplicable() => IsApplicable = _applies?.Invoke(Sc) ?? true;

    /// <inheritdoc />
    protected override string BuildCollapsedSummary() => JoinSummary(_summary(Sc));

    /// <summary>"Label value", or null while the value is not known.</summary>
    protected static string? Labelled(string label, string value) => value is "" or "—" ? null : $"{label} {value}";
}

// One type per card, so the dashboard picks each body template by type.

/// <summary>RSI handle, aUEC, activity and seat.</summary>
public sealed class ScPilotCard(StarCitizenViewModel sc) : ScCardViewModel(sc, "sc.pilot", Resources.StarCitizenStrings.CardPilot,
        s => [s.Handle, s.Balance, s.Activity]);

/// <summary>Health, oxygen, hunger, thirst, temperature and surroundings.</summary>
public sealed class ScVitalsCard(StarCitizenViewModel sc) : ScCardViewModel(sc, "sc.vitals", Resources.StarCitizenStrings.CardVitals,
        s => [Labelled("Health", s.Health), Labelled("Oxygen", s.Oxygen)]);

/// <summary>The vehicle being flown.</summary>
public sealed class ScFlightCard(StarCitizenViewModel sc) : ScCardViewModel(sc, "sc.flight", Resources.StarCitizenStrings.CardFlight,
        s => s.HasShip ? [s.ShipName, s.Speed, s.FlightState] : [s.ShipName]);   // the last speed is kept after leaving a vehicle

/// <summary>Weapons, countermeasures and warning lights; only while the telemetry reports them.</summary>
public sealed class ScCombatCard(StarCitizenViewModel sc)
    : ScCardViewModel(sc, "sc.combat", Resources.StarCitizenStrings.CardCombat,
        s => [Labelled("Weapons", s.WeaponGroup), Labelled("Countermeasures", s.Countermeasures)], applies: s => s.HasCombat);

/// <summary>
/// The combat status display: shields by face and hull around the ship's outline, numbers first, plus the warning
/// panel; only while in a vehicle.
/// </summary>
public sealed class ScShipStatusCard(StarCitizenViewModel sc)
    : ScCardViewModel(sc, "sc.status", Resources.StarCitizenStrings.CardShipStatus,
        s => [s.ShipName, Labelled("Shields", s.Shields), Labelled("Hull", s.ShipHealth)], WideWidth, applies: s => s.HasShip);

/// <summary>Ship specs from the community wiki.</summary>
public sealed class ScSpecsCard(StarCitizenViewModel sc) : ScCardViewModel(sc, "sc.specs", Resources.StarCitizenStrings.CardSpecs,
        s => [s.SpecsStatus]);

/// <summary>A trade route from the player's location that ends in a loop, from community prices.</summary>
public sealed class ScTradeCard(StarCitizenViewModel sc) : ScCardViewModel(sc, "sc.trade", Resources.StarCitizenStrings.CardTrade,
        s => [s.TradeLoopTitle.Length > 0 ? s.TradeLoopTitle : s.TradeStatus]);

/// <summary>Rock signature lookup, ore prices and refinery yields.</summary>
public sealed class ScMiningCard(StarCitizenViewModel sc) : ScCardViewModel(sc, "sc.mining", Resources.StarCitizenStrings.CardMining,
        s => [Labelled("Mining", s.MiningTime), s.MiningMarket.Best]);

/// <summary>Wreck signature lookup and salvage prices.</summary>
public sealed class ScSalvageCard(StarCitizenViewModel sc) : ScCardViewModel(sc, "sc.salvage", Resources.StarCitizenStrings.CardSalvage,
        s => [Labelled("Salvaging", s.SalvageTime), s.SalvageMarket.Best]);

/// <summary>aUEC earned this session, by activity.</summary>
public sealed class ScEarningsCard(StarCitizenViewModel sc) : ScCardViewModel(sc, "sc.earnings", Resources.StarCitizenStrings.CardEarnings,
        s => s.EarningsNet == "—" ? [s.EarningsDetail] : [s.EarningsNet, s.EarningsRate]);

/// <summary>Location, jurisdiction, zones, quantum and shard.</summary>
public sealed class ScLocationCard(StarCitizenViewModel sc) : ScCardViewModel(sc, "sc.location", Resources.StarCitizenStrings.CardLocation,
        s => [s.Location, s.Jurisdiction]);

/// <summary>Active contracts with their objectives.</summary>
public sealed class ScContractsCard(StarCitizenViewModel sc) : ScCardViewModel(sc, "sc.contracts", Resources.StarCitizenStrings.CardContracts,
        s => [s.ContractSummary]);

/// <summary>Injuries, crime, deaths and money flow.</summary>
public sealed class ScHealthCard(StarCitizenViewModel sc) : ScCardViewModel(sc, "sc.health", Resources.StarCitizenStrings.CardHealth,
        s => [Labelled("Injuries", s.Injuries), Labelled("Crime", s.Crime), Labelled("Deaths", s.Deaths)]);

/// <summary>Party members.</summary>
public sealed class ScPartyCard(StarCitizenViewModel sc) : ScCardViewModel(sc, "sc.party", Resources.StarCitizenStrings.CardParty,
        s => [s.PartySummary]);

/// <summary>Shard, ping, packet loss, server and client FPS, frame time and VRAM from the game's debug statistics.</summary>
public sealed class ScPerformanceCard(StarCitizenViewModel sc)
    : ScCardViewModel(sc, "sc.performance", Resources.StarCitizenStrings.CardPerformance,
        s => [Labelled("Ping", s.Ping), Labelled("Server FPS", s.ServerFps), Labelled("Client FPS", s.ClientFps)]);

/// <summary>Game.log and telemetry events, newest first. Two columns wide by default.</summary>
public sealed class ScTimelineCard(StarCitizenViewModel sc)
    : ScCardViewModel(sc, "sc.timeline", Resources.StarCitizenStrings.CardTimeline,
        s => [s.EventLines.FirstOrDefault()], WideWidth);
