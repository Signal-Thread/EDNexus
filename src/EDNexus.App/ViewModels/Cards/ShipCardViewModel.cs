using System.Collections.ObjectModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDNexus.Core.Ship;
using EDNexus.Core.State;
using Strings = EDNexus.App.Resources.ShipCardStrings;

namespace EDNexus.App.ViewModels;

/// <summary>The active ship, its fuel, jump and power figures, and build export for it and the rest of the fleet.</summary>
public sealed partial class ShipCardViewModel : CardViewModel
{
    public ShipCardViewModel(DashboardContext context) : base(context, "ship", "SHIP", 452) { }

    private string? _shipType;   // null until a ship is seen; for the collapsed summary
    [ObservableProperty] private string _ship = "—";
    [ObservableProperty] private string _fuel = "—";
    [ObservableProperty] private double? _fuelFraction;
    [ObservableProperty] private string _fuelPercent = "—";
    [ObservableProperty] private bool _isFuelLow;
    [ObservableProperty] private string? _ammoNote;   // null when there is no warning
    [ObservableProperty] private string? _exportStatus;

    // Fleet: every ship the commander owns, from the engine's FleetLoadoutCache.
    [ObservableProperty] private bool _isFleetExpanded;
    [ObservableProperty] private bool _hasFleet;
    [ObservableProperty] private string _fleetHeader = Strings.FleetHeader(0, 0);
    [ObservableProperty] private string? _fleetStatus;
    private FleetLoadoutCache? _fleetSource;
    private int _fleetVersion;

    /// <summary>One row per ship: the one in use first, then the exportable ones, most recently flown first.</summary>
    public ObservableCollection<FleetShipRowViewModel> FleetShips { get; } = new();

    // Planning figures. Each is "—" until the Loadout that supplies it has been seen.
    [ObservableProperty] private string _jumpRangeNow = "—";
    [ObservableProperty] private string _jumpRangeDetail = "";
    [ObservableProperty] private string _jumpsPerTank = "—";
    [ObservableProperty] private string _mass = "—";
    [ObservableProperty] private string _cargo = "—";
    [ObservableProperty] private string _powerRetracted = "—";
    [ObservableProperty] private string _powerDeployed = "—";
    [ObservableProperty] private string _powerNote = "";
    [ObservableProperty] private double? _powerFraction;
    [ObservableProperty] private bool _isPowerOverloaded;
    [ObservableProperty] private string _powerPercent = "—";
    [ObservableProperty] private bool _hasPowerNote;
    [ObservableProperty] private string _powerHeading = "Power";

    /// <inheritdoc />
    protected override string BuildCollapsedSummary()
        => _shipType is null
            ? "No ship seen yet"
            : JoinSummary(_shipType, FuelFraction is { } fuel ? $"fuel {fuel * 100:0}%" : null, Cargo == "—" ? null : $"hold {Cargo}");

    public override void Update(CommanderState s)
    {
        Ship = FormatShip(s);
        _shipType = string.IsNullOrEmpty(s.Ship) ? null : ShipCatalog.DisplayName(s.Ship) ?? s.Ship;
        var tons = s.HasFuelReading ? $"{s.FuelMain:0.0}" : "—";
        Fuel = s.FuelCapacity > 0 ? $"{tons} / {s.FuelCapacity:0.0} t" : s.HasFuelReading ? $"{tons} t" : tons;
        FuelFraction = s.FuelFraction;
        FuelPercent = FuelFraction is { } fuel ? $"{fuel * 100:0}%" : "—";
        IsFuelLow = FuelFraction <= DashboardAlerts.FuelLow;
        AmmoNote = Context.Host.Ammo.Warning is { } ammo ? EDNexus.App.Resources.AlertStrings.AmmoLine(ammo) : null;
        UpdateJump(s);
        UpdatePower(s);
        UpdateFleet();
    }

    private void UpdateJump(CommanderState s)
    {
        if (s.Fsd is not { BaseMass: > 0 } fsd)
        {
            JumpRangeNow = Mass = Cargo = JumpsPerTank = "—";
            JumpRangeDetail = "";
            return;
        }

        var now = fsd.JumpRangeWith(s.FuelMain, s.CargoTons);
        JumpRangeNow = $"{now:0.0} ly";
        // The journal's own figure is the best case (tank full, hold empty) and includes any Guardian
        // booster; the figures we derive don't, hence the note when one is fitted.
        var best = fsd.MaxJumpRange > 0 ? fsd.MaxJumpRange : fsd.JumpRangeWith(fsd.TankSize, 0);
        var full = fsd.JumpRangeWith(fsd.TankSize, fsd.CargoCapacity);
        JumpRangeDetail = $"best {best:0.0} ly (empty hold) · {full:0.0} ly with a full hold"
            + (fsd.RangeBoost > 0 ? " · excludes Guardian booster" : "");
        JumpsPerTank = $"{fsd.FullRangeJumps(s.FuelMain):0.#} full-range jumps ({fsd.MaxFuelPerJump:0.0} t each)";
        Mass = $"{fsd.MassWith(s.FuelMain, s.CargoTons):#,0.0} t";
        Cargo = fsd.CargoCapacity > 0 ? $"{s.CargoTons:0} / {fsd.CargoCapacity:0} t" : $"{s.CargoTons:0} t";
    }

    private void UpdatePower(CommanderState s)
    {
        PowerHeading = s.HardpointsDeployed ? "Power · hardpoints deployed" : "Power · hardpoints retracted";
        if (s.Power is not { Capacity: > 0 } power)
        {
            PowerRetracted = PowerDeployed = "—";
            PowerNote = "";
            PowerPercent = "—";
            PowerFraction = null;
            IsPowerOverloaded = false;
            HasPowerNote = false;
            return;
        }

        PowerRetracted = FormatPower(power.RetractedDraw, power.Capacity);
        PowerDeployed = FormatPower(power.DeployedDraw, power.Capacity);
        var draw = power.Draw(s.HardpointsDeployed);
        PowerFraction = Math.Clamp(draw / power.Capacity, 0, 1);
        IsPowerOverloaded = draw > power.Capacity;
        PowerPercent = $"{draw / power.Capacity * 100:0}%";
        var overloaded = power.DeployedDraw > power.Capacity;
        PowerNote = overloaded
            ? "Deploying hardpoints overloads the power plant."
            : power.UnknownModules > 0 ? $"{power.UnknownModules} module(s) not in the power table; draw may be higher." : "";
        HasPowerNote = PowerNote.Length > 0;
    }

    private static string FormatPower(double draw, double capacity)
        => $"{draw:0.0} / {capacity:0.0} MW ({draw / capacity:P0})";

    // ---- build export: the current ship ----

    /// <summary>Open the current build in Coriolis, so it can be inspected or shared as a link.</summary>
    [RelayCommand]
    private void OpenCoriolisBuild()
        => ExportStatus = OpenIn(CoriolisShareLink.Build(Context.Host.State.LastLoadoutJson), Strings.OpenedInCoriolis, CurrentShipLabel());

    /// <summary>Open the current build in EDSY, which models engineering and experimentals in full.</summary>
    [RelayCommand]
    private void OpenEdsyBuild()
        => ExportStatus = OpenIn(EdsyShareLink.Build(Context.Host.State.LastLoadoutJson), Strings.OpenedInEdsy, CurrentShipLabel());

    /// <summary>Copy the current build's Coriolis link, for pasting elsewhere.</summary>
    [RelayCommand]
    private async Task CopyCoriolisLink()
    {
        var url = CoriolisShareLink.Build(Context.Host.State.LastLoadoutJson);
        if (url is null)
        {
            ExportStatus = Strings.NoLoadoutYet;
            return;
        }

        await CopyToClipboardAsync(url);
        ExportStatus = Strings.CoriolisLinkCopied(CurrentShipLabel());
    }

    /// <summary>
    /// Copy the current ship's <c>Loadout</c> event exactly as the journal wrote it: Inara's ship import
    /// and other planners take it as is, and it needs no network.
    /// </summary>
    [RelayCommand]
    private async Task CopyLoadoutJson()
    {
        if (Context.Host.State.LastLoadoutJson is not { Length: > 0 } json)
        {
            ExportStatus = Strings.NoLoadoutYet;
            return;
        }

        await CopyToClipboardAsync(json);
        ExportStatus = Strings.LoadoutJsonCopied(CurrentShipLabel());
    }

    private string CurrentShipLabel()
    {
        var s = Context.Host.State;
        return !string.IsNullOrEmpty(s.ShipName) ? s.ShipName : ShipCatalog.DisplayName(s.Ship) ?? "";
    }

    private static string OpenIn(string? url, Func<string, string> opened, string label)
    {
        if (url is null) return Strings.NoLoadoutYet;
        return SystemShell.Open(url, "the ship builder") ? opened(label) : "";
    }

    // ---- build export: every ship in the fleet ----

    /// <summary>Open a stored ship's last-seen build in Coriolis.</summary>
    [RelayCommand]
    private void OpenFleetCoriolis(FleetShipRowViewModel? row)
    {
        if (row is null) return;
        FleetStatus = OpenIn(CoriolisShareLink.Build(row.LoadoutJson), Strings.OpenedInCoriolis, row.Title);
    }

    /// <summary>Open a stored ship's last-seen build in EDSY.</summary>
    [RelayCommand]
    private void OpenFleetEdsy(FleetShipRowViewModel? row)
    {
        if (row is null) return;
        FleetStatus = OpenIn(EdsyShareLink.Build(row.LoadoutJson), Strings.OpenedInEdsy, row.Title);
    }

    /// <summary>Copy a stored ship's last-seen <c>Loadout</c>, verbatim.</summary>
    [RelayCommand]
    private async Task CopyFleetJson(FleetShipRowViewModel? row)
    {
        if (row?.LoadoutJson is not { } json) return;
        await CopyToClipboardAsync(json);
        FleetStatus = Strings.LoadoutJsonCopied(row.Title);
    }

    [RelayCommand]
    private void ToggleFleet() => IsFleetExpanded = !IsFleetExpanded;

    partial void OnIsFleetExpandedChanged(bool value) => OnPropertyChanged(nameof(FleetGlyph));

    /// <summary>Chevron for the fleet section's toggle.</summary>
    public string FleetGlyph => IsFleetExpanded ? "▾" : "▸";

    /// <summary>Rebuild the fleet rows only when the cache (or the engine behind it) has changed.</summary>
    private void UpdateFleet()
    {
        var cache = Context.Host.Fleet;
        if (ReferenceEquals(cache, _fleetSource) && cache.Version == _fleetVersion) return;
        _fleetSource = cache;
        _fleetVersion = cache.Version;

        var ships = cache.Snapshot();
        FleetShips.Clear();
        foreach (var ship in ships) FleetShips.Add(new FleetShipRowViewModel(ship) { Owner = this });
        FleetHeader = Strings.FleetHeader(ships.Count, ships.Count(s => s.HasLoadout));
        HasFleet = ships.Count > 0;
    }

    public override void Reset()
    {
        _fleetSource = null;
        FleetShips.Clear();
        FleetStatus = null;
        ExportStatus = null;
    }

    private static string FormatShip(CommanderState s)
    {
        if (string.IsNullOrEmpty(s.Ship)) return "—";
        var ship = ShipCatalog.DisplayName(s.Ship);
        var label = string.IsNullOrEmpty(s.ShipName) ? ship : $"{ship} · {s.ShipName}";
        return string.IsNullOrEmpty(s.ShipIdent) ? label : $"{label}  [{s.ShipIdent}]";
    }
}

/// <summary>One ship in the Ship card's fleet list. Immutable: the list is rebuilt when the fleet changes.</summary>
public sealed class FleetShipRowViewModel
{
    public FleetShipRowViewModel(FleetShip ship)
    {
        ShipId = ship.ShipId;
        LoadoutJson = ship.LoadoutJson;
        HasLoadout = ship.HasLoadout;
        var type = ship.ShipTypeName ?? Strings.ShipFallbackName(ship.ShipId);
        Title = ship.Name ?? type;
        Detail = string.Join("  ·  ", new[] { ship.Name is null ? null : type, ship.Ident }.Where(x => !string.IsNullOrEmpty(x)));
        HasDetail = Detail.Length > 0;
        Location = ship.IsCurrent ? Strings.FleetCurrentShip
            : ship.InTransit ? Strings.FleetInTransit
            : ship.StationName is { } station
                ? ship.TransferArrives is { } arrives && arrives > DateTimeOffset.UtcNow
                    ? Strings.FleetArriving(station, ship.StarSystem, arrives)
                    : Strings.FleetAtStation(station, ship.StarSystem)
            : ship.StarSystem ?? Strings.FleetLocationUnknown;
        IsCurrent = ship.IsCurrent;
        LoadoutSeen = ship.LoadoutSeen is { } seen ? Strings.FleetLoadoutSeen(seen) : Strings.FleetFlyOnce;
    }

    /// <summary>
    /// The card that owns this row, for the row's export menu. A flyout opens in its own popup, outside
    /// the card's visual tree, so its items can't reach the card with <c>$parent</c>; they bind through this.
    /// </summary>
    public ShipCardViewModel? Owner { get; init; }

    /// <summary>The game's ship id.</summary>
    public long ShipId { get; }

    /// <summary>The ship's name, or its type when unnamed.</summary>
    public string Title { get; }

    /// <summary>Type (when the title is the name) and ident.</summary>
    public string Detail { get; }

    /// <summary>True when <see cref="Detail"/> has anything to show.</summary>
    public bool HasDetail { get; }

    /// <summary>Where the ship is, or "Current ship".</summary>
    public string Location { get; }

    /// <summary>True for the ship in use.</summary>
    public bool IsCurrent { get; }

    /// <summary>When its loadout was last seen, or the "fly it once" hint.</summary>
    public string LoadoutSeen { get; }

    /// <summary>True when a loadout is cached, so the export buttons apply.</summary>
    public bool HasLoadout { get; }

    /// <summary>The cached <c>Loadout</c>, verbatim.</summary>
    public string? LoadoutJson { get; }
}
