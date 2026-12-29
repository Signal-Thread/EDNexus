using System.Collections.Concurrent;

namespace EDNexus.Core.State;

/// <summary>
/// The single live picture of the commander that every feature module reads from.
/// Scalar properties raise <see cref="ObservableObject.PropertyChanged"/>; the collections
/// raise their own change events since dictionaries don't notify on their own.
/// </summary>
public sealed class CommanderState : ObservableObject
{
    private CommanderEpoch _epoch = CommanderEpoch.Unidentified;
    /// <summary>
    /// Which commander this state is about. Compare <see cref="CommanderEpoch.Number"/> to tell whether
    /// something captured earlier still belongs to the current commander.
    /// </summary>
    /// <remarks>
    /// On a switch <see cref="StateTracker"/> clears every commander's field (<see cref="Name"/> included)
    /// first, then sets this, then the new name. So a reader on another thread that finds the same epoch
    /// before and after reading several fields has not mixed one commander's name with another's data.
    /// The switch is made in the bus's any-event phase: every handler subscribed by event name already sees
    /// the new epoch while handling the new commander's first event.
    /// </remarks>
    public CommanderEpoch Epoch
    {
        get => Volatile.Read(ref _epoch);
        internal set
        {
            if (_epoch == value) return;
            Volatile.Write(ref _epoch, value);
            Interlocked.MemoryBarrier();   // the new name, written next, must not become visible before this
            Raise();
        }
    }

    /// <summary>
    /// Builds something from several fields that all belong to one commander: built again if the commander
    /// switched meanwhile. For readers on other threads than the journal's.
    /// </summary>
    internal T ReadOneCommander<T>(Func<T> build)
    {
        while (true)
        {
            var before = Epoch.Number;
            var built = build();
            Interlocked.MemoryBarrier();   // the fields were read before the epoch is looked at again
            if (Epoch.Number == before) return built;
        }
    }

    private volatile bool _isWarm = true;
    /// <summary>
    /// False from a switch to a different commander until the journal has said where they are (or that it
    /// will not: the game closed, or CQC). What is published to other people waits for it, so nobody sees a
    /// half-filled picture. True before the first commander and across a relog of the same one.
    /// </summary>
    public bool IsWarm
    {
        get => _isWarm;
        internal set
        {
            if (_isWarm == value) return;
            _isWarm = value;
            Raise();
        }
    }

    private string? _name;
    public string? Name { get => Volatile.Read(ref _name); set => Set(ref _name, value); }

    private long _balance;
    public long Balance { get => _balance; set => Set(ref _balance, value); }

    private string? _ship;
    public string? Ship { get => _ship; set => Set(ref _ship, value); }

    private string? _shipName;
    public string? ShipName { get => _shipName; set => Set(ref _shipName, value); }

    private string? _shipIdent;
    public string? ShipIdent { get => _shipIdent; set => Set(ref _shipIdent, value); }

    private string? _starSystem;
    public string? StarSystem { get => _starSystem; set => Set(ref _starSystem, value); }

    private string? _body;
    public string? Body { get => _body; set => Set(ref _body, value); }

    private long? _bodyId;
    /// <summary>The journal <c>BodyID</c> of <see cref="Body"/> when an event supplied one, else null.</summary>
    public long? BodyId { get => _bodyId; set => Set(ref _bodyId, value); }

    private Surface.SurfacePosition? _position;
    /// <summary>
    /// Latitude/longitude/heading/altitude on a planet, from <c>Status.json</c>. Non-null only while the
    /// game reports a position (the <c>HasLatLong</c> flag: on or near a body). It follows that flag
    /// and nothing else: it drops with the first <c>Status.json</c> that no longer sets it (takeoff, launch,
    /// supercruise) and is also cleared on a jump. Status.json is replayed at startup, so it can be
    /// non-null at launch from the previous session's last file. The record is immutable and replaced wholesale on each update.
    /// </summary>
    public Surface.SurfacePosition? Position { get => _position; set => Set(ref _position, value); }

    private bool _docked;
    public bool Docked { get => _docked; set => Set(ref _docked, value); }

    private FlightMode _flight;
    /// <summary>
    /// What the commander is doing right now (docked, landed, in supercruise, …), from the game's
    /// <c>Status.json</c>. <see cref="FlightMode.Unknown"/> until the first one is read.
    /// </summary>
    public FlightMode Flight { get => _flight; set => Set(ref _flight, value); }

    private string? _jumpDestination;
    /// <summary>
    /// The system a hyperspace jump in progress is heading to, from <c>StartJump</c>. Null when not
    /// jumping; cleared on arrival.
    /// </summary>
    public string? JumpDestination { get => _jumpDestination; set => Set(ref _jumpDestination, value); }

    private string? _stationName;
    /// <summary>
    /// The docked station exactly as the journal names it. For a fleet carrier that is the callsign,
    /// not the carrier's name — read <see cref="StationDisplayName"/> when showing it to a commander.
    /// </summary>
    public string? StationName
    {
        get => _stationName;
        set { if (Set(ref _stationName, value)) Raise(nameof(StationDisplayName)); }
    }

    private string? _stationType;
    /// <summary>The docked station's kind, from <c>Docked</c>/<c>Location</c> (e.g. "Coriolis", "FleetCarrier"). Null when not docked.</summary>
    public string? StationType { get => _stationType; set => Set(ref _stationType, value); }

    private long? _marketId;
    /// <summary>
    /// The docked station's market id, from <c>Docked</c>/<c>Location</c>/<c>CarrierJump</c>. Null when not
    /// docked. <c>CargoTransfer</c> does not say which carrier it moved cargo on; this is how it is told.
    /// </summary>
    public long? MarketId { get => _marketId; set => Set(ref _marketId, value); }

    private long? _carrierId;
    /// <summary>
    /// The commander's own fleet carrier's id, from <c>CarrierStats</c>. It is the same number as the
    /// carrier's <see cref="MarketId"/> when docked there, so docked-at-my-carrier is
    /// <c>MarketId == CarrierId</c>. A squadron carrier is not recorded. Null until one is seen.
    /// </summary>
    public long? CarrierId { get => _carrierId; set => Set(ref _carrierId, value); }

    private string? _carrierName;
    /// <summary>The name the commander gave their own fleet carrier, from <c>CarrierStats</c>. Null until one is seen.</summary>
    public string? CarrierName
    {
        get => _carrierName;
        set { if (Set(ref _carrierName, value)) Raise(nameof(StationDisplayName)); }
    }

    private string? _carrierCallsign;
    /// <summary>The commander's own fleet carrier callsign (e.g. "K7Q-B3L"), from <c>CarrierStats</c>. Null until one is seen.</summary>
    public string? CarrierCallsign
    {
        get => _carrierCallsign;
        set { if (Set(ref _carrierCallsign, value)) Raise(nameof(StationDisplayName)); }
    }

    /// <summary>
    /// The docked station as a commander would name it: their own carrier's name in place of its
    /// callsign, and <see cref="StationName"/> unchanged for everywhere else.
    /// </summary>
    public string? StationDisplayName => StationDisplay.Resolve(StationName, CarrierName, CarrierCallsign);

    private double _fuelMain;
    public double FuelMain { get => _fuelMain; set => Set(ref _fuelMain, value); }

    private double _fuelCapacity;
    public double FuelCapacity { get => _fuelCapacity; set => Set(ref _fuelCapacity, value); }

    private bool _hasFuelReading;
    /// <summary>
    /// Whether <see cref="FuelMain"/> is a reading rather than its initial 0: false until the game reports the ship's
    /// tank, and again once it stops reporting a ship (the main menu, or the game closing).
    /// </summary>
    public bool HasFuelReading { get => _hasFuelReading; set => Set(ref _hasFuelReading, value); }

    /// <summary>How full the main tank is (0 to 1), or null while the reading or the tank's size is not known.</summary>
    public double? FuelFraction => HasFuelReading && FuelCapacity > 0 ? Math.Clamp(FuelMain / FuelCapacity, 0, 1) : null;

    private double _cargoTons;
    public double CargoTons { get => _cargoTons; set => Set(ref _cargoTons, value); }

    private bool _hardpointsDeployed;
    /// <summary>Whether hardpoints are deployed, from the <c>Status.json</c> flags. Weapons only draw power while this is set.</summary>
    public bool HardpointsDeployed { get => _hardpointsDeployed; set => Set(ref _hardpointsDeployed, value); }

    private bool _isOverheating;
    /// <summary>Whether the ship is over 100% heat, from the <c>Status.json</c> flags.</summary>
    public bool IsOverheating { get => _isOverheating; set => Set(ref _isOverheating, value); }

    private bool _isBeingInterdicted;
    /// <summary>Whether the ship is being interdicted, from the <c>Status.json</c> flags.</summary>
    public bool IsBeingInterdicted { get => _isBeingInterdicted; set => Set(ref _isBeingInterdicted, value); }

    private Ship.ShipPowerProfile? _power;
    /// <summary>The current ship's power plant output and module draw, derived from the last <c>Loadout</c>. Null until one is seen.</summary>
    public Ship.ShipPowerProfile? Power { get => _power; set => Set(ref _power, value); }

    private double _carrierFuel;
    /// <summary>Tritium in the current fleet carrier's fuel reserve (t), from <c>CarrierStats</c>. 0 when unknown.</summary>
    public double CarrierFuel { get => _carrierFuel; set => Set(ref _carrierFuel, value); }

    private double _carrierJumpRange;
    /// <summary>The fleet carrier's current jump range (ly) at its present load, from <c>CarrierStats</c>. 0 when unknown.</summary>
    public double CarrierJumpRange { get => _carrierJumpRange; set => Set(ref _carrierJumpRange, value); }

    private double _carrierUsedCapacity;
    /// <summary>
    /// Tonnage of the carrier's capacity already used by crew, services and cargo (<c>SpaceUsage.TotalCapacity
    /// - SpaceUsage.FreeSpace</c>), from <c>CarrierStats</c>. 0 when unknown. Drives the fleet-carrier route
    /// plot's fuel model — less free space means less room to carry tritium reserves for restocking.
    /// </summary>
    public double CarrierUsedCapacity { get => _carrierUsedCapacity; set => Set(ref _carrierUsedCapacity, value); }

    private string? _carrierPendingSystem;
    /// <summary>
    /// The system a fleet-carrier jump is scheduled to, from a <c>CarrierJumpRequest</c> that hasn't yet
    /// completed or been cancelled. Non-null means the carrier is booked to move but the journal has not
    /// logged the arrival — which is why the live location can lag behind where the commander expects to be.
    /// </summary>
    public string? CarrierPendingSystem { get => _carrierPendingSystem; set => Set(ref _carrierPendingSystem, value); }

    private DateTimeOffset? _carrierPendingDeparture;
    /// <summary>When the pending carrier jump is scheduled to depart, from <c>CarrierJumpRequest</c>. Null when none is pending.</summary>
    public DateTimeOffset? CarrierPendingDeparture { get => _carrierPendingDeparture; set => Set(ref _carrierPendingDeparture, value); }

    private DateTimeOffset? _carrierLastJumpTime;
    /// <summary>
    /// When the commander's carrier last completed a scheduled jump: the request's departure time, which
    /// is when the game logs <c>CarrierLocation</c> in the new system. The post-jump cooldown runs from
    /// here. Null until a jump has been seen completing.
    /// </summary>
    public DateTimeOffset? CarrierLastJumpTime { get => _carrierLastJumpTime; set => Set(ref _carrierLastJumpTime, value); }

    private string? _carrierSystem;
    /// <summary>
    /// The system the commander's own fleet carrier is in, from <c>CarrierLocation</c> (logged at login and
    /// when a booked jump departs) or a docked <c>CarrierJump</c> aboard it. Null until one is seen.
    /// </summary>
    public string? CarrierSystem { get => _carrierSystem; set => Set(ref _carrierSystem, value); }

    private Ship.ShipFsdProfile? _fsd;
    /// <summary>The current ship's Frame Shift Drive, derived from the last <c>Loadout</c>. Null until one is seen. Drives no-boost route plots.</summary>
    public Ship.ShipFsdProfile? Fsd { get => _fsd; set => Set(ref _fsd, value); }

    private double _fsdInjectionMultiplier = 1;
    /// <summary>Range multiplier an FSD Injection has granted the next jump (1 = none). Cleared by the next <c>FSDJump</c>.</summary>
    public double FsdInjectionMultiplier { get => _fsdInjectionMultiplier; set => Set(ref _fsdInjectionMultiplier, value); }

    private string? _lastLoadoutJson;
    /// <summary>
    /// The raw text of the last <c>Loadout</c> event, kept verbatim (not just the fields we parse) so it
    /// can be handed to <see cref="Ship.CoriolisShareLink"/> for a "share my build" link. Null until one
    /// is seen this session.
    /// </summary>
    public string? LastLoadoutJson { get => _lastLoadoutJson; set => Set(ref _lastLoadoutJson, value); }

    private string? _powerplayPower;
    /// <summary>
    /// The power the commander is pledged to, from <c>Powerplay</c>/<c>PowerplayJoin</c>/<c>PowerplayDefect</c>.
    /// Null when not pledged (or not yet known).
    /// </summary>
    public string? PowerplayPower { get => _powerplayPower; set => Set(ref _powerplayPower, value); }

    private int? _powerplayRank;
    /// <summary>Powerplay rank with <see cref="PowerplayPower"/>, from <c>Powerplay</c>/<c>PowerplayRank</c>. Null when unknown.</summary>
    public int? PowerplayRank { get => _powerplayRank; set => Set(ref _powerplayRank, value); }

    private long? _powerplayMerits;
    /// <summary>Total Powerplay merits, from <c>Powerplay</c> and each <c>PowerplayMerits</c>' <c>TotalMerits</c>. Null when unknown.</summary>
    public long? PowerplayMerits { get => _powerplayMerits; set => Set(ref _powerplayMerits, value); }

    private DateTimeOffset? _powerplayPledgedSince;
    /// <summary>
    /// When the current pledge began: the <c>Powerplay</c> event's time minus its <c>TimePledged</c>, or the
    /// time of a <c>PowerplayJoin</c>/<c>PowerplayDefect</c>. Null when unknown.
    /// </summary>
    public DateTimeOffset? PowerplayPledgedSince { get => _powerplayPledgedSince; set => Set(ref _powerplayPledgedSince, value); }

    private Powerplay.SystemPowerplay? _systemPowerplay;
    /// <summary>
    /// The current system's Powerplay state from the last <c>FSDJump</c>/<c>Location</c>/<c>CarrierJump</c>.
    /// Null when the system carries no Powerplay fields. Immutable; replaced wholesale on each arrival.
    /// </summary>
    public Powerplay.SystemPowerplay? SystemPowerplay { get => _systemPowerplay; set => Set(ref _systemPowerplay, value); }

    private DateTimeOffset _lastUpdated;
    public DateTimeOffset LastUpdated { get => _lastUpdated; set => Set(ref _lastUpdated, value); }

    /// <summary>Current cargo hold: commodity name → tons.</summary>
    public ConcurrentDictionary<string, int> Cargo { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The stolen part of <see cref="Cargo"/>: commodity name → stolen tons, holding only commodities with
    /// some stolen. Stolen goods sell only at a black market, so the cargo card marks them. Rebuilt with
    /// <see cref="Cargo"/> on each <c>Cargo</c> event that lists the hold.
    /// </summary>
    public ConcurrentDictionary<string, int> CargoStolen { get; } = new(StringComparer.OrdinalIgnoreCase);

    public MaterialsInventory Materials { get; } = new();

    /// <summary>On-foot (Odyssey) inventory: components, data, goods and consumables in the ship locker/backpack.</summary>
    public OnFootInventory OnFoot { get; } = new();

    private string? _suitName;
    /// <summary>Localised name of the currently equipped suit (e.g. "Dominator Suit"), or null if unknown.</summary>
    public string? SuitName { get => _suitName; set => Set(ref _suitName, value); }

    private string? _suitSymbol;
    /// <summary>Raw journal suit symbol (e.g. "tacticalsuit_class3"), used to resolve the suit + grade.</summary>
    public string? SuitSymbol { get => _suitSymbol; set => Set(ref _suitSymbol, value); }

    private int _suitClass;
    /// <summary>Current suit grade (1-5), parsed from the suit symbol's "_classN" suffix.</summary>
    public int SuitClass { get => _suitClass; set => Set(ref _suitClass, value); }

    public event Action? CargoChanged;
    public event Action? MaterialsChanged;
    public event Action? OnFootChanged;

    public void RaiseCargoChanged() => CargoChanged?.Invoke();
    public void RaiseMaterialsChanged() => MaterialsChanged?.Invoke();
    public void RaiseOnFootChanged() => OnFootChanged?.Invoke();
}

/// <summary>Engineering materials split into the game's three categories.</summary>
public sealed class MaterialsInventory
{
    public ConcurrentDictionary<string, int> Raw { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ConcurrentDictionary<string, int> Manufactured { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ConcurrentDictionary<string, int> Encoded { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int TotalCount => Raw.Values.Sum() + Manufactured.Values.Sum() + Encoded.Values.Sum();
}

/// <summary>On-foot goods split into the game's four ship-locker categories.</summary>
public sealed class OnFootInventory
{
    public ConcurrentDictionary<string, int> Components { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ConcurrentDictionary<string, int> Data { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ConcurrentDictionary<string, int> Items { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ConcurrentDictionary<string, int> Consumables { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Display names (<c>Name_Localised</c>) seen for each raw symbol, for symbols the catalog doesn't know.</summary>
    public ConcurrentDictionary<string, string> Names { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int TotalCount => Components.Values.Sum() + Data.Values.Sum() + Items.Values.Sum() + Consumables.Values.Sum();
}
