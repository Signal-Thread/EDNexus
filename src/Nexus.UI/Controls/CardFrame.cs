using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Media;
using Nexus.UI.Dashboard;

namespace Nexus.UI.Controls;

/// <summary>
/// The frame around a card: a rectangle with its top-left and bottom-right corners cut off, a hairline edge and a
/// heavier bracket at each corner. <see cref="Alert"/> lights it, through the pseudo-classes the styles colour.
/// A <see cref="Border"/> can only round its corners, hence a control of its own.
/// </summary>
[PseudoClasses(":warning", ":alarm", ":critical")]
public class CardFrame : Decorator
{
    private const double Chamfer = 13;
    private const double Bracket = 14;

    /// <summary>Defines <see cref="Background"/>.</summary>
    public static readonly StyledProperty<IBrush?> BackgroundProperty = AvaloniaProperty.Register<CardFrame, IBrush?>(nameof(Background));

    /// <summary>Defines <see cref="BorderBrush"/>.</summary>
    public static readonly StyledProperty<IBrush?> BorderBrushProperty = AvaloniaProperty.Register<CardFrame, IBrush?>(nameof(BorderBrush));

    /// <summary>Defines <see cref="CornerBrush"/>.</summary>
    public static readonly StyledProperty<IBrush?> CornerBrushProperty = AvaloniaProperty.Register<CardFrame, IBrush?>(nameof(CornerBrush));

    /// <summary>Defines <see cref="Alert"/>.</summary>
    public static readonly StyledProperty<CardAlert> AlertProperty = AvaloniaProperty.Register<CardFrame, CardAlert>(nameof(Alert));

    static CardFrame() => AffectsRender<CardFrame>(BackgroundProperty, BorderBrushProperty, CornerBrushProperty, AlertProperty);

    /// <summary>Fill inside the frame.</summary>
    public IBrush? Background { get => GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }

    /// <summary>The edge.</summary>
    public IBrush? BorderBrush { get => GetValue(BorderBrushProperty); set => SetValue(BorderBrushProperty, value); }

    /// <summary>The corner brackets.</summary>
    public IBrush? CornerBrush { get => GetValue(CornerBrushProperty); set => SetValue(CornerBrushProperty, value); }

    /// <summary>How the frame is lit.</summary>
    public CardAlert Alert { get => GetValue(AlertProperty); set => SetValue(AlertProperty, value); }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != AlertProperty) return;
        PseudoClasses.Set(":warning", Alert == CardAlert.Warning);
        PseudoClasses.Set(":alarm", Alert == CardAlert.Alarm);
        PseudoClasses.Set(":critical", Alert == CardAlert.Critical);
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var (w, h) = (Bounds.Width - 1, Bounds.Height - 1);
        if (w <= 0 || h <= 0) return;
        var cut = Math.Min(Chamfer, Math.Min(w, h) / 2);
        var arm = Math.Min(Bracket, Math.Min(w, h) / 2 - cut);

        using var _ = context.PushTransform(Matrix.CreateTranslation(0.5, 0.5));
        var frame = Line(true, new(cut, 0), new(w, 0), new(w, h - cut), new(w - cut, h), new(0, h), new(0, cut));

        // A soft glow, drawn as widening strokes: a blur effect would redraw the whole card's content.
        if (Alert is CardAlert.Warning or CardAlert.Critical)
        {
            foreach (var (width, opacity) in new[] { (12d, 0.07), (8d, 0.10), (4d, 0.20) })
            {
                using var __ = context.PushOpacity(opacity);
                context.DrawGeometry(null, new Pen(BorderBrush, width), frame);
            }
        }

        var lit = Alert is CardAlert.Warning or CardAlert.Critical;
        context.DrawGeometry(Background, new Pen(BorderBrush, lit ? 2 : 1), frame);

        var corner = new Pen(CornerBrush, 2);
        context.DrawGeometry(null, corner, Line(false, new(0, cut + arm), new(0, cut), new(cut, 0), new(cut + arm, 0)));
        context.DrawGeometry(null, corner, Line(false, new(w, h - cut - arm), new(w, h - cut), new(w - cut, h), new(w - cut - arm, h)));
        var small = Math.Min(8, Math.Min(w, h) / 2);
        context.DrawGeometry(null, corner, Line(false, new(w - small, 0), new(w, 0), new(w, small)));
        context.DrawGeometry(null, corner, Line(false, new(small, h), new(0, h), new(0, h - small)));
    }

    private static PolylineGeometry Line(bool closed, params Point[] points)
        => new(closed ? [.. points, points[0], points[1]] : points, closed);
}
