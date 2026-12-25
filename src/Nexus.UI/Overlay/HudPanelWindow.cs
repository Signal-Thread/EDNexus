using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Nexus.Core.Settings;

namespace Nexus.UI.Overlay;

/// <summary>
/// Base of each app's overlay text panel: a fixed-size, transparent, click-through window whose drawn panel
/// fades in and out, has a background as solid as the player chose, and can be dragged in arrange mode.
/// </summary>
public class HudPanelWindow : Window
{
    private static readonly PixelPoint DefaultPosition = new(24, 24);

    private Border? _frame;
    private OverlaySettings _settings = new();
    private bool _arranging;
    private PixelPoint _dragStart;

    /// <summary>Whether the panel is drawn. The native window can be on screen without it.</summary>
    public bool PanelShown { get; private set; }

    /// <summary>Called with the new top-left screen position after the player drags the panel.</summary>
    public Action<PixelPoint>? Moved { get; set; }

    /// <summary>Hands over the visible panel. Call once, right after <c>InitializeComponent</c>.</summary>
    protected void Attach(Border frame)
    {
        _frame = frame;
        frame.Opacity = 0;
        frame.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(250) }];
        // With a see-through background the game can be as bright as the text: a dark edge keeps it readable.
        if (frame.Child is { } content && Find("OverlayScrim") is ISolidColorBrush scrim)
            content.Effect = new DropShadowEffect { OffsetX = 0, OffsetY = 0, BlurRadius = 4, Opacity = 1, Color = Color.FromRgb(scrim.Color.R, scrim.Color.G, scrim.Color.B) };
        ApplySettings(_settings);

        Opened += (_, _) => Win32OverlayStyles.Apply(this, clickThrough: !_arranging);
        // Created non-activating and styled WS_EX_NOACTIVATE, so outside arrange mode this should never fire.
        // If it does, that is exactly the focus problem this window must not cause: leave a trace.
        Activated += (_, _) =>
        {
            if (!_arranging) Trace.TraceWarning("Overlay: the overlay window was activated (it should never take focus).");
        };
    }

    /// <summary>
    /// Applies the background opacity and the position. A saved position no longer on any connected screen
    /// (an unplugged monitor) falls back to the default place.
    /// </summary>
    public void ApplySettings(OverlaySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        if (_frame is not null)
        {
            _frame.Background = Fade(Find("OverlayScrim"), settings.BackgroundOpacity);
            _frame.BorderBrush = _arranging ? Find("AmberBrush") : Fade(Find("AmberBrush"), settings.BackgroundOpacity);
        }

        Position = settings is { X: int x, Y: int y } && Screens.ScreenFromPoint(new PixelPoint(x + 8, y + 8)) is not null
            ? new PixelPoint(x, y)
            : DefaultPosition;
    }

    /// <summary>Fades the drawn panel in or out. The native window is left alone.</summary>
    public void SetPanelShown(bool shown)
    {
        if (PanelShown == shown) return;
        PanelShown = shown;
        if (_frame is not null) _frame.Opacity = shown ? 1 : 0;
    }

    /// <summary>Turns arrange mode on or off: draggable with a full-strength outline, or click-through again.</summary>
    public void SetArranging(bool arranging)
    {
        if (_arranging == arranging) return;
        _arranging = arranging;
        Cursor = arranging ? new Cursor(StandardCursorType.SizeAll) : Cursor.Default;
        ApplySettings(_settings);
        Win32OverlayStyles.Apply(this, clickThrough: !arranging);
    }

    /// <summary>
    /// <paramref name="brush"/>'s colour at <paramref name="opacity"/> (0..1), replacing any transparency the
    /// palette gave it. Anything but a plain colour, or nothing, is returned as it is.
    /// </summary>
    public static IBrush Fade(IBrush brush, double opacity)
        => brush is ISolidColorBrush { Color: { A: > 0 } c } ? new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B), opacity) : brush;

    /// <summary>Secondary text over the game: the palette's dim ink is made for a solid card and vanishes on a bright scene.</summary>
    protected IBrush SecondaryInk => Fade(Find("Ink"), 0.75);

    private IBrush Find(string key)
        => this.TryFindResource(key, ActualThemeVariant, out var resource) && resource is IBrush brush ? brush : Brushes.Transparent;

    /// <inheritdoc />
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!_arranging || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragStart = Position;
        BeginMoveDrag(e);
        // BeginMoveDrag runs the OS move loop and returns once the button is released.
        if (Position != _dragStart) Moved?.Invoke(Position);
    }

    /// <inheritdoc />
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        // Platforms where the move loop is asynchronous report the end of the drag here instead.
        if (_arranging && Position != _dragStart) Moved?.Invoke(Position);
    }
}
