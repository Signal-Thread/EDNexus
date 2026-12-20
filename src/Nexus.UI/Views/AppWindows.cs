using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

namespace Nexus.UI.Views;

/// <summary>Helpers for the shared windows, which cannot name an app's own assets.</summary>
public static class AppWindows
{
    /// <summary>
    /// Give <paramref name="window"/> the app's icon, taken from its main window, unless it already has one.
    /// Shared windows open over the main window, so it always exists by then.
    /// </summary>
    public static void UseAppIcon(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (window.Icon is null
            && (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow is { Icon: { } icon } main
            && !ReferenceEquals(main, window))
            window.Icon = icon;
    }
}
