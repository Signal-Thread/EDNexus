using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Nexus.UI.Controls;

/// <summary>
/// Base of the wireframe drawings: three palette brushes, and a drawing worked out once per size and colour rather
/// than on every frame. Decoration only: the figures beside it carry the information.
/// </summary>
public abstract class Hologram : Control
{
    /// <summary>Defines <see cref="Accent"/>.</summary>
    public static readonly StyledProperty<IBrush?> AccentProperty = AvaloniaProperty.Register<Hologram, IBrush?>(nameof(Accent));

    /// <summary>Defines <see cref="Highlight"/>.</summary>
    public static readonly StyledProperty<IBrush?> HighlightProperty = AvaloniaProperty.Register<Hologram, IBrush?>(nameof(Highlight));

    /// <summary>Defines <see cref="Shade"/>.</summary>
    public static readonly StyledProperty<IBrush?> ShadeProperty = AvaloniaProperty.Register<Hologram, IBrush?>(nameof(Shade));

    private readonly List<Shape> _shapes = [];
    private (Size, Color, Color, Color)? _drawnFor;

    static Hologram()
    {
        AffectsRender<Hologram>(AccentProperty, HighlightProperty, ShadeProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<Hologram>(false);
    }

    /// <summary>The main colour.</summary>
    public IBrush? Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    /// <summary>The bright edges.</summary>
    public IBrush? Highlight { get => GetValue(HighlightProperty); set => SetValue(HighlightProperty, value); }

    /// <summary>The dark side: normally the card's own colour.</summary>
    public IBrush? Shade { get => GetValue(ShadeProperty); set => SetValue(ShadeProperty, value); }

    /// <summary>One piece of the drawing.</summary>
    protected readonly record struct Shape(Geometry Geometry, IImmutableBrush? Fill, ImmutablePen? Stroke);

    /// <summary>Forget the drawing, after something other than its size or colours changed.</summary>
    protected void Redraw()
    {
        _drawnFor = null;
        InvalidateVisual();
    }

    /// <summary>Work out the drawing for a size and three colours.</summary>
    protected abstract void Draw(ICollection<Shape> shapes, Size size, Color accent, Color highlight, Color shade);

    /// <inheritdoc />
    public sealed override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Accent is not ISolidColorBrush accent || Highlight is not ISolidColorBrush highlight || Shade is not ISolidColorBrush shade
            || Bounds.Width < 10 || Bounds.Height < 10) return;

        var key = (Bounds.Size, accent.Color, highlight.Color, shade.Color);
        if (_drawnFor != key)
        {
            _shapes.Clear();
            Draw(_shapes, Bounds.Size, accent.Color, highlight.Color, shade.Color);
            _drawnFor = key;
        }
        foreach (var shape in _shapes) context.DrawGeometry(shape.Fill, shape.Stroke, shape.Geometry);
    }

    /// <summary>A colour <paramref name="t"/> of the way from <paramref name="a"/> to <paramref name="b"/>.</summary>
    protected static Color Mix(Color a, Color b, double t, double opacity = 1)
    {
        byte Channel(byte x, byte y) => (byte)Math.Round(x + (y - x) * Math.Clamp(t, 0, 1));
        return new Color((byte)Math.Round(255 * opacity), Channel(a.R, b.R), Channel(a.G, b.G), Channel(a.B, b.B));
    }
}
