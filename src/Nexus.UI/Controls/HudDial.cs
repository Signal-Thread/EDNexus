using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Media;

namespace Nexus.UI.Controls;

/// <summary>
/// A round gauge: a segmented ring lit up to <see cref="Fraction"/>, the figure in the middle and what it is below.
/// Without a fraction only the unlit ring and the text show, so "not known" never looks like "empty".
/// </summary>
[PseudoClasses(":warning")]
public class HudDial : Control
{
    private const int Segments = 30;
    private const double Start = 135, Sweep = 270;

    /// <summary>Defines <see cref="Fraction"/>.</summary>
    public static readonly StyledProperty<double?> FractionProperty = AvaloniaProperty.Register<HudDial, double?>(nameof(Fraction));

    /// <summary>Defines <see cref="Text"/>.</summary>
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<HudDial, string?>(nameof(Text));

    /// <summary>Defines <see cref="Caption"/>.</summary>
    public static readonly StyledProperty<string?> CaptionProperty = AvaloniaProperty.Register<HudDial, string?>(nameof(Caption));

    /// <summary>Defines <see cref="IsWarning"/>.</summary>
    public static readonly StyledProperty<bool> IsWarningProperty = AvaloniaProperty.Register<HudDial, bool>(nameof(IsWarning));

    /// <summary>Defines <see cref="Accent"/>.</summary>
    public static readonly StyledProperty<IBrush?> AccentProperty = AvaloniaProperty.Register<HudDial, IBrush?>(nameof(Accent));

    /// <summary>Defines <see cref="Tip"/>.</summary>
    public static readonly StyledProperty<IBrush?> TipProperty = AvaloniaProperty.Register<HudDial, IBrush?>(nameof(Tip));

    /// <summary>Defines <see cref="Track"/>.</summary>
    public static readonly StyledProperty<IBrush?> TrackProperty = AvaloniaProperty.Register<HudDial, IBrush?>(nameof(Track));

    /// <summary>Defines <see cref="Ink"/>.</summary>
    public static readonly StyledProperty<IBrush?> InkProperty = AvaloniaProperty.Register<HudDial, IBrush?>(nameof(Ink));

    /// <summary>Defines <see cref="CaptionInk"/>.</summary>
    public static readonly StyledProperty<IBrush?> CaptionInkProperty = AvaloniaProperty.Register<HudDial, IBrush?>(nameof(CaptionInk));

    /// <summary>Defines <see cref="FontFamily"/>.</summary>
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = AvaloniaProperty.Register<HudDial, FontFamily>(nameof(FontFamily), FontFamily.Default);

    static HudDial() => AffectsRender<HudDial>(FractionProperty, TextProperty, CaptionProperty, IsWarningProperty,
        AccentProperty, TipProperty, TrackProperty, InkProperty, CaptionInkProperty, FontFamilyProperty);

    /// <summary>How much of the ring is lit, 0..1; null when it is not known.</summary>
    public double? Fraction { get => GetValue(FractionProperty); set => SetValue(FractionProperty, value); }

    /// <summary>The figure in the middle.</summary>
    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }

    /// <summary>What the figure is.</summary>
    public string? Caption { get => GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }

    /// <summary>Whether the figure needs attention.</summary>
    public bool IsWarning { get => GetValue(IsWarningProperty); set => SetValue(IsWarningProperty, value); }

    /// <summary>The lit part of the ring.</summary>
    public IBrush? Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    /// <summary>The last lit segment.</summary>
    public IBrush? Tip { get => GetValue(TipProperty); set => SetValue(TipProperty, value); }

    /// <summary>The unlit part of the ring.</summary>
    public IBrush? Track { get => GetValue(TrackProperty); set => SetValue(TrackProperty, value); }

    /// <summary>The figure's colour.</summary>
    public IBrush? Ink { get => GetValue(InkProperty); set => SetValue(InkProperty, value); }

    /// <summary>The caption's colour.</summary>
    public IBrush? CaptionInk { get => GetValue(CaptionInkProperty); set => SetValue(CaptionInkProperty, value); }

    /// <summary>The font of both texts.</summary>
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    /// <summary>How many of the ring's segments are lit: at least one for anything above zero, all only when full.</summary>
    internal static int LitSegments(double? fraction)
    {
        if (fraction is not { } f || !double.IsFinite(f) || f <= 0) return 0;
        return f >= 1 ? Segments : Math.Clamp((int)Math.Round(f * Segments), 1, Segments - 1);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsWarningProperty) PseudoClasses.Set(":warning", IsWarning);
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize) => new(92, 92);

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size < 20) return;
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var ring = Math.Max(4, size * 0.075);
        var radius = size / 2 - ring / 2 - 3;

        var lit = LitSegments(Fraction);
        const double step = Sweep / Segments;
        for (var i = 0; i < Segments; i++)
        {
            var brush = i >= lit ? Track : i == lit - 1 ? Tip : Accent;
            context.DrawGeometry(null, new Pen(brush, ring), Arc(center, radius, Start + i * step + 0.9, step - 1.8));
        }
        using (context.PushOpacity(0.5))
            context.DrawGeometry(null, new Pen(Accent), Arc(center, size / 2 - 1, Start, Sweep));

        var value = Format(Text, size * 0.24, FontWeight.SemiBold, Ink);
        context.DrawText(value, new Point(center.X - value.Width / 2, center.Y - value.Height / 2));
        var caption = Format(Caption, Math.Max(10, size * 0.13), FontWeight.SemiBold, CaptionInk);
        context.DrawText(caption, new Point(center.X - caption.Width / 2, center.Y + size * 0.5 - caption.Height));
    }

    private FormattedText Format(string? text, double size, FontWeight weight, IBrush? brush)
        => new(text ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily, FontStyle.Normal, weight), size, brush);

    private static StreamGeometry Arc(Point center, double radius, double from, double sweep)
    {
        Point At(double degrees)
        {
            var a = degrees * Math.PI / 180;
            return new Point(center.X + radius * Math.Cos(a), center.Y + radius * Math.Sin(a));
        }

        var geometry = new StreamGeometry();
        using var g = geometry.Open();
        g.BeginFigure(At(from), false);
        g.ArcTo(At(from + sweep), new Size(radius, radius), 0, sweep > 180, SweepDirection.Clockwise);
        g.EndFigure(false);
        return geometry;
    }

    /// <summary>Reads the dial out as its caption and figure, as the text rows it stands in for were.</summary>
    private sealed class Peer(HudDial dial) : ControlAutomationPeer(dial)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
        protected override string GetNameCore() => base.GetNameCore() is { Length: > 0 } name ? name : $"{dial.Caption} {dial.Text}";
        protected override bool IsContentElementCore() => true;
        protected override bool IsControlElementCore() => true;
    }
}
