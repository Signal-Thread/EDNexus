using Avalonia.Controls;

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
            // Once shown, the window's own display; before that, its owner's.
            var screen = (window.IsVisible ? window.Screens.ScreenFromWindow(window) : null)
                         ?? (window.Owner is WindowBase owner ? window.Screens.ScreenFromWindow(owner) : null)
                         ?? window.Screens.Primary;
            if (screen is null) return;

            // WorkingArea is in physical pixels; window sizes are in device-independent units.
            var usable = screen.WorkingArea.Size.ToSize(screen.Scaling);
            // The screen wins over the window's minimum size: a minimum taller than the screen would push it off again.
            var maxHeight = Math.Max(0, usable.Height - margin);
            var maxWidth = Math.Max(0, usable.Width - margin);
            window.MinHeight = Math.Min(window.MinHeight, maxHeight);
            window.MinWidth = Math.Min(window.MinWidth, maxWidth);
            window.MaxHeight = maxHeight;
            window.MaxWidth = maxWidth;
            if (!double.IsNaN(window.Width)) window.Width = Math.Min(window.Width, window.MaxWidth);
        }
        catch (ObjectDisposedException)
        {
            // The platform window went away mid-query; the uncapped size is harmless here.
        }
    }
}
