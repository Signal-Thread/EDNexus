using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using EDNexus.App.Views;
using EDNexus.App.Views.Overlay;
using EDNexus.Core.Overlay;
using EDNexus.Core.Overlay.Widgets;
using Nexus.Core.Overlay;
using Nexus.Core.Telemetry;
using Nexus.UI.Overlay;
using Nexus.Core.Settings;

namespace EDNexus.App.Services.Overlay;

/// <summary>
/// Windows overlay: a transparent, click-through, always-on-top Avalonia window drawn over Elite
/// Dangerous in borderless/windowed mode. Click-through and "never take focus" are applied via the Win32
/// extended window styles once the native handle exists, so the game keeps input focus and the overlay
/// never intercepts a click meant for the cockpit. All calls are best-effort: a failure here degrades to
/// "no overlay shown" rather than crashing the app.
/// </summary>
/// <remarks>
/// Because it is a topmost window, an overlay that is always up sits over every other app (EDCopilot's own
/// overlay included), and anything it does to its own window (a resize, a z-order change) is a desktop
/// event the game and other overlays can react to. So: the window has a fixed size (the panel grows inside
/// it, the native window never resizes on a jump); content is pushed only when it actually changed; the
/// window can never be activated; and by default it is visible only while the game is in front
/// (<see cref="OverlayVisibilityPolicy"/>). The text panel is also temporary by default: it fades in for a
/// few seconds when something changes (<see cref="OverlayPresence"/>), inside the native window, which stays.
/// </remarks>
public sealed class WindowsOverlay : IOverlay
{
    private static readonly TimeSpan FocusPollInterval = TimeSpan.FromMilliseconds(750);

    // All of the following are touched on the UI thread only.
    private OverlayWindow? _window;
    private DispatcherTimer? _focusTimer;
    private bool _wanted;
    private readonly OverlayPresence _presence = new();
    private OverlaySettings _settings = new();
    private OverlayContent? _lastContent;
    private int _lastForegroundPid;
    private string? _lastForegroundName;
    private readonly string _ownProcess = Process.GetCurrentProcess().ProcessName;

    // Drawable widgets: one small fixed-size window each, created the first time a widget has something to show.
    private readonly Dictionary<string, OverlayWidgetWindow> _widgets = new(StringComparer.Ordinal);
    private IReadOnlyDictionary<string, OverlayWidgetSettings> _widgetSettings = new Dictionary<string, OverlayWidgetSettings>();
    private OverlayWidgetFrame _widgetFrame = OverlayWidgetFrame.Empty;
    private bool _policyShow;
    private bool _arranging;
    private Action<string, int, int>? _widgetMoved;

    public bool IsSupported => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
    public bool IsVisible => _window?.IsVisible == true;

    public void Show()
    {
        if (!IsSupported) return;
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                _wanted = true;
                _presence.Pulse();
                EnsureWindow();
                StartFocusTimer();
                ApplyVisibility();
            }
            catch (Exception ex)
            {
                // Best-effort — see class remarks.
                Failures.Report("Overlay: show", ex);
            }
        });
    }

    private void EnsureWindow()
    {
        if (_window is not null) return;
        _window = new OverlayWindow { Moved = p => _widgetMoved?.Invoke(IOverlay.PanelId, p.X, p.Y) };
        _window.ApplySettings(_settings);
        _window.UpdateContent(_lastContent ?? OverlayContent.Empty);
    }

    public void Hide()
    {
        if (!IsSupported) return;
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                _wanted = false;
                if (!_arranging) _focusTimer?.Stop();
                ApplyVisibility();
            }
            catch (Exception ex) { Failures.Report("Overlay: hide", ex); /* best-effort */ }
        });
    }

    public void Update(OverlayContent content)
    {
        if (!IsSupported) return;
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                if (_window is null) return;

                // Called every UI tick (250 ms) with a freshly built snapshot. Writing identical text back
                // and rebuilding the shortfall list each time churns layout for nothing; touch the window
                // only when something changed.
                _presence.Observe(content.Cues(), onScreen: _window.IsVisible);
                if (_lastContent is null || !_lastContent.SameAs(content))
                {
                    _lastContent = content;
                    _window.UpdateContent(content);
                }

                if (_window.PanelShown != (_arranging || _presence.IsVisible)) ApplyVisibility();
            }
            catch (Exception ex) { Failures.Report("Overlay: update", ex); /* best-effort */ }
        });
    }

    public void Configure(OverlaySettings settings)
    {
        if (!IsSupported) return;
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                _settings = settings;
                _presence.Configure(settings.AlwaysVisible, TimeSpan.FromSeconds(settings.ShowSeconds));
                _window?.ApplySettings(settings);
                foreach (var widget in _widgets.Values) widget.ApplyBackgroundOpacity(settings.BackgroundOpacity);
                ApplyVisibility();
            }
            catch (Exception ex) { Failures.Report("Overlay: apply visibility", ex); /* best-effort */ }
        });
    }

    public void UpdateWidgets(OverlayWidgetFrame frame)
    {
        if (!IsSupported) return;
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                _widgetFrame = frame;
                if (!_arranging) ApplyWidgets();
            }
            catch (Exception ex) { Failures.Report("Overlay: update widgets", ex); /* best-effort */ }
        });
    }

    public void ConfigureWidgets(IReadOnlyDictionary<string, OverlayWidgetSettings> widgets)
    {
        if (!IsSupported) return;
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                _widgetSettings = widgets;
                foreach (var (id, window) in _widgets)
                {
                    var settings = WidgetSettings(id);
                    window.ApplyScale(settings.Scale);
                    window.Position = PositionFor(window, settings);
                }

                ApplyWidgets();
            }
            catch (Exception ex) { Failures.Report("Overlay: configure widgets", ex); /* best-effort */ }
        });
    }

    public void SetArrangeMode(bool enabled, Action<string, int, int>? moved = null)
    {
        if (!IsSupported) return;
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                _arranging = enabled;
                _widgetMoved = enabled ? moved : null;
                // Arrange mode needs the focus timer even when the overlay itself is off.
                if (enabled)
                {
                    EnsureWindow();
                    StartFocusTimer();
                }
                else if (!_wanted) _focusTimer?.Stop();
                _window?.SetArranging(enabled);
                foreach (var window in _widgets.Values) window.SetArranging(enabled);
                ApplyWidgets();
                ApplyVisibility();
            }
            catch (Exception ex) { Failures.Report("Overlay: arrange", ex); /* best-effort */ }
        });
    }

    private OverlayWidgetSettings WidgetSettings(string id)
        => _widgetSettings.TryGetValue(id, out var s) && s is not null ? s : new OverlayWidgetSettings();

    /// <summary>
    /// Shows, hides and feeds each widget window. A widget is on screen when it is enabled and either the
    /// commander is arranging (sample content) or the overlay is showing and the widget has content this tick.
    /// </summary>
    private void ApplyWidgets()
    {
        foreach (var descriptor in OverlayWidgetCatalog.All)
        {
            var settings = WidgetSettings(descriptor.Id);
            var state = _arranging ? OverlayWidgetSamples.For(descriptor.Id) : _widgetFrame.Get(descriptor.Id);
            var show = settings.Enabled && state is not null && (_arranging || _policyShow);
            _widgets.TryGetValue(descriptor.Id, out var window);

            if (!show)
            {
                if (window is { IsVisible: true }) window.Hide();
                continue;
            }

            window ??= CreateWidgetWindow(descriptor, settings);
            if (window is null) continue;
            window.ShowState(state!);
            if (!window.IsVisible) window.Show();
        }
    }

    private OverlayWidgetWindow? CreateWidgetWindow(OverlayWidgetDescriptor descriptor, OverlayWidgetSettings settings)
    {
        if (OverlayWidgetViews.Create(descriptor) is not { } view) return null;
        view.Scale = settings.Scale;
        view.BackgroundOpacity = _settings.BackgroundOpacity;
        var window = new OverlayWidgetWindow(descriptor, view);
        window.SetArranging(_arranging);
        window.Position = PositionFor(window, settings);
        window.Moved = p => _widgetMoved?.Invoke(descriptor.Id, p.X, p.Y);
        window.Activated += (_, _) =>
        {
            if (!_arranging) Trace.TraceWarning($"Overlay: widget '{descriptor.Id}' was activated (it should never take focus).");
        };
        _widgets[descriptor.Id] = window;
        return window;
    }

    /// <summary>
    /// The saved position when it is still on a connected screen; otherwise the widget's default anchor on the
    /// primary screen (a monitor that was unplugged must not strand a widget off-screen).
    /// </summary>
    private static PixelPoint PositionFor(OverlayWidgetWindow window, OverlayWidgetSettings settings)
    {
        var screens = window.Screens;
        if (settings is { X: int x, Y: int y } && screens.ScreenFromPoint(new PixelPoint(x + 8, y + 8)) is not null)
            return new PixelPoint(x, y);

        var screen = screens.Primary ?? screens.All.FirstOrDefault();
        if (screen is null) return new PixelPoint(settings.X ?? 0, settings.Y ?? 0);

        var area = screen.WorkingArea;
        var widthPx = (int)Math.Round(window.Descriptor.Width * settings.Scale * screen.Scaling);
        var heightPx = (int)Math.Round(window.Descriptor.Height * settings.Scale * screen.Scaling);
        var margin = (int)Math.Round(12 * screen.Scaling);
        var left = area.X + (area.Width - widthPx) / 2;
        var top = window.Descriptor.DefaultPlacement == OverlayWidgetPlacement.BottomCentre
            ? area.Bottom - heightPx - margin
            : area.Y + margin;
        return new PixelPoint(left, top);
    }

    private void StartFocusTimer()
    {
        _focusTimer ??= new DispatcherTimer { Interval = FocusPollInterval };
        _focusTimer.Tick -= OnFocusTick;
        _focusTimer.Tick += OnFocusTick;
        _focusTimer.Start();
    }

    private void OnFocusTick(object? sender, EventArgs e)
    {
        try { ApplyVisibility(); }
        catch (Exception ex) { Failures.Report("Overlay: apply visibility", ex); /* best-effort */ }
    }

    /// <summary>Shows or hides the window to match the policy. Does nothing when the state is already right.</summary>
    private void ApplyVisibility()
    {
        var foreground = _wanted && _settings.OnlyWhenGameFocused ? ForegroundProcessName() : null;
        var show = OverlayVisibilityPolicy.ShouldShow(_wanted, _settings.OnlyWhenGameFocused, foreground, _ownProcess);
        if (show != _policyShow)
        {
            _policyShow = show;
            ApplyWidgets();
        }

        var window = _window;
        if (window is null) return;
        show |= _arranging;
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
