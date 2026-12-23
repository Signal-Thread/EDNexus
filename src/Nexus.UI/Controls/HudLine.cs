using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Nexus.UI.Controls;

/// <summary>The stepped line that closes the window header: low under the product name, then up and across.</summary>
public class HudLine : Control
{
    private const double StepAt = 0.24;

    /// <summary>Defines <see cref="Stroke"/>.</summary>
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<HudLine, IBrush?>(nameof(Stroke));

    /// <summary>Defines <see cref="Fill"/>.</summary>
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<HudLine, IBrush?>(nameof(Fill));

    static HudLine()
    {
        AffectsRender<HudLine>(StrokeProperty, FillProperty);
        HeightProperty.OverrideDefaultValue<HudLine>(9);
        IsHitTestVisibleProperty.OverrideDefaultValue<HudLine>(false);
    }

    /// <summary>The line.</summary>
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    /// <summary>The header's own colour, filled above the line.</summary>
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var (w, h) = (Bounds.Width, Bounds.Height);
        if (w <= 0 || h <= 2) return;
        var (low, high) = (h - 1, 1d);
        var step = w * StepAt;
        Point[] line = [new(0, low), new(step, low), new(step + low - high, high), new(w, high)];
        context.DrawGeometry(Fill, null, new PolylineGeometry([.. line, new(w, 0), new(0, 0)], true));
        using (context.PushOpacity(0.45))
            context.DrawGeometry(null, new Pen(Stroke), new PolylineGeometry(line, false));
        context.DrawLine(new Pen(Stroke, 2), new Point(0, low), new Point(step, low));
    }
}
