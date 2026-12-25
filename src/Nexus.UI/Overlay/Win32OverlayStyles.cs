using System.Runtime.InteropServices;
using Avalonia.Controls;
using Nexus.Core.Telemetry;

namespace Nexus.UI.Overlay;

/// <summary>
/// Win32 extended window styles shared by the overlay's text panel and its widget windows.
/// WS_EX_LAYERED | WS_EX_TRANSPARENT makes a window click-through, WS_EX_TOOLWINDOW keeps it out of the
/// taskbar and alt-tab list, and WS_EX_NOACTIVATE guarantees it never becomes the active window.
/// Every call is best-effort and a no-op off Windows.
/// </summary>
public static class Win32OverlayStyles
{
    private const int GwlExStyle = -20;
    private const int WsExLayered = 0x80000;
    private const int WsExTransparent = 0x20;
    private const int WsExToolWindow = 0x80;
    private const int WsExNoActivate = 0x08000000;

    /// <summary>
    /// Make <paramref name="window"/> click-through and never-activating, or (with
    /// <paramref name="clickThrough"/> false) take only the click-through and no-activate bits off so it can
    /// be dragged, as arrange mode needs. It stays a tool window either way.
    /// </summary>
    public static void Apply(Window window, bool clickThrough = true)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;
        try
        {
            var handle = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle == IntPtr.Zero) return;
            var style = GetWindowLong(handle, GwlExStyle) | WsExLayered | WsExToolWindow;
            style = clickThrough
                ? style | WsExTransparent | WsExNoActivate
                : style & ~(WsExTransparent | WsExNoActivate);
            SetWindowLong(handle, GwlExStyle, style);
        }
        catch (Exception ex)
        {
            // Best-effort: worst case the window stays interactive rather than crashing the app.
            Failures.Report("Overlay: make click-through", ex);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
