using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using EDNexus.Core.Overlay.Widgets;
using Nexus.Core.Settings;
using Nexus.UI.Overlay;

namespace EDNexus.App.Views.Overlay;

/// <summary>
/// Draws the heading compass: a scrolling strip of degree ticks and cardinal points under a fixed centre
/// line, the heading in a box below it, and markers for targets (pinned to an edge when out of view).
/// Layout comes from <see cref="CompassStrip"/>; this class only draws it. Every colour is a theme brush.
/// </summary>
internal sealed class CompassWidgetView : Control, IOverlayWidgetView
{
    private const double Inset = 10;          // Strip margin inside the panel.
    private const double LabelTop = 4;
    private const double TickBase = 34;       // Ticks hang up from this line.
    private const double MarkerTop = 37;

    private readonly OverlayWidgetDescriptor _descriptor;
    private CompassWidgetState? _state;
    private double _scale = 1;
    private double _backgroundOpacity = OverlaySettings.DefaultBackgroundOpacity;
    private Brushes? _brushes;

    public CompassWidgetView(OverlayWidgetDescriptor descriptor)
    {
        _descriptor = descriptor;
        IsHitTestVisible = false;
        ApplySize();
    }

    public Control View => this;

    public double Scale
    {
        get => _scale;
        set
        {
            _scale = value;
            ApplySize();
            InvalidateVisual();
        }
    }

    public double BackgroundOpacity
    {
        get => _backgroundOpacity;
        set
        {
            _backgroundOpacity = value;
            _brushes = null;
            InvalidateVisual();
        }
    }

    public void Show(OverlayWidgetState state)
    {
        if (state is not CompassWidgetState compass) return;
        _state = compass;
        InvalidateVisual();
    }

    private void ApplySize()
    {
        Width = _descriptor.Width * _scale;
        Height = _descriptor.Height * _scale;
    }

    public override void Render(DrawingContext context)
    {
        var b = _brushes ??= Brushes.Resolve(this, _backgroundOpacity);
        var w = _descriptor.Width;
        var h = _descriptor.Height;

        using var scale = context.PushTransform(Matrix.CreateScale(_scale, _scale));
        context.DrawRectangle(b.Scrim, b.Frame, new Rect(0.5, 0.5, w - 1, h - 1), 8, 8);

        if (_state is not { } s) return;

        var stripWidth = w - 2 * Inset;
        using (context.PushClip(new Rect(Inset, 0, stripWidth, h)))
        {
            foreach (var t in CompassStrip.Ticks(s.Heading, stripWidth))
            {
                var x = Inset + t.X;
                var (len, pen) = t.Kind switch
                {
                    CompassTickKind.Cardinal => (14.0, t.Degrees == 0 ? b.AccentPen : b.InkPen),
                    CompassTickKind.Major => (9.0, b.InkPen),
                    _ => (5.0, b.DimPen),
                };
                context.DrawLine(pen, new Point(x, TickBase - len), new Point(x, TickBase));

                if (t.Label is { } label)
                {
                    var cardinal = t.Kind == CompassTickKind.Cardinal;
                    var brush = t.Degrees == 0 ? b.Accent : cardinal ? b.Ink : b.Dim;
                    DrawCentred(context, label, cardinal ? 12 : 10, brush, x, LabelTop, cardinal);
                }
            }
        }

        // Fixed centre line and the heading readout under it.
        var cx = w / 2;
        context.DrawLine(b.AccentPen, new Point(cx, LabelTop + 14), new Point(cx, TickBase + 2));
        var readout = Text(CompassStrip.FormatHeading(s.Heading), 12, b.Ink, bold: true);
        var box = new Rect(cx - readout.Width / 2 - 6, TickBase + 3, readout.Width + 12, readout.Height + 2);
        context.DrawRectangle(b.Scrim, b.AccentPen, box, 3, 3);
        context.DrawText(readout, new Point(box.X + 6, box.Y + 1));

        using (context.PushClip(new Rect(Inset, 0, stripWidth, h)))
        {
            foreach (var m in CompassStrip.Place(s.Heading, stripWidth, s.Markers))
                DrawMarker(context, b, Inset + m.X, m, box);
        }
    }

    private void DrawMarker(DrawingContext context, Brushes b, double x, PlacedCompassMarker placed, Rect readout)
    {
        var brush = placed.Marker.Kind switch
        {
            CompassMarkerKind.Sample => b.Warning,
            CompassMarkerKind.PointOfInterest => b.Good,
            _ => b.Accent,
        };

        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            if (placed.Offscreen == 0 && x > readout.X - 5 && x < readout.Right + 5)
            {
                // The readout is in the way below (the target is about dead ahead): point down from above the ticks.
                g.BeginFigure(new Point(x, TickBase - 7), true);
                g.LineTo(new Point(x + 5, TickBase - 14));
                g.LineTo(new Point(x - 5, TickBase - 14));
            }
            else if (placed.Offscreen == 0)
            {
                // A small upward triangle under the ticks.
                g.BeginFigure(new Point(x, MarkerTop), true);
                g.LineTo(new Point(x + 5, MarkerTop + 7));
                g.LineTo(new Point(x - 5, MarkerTop + 7));
            }
            else
            {
                // A chevron at the edge, pointing the way to turn.
                var dir = placed.Offscreen;
                var tip = x + dir * -2;
                g.BeginFigure(new Point(tip, MarkerTop + 4), true);
                g.LineTo(new Point(tip - dir * 7, MarkerTop));
                g.LineTo(new Point(tip - dir * 7, MarkerTop + 8));
            }

            g.EndFigure(true);
        }

        context.DrawGeometry(brush, null, geometry);

        var label = placed.Marker.DistanceMeters is double d
            ? (placed.Marker.Label.Length > 0 ? placed.Marker.Label + " " : "") + CompassStrip.FormatDistance(d)
            : placed.Marker.Label;
        if (label.Length == 0) return;

        var text = Text(label, 9, brush);
        var lx = placed.Offscreen switch
        {
            -1 => x + 9,
            1 => x - 9 - text.Width,
            _ => CompassStrip.LabelLeft(x, text.Width, readout.X, readout.Right),
        };
        context.DrawText(text, new Point(lx, MarkerTop + 7));
    }

    private static void DrawCentred(DrawingContext context, string s, double size, IBrush brush, double x, double y, bool bold)
    {
        var text = Text(s, size, brush, bold);
        context.DrawText(text, new Point(x - text.Width / 2, y));
    }

    private static FormattedText Text(string s, double size, IBrush brush, bool bold = false)
        => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, bold ? FontWeight.Bold : FontWeight.Normal), size, brush);

    /// <summary>The theme brushes this widget draws with, resolved once from the palette (<c>Nexus.UI/Themes/Palettes</c>).</summary>
    private sealed record Brushes(IBrush Scrim, IPen Frame, IBrush Ink, IBrush Dim, IBrush Accent, IBrush Warning, IBrush Good)
    {
        public IPen InkPen { get; } = new Pen(Ink, 1.5);
        public IPen DimPen { get; } = new Pen(Dim, 1);
        public IPen AccentPen { get; } = new Pen(Accent, 1.5);

        public static Brushes Resolve(Control host, double opacity)
        {
            IBrush Find(string key)
                => host.TryFindResource(key, host.ActualThemeVariant, out var r) && r is IBrush brush
                    ? brush
                    : Avalonia.Media.Brushes.Transparent;

            return new Brushes(
                HudPanelWindow.Fade(Find("OverlayScrim"), opacity),
                new Pen(HudPanelWindow.Fade(Find("AmberDim"), opacity), 1),
                Find("Ink"),
                Find("InkDim"),
                Find("AmberBrush"),
                Find("Warning"),
                Find("Good"));
        }
    }
}
