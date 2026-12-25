namespace SignalThread.Elite.EliteBgs;

/// <summary>A background-simulation state (Boom, War, Retreat, ...) with its trend where EliteBGS reports one.</summary>
/// <param name="State">The state name as EliteBGS spells it (lower-case, e.g. "boom").</param>
/// <param name="Trend">Trend value for pending/recovering states; null for active states.</param>
public sealed record BgsState(string State, int? Trend = null);

/// <summary>An open or recent conflict between two factions in a system.</summary>
/// <param name="Type">The kind of conflict, e.g. "war" or "election".</param>
/// <param name="Status">Its stage, as EliteBGS spells it.</param>
/// <param name="OpponentName">The other faction.</param>
/// <param name="Stake">What the winner takes, when anything.</param>
/// <param name="DaysWon">Days this faction has won.</param>
public sealed record BgsConflict(
    string Type,
    string? Status,
    string? OpponentName,
    string? Stake,
    int? DaysWon);

/// <summary>
/// A faction's standing in one system: influence (a 0..1 fraction, normalised by <see cref="InfluenceScale"/>), happiness and simulation
/// states. Like every model in this file, the EliteBGS v5 field names behind it are unverified
/// against the live API (see <see cref="EliteBgsClient"/>).
/// </summary>
/// <param name="SystemName">The system.</param>
/// <param name="State">The faction's main state there.</param>
/// <param name="Influence">Influence as a 0..1 fraction; null when missing or out of range.</param>
/// <param name="Happiness">Happiness, as EliteBGS spells it.</param>
/// <param name="ActiveStates">States in effect now.</param>
/// <param name="PendingStates">States about to start.</param>
/// <param name="RecoveringStates">States that are ending.</param>
/// <param name="Conflicts">The faction's conflicts there.</param>
/// <param name="UpdatedAt">When EliteBGS last updated this entry.</param>
public sealed record BgsFactionPresence(
    string SystemName,
    string? State,
    double? Influence,
    string? Happiness,
    IReadOnlyList<BgsState> ActiveStates,
    IReadOnlyList<BgsState> PendingStates,
    IReadOnlyList<BgsState> RecoveringStates,
    IReadOnlyList<BgsConflict> Conflicts,
    DateTimeOffset? UpdatedAt);

/// <summary>A faction and every system it is present in.</summary>
/// <param name="Name">The faction's name.</param>
/// <param name="Allegiance">Its superpower allegiance.</param>
/// <param name="Government">Its government type.</param>
/// <param name="UpdatedAt">When EliteBGS last updated it.</param>
/// <param name="Presence">Its standing in each system it is present in.</param>
public sealed record BgsFaction(
    string Name,
    string? Allegiance,
    string? Government,
    DateTimeOffset? UpdatedAt,
    IReadOnlyList<BgsFactionPresence> Presence);

/// <summary>
/// One faction as listed inside a system, with its standing there. <see cref="Influence"/> is a 0..1
/// fraction, scaled with its siblings by <see cref="InfluenceScale"/>; null when missing or out of range.
/// </summary>
/// <param name="Name">The faction's name.</param>
/// <param name="State">Its main state in the system.</param>
/// <param name="Influence">Influence as a 0..1 fraction; null when missing or out of range.</param>
/// <param name="ActiveStates">States in effect now.</param>
/// <param name="PendingStates">States about to start.</param>
/// <param name="RecoveringStates">States that are ending.</param>
public sealed record BgsSystemFaction(
    string Name,
    string? State,
    double? Influence,
    IReadOnlyList<BgsState> ActiveStates,
    IReadOnlyList<BgsState> PendingStates,
    IReadOnlyList<BgsState> RecoveringStates);

/// <summary>A system, its controlling faction and every faction present, highest influence first.</summary>
/// <param name="Name">The system's name.</param>
/// <param name="ControllingFaction">The faction that controls it.</param>
/// <param name="Allegiance">Its superpower allegiance.</param>
/// <param name="Government">Its government type.</param>
/// <param name="Security">Its security level.</param>
/// <param name="Population">Its population.</param>
/// <param name="UpdatedAt">When EliteBGS last updated it.</param>
/// <param name="Factions">The factions present, highest influence first.</param>
/// <param name="Conflicts">The conflicts in the system.</param>
public sealed record BgsSystem(
    string Name,
    string? ControllingFaction,
    string? Allegiance,
    string? Government,
    string? Security,
    long? Population,
    DateTimeOffset? UpdatedAt,
    IReadOnlyList<BgsSystemFaction> Factions,
    IReadOnlyList<BgsConflict> Conflicts);

/// <summary>
/// The result of an EliteBGS lookup. Mirrors the Edsm/Spansh convention: transport, HTTP, consent and
/// parse failures never throw — they surface as <see cref="IsOk"/> false with an <see cref="Error"/>
/// (and <see cref="IsRateLimited"/> when the API pushed back), and a successful-but-unknown name comes
/// back as <see cref="IsOk"/> true with a null <see cref="Value"/>.
/// </summary>
public sealed class EliteBgsResult<T> where T : class
{
    /// <summary>True when the request reached EliteBGS (or the cache) and parsed cleanly, even if nothing matched.</summary>
    public bool IsOk { get; init; }

    /// <summary>The parsed payload, or null when EliteBGS had no data for the query.</summary>
    public T? Value { get; init; }

    /// <summary>Failure detail when <see cref="IsOk"/> is false; null on success.</summary>
    public string? Error { get; init; }

    /// <summary>True when the failure was a rate-limit rejection (or the client's cool-down after one).</summary>
    public bool IsRateLimited { get; init; }

    /// <summary>True when the value was served from the in-memory cache rather than the network.</summary>
    public bool FromCache { get; init; }

    /// <summary>A successful result; a null <paramref name="value"/> means the service had nothing for the query.</summary>
    public static EliteBgsResult<T> Ok(T? value, bool fromCache = false) => new() { IsOk = true, Value = value, FromCache = fromCache };

    /// <summary>A failed result.</summary>
    public static EliteBgsResult<T> Failure(string message, bool rateLimited = false) =>
        new() { IsOk = false, Error = message, IsRateLimited = rateLimited };
}
