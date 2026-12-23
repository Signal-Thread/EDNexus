using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Nexus.Core;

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

    /// <summary>
    /// The window a card should open its dialogs and reader windows over: the popped-out card's own while that is
    /// in front, else the main window (null when there is none, as in tests). A window opened over a minimized
    /// dashboard would not be seen.
    /// </summary>
    public static Window? CardOwner
        => (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime) is { } desktop
            ? desktop.Windows.OfType<PopOutWindow>().FirstOrDefault(w => w.IsActive) ?? desktop.MainWindow
            : null;

    /// <summary>Open <paramref name="url"/> in the default browser. Best-effort: no browser registered must not crash the window.</summary>
    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Trace.TraceWarning($"Could not open {url}: {ex.Message}"); }
    }

    /// <summary>Open the privacy policy (<see cref="AppIdentity.PrivacyPolicyUrl"/>) in the default browser.</summary>
    public static void OpenPrivacyPolicy() => OpenUrl(AppIdentity.PrivacyPolicyUrl);
}
