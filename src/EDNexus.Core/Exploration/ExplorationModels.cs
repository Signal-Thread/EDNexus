using EDNexus.Core.Exobio;

namespace EDNexus.Core.Exploration;

/// <summary>Where a body's row came from, so the card can tell a known value from a looked-up one.</summary>
public enum BodySource
{
    /// <summary>The commander's own journal scanned it. Always wins over online data.</summary>
    Journal,

    /// <summary>Known only from Spansh's database.</summary>
    Spansh,
}

/// <summary>State of the online body lookup for the current system.</summary>
public enum LookupStatus
{
    /// <summary>Switched off, unavailable, or not attempted (e.g. during journal replay).</summary>
    Off,
    Pending,
    Found,

    /// <summary>The source answered but does not know the system — likely nobody has reported it.</summary>
    NotFound,
    Failed,
}

/// <summary>
/// One body in the current system and what it is estimated to be worth.
/// </summary>
/// <param name="Class">Planet class or star type, as the source spelled it.</param>
/// <param name="ScanValue">What the detailed scan pays (stars: the whole value).</param>
/// <param name="MapValue">What the body pays once mapped, scan included (stars: same as <paramref name="ScanValue"/>).</param>
/// <param name="BioRange">Estimated exobiology payout, or null when there are no signals or nothing to predict from.</param>
/// <param name="FirstDiscovery">Nobody had scanned it before the commander: cartography pays 2.6×.</param>
/// <param name="FirstFootfall">Nobody has set foot on it, so the 5× first-logged bio bonus is likely.</param>
/// <param name="GeneraFromApi">The genera came from Spansh, not the commander's own DSS.</param>
/// <param name="FootfallUnknown">
/// A landable body known only from the online source: the journal cannot say whether anyone has set
/// foot on it until the commander scans it, so the card says "footfall unknown" rather than guessing.
/// </param>
public sealed record SurveyBody(
    int? BodyId,
    string Name,
    BodySource Source,
    bool IsStar,
    string Class,
    double? DistanceLs,
    bool Terraformable,
    bool Landable,
    long ScanValue,
    long MapValue,
    int BioSignals,
    IReadOnlyList<BioGenus> Genera,
    (long Min, long Max)? BioRange,
    bool FirstDiscovery,
    bool FirstFootfall,
    bool ScannedByMe,
    bool MappedByMe,
    bool GeneraFromApi = false,
    bool FootfallUnknown = false)
{
    /// <summary>Cartography value the commander can still earn here: nothing once mapped (planets) or scanned (stars).</summary>
    public long UnclaimedMapValue => IsStar ? (ScannedByMe ? 0 : ScanValue) : (MappedByMe ? 0 : MapValue);
}

/// <summary>What the online source knew about the current system before the commander scanned anything.</summary>
public enum SystemDiscovery
{
    /// <summary>Not looked up (lookups off, pending, or failed).</summary>
    NotChecked,

    /// <summary>The source does not know the system, or knows no bodies in it: likely undiscovered.</summary>
    Undiscovered,

    /// <summary>The source knows some bodies, but fewer than the honk counted (or no count was reported).</summary>
    PartlyKnown,

    /// <summary>The source knows every body.</summary>
    Known,
}

/// <summary>Everything known about the system the commander is in.</summary>
/// <param name="BodyCount">Total bodies, from the FSS honk or Spansh. Null until either reports it.</param>
/// <param name="Bodies">Terraformables first, then by estimated value.</param>
public sealed record SystemSurvey(
    long SystemAddress,
    string SystemName,
    int? BodyCount,
    IReadOnlyList<SurveyBody> Bodies,
    LookupStatus Lookup)
{
    /// <summary>Bodies the journal or Spansh has named.</summary>
    public int Found => Bodies.Count;

    /// <summary>What the online source knew about this system, before any scan.</summary>
    public SystemDiscovery Discovery { get; init; }

    /// <summary>
    /// After the FSS honk: how many of the honked bodies the online source has no report of. Null
    /// before the honk or when the source was not asked.
    /// </summary>
    public int? UnreportedBodies { get; init; }

    /// <summary>Cartography value still to earn in this system.</summary>
    public long UnclaimedMapValue => Bodies.Sum(b => b.UnclaimedMapValue);

    /// <summary>Summed bio estimate over every body with a range.</summary>
    public (long Min, long Max) BioValue => (
        Bodies.Sum(b => b.BioRange?.Min ?? 0),
        Bodies.Sum(b => b.BioRange?.Max ?? 0));
}

/// <summary>A body as an online source reports it, normalised to the terms the tracker uses.</summary>
/// <param name="StarType">Journal-style star type ("G", "DA", "N", "H") for stars.</param>
/// <param name="GravityG">Surface gravity in g.</param>
/// <param name="Atmosphere">Free-text atmosphere, e.g. "Thin Carbon dioxide".</param>
public sealed record RemoteBody(
    int? BodyId,
    string Name,
    bool IsStar,
    string? StarType,
    string? PlanetClass,
    double? DistanceLs,
    double? MassEm,
    double? SolarMasses,
    string? TerraformState,
    bool Landable,
    double? GravityG,
    double? TemperatureK,
    string? Atmosphere,
    string? Volcanism,
    int BioSignals,
    IReadOnlyList<string> GenusSymbols);

/// <summary>A system as an online source reports it.</summary>
public sealed record RemoteSystem(int? BodyCount, IReadOnlyList<RemoteBody> Bodies);

/// <summary>
/// Looks up the bodies other commanders have reported in a system. Network-bound; implementations
/// return null when the system is unknown and may throw on failure (the tracker reports it).
/// </summary>
public interface ISystemBodySource
{
    /// <summary>Human-readable name, e.g. "Spansh".</summary>
    string SourceName { get; }

    Task<RemoteSystem?> GetAsync(long systemAddress, CancellationToken ct);
}
