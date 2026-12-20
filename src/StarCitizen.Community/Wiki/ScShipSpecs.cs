namespace StarCitizen.Community.Wiki;

/// <summary>
/// The headline specs of one Star Citizen vehicle as the Star Citizen Wiki API reports them. Every value
/// the API may omit is nullable; nothing here is guessed or computed except <see cref="PriceAuec"/>
/// (the cheapest in-game purchase price the API lists).
/// </summary>
/// <param name="Name">Display name, e.g. "Cutlass Black".</param>
/// <param name="ClassName">Game class name, e.g. "DRAK_Cutlass_Black" (the name the game's telemetry uses).</param>
/// <param name="Manufacturer">Manufacturer name, e.g. "Drake Interplanetary".</param>
/// <param name="ManufacturerCode">Manufacturer code, e.g. "DRAK".</param>
/// <param name="Career">Primary career, e.g. "Combat" or "Light Freight".</param>
/// <param name="Role">Role within the career, e.g. "Medium Fighter".</param>
/// <param name="Focus">First Ship-Matrix focus, e.g. "Medium Freight", when the API returns one.</param>
/// <param name="SizeClass">Vehicle size class (1-6), when known.</param>
/// <param name="Size">Ship-Matrix size label, e.g. "medium", when known.</param>
/// <param name="CrewMin">Minimum crew.</param>
/// <param name="CrewMax">Maximum crew.</param>
/// <param name="CargoScu">Cargo grid capacity in SCU.</param>
/// <param name="ScmSpeed">SCM speed in m/s.</param>
/// <param name="MaxSpeed">Maximum (NAV) speed in m/s.</param>
/// <param name="QuantumFuelCapacity">Quantum fuel capacity as reported (SCU).</param>
/// <param name="HydrogenFuelCapacity">Hydrogen fuel capacity as reported (SCU).</param>
/// <param name="ShieldHp">Total shield hit points.</param>
/// <param name="HullHp">Total vehicle health pool.</param>
/// <param name="PriceAuec">Cheapest in-game purchase price in aUEC listed with the vehicle (UEX data relayed by the wiki), if any.</param>
/// <param name="MsrpUsd">Ship-Matrix pledge price in USD, if any.</param>
/// <param name="PledgeUrl">Link to the RSI pledge store page, if any.</param>
/// <param name="WebUrl">The vehicle's page on api.star-citizen.wiki, if any.</param>
/// <param name="GameVersion">The game version the data is for, e.g. "4.3.1-LIVE.12345", if given.</param>
public sealed record ScShipSpecs(
    string Name,
    string? ClassName,
    string? Manufacturer,
    string? ManufacturerCode,
    string? Career,
    string? Role,
    string? Focus,
    int? SizeClass,
    string? Size,
    int? CrewMin,
    int? CrewMax,
    double? CargoScu,
    double? ScmSpeed,
    double? MaxSpeed,
    double? QuantumFuelCapacity,
    double? HydrogenFuelCapacity,
    double? ShieldHp,
    double? HullHp,
    double? PriceAuec,
    double? MsrpUsd,
    string? PledgeUrl,
    string? WebUrl,
    string? GameVersion)
{
    /// <summary>Stock IR emission with shields on (<c>emission.ir</c>), as the wiki lists it; not a live reading.</summary>
    public double? IrEmission { get; init; }
    /// <summary>Stock EM emission at idle (<c>emission.em_idle</c>); not a live reading.</summary>
    public double? EmIdle { get; init; }
    /// <summary>Stock EM emission at full power (<c>emission.em_max</c>); not a live reading.</summary>
    public double? EmMax { get; init; }
    /// <summary>Largest cross-section signature (<c>cross_section_max</c>, else the largest of length/width/height).</summary>
    public double? CrossSection { get; init; }
    /// <summary>Armour hit points (<c>armor.health</c>).</summary>
    public double? ArmorHp { get; init; }
    /// <summary>Stock pilot-controlled guns (<c>weapon_snapshot.pilot_guns_count</c>).</summary>
    public int? GunCount { get; init; }
    /// <summary>Stock missiles carried (<c>weapon_snapshot.missile_count</c>, else <c>missiles.count</c>).</summary>
    public int? MissileCount { get; init; }
}
