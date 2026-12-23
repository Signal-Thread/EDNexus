using System.Numerics;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Nexus.UI.Controls;

/// <summary>
/// A planet as a dotted globe. <see cref="Seed"/> picks its made-up continents, so each body looks different but
/// always the same; they are not the body's real surface.
/// </summary>
public class HologramPlanet : Hologram
{
    /// <summary>Defines <see cref="Seed"/>.</summary>
    public static readonly StyledProperty<string?> SeedProperty = AvaloniaProperty.Register<HologramPlanet, string?>(nameof(Seed));

    /// <summary>The body's name.</summary>
    public string? Seed { get => GetValue(SeedProperty); set => SetValue(SeedProperty, value); }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SeedProperty) Redraw();
    }

    /// <summary>The same number for the same text on every run (string.GetHashCode is not).</summary>
    internal static int StableSeed(string? text)
        => unchecked((int)(text ?? "").Aggregate(2166136261u, (hash, c) => (hash ^ c) * 16777619u));

    /// <inheritdoc />
    protected override void Draw(ICollection<Shape> shapes, Size size, Color accent, Color highlight, Color shade)
    {
        var radius = Math.Min(size.Width, size.Height) / 2 - 2;
        var center = new Point(size.Width / 2, size.Height / 2);
        var tilt = Matrix4x4.CreateRotationZ(.3f) * Matrix4x4.CreateRotationX(.42f);

        shapes.Add(new Shape(new EllipseGeometry(new Rect(center.X - radius, center.Y - radius, radius * 2, radius * 2)),
            new ImmutableSolidColorBrush(Mix(shade, accent, .16)), Pen(highlight, .7, 1.2)));

        var random = new Random(StableSeed(Seed));
        float Between(float low, float high) => low + random.NextSingle() * (high - low);
        var waves = Enumerable.Range(0, 14)
            .Select(_ => (Along: Vector3.Normalize(new Vector3(Between(-1, 1), Between(-1, 1), Between(-1, 1)) + new Vector3(1e-3f)),
                Rate: Between(1.5f, 6), Phase: Between(0, 6)))
            .ToArray();
        float Height(Vector3 p) => waves.Sum(w => MathF.Sin(w.Rate * 2 * Vector3.Dot(p, w.Along) + w.Phase) / MathF.Sqrt(w.Rate));

        var count = (int)Math.Clamp(radius * 32, 600, 5200);
        var (sea, land, peak) = (new StreamGeometry(), new StreamGeometry(), new StreamGeometry());
        using (var seaDots = sea.Open())
        using (var landDots = land.Open())
        using (var peakDots = peak.Open())
        {
            for (var i = 0; i < count; i++)
            {
                // Evenly spread points: a golden-angle spiral from pole to pole.
                var y = 1 - 2 * (i + .5f) / count;
                var (s, c) = MathF.SinCos(i * 2.399963f);
                var ring = MathF.Sqrt(1 - y * y);
                var p = new Vector3(ring * c, y, ring * s);
                var q = Vector3.Transform(p, tilt);
                if (q.Z < .02f) continue;
                var at = new Point(center.X + q.X * radius, center.Y - q.Y * radius);
                var height = Height(p);
                if (height > 1.3f) Dot(peakDots, at, .95);
                else if (height > .1f) Dot(landDots, at, .75);
                else if (i % 4 == 0) Dot(seaDots, at, .45);
            }
        }
        shapes.Add(new Shape(sea, new ImmutableSolidColorBrush(Mix(accent, accent, 0, .5)), null));
        shapes.Add(new Shape(land, new ImmutableSolidColorBrush(Mix(accent, accent, 0, .85)), null));
        shapes.Add(new Shape(peak, new ImmutableSolidColorBrush(highlight), null));

        var grid = new StreamGeometry();
        using (var g = grid.Open())
        {
            for (var lat = -60; lat <= 60; lat += 30)
            {
                var (s, c) = MathF.SinCos(lat * MathF.PI / 180);
                Trace(g, Enumerable.Range(0, 41).Select(t => new Vector3(c * MathF.Cos(t / 40f * MathF.Tau), s, c * MathF.Sin(t / 40f * MathF.Tau))));
            }
            for (var lon = 0; lon < 360; lon += 30)
            {
                var (s, c) = MathF.SinCos(lon * MathF.PI / 180);
                Trace(g, Enumerable.Range(-15, 31).Select(t => t * 6 * MathF.PI / 180)
                    .Select(t => new Vector3(MathF.Cos(t) * c, MathF.Sin(t), MathF.Cos(t) * s)));
            }
        }
        shapes.Add(new Shape(grid, null, Pen(highlight, .3, .6)));

        // The part of a line on the near side.
        void Trace(StreamGeometryContext g, IEnumerable<Vector3> line)
        {
            var drawing = false;
            foreach (var q in line.Select(p => Vector3.Transform(p, tilt)))
            {
                var at = new Point(center.X + q.X * radius, center.Y - q.Y * radius);
                if (q.Z > 0 && drawing) g.LineTo(at);
                else if (q.Z > 0) g.BeginFigure(at, false);
                else if (drawing) g.EndFigure(false);
                drawing = q.Z > 0;
            }
            if (drawing) g.EndFigure(false);
        }
    }

    private static ImmutablePen Pen(Color color, double opacity, double width)
        => new(new ImmutableSolidColorBrush(Mix(color, color, 0, opacity)), width);

    private static void Dot(StreamGeometryContext g, Point at, double half)
    {
        g.BeginFigure(new Point(at.X - half, at.Y - half), true);
        g.LineTo(new Point(at.X + half, at.Y - half));
        g.LineTo(new Point(at.X + half, at.Y + half));
        g.LineTo(new Point(at.X - half, at.Y + half));
        g.EndFigure(true);
    }
}
