using EDNexus.Core.Carrier;
using EDNexus.Core.Colonisation;
using EDNexus.Core.Exobio;
using EDNexus.Core.Routes;
using EDNexus.Core.Settings;
using EDNexus.Core.State;

namespace EDNexus.Core.Overlay;

/// <summary>
/// Pure function that turns live state into an <see cref="OverlayContent"/> snapshot. Kept free of
/// any UI or platform dependency so both the Windows overlay window and unit tests can drive it the
/// same way.
/// </summary>
public static class OverlayContentBuilder
{
    /// <summary>How many outstanding commodities the overlay's colonisation panel shows at once.</summary>
    public const int MaxShortfallLines = 5;

    /// <summary>
    /// How long after a fleet carrier jumps before another can be booked. The game never logs it, so it
    /// is timed from departure: real journals show the next booking accepted from about 5:02 after it.
    /// </summary>
    public static readonly TimeSpan CarrierCooldown = TimeSpan.FromMinutes(5);

    /// <param name="state">The live commander state (never mutated).</param>
    /// <param name="currentBodySignals">The body the commander is currently at, from <see cref="ExobiologyTracker.CurrentBody"/>, or null.</param>
    /// <param name="activeSite">The most recently touched colonisation site, from <see cref="ColonisationTracker.ActiveSite"/>, or null.</param>
    /// <param name="route">The last saved/plotted route, or null when nothing has been plotted.</param>
    /// <param name="activeScan">The sample run in progress, from <see cref="ExobiologyTracker.ActiveScan"/>, or null.</param>
    /// <param name="carrierStock">Fleet-carrier stock from <see cref="CarrierCargoTracker.Stock"/>, so stored cargo isn't listed as still to buy.</param>
    /// <param name="now">The wall-clock time the carrier countdown is measured against; the current time when omitted.</param>
    /// <param name="creditsPerHour">
    /// This session's net credits per hour, from <see cref="Session.SessionLedger.InProgressNetPerHour"/>, when the
    /// commander has switched the overlay line on; null otherwise. Rounded to the credit, so the snapshot only
    /// changes when the figure does.
    /// </param>
    /// <param name="carrierRoute">
    /// The fleet-carrier route walker. When <paramref name="route"/> is a fleet-carrier route, the next-jump
    /// line follows its <see cref="CarrierRouteProgress.NextWaypoint"/> (the one the Carrier card shows),
    /// because carrier arrivals move that, not the Route card's stepper.
    /// </param>
    /// <param name="ammo">The low-ammunition warning from <see cref="Ship.AmmoTracker.Warning"/>, if one holds.</param>
    public static OverlayContent Build(
        CommanderState state,
        BodyBioSignals? currentBodySignals,
        ColonisationSite? activeSite,
        RouteSettings? route,
        OrganicScan? activeScan = null,
        IReadOnlyDictionary<string, int>? carrierStock = null,
        DateTimeOffset? now = null,
        double? creditsPerHour = null,
        CarrierRouteProgress? carrierRoute = null,
        Ship.AmmoWarning? ammo = null)
    {
        IReadOnlyList<OverlayShortfallLine> shortfalls = activeSite is null
            ? Array.Empty<OverlayShortfallLine>()
            : activeSite.BuildShoppingList(state.Cargo, carrierStock)
                .Where(i => i.StillNeeded > 0)
                .OrderByDescending(i => i.StillNeeded)
                .Take(MaxShortfallLines)
                .Select(i => new OverlayShortfallLine(i.Name, i.StillNeeded))
                .ToList();

        return new OverlayContent(
            StarSystem: state.StarSystem,
            NextJumpSystem: NextJumpSystem(route, carrierRoute),
            FuelMain: state.HasFuelReading ? state.FuelMain : null,
            FuelCapacity: state.FuelCapacity,
            BioSignalBody: currentBodySignals is { SignalCount: > 0 } ? currentBodySignals.BodyName : null,
            BioSignalCount: currentBodySignals?.SignalCount ?? 0,
            ColonisationShortfalls: shortfalls,
            BioSignalDetail: BioDetail(currentBodySignals, activeScan),
            Carrier: CarrierStatus(state, now ?? DateTimeOffset.UtcNow),
            CreditsPerHour: creditsPerHour is double r ? Math.Round(r) : null,
            Ammo: ammo);
    }

    /// <summary>
    /// Count down a booked carrier jump to its departure, then the cooldown after it. The cooldown runs
    /// from the booked departure as soon as that time passes, so it starts on time even before (or
    /// without) the journal confirming the arrival.
    /// </summary>
    private static OverlayCarrierStatus? CarrierStatus(CommanderState state, DateTimeOffset now)
    {
        if (state.CarrierPendingSystem is { Length: > 0 } destination)
        {
            if (state.CarrierPendingDeparture is not { } departure)
                return new OverlayCarrierStatus(OverlayCarrierPhase.JumpScheduled, destination, null);
            if (now < departure)
                return new OverlayCarrierStatus(OverlayCarrierPhase.JumpScheduled, destination, WholeSeconds(departure - now));
            return Cooldown(departure, now);
        }

        return state.CarrierLastJumpTime is { } jumped ? Cooldown(jumped, now) : null;
    }

    private static OverlayCarrierStatus? Cooldown(DateTimeOffset jumped, DateTimeOffset now)
    {
        var left = jumped + CarrierCooldown - now;
        return left > TimeSpan.Zero
            ? new OverlayCarrierStatus(OverlayCarrierPhase.Cooldown, null, WholeSeconds(left))
            : null;
    }

    /// <summary>
    /// Round up to the second, so the shown time never reaches 0:00 while there is time left, and the
    /// snapshot changes once a second rather than on every tick.
    /// </summary>
    private static TimeSpan WholeSeconds(TimeSpan t) => TimeSpan.FromSeconds(Math.Ceiling(t.TotalSeconds));

    /// <summary>
    /// The one bio line worth a glance on foot. Mid-run, that is how far to walk before the next
    /// sample counts; otherwise the richest candidate here and its sample distance.
    /// </summary>
    private static string? BioDetail(BodyBioSignals? body, OrganicScan? scan)
    {
        if (scan is { Complete: false })
            return scan.SampleDistanceMeters > 0
                ? $"Sampling {scan.SpeciesName} {scan.Progress} · move {scan.SampleDistanceMeters} m"
                : $"Sampling {scan.SpeciesName} {scan.Progress}";

        if (body is not { SignalCount: > 0 }) return null;

        // A genus already sampled here is no longer something to look for.
        var sampled = new HashSet<string>(body.Identified.Select(s => s.GenusSymbol), StringComparer.OrdinalIgnoreCase);

        if (body.Predictions.FirstOrDefault(p => !sampled.Contains(p.Genus.Symbol)) is { } top)
        {
            return $"Top candidate: {top.Species.Name} · {top.SampleDistanceMeters} m · ~{Money(top.EstimatedValue)}";
        }

        if (body.Genera.Where(g => !sampled.Contains(g.Symbol)).OrderByDescending(g => g.MaxValue).FirstOrDefault() is { } richest)
        {
            return $"Richest genus: {richest.Name} · {richest.SampleDistanceMeters} m";
        }

        return null;
    }

    private static string Money(long credits) => credits >= 1_000_000
        ? $"{credits / 1_000_000.0:0.#}M cr"
        : $"{credits:N0} cr";

    /// <summary>
    /// Mirrors the route card's "next system" pointer: the saved route's hop at
    /// <see cref="RouteSettings.StepIndex"/>, clamped to the hop list. That index is left pointing at
    /// the first real waypoint after the origin once a route has been plotted, not the origin itself.
    /// A fleet-carrier route is the exception: carrier arrivals never move that stepper, so it follows
    /// <paramref name="carrierRoute"/>'s next waypoint instead (null once the route is done).
    /// </summary>
    private static string? NextJumpSystem(RouteSettings? route, CarrierRouteProgress? carrierRoute)
    {
        if (route?.Hops is not { Count: > 0 } hops) return null;
        if (carrierRoute?.Plan is not null
            && Enum.TryParse<RouteMode>(route.Mode, out var mode) && mode == RouteMode.FleetCarrier)
            return carrierRoute.NextWaypoint?.System is { Length: > 0 } waypoint ? waypoint : null;
        var index = Math.Clamp(route.StepIndex, 0, hops.Count - 1);
        var system = hops[index].System;
        return string.IsNullOrWhiteSpace(system) ? null : system;
    }
}
