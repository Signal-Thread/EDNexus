namespace Nexus.Core.Dashboard;

/// <summary>A monitor as window placement sees it: its working area in physical pixels, and its scaling.</summary>
/// <param name="Name">The monitor's name, or null where the platform gives none.</param>
/// <param name="X">Left edge of the working area.</param>
/// <param name="Y">Top edge of the working area.</param>
/// <param name="Width">Width of the working area.</param>
/// <param name="Height">Height of the working area.</param>
/// <param name="Scaling">Physical pixels per device-independent unit.</param>
/// <param name="IsPrimary">Whether it is the primary monitor.</param>
public readonly record struct ScreenArea(string? Name, double X, double Y, double Width, double Height, double Scaling, bool IsPrimary);

/// <summary>Where to put a window: position in physical pixels, content size in device-independent units.</summary>
public readonly record struct WindowSpot(int X, int Y, double Width, double Height);

/// <summary>
/// Turns saved window bounds into bounds that are fully on a monitor that exists now. Pure, so every monitor
/// arrangement can be tested without one.
/// </summary>
public static class WindowPlacement
{
    /// <summary>Allowance for the window's side borders, in device-independent units: saved sizes are content sizes.</summary>
    public const double FrameWidth = 16;

    /// <summary>Allowance for the title bar and bottom border, in device-independent units.</summary>
    public const double FrameHeight = 40;

    /// <summary>
    /// Fit <paramref name="saved"/> onto one of <paramref name="screens"/>. The window goes to the monitor it was
    /// on, wherever that monitor now sits; if that one is gone, to the monitor its old bounds overlap most; failing
    /// both, to the primary one. It is then shrunk and moved until it is all on that monitor.
    /// </summary>
    /// <param name="saved">The saved bounds. No number in it is trusted.</param>
    /// <param name="screens">The monitors present now.</param>
    /// <param name="minWidth">Smallest content width. A monitor narrower than this wins over it.</param>
    /// <param name="minHeight">Smallest content height. A monitor shorter than this wins over it.</param>
    /// <param name="defaultWidth">Content width when none usable was saved.</param>
    /// <param name="defaultHeight">Content height when none usable was saved.</param>
    /// <returns>The spot, or null when no usable monitor is reported: leave the placement to the system.</returns>
    public static WindowSpot? Fit(PopOutCard saved, IEnumerable<ScreenArea> screens,
        double minWidth, double minHeight, double defaultWidth, double defaultHeight)
    {
        ArgumentNullException.ThrowIfNull(saved);
        var usable = screens
            .Where(s => double.IsFinite(s.X) && double.IsFinite(s.Y) && double.IsFinite(s.Width) && double.IsFinite(s.Height)
                        && s.Width > 0 && s.Height > 0)
            .Select(s => s with { Scaling = Scale(s.Scaling) })
            .ToList();
        if (usable.Count == 0) return null;

        var width = saved.Width > 0 ? saved.Width : defaultWidth;
        var height = saved.Height > 0 ? saved.Height : defaultHeight;
        var savedScale = Scale(saved.Scaling);

        double Overlap(ScreenArea s)
        {
            var across = Math.Min(saved.X + width * savedScale, s.X + s.Width) - Math.Max(saved.X, s.X);
            var down = Math.Min(saved.Y + height * savedScale, s.Y + s.Height) - Math.Max(saved.Y, s.Y);
            return across > 0 && down > 0 ? across * down : 0;
        }

        // Two identical monitors share a name: the one still in the same place is the right one, else the likelier.
        var named = usable.Where(s => !string.IsNullOrEmpty(s.Name) && s.Name == saved.Screen)
            .OrderByDescending(s => s.X == saved.ScreenX && s.Y == saved.ScreenY).ThenByDescending(Overlap).ToList();

        ScreenArea screen;
        double x, y;
        if (named.Count == 0 && usable.MaxBy(Overlap) is var under && Overlap(under) > 0)
        {
            (screen, x, y) = (under, saved.X, saved.Y);
        }
        else
        {
            screen = named.Count > 0 ? named[0] : usable.OrderByDescending(s => s.IsPrimary).First();
            // The same distance from the monitor's corner as before, in units that survive a change of scaling.
            x = screen.X + (saved.X - saved.ScreenX) / savedScale * screen.Scaling;
            y = screen.Y + (saved.Y - saved.ScreenY) / savedScale * screen.Scaling;
        }

        width = FitLength(width, minWidth, screen.Width / screen.Scaling - FrameWidth);
        height = FitLength(height, minHeight, screen.Height / screen.Scaling - FrameHeight);
        return new WindowSpot(
            FitEdge(x, (width + FrameWidth) * screen.Scaling, screen.X, screen.Width),
            FitEdge(y, (height + FrameHeight) * screen.Scaling, screen.Y, screen.Height),
            width, height);
    }

    private static double FitLength(double length, double min, double max) => Math.Max(1, Math.Min(Math.Max(length, min), max));

    private static int FitEdge(double edge, double length, double start, double available)
    {
        if (double.IsNaN(edge)) edge = start;
        return (int)Math.Floor(Math.Clamp(edge, start, Math.Max(start, start + available - length)));
    }

    // Outside any real monitor's range is a damaged value.
    private static double Scale(double scaling) => scaling is >= 0.5 and <= 8 ? scaling : 1;
}
