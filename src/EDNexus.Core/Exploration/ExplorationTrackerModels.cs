namespace EDNexus.Core.Exploration;

/// <summary>
/// Running estimated cartography value: what Universal Cartographics would pay for the scans and maps
/// counted so far, if sold. An estimate from <see cref="CartographyValue"/>, not a sale.
/// </summary>
/// <param name="BodiesScanned">Stars and planets scanned (each counted once). Belts, rings and nav-beacon data are left out.</param>
/// <param name="ScanValue">What those scans pay, first-discovery multiplier included.</param>
/// <param name="BodiesMapped">Planets surface-mapped (DSS) whose scan was seen, each once.</param>
/// <param name="MappingValue">What mapping adds on top of the scan value of those planets (efficiency and first-mapped bonuses included).</param>
/// <param name="FirstDiscoveries">Scanned bodies the journal said nobody had discovered (<c>WasDiscovered: false</c>).</param>
/// <param name="FirstMapped">Mapped planets the journal said nobody had mapped (<c>WasMapped: false</c>).</param>
/// <param name="EfficientMaps">Maps that used no more probes than the efficiency target.</param>
public sealed record CartographyTally(
    int BodiesScanned,
    long ScanValue,
    int BodiesMapped,
    long MappingValue,
    int FirstDiscoveries,
    int FirstMapped,
    int EfficientMaps)
{
    /// <summary>Nothing counted.</summary>
    public static readonly CartographyTally Empty = new(0, 0, 0, 0, 0, 0, 0);

    /// <summary>Scan and mapping value together.</summary>
    public long Total => ScanValue + MappingValue;

    /// <summary>True when nothing has been scanned or mapped.</summary>
    public bool IsEmpty => BodiesScanned == 0 && BodiesMapped == 0;
}

/// <summary>Travel this session, from the commander's own hyperspace jumps.</summary>
/// <param name="Jumps">FSD jumps (<c>FSDJump</c>). Carrier jumps are not the commander's jumps and are not counted.</param>
/// <param name="DistanceLy">Sum of <c>JumpDist</c> over those jumps, in light years.</param>
/// <param name="SystemsVisited">Distinct systems arrived in by FSD or carrier jump.</param>
/// <param name="LongestJumpLy">The longest single jump, in light years; 0 before any.</param>
public sealed record TravelTally(int Jumps, double DistanceLy, int SystemsVisited, double LongestJumpLy)
{
    /// <summary>No travel yet.</summary>
    public static readonly TravelTally Empty = new(0, 0, 0, 0);

    /// <summary>True before the first jump.</summary>
    public bool IsEmpty => Jumps == 0 && SystemsVisited == 0;
}

/// <summary>One signal type reported on a body, by its localised name where the journal gives one.</summary>
public sealed record BodySignal(string Type, int Count);

/// <summary>
/// The facts about one body from its latest <c>Scan</c>, plus what later events added (signals,
/// mapping). Any field the journal left out is null rather than guessed.
/// </summary>
/// <param name="Class">Planet class ("High metal content body") or star class ("K", "DA").</param>
/// <param name="StarSubclass">Star subclass digit (0-9); null for planets or when not reported.</param>
/// <param name="Luminosity">Star luminosity class, e.g. "Va"; null for planets or when not reported.</param>
/// <param name="Mass">Earth masses for planets, solar masses for stars.</param>
/// <param name="GravityG">Surface gravity in g (the journal reports m/s²).</param>
/// <param name="PressureAtm">Surface pressure in atmospheres (the journal reports pascals).</param>
/// <param name="Atmosphere">The journal's atmosphere description; empty means none.</param>
/// <param name="Volcanism">The journal's volcanism description; empty means none.</param>
/// <param name="Terraformable">Terraformable or being terraformed.</param>
/// <param name="ScanValue">Estimated scan value.</param>
/// <param name="MappedValue">Estimated value once mapped, scan included (equal to <paramref name="ScanValue"/> for stars).</param>
public sealed record BodyDetails(
    long SystemAddress,
    int BodyId,
    string Name,
    bool IsStar,
    string Class,
    int? StarSubclass,
    string? Luminosity,
    double? DistanceLs,
    double? Mass,
    double? RadiusKm,
    double? GravityG,
    double? TemperatureK,
    double? PressureAtm,
    string? Atmosphere,
    string? Volcanism,
    bool? Landable,
    bool Terraformable,
    bool? WasDiscovered,
    bool? WasMapped,
    bool? WasFootfalled,
    IReadOnlyList<BodySignal> Signals,
    bool MappedByMe,
    long ScanValue,
    long MappedValue);

/// <summary>The system the commander is in, as the exploration tracker sees it.</summary>
/// <param name="BodyCount">Bodies in the system, from the FSS honk or <c>FSSAllBodiesFound</c>; null until either reports it.</param>
/// <param name="AllBodiesFound">The FSS reported every body found (<c>FSSAllBodiesFound</c>).</param>
/// <param name="Cartography">Estimated value of what was scanned and mapped here.</param>
public sealed record ExplorationSystem(
    long SystemAddress,
    string Name,
    int? BodyCount,
    bool AllBodiesFound,
    CartographyTally Cartography);

/// <summary>Everything the exploration tracker knows, frozen at the moment it was taken.</summary>
/// <param name="SessionStartedAt">When the current play session began, or null before the first <c>LoadGame</c>.</param>
/// <param name="Session">Estimated value scanned and mapped this session, across systems.</param>
/// <param name="Travel">Jumps, distance and systems this session.</param>
/// <param name="System">The current system, or null before the journal names one.</param>
/// <param name="FocusBody">The body last scanned, mapped or approached in the current system, or null.</param>
/// <param name="SystemsFullyScanned">Systems this session where the FSS found every body.</param>
public sealed record ExplorationSnapshot(
    DateTimeOffset? SessionStartedAt,
    CartographyTally Session,
    TravelTally Travel,
    ExplorationSystem? System,
    BodyDetails? FocusBody,
    int SystemsFullyScanned)
{
    /// <summary>The empty snapshot, before any journal event.</summary>
    public static readonly ExplorationSnapshot Empty = new(null, CartographyTally.Empty, TravelTally.Empty, null, null, 0);

    /// <summary>True when there is nothing to show at all.</summary>
    public bool IsEmpty => Session.IsEmpty && Travel.IsEmpty && System is null && FocusBody is null;
}
