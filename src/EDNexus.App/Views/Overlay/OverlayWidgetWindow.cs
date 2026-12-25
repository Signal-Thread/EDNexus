using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using EDNexus.Core.Overlay.Widgets;
using Nexus.UI.Overlay;

namespace EDNexus.App.Views.Overlay;

/// <summary>
/// A small, transparent, click-through, topmost window holding one overlay widget. Like the text panel it
/// has a fixed size (set from the widget's size and scale, changed only when the commander changes the
/// scale) and never takes focus. In arrange mode it stops being click-through and can be dragged.
/// </summary>
internal sealed class OverlayWidgetWindow : Window
{
    private readonly IOverlayWidgetView _view;
    private readonly Border _frame;
    private bool _arranging;
    private PixelPoint _dragStart;

    public OverlayWidgetWindow(OverlayWidgetDescriptor descriptor, IOverlayWidgetView view)
    {
        Descriptor = descriptor;
        _view = view;
        Title = "EDNexus Overlay · " + descriptor.DisplayName;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        WindowDecorations = WindowDecorations.None;
        ShowActivated = false;
        ShowInTaskbar = false;
        CanResize = false;
        Topmost = true;
        Focusable = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SizeToContent = SizeToContent.Manual;

        // The dashed outline only shows in arrange mode, so the commander can see the widget's full extent.
        _frame = new Border { Child = view.View, BorderThickness = new Thickness(0) };
        if (this.TryFindResource("AmberBrush", out var accent) && accent is IBrush brush) _frame.BorderBrush = brush;
        Content = _frame;
        ApplyScale(view.Scale);

        Opened += (_, _) => Win32OverlayStyles.Apply(this, clickThrough: !_arranging);
    }

    /// <summary>The widget this window shows.</summary>
    public OverlayWidgetDescriptor Descriptor { get; }

    /// <summary>The snapshot last drawn, so an unchanged one can be skipped.</summary>
    public OverlayWidgetState? LastState { get; private set; }

    /// <summary>Called with the new top-left screen position after the commander drags the widget.</summary>
    public Action<PixelPoint>? Moved { get; set; }

    /// <summary>Draw a snapshot, unless it is the same as the last one.</summary>
    public void ShowState(OverlayWidgetState state)
    {
        if (LastState is not null && state.SameAs(LastState)) return;
        LastState = state;
        _view.Show(state);
    }

    /// <summary>Resize to the widget's size at <paramref name="scale"/>. Only on a settings change, never per tick.</summary>
    public void ApplyScale(double scale)
    {
        if (Math.Abs(_view.Scale - scale) > 1e-6) _view.Scale = scale;
        var border = _arranging ? 2 : 0;
        Width = Descriptor.Width * scale + border * 2;
        Height = Descriptor.Height * scale + border * 2;
    }

    /// <summary>Set how solid the widget's background is, 0..1.</summary>
    public void ApplyBackgroundOpacity(double opacity) => _view.BackgroundOpacity = opacity;

    /// <summary>Turn arrange mode on or off: draggable with an outline, or click-through again.</summary>
    public void SetArranging(bool arranging)
    {
        if (_arranging == arranging) return;
        _arranging = arranging;
        _frame.BorderThickness = new Thickness(arranging ? 2 : 0);
        Cursor = arranging ? new Cursor(StandardCursorType.SizeAll) : Cursor.Default;
        ApplyScale(_view.Scale);
        Win32OverlayStyles.Apply(this, clickThrough: !arranging);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!_arranging || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragStart = Position;
        BeginMoveDrag(e);
        // BeginMoveDrag runs the OS move loop and returns once the button is released.
        if (Position != _dragStart) Moved?.Invoke(Position);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        // Platforms where the move loop is asynchronous report the end of the drag here instead.
        if (_arranging && Position != _dragStart) Moved?.Invoke(Position);
    }
}
