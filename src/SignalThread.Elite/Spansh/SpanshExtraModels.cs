namespace SignalThread.Elite.Spansh;

/// <summary>
/// A survey-route request shared by Spansh's Road to Riches and exobiology routers: starting at
/// <see cref="From"/>, hop between systems within <see cref="RadiusLy"/> of the route that have bodies
/// worth at least <see cref="MinValue"/> credits, ending at <see cref="To"/> (or back at the start when
/// <see cref="Loop"/> is set).
/// </summary>
public sealed class SpanshSurveyRouteQuery
{
    /// <summary>The system to start from.</summary>
    public required string From { get; init; }

    /// <summary>Destination; when null or blank the router plots from <see cref="From"/> only (or a loop).</summary>
    public string? To { get; init; }

    /// <summary>The ship's laden jump range, in light years.</summary>
    public required double RangeLy { get; init; }

    /// <summary>How far (ly) the router may stray from the straight path to reach a valuable system.</summary>
    public int RadiusLy { get; init; } = 25;

    /// <summary>Maximum number of systems in the result.</summary>
    public int MaxSystems { get; init; } = 25;

    /// <summary>Ignore bodies further than this from the arrival star (ls).</summary>
    public int MaxDistanceLs { get; init; } = 1_000_000;

    /// <summary>
    /// Ignore bodies worth less than this many credits. Sent as <c>min_value</c> to both routers; whether
    /// the exobiology router honours it is unverified.
    /// </summary>
    public int MinValue { get; init; } = 100_000;

    /// <summary>Return to the start system at the end of the route.</summary>
    public bool Loop { get; init; }

    /// <summary>Skip Thargoid-ravaged systems.</summary>
    public bool AvoidThargoids { get; init; } = true;

    /// <summary>Road to Riches only: value bodies by their mapped (not just scanned) payout. Ignored by the exobiology router.</summary>
    public bool UseMappingValue { get; init; } = true;
}

/// <summary>A biological landmark Spansh predicts on a body, e.g. a genus with its count and estimated payout.</summary>
/// <param name="Type">The kind of landmark, as Spansh reports it.</param>
/// <param name="Subtype">The finer kind.</param>
/// <param name="Count">How many Spansh reports.</param>
/// <param name="Value">The estimated payout, in credits.</param>
public sealed record SpanshLandmark(string Type, string Subtype, int Count, long Value);

/// <summary>
/// A body flagged by a survey router: where it is, what it is worth, and (for the exobiology router)
/// the predicted biological landmarks.
/// </summary>
/// <param name="Name">The body's name.</param>
/// <param name="SubType">Its class, e.g. "Water world".</param>
/// <param name="DistanceToArrivalLs">Distance from the arrival star, in light seconds.</param>
/// <param name="ScanValue">Estimated payout for scanning it, in credits.</param>
/// <param name="MappingValue">Estimated payout for mapping it, in credits.</param>
/// <param name="IsTerraformable">Whether it can be terraformed.</param>
/// <param name="Landmarks">The biological landmarks; empty for Road to Riches.</param>
public sealed record SpanshSurveyBody(
    string Name,
    string SubType,
    double DistanceToArrivalLs,
    long ScanValue,
    long MappingValue,
    bool IsTerraformable,
    IReadOnlyList<SpanshLandmark> Landmarks);

/// <summary>One system on a survey route with the bodies worth visiting there.</summary>
/// <param name="Name">The system's name.</param>
/// <param name="Jumps">Jumps to reach it from the previous stop.</param>
/// <param name="DistanceJumpedLy">Distance from the previous stop, in light years.</param>
/// <param name="Bodies">The bodies worth visiting there.</param>
public sealed record SpanshSurveySystem(
    string Name,
    int Jumps,
    double DistanceJumpedLy,
    IReadOnlyList<SpanshSurveyBody> Bodies);

/// <summary>
/// The parsed result of a Road to Riches / exobiology plot. Never throws: failures surface as
/// <see cref="IsOk"/> false with an <see cref="Error"/>.
/// </summary>
public sealed class SpanshSurveyRouteResult
{
    /// <summary>True when the request reached Spansh and parsed cleanly.</summary>
    public bool IsOk { get; init; }
    /// <summary>Failure detail when <see cref="IsOk"/> is false; null on success.</summary>
    public string? Error { get; init; }

    /// <summary>The ordered systems, first stop first. Empty on failure.</summary>
    public IReadOnlyList<SpanshSurveySystem> Systems { get; init; } = Array.Empty<SpanshSurveySystem>();

    /// <summary>A successful result.</summary>
    public static SpanshSurveyRouteResult Ok(IReadOnlyList<SpanshSurveySystem> systems)
        => new() { IsOk = true, Systems = systems };

    /// <summary>A failed result.</summary>
    public static SpanshSurveyRouteResult Failure(string message)
        => new() { IsOk = false, Error = message };
}

/// <summary>
/// A tourist-router request: visit every system in <see cref="Systems"/>, starting from
/// <see cref="From"/>, in a sensible order.
/// </summary>
public sealed class SpanshTouristRouteQuery
{
    /// <summary>The system to start from.</summary>
    public required string From { get; init; }
    /// <summary>Target systems; sent comma-joined, so names containing a comma are not representable. Must be non-empty.</summary>
    public required IReadOnlyList<string> Systems { get; init; }
    /// <summary>The ship's laden jump range, in light years.</summary>
    public required double RangeLy { get; init; }
}

/// <summary>Well-known Spansh body sub-type names for <see cref="SpanshBodyQuery.SubTypes"/>.</summary>
public static class SpanshBodyTypes
{
    /// <summary>Earth-like worlds.</summary>
    public const string EarthLike = "Earth-like world";
    /// <summary>Ammonia worlds.</summary>
    public const string Ammonia = "Ammonia world";
    /// <summary>Water worlds.</summary>
    public const string WaterWorld = "Water world";
    /// <summary>High metal content worlds.</summary>
    public const string HighMetalContent = "High metal content world";
}

/// <summary>
/// A body search: find bodies near <see cref="ReferenceSystem"/> of the given sub-types, optionally
/// restricted to landable ones.
/// </summary>
public sealed class SpanshBodyQuery
{
    /// <summary>The system to search around.</summary>
    public required string ReferenceSystem { get; init; }
    /// <summary>The body classes wanted, spelled as Spansh does; see <see cref="SpanshBodyTypes"/>.</summary>
    public required IReadOnlyList<string> SubTypes { get; init; }
    /// <summary>True for landable bodies only, false for the others only, null for both.</summary>
    public bool? Landable { get; init; }

    /// <summary>Number of rows requested; clamped to 1..100 before sending.</summary>
    public int MaxResults { get; init; } = 10;
}

/// <summary>A body returned by a body search.</summary>
/// <param name="Name">The body's name.</param>
/// <param name="SystemName">The system it is in.</param>
/// <param name="SubType">Its class, e.g. "Earth-like world".</param>
/// <param name="DistanceLy">Distance from the reference system, in light years.</param>
/// <param name="DistanceToArrivalLs">Distance from the arrival star, in light seconds.</param>
/// <param name="IsLandable">Whether a ship can land on it.</param>
public sealed record SpanshBody(
    string Name,
    string SystemName,
    string SubType,
    double DistanceLy,
    double DistanceToArrivalLs,
    bool IsLandable);

/// <summary>The parsed result of a body search; failures never throw.</summary>
public sealed class SpanshBodiesResult
{
    /// <summary>True when the request reached Spansh and parsed cleanly.</summary>
    public bool IsOk { get; init; }
    /// <summary>Failure detail when <see cref="IsOk"/> is false; null on success.</summary>
    public string? Error { get; init; }
    /// <summary>The matching bodies. Empty on failure or no match.</summary>
    public IReadOnlyList<SpanshBody> Bodies { get; init; } = Array.Empty<SpanshBody>();

    /// <summary>A successful result.</summary>
    public static SpanshBodiesResult Ok(IReadOnlyList<SpanshBody> bodies) => new() { IsOk = true, Bodies = bodies };
    /// <summary>A failed result.</summary>
    public static SpanshBodiesResult Failure(string message) => new() { IsOk = false, Error = message };
}

/// <summary>Well-known Spansh station service names for <see cref="SpanshServiceQuery.Services"/>.</summary>
public static class SpanshServices
{
    /// <summary>Sells ships.</summary>
    public const string Shipyard = "Shipyard";
    /// <summary>Sells ship modules.</summary>
    public const string Outfitting = "Outfitting";
    /// <summary>Trades engineering materials.</summary>
    public const string MaterialTrader = "Material Trader";
    /// <summary>Clears bounties and fines from elsewhere.</summary>
    public const string InterstellarFactors = "Interstellar Factors Contact";
    /// <summary>Unlocks special modules and weapons.</summary>
    public const string TechnologyBroker = "Technology Broker";
    /// <summary>Refuels ships.</summary>
    public const string Refuel = "Refuel";
    /// <summary>Repairs ships.</summary>
    public const string Repair = "Repair";
}

/// <summary>
/// A "nearest service" search: find stations near <see cref="ReferenceSystem"/> offering every service
/// in <see cref="Services"/>, optionally requiring a large landing pad.
/// </summary>
public sealed class SpanshServiceQuery
{
    /// <summary>The system to search around.</summary>
    public required string ReferenceSystem { get; init; }
    /// <summary>The services a station must all have, spelled as Spansh does; see <see cref="SpanshServices"/>.</summary>
    public required IReadOnlyList<string> Services { get; init; }
    /// <summary>Only stations with a large landing pad.</summary>
    public bool RequireLargePad { get; init; }

    /// <summary>
    /// Spansh field carrying the service's flavour, e.g. <c>material_trader</c> or
    /// <c>technology_broker</c>. Only sent together with <see cref="Subtype"/>.
    /// </summary>
    public string? SubtypeField { get; init; }

    /// <summary>The flavour wanted in <see cref="SubtypeField"/>, e.g. "Raw" or "Guardian". Null means any.</summary>
    public string? Subtype { get; init; }

    /// <summary>Number of rows requested; clamped to 1..100 before sending.</summary>
    public int MaxResults { get; init; } = 10;
}

/// <summary>A station returned by a service search.</summary>
/// <param name="SystemName">The system it is in.</param>
/// <param name="StationName">The station's name.</param>
/// <param name="StationType">The type of station, as Spansh spells it.</param>
/// <param name="DistanceLy">Distance from the reference system, in light years.</param>
/// <param name="DistanceToArrivalLs">Distance from the arrival star, in light seconds.</param>
/// <param name="HasLargePad">Whether it has a large landing pad.</param>
/// <param name="Services">The services Spansh lists for it.</param>
/// <param name="IsPlanetary">True for surface ports.</param>
/// <param name="Subtype">The station's value in the query's <see cref="SpanshServiceQuery.SubtypeField"/>, when one was asked for.</param>
/// <param name="Updated">When Spansh last saw the station, if reported.</param>
public sealed record SpanshServiceStation(
    string SystemName,
    string StationName,
    string StationType,
    double DistanceLy,
    double DistanceToArrivalLs,
    bool HasLargePad,
    IReadOnlyList<string> Services,
    bool IsPlanetary = false,
    string? Subtype = null,
    DateTimeOffset? Updated = null);

/// <summary>The parsed result of a service search; failures never throw.</summary>
public sealed class SpanshServiceStationsResult
{
    /// <summary>True when the request reached Spansh and parsed cleanly.</summary>
    public bool IsOk { get; init; }
    /// <summary>Failure detail when <see cref="IsOk"/> is false; null on success.</summary>
    public string? Error { get; init; }
    /// <summary>The matching stations. Empty on failure or no match.</summary>
    public IReadOnlyList<SpanshServiceStation> Stations { get; init; } = Array.Empty<SpanshServiceStation>();

    /// <summary>A successful result.</summary>
    public static SpanshServiceStationsResult Ok(IReadOnlyList<SpanshServiceStation> stations) => new() { IsOk = true, Stations = stations };
    /// <summary>A failed result.</summary>
    public static SpanshServiceStationsResult Failure(string message) => new() { IsOk = false, Error = message };
}

/// <summary>
/// One body from a Spansh system dump. Fields follow Spansh's published galaxy schema; any of them may
/// be missing for a body Spansh knows only partly, so the optional ones are nullable.
/// </summary>
/// <param name="BodyId">The journal <c>BodyID</c>, when Spansh has it.</param>
/// <param name="Name">The body's full name.</param>
/// <param name="Type">"Star", "Planet", or another kind Spansh reports.</param>
/// <param name="SubType">e.g. "High metal content world", "G (White-Yellow) Star".</param>
/// <param name="SpectralClass">Stars only, e.g. "G2", "DA4", "N0".</param>
/// <param name="DistanceToArrivalLs">Distance from the arrival star, in light seconds.</param>
/// <param name="EarthMasses">Mass in Earth masses (planets).</param>
/// <param name="SolarMasses">Mass in solar masses (stars).</param>
/// <param name="GravityG">Surface gravity in g (not m/s² as the journal reports it).</param>
/// <param name="SurfaceTemperatureK">Surface temperature, in kelvin.</param>
/// <param name="AtmosphereType">e.g. "Thin Carbon dioxide", "No atmosphere".</param>
/// <param name="VolcanismType">The volcanism, when reported.</param>
/// <param name="TerraformingState">e.g. "Candidate for terraforming", "Not terraformable".</param>
/// <param name="IsLandable">Whether a ship can land on it.</param>
/// <param name="BiologicalSignals">Count of biological signals, 0 when none reported.</param>
/// <param name="Genuses">Genus codex symbols, when someone has mapped the body.</param>
public sealed record SpanshDumpBody(
    int? BodyId,
    string Name,
    string Type,
    string? SubType,
    string? SpectralClass,
    double? DistanceToArrivalLs,
    double? EarthMasses,
    double? SolarMasses,
    double? GravityG,
    double? SurfaceTemperatureK,
    string? AtmosphereType,
    string? VolcanismType,
    string? TerraformingState,
    bool IsLandable,
    int BiologicalSignals,
    IReadOnlyList<string> Genuses);

/// <summary>A system and the bodies Spansh knows in it.</summary>
/// <param name="SystemAddress">The journal's <c>SystemAddress</c> (Spansh's id64).</param>
/// <param name="Name">The system's name.</param>
/// <param name="BodyCount">Total bodies in the system, when Spansh knows it.</param>
/// <param name="Bodies">The bodies Spansh knows in it.</param>
public sealed record SpanshSystemDump(
    long SystemAddress,
    string Name,
    int? BodyCount,
    IReadOnlyList<SpanshDumpBody> Bodies);

/// <summary>
/// The result of a system dump lookup; failures never throw. An OK result with a null
/// <see cref="Value"/> means Spansh does not know the system.
/// </summary>
public sealed class SpanshSystemDumpResult
{
    /// <summary>True when the request reached Spansh and parsed cleanly.</summary>
    public bool IsOk { get; init; }
    /// <summary>Failure detail when <see cref="IsOk"/> is false; null on success.</summary>
    public string? Error { get; init; }
    /// <summary>The system and its bodies, or null when Spansh does not know it.</summary>
    public SpanshSystemDump? Value { get; init; }

    /// <summary>A successful result.</summary>
    public static SpanshSystemDumpResult Ok(SpanshSystemDump? value) => new() { IsOk = true, Value = value };
    /// <summary>A failed result.</summary>
    public static SpanshSystemDumpResult Failure(string message) => new() { IsOk = false, Error = message };
}
