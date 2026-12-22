namespace EDNexus.Core.Surface;

/// <summary>
/// A remembered point on a body's surface: the part of the saved data that recorded mining spots and
/// ground targets have in common.
/// </summary>
public abstract class SurfacePlace
{
    /// <summary>The system the body is in, or empty when it was not known.</summary>
    public string StarSystem { get; set; } = "";

    /// <summary>The body's full name, as <c>Status.json</c> writes it.</summary>
    public string Body { get; set; } = "";

    /// <summary>Degrees, -90 (south) to +90 (north).</summary>
    public double Latitude { get; set; }

    /// <summary>Degrees, -180 (west) to +180 (east).</summary>
    public double Longitude { get; set; }
}
