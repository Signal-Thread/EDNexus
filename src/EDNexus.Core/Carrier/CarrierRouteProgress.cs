using SignalThread.Elite.Journal;
using EDNexus.Core.Routes;
using EDNexus.Core.Settings;
using EDNexus.Core.State;

namespace EDNexus.Core.Carrier;

/// <summary>
/// Walks the commander through a plotted fleet-carrier route one waypoint at a time. Each carrier jump
/// has to be typed into the carrier's galaxy map by hand, so the card shows the next waypoint to copy,
/// and this service moves it on when the carrier arrives: <c>CarrierLocation</c> (logged for the own
/// carrier at departure, aboard or not) or a docked <c>CarrierJump</c> on the own carrier.
/// </summary>
/// <remarks>
/// Arriving at a waypoint further along (one was skipped) jumps ahead to the one after it. Arriving
/// anywhere that is not a waypoint ahead — a detour, or a login report from the system the carrier was
/// already in — leaves the next waypoint where it was. The route itself comes from the Route card
/// (<see cref="SetRoute"/>); this service owns only the position along it. Squadron carriers never move it.
/// </remarks>
public sealed class CarrierRouteProgress
{
    private readonly CommanderState _state;
    private readonly object _gate = new();
    private RoutePlan? _plan;
    private int _nextIndex;

    /// <param name="bus">The journal bus to listen on.</param>
    /// <param name="state">Read for the own carrier's id and current system; never written.</param>
    public CarrierRouteProgress(JournalEventBus bus, CommanderState state)
    {
        _state = state;
        bus.Subscribe("CarrierLocation", OnCarrierLocation);
        bus.Subscribe("CarrierJump", OnCarrierJump);
    }

    /// <summary>Raised when the next waypoint changes because the carrier arrived somewhere on the route.</summary>
    public event Action? Advanced;

    /// <summary>The fleet-carrier route being walked, or null when none is set.</summary>
    public RoutePlan? Plan { get { lock (_gate) return _plan; } }

    /// <summary>Index into <see cref="RoutePlan.Hops"/> of the next waypoint. Equal to the hop count once the route is done.</summary>
    public int NextIndex { get { lock (_gate) return _nextIndex; } }

    /// <summary>The waypoint to type into the carrier's galaxy map next, or null when there is no route or it is finished.</summary>
    public RouteHop? NextWaypoint
    {
        get { lock (_gate) return _plan is { } p && _nextIndex < p.Hops.Count ? p.Hops[_nextIndex] : null; }
    }

    /// <summary>True when a route is set and the carrier has reached its last waypoint.</summary>
    public bool IsComplete { get { lock (_gate) return _plan is { } p && _nextIndex >= p.Hops.Count; } }

    /// <summary>Waypoints still to reach, the next one included.</summary>
    public int JumpsLeft { get { lock (_gate) return _plan is { } p ? Math.Max(0, p.Hops.Count - _nextIndex) : 0; } }

    /// <summary>
    /// Tritium the rest of the route burns, from the next waypoint on (each hop's <see cref="RouteHop.FuelUsed"/>
    /// is the fuel spent reaching it). Null when there is no route or the plot reported no fuel.
    /// </summary>
    public double? TritiumStillNeeded
    {
        get
        {
            lock (_gate)
            {
                if (_plan is not { } p || !p.Hops.Any(h => h.FuelUsed.HasValue)) return null;
                var need = 0.0;
                for (var i = Math.Max(1, _nextIndex); i < p.Hops.Count; i++) need += p.Hops[i].FuelUsed ?? 0;
                return need;
            }
        }
    }

    /// <summary>
    /// Start walking <paramref name="plan"/> (a <see cref="RouteMode.FleetCarrier"/> route), or stop with
    /// null. Setting the route already being walked keeps the position. A new route starts after the
    /// waypoint the carrier is in now, if it is on the route, else at the first hop after the origin.
    /// </summary>
    public void SetRoute(RoutePlan? plan)
    {
        if (plan is not null && (plan.Mode != RouteMode.FleetCarrier || plan.Hops.Count == 0)) plan = null;

        lock (_gate)
        {
            if (SameRoute(_plan, plan)) return;
            _plan = plan;
            _nextIndex = plan is null ? 0 : StartIndex(plan, _state.CarrierSystem);
        }
    }

    /// <summary>Move the next waypoint by hand (the card's back/forward buttons), clamped to the route.</summary>
    public void Step(int delta)
    {
        lock (_gate)
        {
            if (_plan is not { } p) return;
            _nextIndex = Math.Clamp(_nextIndex + delta, 1, p.Hops.Count);
        }
    }

    /// <summary>
    /// The fleet-carrier route the Route card saved, as a plan to walk; null when the saved route is empty or
    /// not a fleet-carrier one.
    /// </summary>
    public static RoutePlan? FromSaved(RouteSettings? saved)
    {
        if (saved is null || saved.Hops.Count == 0
            || !Enum.TryParse<RouteMode>(saved.Mode, out var mode) || mode != RouteMode.FleetCarrier)
            return null;
        var hops = saved.Hops.Select(h => new RouteHop(
            h.System, h.Jumps, h.IsNeutron, h.DistanceJumpedLy, h.DistanceRemainingLy,
            h.FuelUsed, h.FuelInTank, h.IsScoopable, h.MustRestock, h.RestockAmount, h.HasIcyRing)).ToList();
        return new RoutePlan(saved.From ?? hops[0].System, saved.To ?? hops[^1].System, hops, mode);
    }

    private static int StartIndex(RoutePlan plan, string? carrierSystem)
    {
        if (carrierSystem is { Length: > 0 })
            for (var i = plan.Hops.Count - 1; i >= 0; i--)
                if (Same(plan.Hops[i].System, carrierSystem)) return i + 1;
        return Math.Min(1, plan.Hops.Count);
    }

    private static bool SameRoute(RoutePlan? a, RoutePlan? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null || a.Hops.Count != b.Hops.Count) return false;
        for (var i = 0; i < a.Hops.Count; i++)
            if (!Same(a.Hops[i].System, b.Hops[i].System)) return false;
        return true;
    }

    private static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    private void OnCarrierLocation(JournalEntry e)
    {
        if (!OwnCarrier.Matches(e, _state)) return;
        Arrived(e.GetString("StarSystem"));
    }

    /// <summary>A carrier jump with the commander docked aboard: only the own carrier's counts.</summary>
    private void OnCarrierJump(JournalEntry e)
    {
        if (e.GetBool("Docked") != true) return;
        if (_state.CarrierId is not long mine || e.GetInt64("MarketID") != mine) return;
        Arrived(e.GetString("StarSystem"));
    }

    /// <summary>
    /// The carrier is now in <paramref name="system"/>. Only a waypoint at or after the next one moves the
    /// position, to just past it; anywhere else leaves it alone.
    /// </summary>
    internal void Arrived(string? system)
    {
        if (string.IsNullOrWhiteSpace(system)) return;

        bool moved;
        lock (_gate)
        {
            if (_plan is not { } p) return;
            var before = _nextIndex;
            for (var i = _nextIndex; i < p.Hops.Count; i++)
            {
                if (!Same(p.Hops[i].System, system)) continue;
                _nextIndex = i + 1;
                break;
            }
            moved = _nextIndex != before;
        }
        if (moved) Advanced?.Invoke();
    }
}
