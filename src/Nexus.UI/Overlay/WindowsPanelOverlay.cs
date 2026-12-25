using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia.Threading;
using Nexus.Core.Overlay;
using Nexus.Core.Settings;
using Nexus.Core.Telemetry;

namespace Nexus.UI.Overlay;

/// <summary>
/// Windows panel overlay: a <see cref="PanelOverlayWindow"/> made click-through and never-activating with
/// <see cref="Win32OverlayStyles"/>, shown by default only while the game is in front
/// (<see cref="OverlayFocusRule"/>, polled every 750 ms) and only for a few seconds when something changes
/// (<see cref="OverlayPresence"/>). Calls may come from any thread; everything happens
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
    private readonly OverlayPresence _presence = new();
    private OverlaySettings _settings = new();
    private bool _arranging;
    private Action<int, int>? _moved;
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
        _presence.Pulse();
        EnsureWindow();
        StartFocusTimer();
        ApplyVisibility();
    });

    private void EnsureWindow()
    {
        if (_window is not null) return;
        _window = new PanelOverlayWindow { Moved = p => _moved?.Invoke(p.X, p.Y) };
        _window.ApplySettings(_settings);
        // Until the game has said anything: only ever seen in arrange mode.
        _window.ShowPanel(_last ?? new OverlayPanel("OVERLAY", [new OverlayPanelRow("Drag to move", OverlayEmphasis.Dim)]));
    }

    private void StartFocusTimer()
    {
        _focusTimer ??= new DispatcherTimer(FocusPollInterval, DispatcherPriority.Background, (_, _) => Safe(ApplyVisibility));
        _focusTimer.Start();
    }

    /// <inheritdoc />
    public void Hide() => Post(() =>
    {
        _wanted = false;
        if (!_arranging) _focusTimer?.Stop();
        ApplyVisibility();
    });

    /// <inheritdoc />
    public void Update(OverlayPanel panel)
    {
        ArgumentNullException.ThrowIfNull(panel);
        Post(() =>
        {
            // Called every UI tick with a fresh panel: touch the window only when something changed.
            _presence.Observe(panel.Cues, panel.HasAlert, onScreen: _window?.IsVisible == true);
            if (!panel.SameAs(_last))
            {
                _last = panel;
                _window?.ShowPanel(panel);
            }
            // An alert must not wait for the next focus poll.
            if (_window is { } window && window.PanelShown != (_arranging || _presence.IsVisible)) ApplyVisibility();
        });
    }

    /// <inheritdoc />
    public void Configure(OverlaySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Post(() =>
        {
            _settings = settings;
            _presence.Configure(settings.AlwaysVisible, TimeSpan.FromSeconds(settings.ShowSeconds));
            _window?.ApplySettings(settings);
            ApplyVisibility();
        });
    }

    /// <inheritdoc />
    public void SetArrangeMode(bool enabled, Action<int, int>? moved = null) => Post(() =>
    {
        _arranging = enabled;
        _moved = enabled ? moved : null;
        if (enabled)
        {
            // Works with the overlay switched off too, so it can be placed first.
            EnsureWindow();
            StartFocusTimer();
        }
        else if (!_wanted)
        {
            _focusTimer?.Stop();
        }
        _window?.SetArranging(enabled);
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
        var onlyWhenGameFocused = _settings.OnlyWhenGameFocused;
        var foreground = _wanted && onlyWhenGameFocused ? ForegroundProcessName() : null;
        var show = _arranging || OverlayFocusRule.ShouldShow(_wanted, onlyWhenGameFocused, foreground, _ownProcess, _gameProcessNames);
        if (_window is not { } window) return;
        // Coming and going with the news only fades the drawn panel. The native window stays: showing and
        // hiding a topmost window over the game is a desktop event other apps react to.
        window.SetPanelShown(_arranging || _presence.IsVisible);
        if (show == window.IsVisible) return;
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
