using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using EDNexus.Core.Overlay.Widgets;
using Nexus.Core.Settings;
using Nexus.UI.Overlay;

namespace EDNexus.App.Views.Overlay;

/// <summary>
/// Draws the exobiology sampling radar: the commander at the centre (heading up), each earlier sample as a
/// numbered dot with a ring of the genus's minimum distance around it, and the guide's summary underneath.
/// A ring the commander is still inside is drawn in the warning colour; one they have cleared in the good
/// colour. Projection comes from <see cref="SamplingRadar"/>; every colour is a theme brush.
/// </summary>
internal sealed class SamplingRadarView : Control, IOverlayWidgetView
{
    private const double Pad = 10;
    private const double CaptionHeight = 32;

    private readonly OverlayWidgetDescriptor _descriptor;
    private SamplingRadarWidgetState? _state;
    private double _scale = 1;
    private double _backgroundOpacity = OverlaySettings.DefaultBackgroundOpacity;
    private Palette? _palette;

    public SamplingRadarView(OverlayWidgetDescriptor descriptor)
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
            _palette = null;
            InvalidateVisual();
        }
    }

    public void Show(OverlayWidgetState state)
    {
        if (state is not SamplingRadarWidgetState radar) return;
        _state = radar;
        InvalidateVisual();
    }

    private void ApplySize()
    {
        Width = _descriptor.Width * _scale;
        Height = _descriptor.Height * _scale;
    }

    public override void Render(DrawingContext context)
    {
        var p = _palette ??= Palette.Resolve(this, _backgroundOpacity);
        var w = _descriptor.Width;
        var h = _descriptor.Height;

        using var scale = context.PushTransform(Matrix.CreateScale(_scale, _scale));
        context.DrawRectangle(p.Scrim, p.Frame, new Rect(0.5, 0.5, w - 1, h - 1), 8, 8);
        if (_state is not { } s) return;

        var radius = (w - 2 * Pad) / 2;
        var centre = new Point(w / 2, Pad + radius);
        var range = SamplingRadar.RangeMeters(s);

        using (context.PushGeometryClip(new EllipseGeometry(new Rect(centre.X - radius, centre.Y - radius, radius * 2, radius * 2))))
        {
            // Range rings at the required distance and twice it, as a scale reference.
            context.DrawEllipse(null, p.GridPen, centre, radius, radius);
            var reqR = radius * s.RequiredMeters / range;
            context.DrawEllipse(null, p.GridPen, centre, reqR, reqR);

            foreach (var sample in s.Samples)
            {
                var pt = SamplingRadar.Project(sample, s.Heading, s.RequiredMeters, range, radius);
                var at = new Point(centre.X + pt.X, centre.Y + pt.Y);
                var (fill, pen) = sample.Clear switch
                {
                    true => (p.GoodFill, p.GoodPen),
                    false => (p.WarnFill, p.WarnPen),
                    _ => (null, p.GridPen),
                };
                context.DrawEllipse(fill, pen, at, pt.RingRadius, pt.RingRadius);
                context.DrawEllipse(pen.Brush, null, at, 4, 4);
                var label = Text(sample.Stage.ToString(CultureInfo.InvariantCulture), 9, p.Ink, bold: true);
                context.DrawText(label, new Point(at.X + 5, at.Y - label.Height));
            }
        }

        // The commander: a small arrow pointing up (the heading).
        var arrow = new StreamGeometry();
        using (var g = arrow.Open())
        {
            g.BeginFigure(new Point(centre.X, centre.Y - 7), true);
            g.LineTo(new Point(centre.X + 5, centre.Y + 6));
            g.LineTo(new Point(centre.X, centre.Y + 3));
            g.LineTo(new Point(centre.X - 5, centre.Y + 6));
            g.EndFigure(true);
        }
        context.DrawGeometry(p.Accent, null, arrow);

        // Scale note top-left, state and summary under the radar.
        var scaleText = Text($"{Math.Round(range):0} m", 9, p.Dim);
        context.DrawText(scaleText, new Point(Pad, Pad - 2));

        var state = s.Clear switch
        {
            true => ("CLEAR TO SAMPLE", p.Good),
            false => ("TOO CLOSE", p.Warning),
            _ => ("DISTANCE UNKNOWN", p.Dim),
        };
        var stateText = Text(state.Item1, 11, state.Item2, bold: true);
        var captionTop = h - CaptionHeight - 2;
        context.DrawText(stateText, new Point((w - stateText.Width) / 2, captionTop));
        var caption = Text(s.Caption, 9, p.Ink);
        caption.MaxTextWidth = w - 2 * Pad;
        caption.Trimming = TextTrimming.CharacterEllipsis;
        caption.MaxLineCount = 1;
        context.DrawText(caption, new Point((w - Math.Min(caption.Width, w - 2 * Pad)) / 2, captionTop + 16));
    }

    private static FormattedText Text(string s, double size, IBrush brush, bool bold = false)
        => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, bold ? FontWeight.Bold : FontWeight.Normal), size, brush);

    /// <summary>The theme brushes this widget draws with, resolved once from the palette (<c>Nexus.UI/Themes/Palettes</c>).</summary>
    private sealed record Palette(IBrush Scrim, IPen Frame, IBrush Ink, IBrush Dim, IBrush Accent, IBrush Warning, IBrush Good,
        IBrush WarnFill, IBrush GoodFill)
    {
        public IPen GridPen { get; } = new Pen(Dim, 1, new DashStyle([3, 3], 0));
        public IPen WarnPen { get; } = new Pen(Warning, 1.5);
        public IPen GoodPen { get; } = new Pen(Good, 1.5);

        public static Palette Resolve(Control host, double opacity)
        {
            IBrush Find(string key)
                => host.TryFindResource(key, host.ActualThemeVariant, out var r) && r is IBrush brush
                    ? brush
                    : Brushes.Transparent;

            return new Palette(
                HudPanelWindow.Fade(Find("OverlayScrim"), opacity),
                new Pen(HudPanelWindow.Fade(Find("AmberDim"), opacity), 1),
                Find("Ink"),
                Find("InkDim"),
                Find("AmberBrush"),
                Find("Warning"),
                Find("Good"),
                Find("OverlayWarnFill"),
                Find("OverlayGoodFill"));
        }
    }
}
