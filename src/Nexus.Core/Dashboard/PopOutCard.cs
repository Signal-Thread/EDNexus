namespace Nexus.Core.Dashboard;

/// <summary>
/// A card the user has shown in its own window: whether it is out now, and where that window last was. Kept after
/// the card is docked, so popping it out again puts it back in the same place.
/// </summary>
/// <remarks>
/// Every number is a <see cref="double"/> that refuses NaN and infinity: a hand-edited or damaged value must not
/// make the whole settings file unreadable, and JSON cannot hold a non-finite one. Whether the numbers make sense
/// is for <see cref="WindowPlacement.Fit"/> to decide.
/// </remarks>
public sealed class PopOutCard
{
    /// <summary>Card key, matching <see cref="CardLayout.Id"/>.</summary>
    public string Id { get; set; } = "";

    /// <summary>True while the card is out, so it comes back in its window at the next start.</summary>
    public bool Open { get; set; }

    /// <summary>Left edge of the window, frame included, in physical pixels.</summary>
    public double X { get; set => field = Finite(value); }

    /// <summary>Top edge of the window, frame included, in physical pixels.</summary>
    public double Y { get; set => field = Finite(value); }

    /// <summary>Width of the window's content in device-independent units. 0 until the window has been placed once.</summary>
    public double Width { get; set => field = Finite(value); }

    /// <summary>Height of the window's content in device-independent units. 0 until the window has been placed once.</summary>
    public double Height { get; set => field = Finite(value); }

    /// <summary>Whether the window was maximized; the bounds are then the ones it restores to.</summary>
    public bool Maximized { get; set; }

    /// <summary>The monitor's name, where the platform gives one. Not unique: two identical monitors share it.</summary>
    public string? Screen { get; set; }

    /// <summary>Left edge of that monitor's working area when the window was there, in physical pixels.</summary>
    public double ScreenX { get; set => field = Finite(value); }

    /// <summary>Top edge of that monitor's working area when the window was there, in physical pixels.</summary>
    public double ScreenY { get; set => field = Finite(value); }

    /// <summary>That monitor's scaling (1.5 for 150%).</summary>
    public double Scaling { get; set => field = Finite(value); } = 1;

    private static double Finite(double value) => double.IsFinite(value) ? value : 0;
}
