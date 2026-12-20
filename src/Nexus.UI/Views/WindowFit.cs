using Avalonia.Controls;
using Avalonia.Platform;

namespace Nexus.UI.Views;

/// <summary>
/// Keeps a window that sizes itself to its content on the screen. Without a cap, a <c>SizeToContent</c>
/// window grows past the bottom of the display and its <see cref="ScrollViewer"/> never gets to scroll.
/// </summary>
public static class WindowFit
{
    /// <summary>Space left between the window and the edges of the screen's working area, in DIPs.</summary>
    public const double DefaultMargin = 80;

    /// <summary>
    /// Cap <paramref name="window"/>'s size to the working area of the screen it is on (its owner's screen
    /// before it is shown, else the primary screen). Call it from the constructor and again from
    /// <c>OnOpened</c>, once the window knows which display it landed on.
    /// </summary>
    public static void FitToScreen(Window window, double margin = DefaultMargin)
    {
        try
        {
            var screen = (window.Owner is WindowBase owner ? window.Screens.ScreenFromWindow(owner) : null)
                         ?? window.Screens.ScreenFromWindow(window)
                         ?? window.Screens.Primary;
            if (screen is null) return;

            // WorkingArea is in physical pixels; window sizes are in device-independent units.
            var usable = screen.WorkingArea.Size.ToSize(screen.Scaling);
            window.MaxHeight = Math.Max(window.MinHeight, usable.Height - margin);
            window.MaxWidth = Math.Max(window.MinWidth, usable.Width - margin);
            if (!double.IsNaN(window.Width)) window.Width = Math.Min(window.Width, window.MaxWidth);
        }
        catch (ObjectDisposedException)
        {
            // The platform window went away mid-query; the uncapped size is harmless here.
        }
    }
}
