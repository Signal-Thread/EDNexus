namespace SignalThread.Elite.Edsm;

/// <summary>Galactic coordinates of a system, in light years from Sol.</summary>
/// <param name="X">X, in light years from Sol.</param>
/// <param name="Y">Y, in light years from Sol.</param>
/// <param name="Z">Z, in light years from Sol.</param>
public readonly record struct EdsmCoords(double X, double Y, double Z)
{
    /// <summary>Straight-line distance to another system, in light years.</summary>
    public double DistanceTo(EdsmCoords other)
    {
        double dx = X - other.X, dy = Y - other.Y, dz = Z - other.Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }
}

/// <summary>
/// A system as EDSM reports it. <see cref="Coords"/> is null when EDSM has no confirmed position
/// (unvisited systems), and <see cref="DistanceLy"/> is only populated by nearby/sphere queries.
/// </summary>
/// <param name="Name">The system's name.</param>
/// <param name="Coords">Its position, or null when EDSM has no confirmed one.</param>
/// <param name="DistanceLy">Distance from the reference system, in light years; only set by a nearby search.</param>
public sealed record EdsmSystem(
    string Name,
    EdsmCoords? Coords,
    double? DistanceLy = null);

/// <summary>One body (star, planet, moon, belt) in a system, as EDSM reports it.</summary>
/// <param name="Name">The body's full name.</param>
/// <param name="Type">The kind of body, e.g. "Star" or "Planet".</param>
/// <param name="SubType">The finer class, e.g. "High metal content world", when known.</param>
/// <param name="IsLandable">Whether a ship can land on it.</param>
/// <param name="DistanceToArrivalLs">Distance from the arrival star, in light seconds, when known.</param>
public sealed record EdsmBody(
    string Name,
    string Type,
    string? SubType,
    bool IsLandable,
    double? DistanceToArrivalLs);

/// <summary>The bodies EDSM knows for a system, keyed by the system name it was asked about.</summary>
/// <param name="SystemName">The system asked about.</param>
/// <param name="Bodies">The bodies EDSM knows in it.</param>
public sealed record EdsmSystemBodies(
    string SystemName,
    IReadOnlyList<EdsmBody> Bodies);

/// <summary>
/// The result of an EDSM lookup. Mirrors the Spansh client's convention: transport, HTTP and parse
/// failures never throw — they surface as <see cref="IsOk"/> false with an <see cref="Error"/>, and a
/// successful-but-unknown system comes back as <see cref="IsOk"/> true with a null <see cref="Value"/>.
/// </summary>
public sealed class EdsmResult<T> where T : class
{
    /// <summary>True when the request reached EDSM and parsed cleanly (even if nothing matched).</summary>
    public bool IsOk { get; init; }

    /// <summary>The parsed payload, or null when EDSM had no data for the query.</summary>
    public T? Value { get; init; }

    /// <summary>Failure detail when <see cref="IsOk"/> is false; null on success.</summary>
    public string? Error { get; init; }

    /// <summary>A successful result; a null <paramref name="value"/> means the service had nothing for the query.</summary>
    public static EdsmResult<T> Ok(T? value) => new() { IsOk = true, Value = value };

    /// <summary>A failed result.</summary>
    public static EdsmResult<T> Failure(string message) => new() { IsOk = false, Error = message };
}
