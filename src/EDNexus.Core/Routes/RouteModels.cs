using EDNexus.Core.Ship;

namespace EDNexus.Core.Routes;

/// <summary>How a route should be plotted — which Spansh planner and travel model to use.</summary>
public enum RouteMode
{
    /// <summary>Neutron highway: boost off neutron stars for the fewest jumps. Default for exploration ships.</summary>
    NeutronHighway,

    /// <summary>Plain jump range with neutron boosting off, using the ship's real FSD. Needs a <see cref="RoutePlotRequest.Ship"/>.</summary>
    NoBoost,

    /// <summary>Fleet-carrier hops: fixed 500 ly jumps, tritium-fuelled, never boosting.</summary>
    FleetCarrier,

    /// <summary>
    /// Road to Riches: systems near the way with bodies worth scanning and mapping. The destination is
    /// optional; options come from <see cref="RoutePlotRequest.Survey"/>. Each hop carries its <see cref="RouteHop.Bodies"/>.
    /// </summary>
    RoadToRiches,

    /// <summary>Exobiology: systems with the best predicted biological payouts. Like <see cref="RoadToRiches"/>, with landmarks per body.</summary>
    Exobiology,

    /// <summary>Tourist: visit every system in <see cref="RoutePlotRequest.Targets"/> in a sensible order. <see cref="RoutePlotRequest.To"/> is ignored.</summary>
    Tourist,
}

/// <summary>What each <see cref="RouteMode"/> needs from the request.</summary>
public static class RouteModes
{
    /// <summary>Road to Riches or exobiology: a survey route whose hops carry bodies and whose destination is optional.</summary>
    public static bool IsSurvey(this RouteMode mode) => mode is RouteMode.RoadToRiches or RouteMode.Exobiology;

    /// <summary>True when the plot is driven by <see cref="RoutePlotRequest.JumpRangeLy"/> (everything but no-boost and fleet carrier).</summary>
    public static bool UsesJumpRange(this RouteMode mode) => mode is not (RouteMode.NoBoost or RouteMode.FleetCarrier);

    /// <summary>True when the mode needs <see cref="RoutePlotRequest.To"/>; survey destinations are optional and a tourist route uses targets.</summary>
    public static bool NeedsDestination(this RouteMode mode) => mode is RouteMode.NeutronHighway or RouteMode.NoBoost or RouteMode.FleetCarrier;
}

/// <summary>
/// The knobs of a Road to Riches / exobiology plot. Defaults follow the Spansh client's. <see cref="MinValue"/>
/// is in credits; <see cref="UseMappingValue"/> applies to Road to Riches only.
/// </summary>
/// <param name="RadiusLy">How far (ly) the router may stray from the straight path.</param>
/// <param name="MaxSystems">The most systems in the route.</param>
/// <param name="MinValue">Ignore bodies worth less than this.</param>
/// <param name="Loop">Return to the start at the end.</param>
/// <param name="UseMappingValue">Value bodies by their mapped payout rather than the scan alone.</param>
/// <param name="AvoidThargoids">Skip Thargoid-controlled systems.</param>
public sealed record SurveyRouteOptions(
    int RadiusLy = 25,
    int MaxSystems = 25,
    int MinValue = 100_000,
    bool Loop = false,
    bool UseMappingValue = true,
    bool AvoidThargoids = true);

/// <summary>
/// A request to plot a route: from where, to where, and how. <see cref="JumpRangeLy"/> drives the
/// neutron plot; <see cref="Ship"/> drives a no-boost plot (its FSD physics are what let Spansh model
/// fuel burn) with <see cref="CargoTons"/> aboard, so laden ships get jumps they can actually make;
/// <see cref="CarrierCargoUsed"/> is the carrier's total used capacity (crew, services and cargo,
/// tonnes — matching the figure shown on the carrier management screen) for a fleet-carrier plot.
/// <see cref="Efficiency"/>
/// is Spansh's 0–100 neutron detour tolerance (higher = more boosts, fewer jumps, longer path); 60
/// matches Spansh's own default. <see cref="FirstJumpMultiplier"/> is a one-shot range boost (an FSD
/// Injection) that applies to the first jump only, so the plotter plots that jump at the boosted range
/// and the rest at normal range.
/// </summary>
public sealed record RoutePlotRequest(
    string From,
    string To,
    double JumpRangeLy,
    int Efficiency = 60,
    RouteMode Mode = RouteMode.NeutronHighway,
    ShipFsdProfile? Ship = null,
    double CarrierCargoUsed = 0,
    double CargoTons = 0,
    double FirstJumpMultiplier = 1)
{
    /// <summary>Road to Riches / exobiology options; the defaults apply when null.</summary>
    public SurveyRouteOptions? Survey { get; init; }

    /// <summary>The systems a tourist route visits, in any order. Ignored by the other modes.</summary>
    public IReadOnlyList<string>? Targets { get; init; }
}

/// <summary>A biological landmark the exobiology router predicts on a body: a genus or species, how many, and its estimated payout.</summary>
public sealed record RouteLandmark(string Type, string Subtype, int Count, long Value);

/// <summary>
/// A body a survey route stops for: what it is, how far from the arrival star, and what it is worth.
/// <see cref="Landmarks"/> is set by the exobiology router.
/// </summary>
public sealed record RouteBody(
    string Name,
    string SubType,
    double DistanceToArrivalLs,
    long ScanValue,
    long MappingValue,
    bool IsTerraformable,
    IReadOnlyList<RouteLandmark>? Landmarks = null)
{
    /// <summary>
    /// What the body pays in <paramref name="mode"/>: the landmarks' total for exobiology, otherwise the
    /// mapped value when there is one (it includes the scan), else the scan value.
    /// </summary>
    public long ValueFor(RouteMode mode) => mode == RouteMode.Exobiology
        ? (Landmarks ?? Array.Empty<RouteLandmark>()).Sum(l => l.Value)
        : Math.Max(MappingValue, ScanValue);
}

/// <summary>
/// One waypoint on a plotted route: the system to jump to, how many jumps it takes from the previous
/// waypoint (a neutron boost condenses several plain jumps into one), whether it is a neutron star to
/// boost off, and how far along the route this leaves the commander. The fuel fields are set for
/// no-boost and fleet-carrier plots (ship fuel / tritium in tonnes) and null for neutron plots.
/// </summary>
public sealed record RouteHop(
    string System,
    int Jumps,
    bool IsNeutron,
    double DistanceJumpedLy,
    double DistanceRemainingLy,
    double? FuelUsed = null,
    double? FuelInTank = null,
    bool IsScoopable = false,
    bool MustRestock = false,
    double? RestockAmount = null,
    bool HasIcyRing = false,
    IReadOnlyList<RouteBody>? Bodies = null);

/// <summary>
/// A plotted route: its ordered <see cref="Hops"/> (source first, destination last) plus the totals
/// derived from them, so the UI can step through the hops and show progress.
/// </summary>
public sealed record RoutePlan(string From, string To, IReadOnlyList<RouteHop> Hops, RouteMode Mode = RouteMode.NeutronHighway)
{
    /// <summary>Total in-game jumps across the whole route (neutron boosts counted as they occur).</summary>
    public int TotalJumps => Hops.Sum(h => h.Jumps);

    /// <summary>Number of waypoints excluding the origin — i.e. how many systems there are to travel to.</summary>
    public int WaypointCount => Math.Max(0, Hops.Count - 1);

    /// <summary>Neutron scoop-boost stars along the way.</summary>
    public int NeutronCount => Hops.Count(h => h.IsNeutron);

    /// <summary>Total fuel burned across the route (ship fuel or tritium, in tonnes), when the plot reports it.</summary>
    public double? TotalFuelUsed => Hops.Any(h => h.FuelUsed.HasValue) ? Hops.Sum(h => h.FuelUsed ?? 0) : null;

    /// <summary>Bodies to visit across a survey route; 0 for the other modes.</summary>
    public int BodyCount() => Hops.Sum(h => h.Bodies?.Count ?? 0);

    /// <summary>What every body on a survey route pays, valued as <see cref="RouteBody.ValueFor"/> does for <see cref="Mode"/>.</summary>
    public long TotalBodyValue() => Hops.Sum(h => h.Bodies?.Sum(b => b.ValueFor(Mode)) ?? 0);
}

/// <summary>A plot's outcome with the reason when there is no route, for callers that report it (the CLI).</summary>
public sealed record RoutePlotOutcome(RoutePlan? Plan, string? Error)
{
    public static RoutePlotOutcome Ok(RoutePlan plan) => new(plan, null);
    public static RoutePlotOutcome Failure(string error) => new(null, error);
}

/// <summary>
/// Plots long-distance routes for the app. Backed by an external plotter (Spansh); implementations
/// are network-bound and cancellable, and return null when no route could be plotted (unknown system,
/// out-of-range ship, or a transient failure) rather than throwing.
/// </summary>
public interface IRoutePlotter
{
    /// <summary>Human-readable name of the backing data source, e.g. "Spansh".</summary>
    string SourceName { get; }

    /// <summary>
    /// Plot the route for <paramref name="request"/>, or null when none could be produced. The backing
    /// client never throws for network/HTTP problems, matching the reporting clients' convention.
    /// </summary>
    Task<RoutePlan?> PlotAsync(RoutePlotRequest request, CancellationToken ct = default);
}
