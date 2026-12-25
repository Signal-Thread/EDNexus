using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDNexus.App.Resources;
using EDNexus.Core.Dev;
using EDNexus.Core.Exploration;
using EDNexus.Core.Routes;
using EDNexus.Core.Settings;
using EDNexus.Core.Ship;
using EDNexus.Core.State;
using Nexus.Core.Telemetry;

namespace EDNexus.App.ViewModels;

/// <summary>
/// Route plotter: a plot between two systems with a stepper over the waypoints. Six modes — the
/// neutron highway (boosting off neutron stars), a plain no-boost route modelled on the ship's FSD, a
/// fleet-carrier run (500 ly hops with tritium tracking), and the Road to Riches, exobiology and tourist
/// routers (see <c>RouteCardViewModel.Exploration.cs</c>), plus a nearest-body finder. Backed by the live
/// Spansh plotter, or offline sample generators while developer mode is on.
/// </summary>
public sealed partial class RouteCardViewModel : CardViewModel
{
    private SampleRoutePlotter? _sampleRoutes;
    private ShipFsdProfile? _fsd;
    private double _injection = 1;   // pending FSD Injection range multiplier for the next jump
    private double _cargoTons;
    private double _carrierUsedCapacity;
    private string _currentSystem = "";

    /// <summary>The plotted route behind the displayed hops — the source of truth <see cref="PersistRoute"/> saves from.</summary>
    private RoutePlan? _lastPlan;

    /// <summary>True while <see cref="RestoreSavedRoute"/> is applying a saved route, so it doesn't re-save itself.</summary>
    private bool _restoring;

    public RouteCardViewModel(DashboardContext context) : base(context, "route", "ROUTE PLOTTER", 452)
    {
        SelectedBodyKind = BodyKinds[0];
        RefreshMode();
        RestoreSavedRoute();
    }

    private IRoutePlotter Plotter => Context.DevEnabled ? _sampleRoutes ??= new SampleRoutePlotter(Context.Rng) : Context.Host.Routes;

    [ObservableProperty] private string _routeFrom = "";
    [ObservableProperty] private string _routeTo = "";
    [ObservableProperty] private string _routeJumpRange = "50";
    [ObservableProperty] private string _routeStatus = "";
    [ObservableProperty] private string _routeSummary = "";
    [ObservableProperty] private bool _routeBusy;
    [ObservableProperty] private bool _routeHasPlan;
    [ObservableProperty] private string _routeNextSystem = "—";
    [ObservableProperty] private int _routeStepIndex;

    // Mode selection — radio buttons in one group. Neutron highway is the default.
    [ObservableProperty] private bool _modeNeutron = true;
    [ObservableProperty] private bool _modeNoBoost;
    [ObservableProperty] private bool _modeCarrier;

    /// <summary>The jump-range field drives the neutron and exploration plots; no-boost reads the ship, carrier is fixed 500 ly.</summary>
    [ObservableProperty] private bool _showJumpRange = true;

    /// <summary>Live fleet-carrier tritium reserve, shown while carrier mode is selected.</summary>
    [ObservableProperty] private bool _showCarrierFuel;
    [ObservableProperty] private string _carrierFuelText = "";

    /// <summary>A pending carrier jump (from CarrierJumpRequest) that hasn't arrived yet — explains a lagging location.</summary>
    [ObservableProperty] private bool _showCarrierPending;
    [ObservableProperty] private string _carrierPendingText = "";

    /// <summary>A short hint under the mode selector explaining the active mode / any prerequisite.</summary>
    [ObservableProperty] private string _modeHint = "";

    public ObservableCollection<RouteHopLine> RouteHops { get; } = new();

    // --- Discovery lookahead (#306): which upcoming systems nobody has reported. ---

    /// <summary>The next systems on the in-game route, with their discovery marks.</summary>
    public ObservableCollection<RouteLookaheadLine> NavLookahead { get; } = new();
    [ObservableProperty] private bool _hasNavLookahead;
    [ObservableProperty] private string _lookaheadNote = "";
    private RouteDiscoveryLookahead? _syncedLookahead;
    private RoutePlan? _syncedPlan;
    private string _lookaheadSignature = "";

    internal RouteMode CurrentMode => ModeCarrier ? RouteMode.FleetCarrier
        : ModeNoBoost ? RouteMode.NoBoost
        : ModeRiches ? RouteMode.RoadToRiches
        : ModeExobio ? RouteMode.Exobiology
        : ModeTourist ? RouteMode.Tourist
        : RouteMode.NeutronHighway;

    partial void OnModeNeutronChanged(bool value) => RefreshMode();
    partial void OnModeNoBoostChanged(bool value) => RefreshMode();
    partial void OnModeCarrierChanged(bool value) => RefreshMode();

    private void RefreshMode()
    {
        var mode = CurrentMode;
        ShowJumpRange = mode.UsesJumpRange();
        ShowCarrierFuel = mode == RouteMode.FleetCarrier;
        RefreshExplorationMode(mode);
        // The injection boosts one ship jump; only the neutron and no-boost plotters model it.
        var injector = _injection > 1 && mode is RouteMode.NeutronHighway or RouteMode.NoBoost
            ? $" FSD injector active: next jump ×{_injection:0.##} range."
            : "";
        ModeHint = injector + mode switch
        {
            RouteMode.RoadToRiches => RouteCardStrings.HintRiches,
            RouteMode.Exobiology => RouteCardStrings.HintExobio,
            RouteMode.Tourist => RouteCardStrings.HintTourist,
            RouteMode.FleetCarrier => "Fleet carrier: fixed 500 ly hops, tritium-fuelled — no neutron boosting.",
            RouteMode.NoBoost => _fsd is { } f
                ? $"No boost: plain jumps at your ship's ~{ShipRange(f):N1} ly range."
                : Context.DevEnabled
                    ? "No boost: plain jumps at your ship's range."
                    : "No boost needs your ship's FSD — jump once in-game so EDNexus reads the Loadout.",
            _ => "Neutron highway: boosts off neutron stars for the fewest jumps.",
        };
    }

    /// <inheritdoc />
    protected override string BuildCollapsedSummary()
        => RouteHasPlan
            ? JoinSummary($"Next {RouteNextSystem}", $"stop {RouteStepIndex + 1} of {RouteHops.Count}")
            : RouteBusy ? RouteStatus
            : "No route plotted";

    /// <summary>Pre-fill the origin from live state, and track the ship FSD / carrier fuel the plot needs.</summary>
    public override void Update(CommanderState s)
    {
        ApplyState(s);
        UpdateLookahead(Context.Host.RouteLookahead);
    }

    /// <summary>
    /// Everything <see cref="Update"/> takes from live state except the discovery lookahead (which needs the
    /// engine host). The origin and jump range follow the commander until they're typed over (the origin
    /// also stops following once a route is plotted from it).
    /// </summary>
    internal void ApplyState(CommanderState s)
    {
        _currentSystem = s.StarSystem ?? "";
        if (_currentSystem.Length > 0)
        {
            var following = RouteFrom.Length == 0 || (RouteFrom == _autoFrom && !RouteHasPlan);
            _autoFrom = _currentSystem;
            if (following) RouteFrom = _currentSystem;
        }

        _fsd = s.Fsd;
        FollowShipRange(s.Fsd, s.CargoTons);
        var injectionChanged = _injection != s.FsdInjectionMultiplier;
        _injection = s.FsdInjectionMultiplier;
        _cargoTons = s.CargoTons;
        _carrierUsedCapacity = s.CarrierUsedCapacity;
        if (s.CarrierFuel > 0)
        {
            var range = s.CarrierJumpRange > 0 ? $" · {s.CarrierJumpRange:N0} ly range" : "";
            CarrierFuelText = $"Carrier tritium: {s.CarrierFuel:N0} t{range}";
        }
        else
        {
            CarrierFuelText = "Carrier tritium: unknown (no CarrierStats seen yet).";
        }

        if (s.CarrierPendingSystem is { Length: > 0 } pending)
        {
            var when = s.CarrierPendingDeparture is { } dep ? $" (departs {dep.ToLocalTime():HH:mm})" : "";
            CarrierPendingText = $"Jump scheduled → {pending}{when} — not arrived yet.";
            ShowCarrierPending = true;
        }
        else
        {
            ShowCarrierPending = false;
        }

        if (ModeNoBoost || injectionChanged) RefreshMode();   // keep the hint's ship-range / injector figure current
    }

    /// <summary>
    /// Keep the lookahead told about the plotted route (the host is rebuilt on leaving developer mode,
    /// so it is re-sent whenever either side changes) and show its marks.
    /// </summary>
    private void UpdateLookahead(RouteDiscoveryLookahead lookahead)
    {
        if (!ReferenceEquals(lookahead, _syncedLookahead) || !ReferenceEquals(_lastPlan, _syncedPlan))
        {
            _syncedLookahead = lookahead;
            _syncedPlan = _lastPlan;
            lookahead.SetPlottedRoute(_lastPlan?.Hops.Select(h => h.System).ToList());
        }
        ShowLookahead(lookahead.Current, lookahead.LookupsOn);
    }

    /// <summary>Apply a lookahead snapshot: the nav-route list, and a mark on each upcoming plotted hop.</summary>
    internal void ShowLookahead(RouteLookahead marks, bool lookupsOn)
    {
        LookaheadNote = lookupsOn || marks.NavRoute.Count == 0 ? "" : DiscoveryText.LookupsOffNote;

        var lines = marks.NavRoute.Select(m => new RouteLookaheadLine(
            m.Name, DiscoveryText.Mark(m.Mark), DiscoveryText.MarkTip(m), m.Mark == DiscoveryMark.Unknown)).ToList();
        HasNavLookahead = lines.Count > 0;
        var signature = string.Join("|", lines);
        if (signature != _lookaheadSignature)
        {
            _lookaheadSignature = signature;
            NavLookahead.Clear();
            foreach (var line in lines) NavLookahead.Add(line);
        }

        foreach (var hop in RouteHops)
        {
            var mark = marks.PlottedRoute.FirstOrDefault(m => string.Equals(m.Name, hop.System, StringComparison.OrdinalIgnoreCase));
            hop.Discovery = mark is null ? "" : DiscoveryText.Mark(mark.Mark);
            hop.DiscoveryTip = mark is null ? "" : DiscoveryText.MarkTip(mark);
            hop.IsUndiscovered = mark?.Mark == DiscoveryMark.Unknown;
        }
    }

    /// <summary>Fill the FROM field with the commander's current system (the compass button beside it).</summary>
    [RelayCommand]
    private void UseCurrentSystem()
    {
        if (_currentSystem.Length == 0)
        {
            RouteStatus = "Current system unknown — no location seen in the journal yet.";
            return;
        }
        if (string.Equals(RouteFrom, _currentSystem, StringComparison.Ordinal)) return;

        // A plotted route belongs to its origin; swapping the origin leaves it stale, so drop it
        // (and its saved copy) rather than let the stepper/copy actions walk the old hops.
        if (_lastPlan is not null) DiscardPlan();
        RouteFrom = _currentSystem;
        RouteStatus = "";
    }

    [RelayCommand]
    private async Task PlotRoute()
    {
        var from = RouteFrom.Trim();
        var to = RouteTo.Trim();
        var mode = CurrentMode;
        if (mode.NeedsDestination() && (from.Length == 0 || to.Length == 0))
        {
            RouteStatus = "Enter a start and destination system.";
            return;
        }
        if (from.Length == 0)
        {
            RouteStatus = RouteCardStrings.NeedStart;
            return;
        }

        if (!TryBuildRequest(from, to, out var request, out var error))
        {
            RouteStatus = error;
            return;
        }

        RouteBusy = true;
        RouteStatus = PlottingText(request);
        RouteHasPlan = false;
        RouteHops.Clear();
        try
        {
            var plan = await Plotter.PlotAsync(request, CancellationToken.None);
            if (plan is null || plan.Hops.Count == 0)
            {
                RouteStatus = mode switch
                {
                    RouteMode.RoadToRiches or RouteMode.Exobiology => RouteCardStrings.NoSurveyRoute,
                    RouteMode.Tourist => RouteCardStrings.NoTouristRoute,
                    _ => "No route found. Check the system names and that the ship's range can bridge the gap.",
                };
                return;
            }

            ShowPlan(plan);
            RouteStatus = $"via {Plotter.SourceName}";
            Context.Usage?.Count(Telemetry.UsageMetrics.RoutePlotted, ("mode", mode.ToString()));
            SetRouteStep(Math.Min(1, RouteHops.Count - 1));   // first target after the origin

            // Straight-line context is a nice-to-have; a failed EDSM lookup must not spoil the plot.
            if (to.Length > 0 && mode != RouteMode.Tourist)
                AnnotateDirectDistanceAsync(from, to).Forget("Route: direct distance");
        }
        catch (Exception ex)
        {
            Failures.Report("Route: plot", ex);
            RouteStatus = "Route plot failed: " + ex.Message;
        }
        finally
        {
            RouteBusy = false;
        }
    }

    /// <summary>Assemble the mode-specific request, or explain why it can't be built yet.</summary>
    private bool TryBuildRequest(string from, string to, out RoutePlotRequest request, out string error)
    {
        request = null!;
        error = "";
        var mode = CurrentMode;
        var hasRange = TryParseRange(RouteJumpRange, out var range);

        switch (mode)
        {
            case RouteMode.NeutronHighway:
                if (!hasRange)
                {
                    error = "Enter the ship's jump range in light years (e.g. 48.5).";
                    return false;
                }
                request = new RoutePlotRequest(from, to, range, Mode: mode, FirstJumpMultiplier: _injection);
                return true;

            case RouteMode.NoBoost:
                if (_fsd is null && !Context.DevEnabled)
                {
                    error = "A no-boost route needs your ship's FSD. Jump once in-game so EDNexus can read the Loadout.";
                    return false;
                }
                // Range is a fallback the dev sample plotter uses; live plots read the FSD. Current cargo
                // keeps the jumps achievable for a laden ship rather than optimistically unladen.
                request = new RoutePlotRequest(from, to, hasRange ? range : 0, Mode: mode, Ship: _fsd, CargoTons: _cargoTons, FirstJumpMultiplier: _injection);
                return true;

            case RouteMode.RoadToRiches or RouteMode.Exobiology or RouteMode.Tourist:
                return TryBuildExplorationRequest(mode, from, to, hasRange, range, out request, out error);

            default: // FleetCarrier — no range or ship needed, but used capacity shapes the fuel model.
                request = new RoutePlotRequest(from, to, 0, Mode: mode, CarrierCargoUsed: _carrierUsedCapacity);
                return true;
        }
    }

    /// <summary>Populate the hop list and totals from a plotted route, live or restored.</summary>
    private void ShowPlan(RoutePlan plan)
    {
        _lastPlan = plan;
        Context.CarrierRoutePlan = plan.Mode == RouteMode.FleetCarrier ? plan : null;   // the Fleet carrier card walks it
        RouteHops.Clear();
        for (var i = 0; i < plan.Hops.Count; i++)
            RouteHops.Add(ToLine(i, plan.Hops[i], plan.Mode));

        RouteHasPlan = true;
        RouteSummary = Summarise(plan);
    }

    /// <summary>
    /// Bring back the route the commander had plotted last session, so restarting EDNexus mid-trip
    /// doesn't lose their place. A missing or empty saved route (the common case — nothing plotted
    /// yet, or it was cleared) leaves the card blank, same as a fresh install.
    /// </summary>
    private void RestoreSavedRoute()
    {
        var saved = Context.GetSavedRoute();
        if (string.IsNullOrWhiteSpace(saved.From) || saved.Hops.Count == 0) return;

        _restoring = true;
        try
        {
            var mode = Enum.TryParse<RouteMode>(saved.Mode, out var m) && Enum.IsDefined(m) ? m : RouteMode.NeutronHighway;
            ModeNeutron = mode == RouteMode.NeutronHighway;
            ModeNoBoost = mode == RouteMode.NoBoost;
            ModeCarrier = mode == RouteMode.FleetCarrier;
            ModeRiches = mode == RouteMode.RoadToRiches;
            ModeExobio = mode == RouteMode.Exobiology;
            ModeTourist = mode == RouteMode.Tourist;

            RouteFrom = saved.From ?? "";
            RouteTo = saved.To ?? "";
            RouteJumpRange = saved.JumpRangeText;
            if (saved.Targets is { Count: > 0 } targets) RouteTargets = string.Join(Environment.NewLine, targets);

            var hops = saved.Hops.Select(h => new RouteHop(
                h.System, h.Jumps, h.IsNeutron, h.DistanceJumpedLy, h.DistanceRemainingLy,
                h.FuelUsed, h.FuelInTank, h.IsScoopable, h.MustRestock, h.RestockAmount, h.HasIcyRing,
                RestoreBodies(h.Bodies))).ToList();
            ShowPlan(new RoutePlan(RouteFrom, RouteTo, hops, mode));
            RouteStatus = "Restored from last session.";
            SetRouteStep(Math.Clamp(saved.StepIndex, 0, RouteHops.Count - 1));
        }
        finally
        {
            _restoring = false;
        }
    }

    /// <summary>
    /// Save the currently displayed route (inputs, mode and every hop) so it survives a restart. A
    /// no-op while restoring (nothing changed) or in developer mode (fabricated data has no business
    /// coming back as a real plan next launch).
    /// </summary>
    private void PersistRoute()
    {
        if (_restoring || _lastPlan is null || Context.DevEnabled) return;

        Context.SaveRoute(new RouteSettings
        {
            From = RouteFrom,
            To = RouteTo,
            Mode = CurrentMode.ToString(),
            JumpRangeText = RouteJumpRange,
            StepIndex = RouteStepIndex,
            Targets = CurrentMode == RouteMode.Tourist ? ParseTargets(RouteTargets) : null,
            Hops = _lastPlan.Hops.Select(h => new SavedRouteHop
            {
                System = h.System,
                Jumps = h.Jumps,
                IsNeutron = h.IsNeutron,
                DistanceJumpedLy = h.DistanceJumpedLy,
                DistanceRemainingLy = h.DistanceRemainingLy,
                FuelUsed = h.FuelUsed,
                FuelInTank = h.FuelInTank,
                IsScoopable = h.IsScoopable,
                MustRestock = h.MustRestock,
                RestockAmount = h.RestockAmount,
                HasIcyRing = h.HasIcyRing,
                Bodies = SaveBodies(h.Bodies),
            }).ToList(),
        });
    }

    /// <summary>Drop the plotted route (from the card and from disk) so the commander can start clean.</summary>
    [RelayCommand]
    private void ClearRoute()
    {
        DiscardPlan();
        RouteFrom = "";
        RouteTo = "";
        RouteStatus = "Route cleared.";
    }

    /// <summary>Drop the displayed plan, its stepper position and its saved copy; leaves the input fields alone.</summary>
    private void DiscardPlan()
    {
        _lastPlan = null;
        Context.CarrierRoutePlan = null;
        RouteHops.Clear();
        RouteHasPlan = false;
        RouteSummary = "";
        RouteStepIndex = 0;
        RouteNextSystem = "—";
        Context.SaveRoute(new RouteSettings());
    }

    /// <summary>Fold in the EDSM straight-line distance once it comes back, without blocking the plot.</summary>
    private async Task AnnotateDirectDistanceAsync(string from, string to)
    {
        if (Context.DevEnabled) return;   // offline mode has no EDSM catalogue to consult
        try
        {
            var direct = await Context.Host.Navigation.DistanceBetweenAsync(from, to, CancellationToken.None);
            if (direct is { } ly && RouteHasPlan)
                RouteSummary += $" · {ly:N0} ly direct";
        }
        catch (Exception ex) { Failures.Report("Route: direct distance", ex); /* best effort — the route itself is already shown */ }
    }

    private static RouteHopLine ToLine(int index, RouteHop h, RouteMode mode)
    {
        var fuel = FuelText(h, mode);
        return new RouteHopLine(index, h.System, JumpText(index, h, mode), h.IsNeutron, $"{h.DistanceRemainingLy:N0} ly left", fuel, h.MustRestock)
        {
            Bodies = BodyLines(h, mode),
            Value = h.Bodies is { Count: > 0 } b ? RouteCardStrings.Credits(b.Sum(x => x.ValueFor(mode))) : "",
        };
    }

    /// <summary>
    /// The hop's sub-label. A neutron waypoint can span several jumps, so its count is what matters; a
    /// carrier hop or a no-boost jump is always exactly one jump, so its length in light years is the
    /// useful figure instead.
    /// </summary>
    private static string JumpText(int index, RouteHop h, RouteMode mode)
    {
        if (index == 0) return "start";
        if (mode == RouteMode.NeutronHighway) return h.Jumps == 1 ? "1 jump" : $"{h.Jumps} jumps";
        if (mode is RouteMode.RoadToRiches or RouteMode.Exobiology or RouteMode.Tourist) return RouteCardStrings.Jumps(h.Jumps);
        return $"{h.DistanceJumpedLy:N0} ly";
    }

    /// <summary>Per-hop fuel line: tritium for a carrier, ship fuel for a no-boost run, nothing for neutron.</summary>
    private static string FuelText(RouteHop h, RouteMode mode)
    {
        if (h.FuelUsed is not { } used || used <= 0) return "";
        var tank = h.FuelInTank is { } t ? $" · {t:N0} t in tank" : "";
        var unit = mode == RouteMode.FleetCarrier ? "t tritium" : "t fuel";
        var restock = h.MustRestock ? (h.HasIcyRing ? " · restock (icy ring)" : " · restock needed") : "";
        return $"−{used:N0} {unit}{tank}{restock}";
    }

    private static string Summarise(RoutePlan plan) => plan.Mode switch
    {
        RouteMode.FleetCarrier =>
            $"{plan.WaypointCount} hops"
            + (plan.TotalFuelUsed is { } tri ? $" · {tri:N0} t tritium" : "")
            + $" · {RestockCount(plan)} restocks",
        RouteMode.NoBoost =>
            $"{plan.WaypointCount} jumps"
            + (plan.TotalFuelUsed is { } fuel ? $" · {fuel:N0} t fuel" : ""),
        RouteMode.RoadToRiches or RouteMode.Exobiology =>
            RouteCardStrings.SurveySummary(plan.WaypointCount, plan.BodyCount(), plan.TotalBodyValue(), plan.TotalJumps),
        RouteMode.Tourist => RouteCardStrings.TouristSummary(plan.WaypointCount, plan.TotalJumps),
        _ => $"{plan.WaypointCount} waypoints · {plan.TotalJumps} jumps · {plan.NeutronCount} neutron boosts",
    };

    private static int RestockCount(RoutePlan plan)
    {
        // Skip the origin: a "restock" flag there just means "leave with a full tank", not a mid-route stop.
        var count = 0;
        for (var i = 1; i < plan.Hops.Count; i++) if (plan.Hops[i].MustRestock) count++;
        return count;
    }

    /// <summary>Rough unladen jump range for the mode hint (full tank, no cargo, incl. Guardian bonus).</summary>
    // The game's own figure when the Loadout carried one (it includes a Guardian booster); the drive model otherwise.
    private static double ShipRange(ShipFsdProfile f) => f.MaxJumpRange > 0
        ? f.MaxJumpRange
        : f.JumpRangeAt(f.BaseMass + Math.Min(f.MaxFuelPerJump, f.TankSize)) + f.RangeBoost;

    [RelayCommand]
    private async Task CopyNextSystem()
    {
        if (RouteHops.Count == 0) return;
        var system = RouteHops[Math.Clamp(RouteStepIndex, 0, RouteHops.Count - 1)].System;
        await CopyToClipboardAsync(system);
        RouteStatus = $"Copied “{system}” — paste into the galaxy map.";
    }

    [RelayCommand]
    private void NextHop()
    {
        if (RouteStepIndex < RouteHops.Count - 1) SetRouteStep(RouteStepIndex + 1);
    }

    [RelayCommand]
    private void PrevHop()
    {
        if (RouteStepIndex > 0) SetRouteStep(RouteStepIndex - 1);
    }

    /// <summary>Move the "next system" pointer, flipping the highlighted row so the list tracks progress.</summary>
    private void SetRouteStep(int index)
    {
        index = Math.Clamp(index, 0, Math.Max(0, RouteHops.Count - 1));
        for (var i = 0; i < RouteHops.Count; i++)
            RouteHops[i].IsCurrent = i == index;
        RouteStepIndex = index;
        RouteNextSystem = RouteHops.Count > 0 ? RouteHops[index].System : "—";
        PersistRoute();   // keeps the saved step position current as the commander works through the route
    }

    private static bool TryParseRange(string text, out double range) =>
        double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out range) && range > 0 && double.IsFinite(range);
}

/// <summary>
/// One row on the route card: a waypoint with its jump cost, whether it is a neutron boost star, how far
/// along the route it leaves the commander, and (for no-boost / carrier plots) the fuel it burns.
/// <see cref="IsCurrent"/> marks the "next" hop the stepper is pointing at so the list can highlight
/// travel progress.
/// </summary>
public sealed partial class RouteHopLine : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    public int Number { get; }
    public string System { get; }
    public string Jumps { get; }
    public bool IsNeutron { get; }
    public string Remaining { get; }
    public string Fuel { get; }
    public bool ShowFuel => Fuel.Length > 0;
    public bool MustRestock { get; }

    [ObservableProperty] private bool _isCurrent;

    /// <summary>The discovery mark for an upcoming hop ("undiscovered", "partly known"…); empty otherwise.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasDiscovery))] private string _discovery = "";
    [ObservableProperty] private string _discoveryTip = "";
    [ObservableProperty] private bool _isUndiscovered;

    public bool HasDiscovery => Discovery.Length > 0;

    /// <summary>The bodies a Road to Riches / exobiology stop is for; empty for the other modes.</summary>
    public IReadOnlyList<RouteBodyLine> Bodies { get; init; } = Array.Empty<RouteBodyLine>();
    public bool HasBodies => Bodies.Count > 0;

    /// <summary>What the stop's bodies pay, e.g. "12.4M cr"; empty when it has none.</summary>
    public string Value { get; init; } = "";
    public bool HasValue => Value.Length > 0;

    public RouteHopLine(int number, string system, string jumps, bool isNeutron, string remaining, string fuel = "", bool mustRestock = false)
    {
        Number = number;
        System = system;
        Jumps = jumps;
        IsNeutron = isNeutron;
        Remaining = remaining;
        Fuel = fuel;
        MustRestock = mustRestock;
    }
}

/// <summary>One upcoming system on the in-game route with its discovery mark.</summary>
/// <param name="IsUndiscovered">Nobody has reported it, so the mark is drawn in the first-discovery amber.</param>
public sealed record RouteLookaheadLine(string System, string Mark, string Tip, bool IsUndiscovered);
