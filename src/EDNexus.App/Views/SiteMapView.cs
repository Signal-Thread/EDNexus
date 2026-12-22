using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using EDNexus.App.Resources;
using EDNexus.Core.SiteSurveys;

namespace EDNexus.App.Views;

/// <summary>
/// Draws a <see cref="SiteMap"/>: north up, the site's logged position as a cross in the middle, each
/// recorded point as a numbered dot and the commander as an arrow (a ring when the heading is unknown).
/// Layout comes from Core; every colour is a theme brush.
/// </summary>
public sealed class SiteMapView : Control
{
    /// <summary>What to draw; null draws an empty frame.</summary>
    public static readonly StyledProperty<SiteMap?> MapProperty = AvaloniaProperty.Register<SiteMapView, SiteMap?>(nameof(Map));

    static SiteMapView() => AffectsRender<SiteMapView>(MapProperty);

    /// <inheritdoc cref="MapProperty"/>
    public SiteMap? Map
    {
        get => GetValue(MapProperty);
        set => SetValue(MapProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var (w, h) = (Bounds.Width, Bounds.Height);
        if (w < 40 || h < 40) return;
        var ink = Find("Ink");
        var dim = Find("InkDim");
        var frame = new Rect(0.5, 0.5, w - 1, h - 1);
        context.DrawRectangle(Find("SurfaceField"), new Pen(Find("CardBorder")), frame, 4, 4);
        if (Map is not { } map) return;

        using var clip = context.PushClip(frame);
        var centre = new Point(w / 2, h / 2);
        var radius = Math.Min(w, h) / 2 - 12;
        var scale = radius / map.RangeMeters;
        Point At(double east, double north) => new(centre.X + east * scale, centre.Y - north * scale);

        // Two range rings as the scale; their distances go in the corner, clear of the points.
        var grid = new Pen(Find("CardBorder"), 1, new DashStyle([3, 3], 0));
        context.DrawEllipse(null, grid, centre, radius / 2, radius / 2);
        context.DrawEllipse(null, grid, centre, radius, radius);
        var rings = map.ScaleKnown ? SiteSurveysStrings.MapRings(map.RangeMeters / 2, map.RangeMeters) : SiteSurveysStrings.MapNoScale;
        context.DrawText(Text(rings, 10, dim), new Point(8, h - 20));
        var north = Text(SiteSurveysStrings.MapNorth, 11, dim, bold: true);
        context.DrawText(north, new Point(centre.X - north.Width / 2, 1));

        var cross = new Pen(dim, 1.5);
        context.DrawLine(cross, centre - new Point(5, 0), centre + new Point(5, 0));
        context.DrawLine(cross, centre - new Point(0, 5), centre + new Point(0, 5));

        var accent = Find("AmberBrush");
        foreach (var p in map.Points)
        {
            var at = At(p.East, p.North);
            context.DrawEllipse(p.Kind == SitePointKind.Hazard ? Find("Bad") : accent, null, at, 4, 4);
            var label = Text(p.Number.ToString(CultureInfo.CurrentCulture), 11, ink, bold: true);
            context.DrawText(label, new Point(at.X + 6, at.Y - label.Height / 2));
        }

        if (map.Commander is not { } me) return;
        var here = At(me.East, me.North);
        var good = Find("Good");
        if (me.Heading is not double heading)
        {
            context.DrawEllipse(null, new Pen(good, 2), here, 5, 5);
            return;
        }
        var arrow = new StreamGeometry();
        using (var g = arrow.Open())
        {
            g.BeginFigure(new Point(0, -8), true);
            g.LineTo(new Point(6, 7));
            g.LineTo(new Point(0, 3));
            g.LineTo(new Point(-6, 7));
            g.EndFigure(true);
        }
        using (context.PushTransform(Matrix.CreateRotation(heading * Math.PI / 180) * Matrix.CreateTranslation(here.X, here.Y)))
            context.DrawGeometry(me.Outside ? null : good, new Pen(good, 1.5), arrow);
    }

    private IBrush Find(string key)
        => this.TryFindResource(key, ActualThemeVariant, out var r) && r is IBrush brush ? brush : Brushes.Transparent;

    private static FormattedText Text(string s, double size, IBrush brush, bool bold = false)
        => new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, bold ? FontWeight.Bold : FontWeight.Normal), size, brush);
}
