using System.Globalization;
using System.Text.Json;
using EDNexus.Core.Trade;
using SignalThread.Elite.Spansh;

namespace EDNexus.Core.Routes;

/// <summary>
/// The engine-side <see cref="IRoutePlotter"/> adapter over the reusable <see cref="SpanshClient"/>.
/// The library is pure transport and returns Spansh-shaped waypoints; this adapter picks the right
/// planner for the requested <see cref="RouteMode"/> (including the Road to Riches, exobiology and
/// tourist routers), maps the waypoints to the engine's
/// <see cref="RoutePlan"/>, and caches plotted routes on disk so repeating a plot skips the (slow,
/// job-based) Spansh round-trip — reusing the same <see cref="IResponseCache"/> the trade search uses.
/// </summary>
public sealed class SpanshRoutePlotter : IRoutePlotter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly SpanshClient _client;
    private readonly IResponseCache? _cache;

    public string SourceName => "Spansh";

    public SpanshRoutePlotter(SpanshClient client, IResponseCache? cache = null)
    {
        _client = client;
        _cache = cache;
    }

    public async Task<RoutePlan?> PlotAsync(RoutePlotRequest request, CancellationToken ct = default)
        => (await PlotDetailedAsync(request, ct).ConfigureAwait(false)).Plan;

    /// <summary>
    /// <see cref="PlotAsync"/> with the reason when there is no route (an invalid request, or the Spansh
    /// error), for callers that show it. Same caching; never throws except on cancellation.
    /// </summary>
    public async Task<RoutePlotOutcome> PlotDetailedAsync(RoutePlotRequest request, CancellationToken ct = default)
    {
        if (Invalid(request) is { } problem) return RoutePlotOutcome.Failure(problem);

        if (request.FirstJumpMultiplier > 1 && request.Mode is RouteMode.NeutronHighway or RouteMode.NoBoost)
            return await PlotWithInjectionAsync(request, ct).ConfigureAwait(false) is { } injected
                ? RoutePlotOutcome.Ok(injected)
                : RoutePlotOutcome.Failure("no route");

        var key = CacheKey(request);
        if (_cache.GetTyped<List<RouteHop>>(key, Json) is { Count: > 0 } cachedHops)
            return RoutePlotOutcome.Ok(NewPlan(request, cachedHops));

        var (hops, error) = await PlotWithSpanshAsync(request, ct).ConfigureAwait(false);

        // A failed or empty plot is transient/uninteresting — surface it as "no route" without caching,
        // so the next attempt retries rather than serving an empty answer for the whole TTL.
        if (hops is null) return RoutePlotOutcome.Failure(error ?? "no route");
        if (hops.Count == 0) return RoutePlotOutcome.Failure("the router returned an empty route");

        _cache?.Put(key, JsonSerializer.Serialize(hops, Json));
        return RoutePlotOutcome.Ok(NewPlan(request, hops));
    }

    /// <summary>Why <paramref name="r"/> can't be plotted, or null when it can.</summary>
    private static string? Invalid(RoutePlotRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.From)) return "start system is required";
        if (r.Mode.NeedsDestination() && string.IsNullOrWhiteSpace(r.To)) return "destination is required";
        // A no-boost plot needs the ship's FSD; the range-driven plots need a jump range. Fleet-carrier needs neither.
        if (r.Mode == RouteMode.NoBoost && r.Ship is null) return "a no-boost route needs the ship's FSD";
        if (r.Mode.UsesJumpRange() && !(r.JumpRangeLy > 0 && double.IsFinite(r.JumpRangeLy))) return "jump range must be > 0";
        if (r.Mode == RouteMode.Tourist && TouristTargets(r).Count == 0) return "at least one target system is required";
        return null;
    }

    /// <summary>The tourist targets, trimmed, blank and duplicate names dropped.</summary>
    private static List<string> TouristTargets(RoutePlotRequest r) => (r.Targets ?? Array.Empty<string>())
        .Select(t => t?.Trim() ?? "")
        .Where(t => t.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>A plan for <paramref name="r"/>; a tourist plan's destination is its last stop.</summary>
    private static RoutePlan NewPlan(RoutePlotRequest r, IReadOnlyList<RouteHop> hops)
        => new(r.From, r.Mode == RouteMode.Tourist ? hops[^1].System : r.To ?? "", hops, r.Mode);

    /// <summary>
    /// An FSD Injection boosts one jump only, and Spansh can't model that, so: plot the whole route at the
    /// boosted range and keep just its first jump, then plot the rest from there at normal range. Falls
    /// back to the plain route when the boosted plot fails or its first waypoint isn't a single jump.
    /// </summary>
    private async Task<RoutePlan?> PlotWithInjectionAsync(RoutePlotRequest request, CancellationToken ct)
    {
        var m = request.FirstJumpMultiplier;
        var plain = request with { FirstJumpMultiplier = 1 };
        var boosted = plain with
        {
            JumpRangeLy = request.JumpRangeLy * m,
            Ship = request.Ship is { } s ? s with { OptimalMass = s.OptimalMass * m } : null,
        };

        var first = await PlotAsync(boosted, ct).ConfigureAwait(false);
        if (first is null || first.Hops.Count < 2 || first.Hops[1].Jumps != 1)
            return await PlotAsync(plain, ct).ConfigureAwait(false);
        if (first.Hops.Count == 2) return first;   // the boosted jump reaches the destination

        var step = first.Hops[1];
        var rest = await PlotAsync(plain with { From = step.System }, ct).ConfigureAwait(false);
        if (rest is null || rest.Hops.Count < 2)
            return await PlotAsync(plain, ct).ConfigureAwait(false);

        var left = rest.Hops[0].DistanceRemainingLy;
        var hops = new List<RouteHop>(rest.Hops.Count + 1)
        {
            first.Hops[0] with { DistanceRemainingLy = left + step.DistanceJumpedLy },
            step with { DistanceRemainingLy = left },
        };
        hops.AddRange(rest.Hops.Skip(1));
        return new RoutePlan(request.From, request.To, hops, request.Mode);
    }

    /// <summary>Run the Spansh planner for the mode; the hops, or null with the error.</summary>
    private async Task<(List<RouteHop>? Hops, string? Error)> PlotWithSpanshAsync(RoutePlotRequest r, CancellationToken ct)
    {
        if (r.Mode.IsSurvey())
        {
            var o = r.Survey ?? new SurveyRouteOptions();
            var query = new SpanshSurveyRouteQuery
            {
                From = r.From.Trim(),
                To = string.IsNullOrWhiteSpace(r.To) ? null : r.To.Trim(),
                RangeLy = r.JumpRangeLy,
                RadiusLy = Math.Max(0, o.RadiusLy),
                MaxSystems = Math.Max(0, o.MaxSystems),
                MinValue = Math.Max(0, o.MinValue),
                Loop = o.Loop,
                AvoidThargoids = o.AvoidThargoids,
                UseMappingValue = o.UseMappingValue,
            };
            var survey = r.Mode == RouteMode.RoadToRiches
                ? await _client.PlotRoadToRichesAsync(query, ct).ConfigureAwait(false)
                : await _client.PlotExobiologyRouteAsync(query, ct).ConfigureAwait(false);
            return survey.IsOk ? (SurveyHops(r.From.Trim(), survey.Systems), null) : (null, survey.Error);
        }

        var result = r.Mode switch
        {
            RouteMode.Tourist => await _client.PlotTouristRouteAsync(new SpanshTouristRouteQuery
            {
                From = r.From.Trim(),
                Systems = TouristTargets(r),
                RangeLy = r.JumpRangeLy,
            }, ct).ConfigureAwait(false),

            RouteMode.FleetCarrier => await _client.PlotFleetCarrierRouteAsync(new SpanshFleetCarrierRouteQuery
            {
                From = r.From,
                To = r.To,
                CapacityUsed = r.CarrierCargoUsed,
            }, ct).ConfigureAwait(false),

            RouteMode.NoBoost => await _client.PlotGalaxyRouteAsync(new SpanshGalaxyRouteQuery
            {
                From = r.From,
                To = r.To,
                OptimalMass = r.Ship!.OptimalMass,
                BaseMass = r.Ship.BaseMass,
                TankSize = r.Ship.TankSize,
                ReserveSize = r.Ship.ReserveSize,
                FuelMultiplier = r.Ship.FuelMultiplier,
                FuelPower = r.Ship.FuelPower,
                MaxFuelPerJump = r.Ship.MaxFuelPerJump,
                RangeBoost = r.Ship.RangeBoost,
                Cargo = r.CargoTons,
                UseSupercharge = false,
            }, ct).ConfigureAwait(false),

            _ => await _client.PlotRouteAsync(new SpanshRouteQuery
            {
                From = r.From,
                To = r.To,
                RangeLy = r.JumpRangeLy,
                Efficiency = r.Efficiency,
            }, ct).ConfigureAwait(false),
        };
        if (!result.IsOk) return (null, result.Error);

        var hops = result.Waypoints.Select(ToHop).ToList();
        // Fill the distance left only when the tourist router reported none (the shape is unverified, #247).
        return (r.Mode == RouteMode.Tourist ? FillRemaining(WithOrigin(r.From.Trim(), hops), force: false) : hops, null);
    }

    /// <summary>
    /// Survey systems as hops, the origin first. The distance left is summed from the jumps still to come,
    /// since the survey routers report only the distance jumped.
    /// </summary>
    internal static List<RouteHop> SurveyHops(string from, IReadOnlyList<SpanshSurveySystem> systems)
    {
        var hops = systems.Select(s => new RouteHop(s.Name, s.Jumps, false, s.DistanceJumpedLy, 0,
            Bodies: s.Bodies.Select(b => new RouteBody(b.Name, b.SubType, b.DistanceToArrivalLs, b.ScanValue, b.MappingValue,
                b.IsTerraformable, b.Landmarks.Count == 0 ? null : b.Landmarks.Select(l => new RouteLandmark(l.Type, l.Subtype, l.Count, l.Value)).ToList()))
                .ToList())).ToList();
        if (hops.Count == 0) return hops;
        hops = WithOrigin(from, hops);
        return FillRemaining(hops, force: true);
    }

    /// <summary>Prepend <paramref name="from"/> as a zero-jump start when the router left the origin out.</summary>
    private static List<RouteHop> WithOrigin(string from, List<RouteHop> hops)
    {
        if (hops.Count == 0 || string.Equals(hops[0].System, from, StringComparison.OrdinalIgnoreCase)) return hops;
        var origin = new RouteHop(from, 0, false, 0, hops[0].DistanceRemainingLy + hops[0].DistanceJumpedLy);
        return new List<RouteHop>(hops.Count + 1) { origin }.Concat(hops).ToList();
    }

    /// <summary>
    /// Derive each hop's distance left from the distances still to jump when <paramref name="force"/> is set or
    /// the router reported none at all (every value zero on a route that does cover distance).
    /// </summary>
    private static List<RouteHop> FillRemaining(List<RouteHop> hops, bool force)
    {
        if (!force && hops.Any(h => h.DistanceRemainingLy > 0)) return hops;
        var left = 0.0;
        for (var i = hops.Count - 1; i >= 0; i--)
        {
            hops[i] = hops[i] with { DistanceRemainingLy = left };
            left += i == 0 ? 0 : hops[i].DistanceJumpedLy;
        }
        return hops;
    }

    private static RouteHop ToHop(SpanshRouteWaypoint w) => new(
        w.System, w.Jumps, w.IsNeutron, w.DistanceJumpedLy, w.DistanceRemainingLy,
        w.FuelUsed, w.FuelInTank, w.IsScoopable, w.MustRestock, w.RestockAmount, w.HasIcyRing);

    private static string CacheKey(RoutePlotRequest r) =>
        "spansh|route|" + string.Join("|", new[]
        {
            r.Mode.ToString().ToLowerInvariant(),
            r.From.Trim().ToLowerInvariant(),
            (r.To ?? "").Trim().ToLowerInvariant(),
            ModeParams(r),
        });

    /// <summary>The mode-specific inputs that change the answer, so caches don't collide across ships/loads.</summary>
    private static string ModeParams(RoutePlotRequest r) => r.Mode switch
    {
        RouteMode.FleetCarrier => "cargo:" + r.CarrierCargoUsed.ToString("0.##", CultureInfo.InvariantCulture),
        RouteMode.NoBoost => r.Ship is { } s
            ? string.Join(",", new[] { s.OptimalMass, s.BaseMass, s.TankSize, s.ReserveSize, s.MaxFuelPerJump, s.RangeBoost, r.CargoTons }
                .Select(v => v.ToString("0.###", CultureInfo.InvariantCulture)))
            : "noship",
        RouteMode.RoadToRiches or RouteMode.Exobiology => Range(r) + "|" + SurveyParams(r.Survey ?? new SurveyRouteOptions()),
        RouteMode.Tourist => Range(r) + "|to:" + string.Join(",", TouristTargets(r).Select(t => t.ToLowerInvariant())),
        _ => Range(r) + "|eff:" + r.Efficiency.ToString(CultureInfo.InvariantCulture),
    };

    private static string Range(RoutePlotRequest r) => "range:" + r.JumpRangeLy.ToString("0.##", CultureInfo.InvariantCulture);

    private static string SurveyParams(SurveyRouteOptions o)
    {
        static string I(int v) => v.ToString(CultureInfo.InvariantCulture);
        static string B(bool v) => v ? "1" : "0";
        return string.Join(",", I(o.RadiusLy), I(o.MaxSystems), I(o.MinValue), B(o.Loop), B(o.UseMappingValue), B(o.AvoidThargoids));
    }
}
