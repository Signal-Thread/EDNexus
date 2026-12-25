using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia.Threading;
using Nexus.Core.Overlay;
using Nexus.Core.Telemetry;

namespace Nexus.UI.Overlay;

/// <summary>
/// Windows panel overlay: a <see cref="PanelOverlayWindow"/> made click-through and never-activating with
/// <see cref="Win32OverlayStyles"/>, shown by default only while the game is in front
/// (<see cref="OverlayFocusRule"/>, polled every 750 ms). Calls may come from any thread; everything happens
/// on the UI thread and is best-effort: a failure degrades to "no overlay shown", never a crash.
/// </summary>
public sealed class WindowsPanelOverlay : IPanelOverlay
{
    private static readonly TimeSpan FocusPollInterval = TimeSpan.FromMilliseconds(750);

    private readonly IReadOnlyList<string> _gameProcessNames;
    private readonly string _ownProcess = Process.GetCurrentProcess().ProcessName;

    // Touched on the UI thread only.
    private PanelOverlayWindow? _window;
    private DispatcherTimer? _focusTimer;
    private bool _wanted;
    private bool _onlyWhenGameFocused = true;
    private OverlayPanel? _last;
    private int _lastForegroundPid;
    private string? _lastForegroundName;

    /// <param name="gameProcessNames">The game client's process names (with or without <c>.exe</c>).</param>
    public WindowsPanelOverlay(IReadOnlyList<string> gameProcessNames)
        => _gameProcessNames = gameProcessNames ?? throw new ArgumentNullException(nameof(gameProcessNames));

    /// <summary>The Windows overlay on Windows, <see cref="NullPanelOverlay"/> elsewhere.</summary>
    public static IPanelOverlay Create(IReadOnlyList<string> gameProcessNames)
        => RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? new WindowsPanelOverlay(gameProcessNames) : NullPanelOverlay.Instance;

    /// <inheritdoc />
    public bool IsSupported => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

    /// <inheritdoc />
    public void Show() => Post(() =>
    {
        _wanted = true;
        if (_window is null)
        {
            _window = new PanelOverlayWindow();
            _window.Opened += (_, _) => Win32OverlayStyles.Apply(_window);
            // Created non-activating and styled WS_EX_NOACTIVATE, so this should never fire. If it does,
            // that is exactly the focus problem this window must not cause: leave a trace.
            _window.Activated += (_, _) => Trace.TraceWarning("Overlay: the overlay window was activated (it should never take focus).");
            if (_last is { } panel) _window.ShowPanel(panel);
        }
        _focusTimer ??= new DispatcherTimer(FocusPollInterval, DispatcherPriority.Background, (_, _) => Safe(ApplyVisibility));
        _focusTimer.Start();
        ApplyVisibility();
    });

    /// <inheritdoc />
    public void Hide() => Post(() =>
    {
        _wanted = false;
        _focusTimer?.Stop();
        ApplyVisibility();
    });

    /// <inheritdoc />
    public void Update(OverlayPanel panel)
    {
        ArgumentNullException.ThrowIfNull(panel);
        Post(() =>
        {
            // Called every UI tick with a fresh panel: touch the window only when something changed.
            if (panel.SameAs(_last)) return;
            _last = panel;
            _window?.ShowPanel(panel);
        });
    }

    /// <inheritdoc />
    public void SetOnlyWhenGameFocused(bool value) => Post(() =>
    {
        _onlyWhenGameFocused = value;
        ApplyVisibility();
    });

    private void Post(Action action)
    {
        if (!IsSupported) return;
        Dispatcher.UIThread.Post(() => Safe(action));
    }

    private static void Safe(Action action)
    {
        try { action(); }
        catch (Exception ex) { Failures.Report("Overlay: update", ex); }
    }

    /// <summary>Shows or hides the window to match the focus rule. Does nothing when the state is already right.</summary>
    private void ApplyVisibility()
    {
        var foreground = _wanted && _onlyWhenGameFocused ? ForegroundProcessName() : null;
        var show = OverlayFocusRule.ShouldShow(_wanted, _onlyWhenGameFocused, foreground, _ownProcess, _gameProcessNames);
        if (_window is not { } window || show == window.IsVisible) return;
        if (show) window.Show();
        else window.Hide();
        Trace.TraceInformation($"Overlay: {(show ? "shown" : "hidden")} (foreground: {foreground ?? "n/a"}).");
    }

    /// <summary>The process that owns the foreground window, or null when it cannot be determined.</summary>
    private string? ForegroundProcessName()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return null;
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0) return null;
            if ((int)pid == _lastForegroundPid) return _lastForegroundName;

            using var process = Process.GetProcessById((int)pid);
            _lastForegroundPid = (int)pid;
            _lastForegroundName = process.ProcessName;
            return _lastForegroundName;
        }
        catch (Exception ex)
        {
            Failures.Report("Overlay: read the foreground window", ex);
            return null;
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
}
