using System.Numerics;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Nexus.UI.Controls;

/// <summary>Which of the two made-up ships to draw. Neither is a ship from any game.</summary>
public enum HologramShipModel
{
    /// <summary>A narrow fighter with swept wings.</summary>
    Interceptor,

    /// <summary>A broad, blunt explorer with side pods.</summary>
    Explorer,
}

/// <summary>A generic ship as a shaded wireframe, seen from a chosen angle.</summary>
public class HologramShip : Hologram
{
    /// <summary>Defines <see cref="Model"/>.</summary>
    public static readonly StyledProperty<HologramShipModel> ModelProperty = AvaloniaProperty.Register<HologramShip, HologramShipModel>(nameof(Model));

    /// <summary>Defines <see cref="Yaw"/>.</summary>
    public static readonly StyledProperty<double> YawProperty = AvaloniaProperty.Register<HologramShip, double>(nameof(Yaw), -35);

    /// <summary>Defines <see cref="Pitch"/>.</summary>
    public static readonly StyledProperty<double> PitchProperty = AvaloniaProperty.Register<HologramShip, double>(nameof(Pitch), 30);

    /// <summary>The ship to draw.</summary>
    public HologramShipModel Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }

    /// <summary>Degrees turned to the side; 0 has the nose towards the viewer, or down when seen from above.</summary>
    public double Yaw { get => GetValue(YawProperty); set => SetValue(YawProperty, value); }

    /// <summary>Degrees seen from above; 90 looks straight down.</summary>
    public double Pitch { get => GetValue(PitchProperty); set => SetValue(PitchProperty, value); }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ModelProperty || change.Property == YawProperty || change.Property == PitchProperty) Redraw();
    }

    /// <inheritdoc />
    protected override void Draw(ICollection<Shape> shapes, Size size, Color accent, Color highlight, Color shade)
    {
        const float distance = 26;
        var turn = Matrix4x4.CreateRotationY((float)(Yaw * Math.PI / 180)) * Matrix4x4.CreateRotationX((float)(Pitch * Math.PI / 180));
        Vector3 Project(Vector3 p)
        {
            var q = Vector3.Transform(p, turn);
            var s = distance / (distance - q.Z);
            return new Vector3(q.X * s, q.Y * s, q.Z);
        }

        var faces = ShipMeshes.Get(Model).Select(f => (Points: f.Points.Select(Project).ToArray(), f.Part)).ToList();
        var all = faces.SelectMany(f => f.Points).ToList();
        var (minX, maxX, minY, maxY) = (all.Min(p => p.X), all.Max(p => p.X), all.Min(p => p.Y), all.Max(p => p.Y));
        var scale = Math.Min((size.Width - 4) / (maxX - minX), (size.Height - 4) / (maxY - minY));
        Point Place(Vector3 p) => new(
            size.Width / 2 + (p.X - (minX + maxX) / 2) * scale,
            size.Height / 2 - (p.Y - (minY + maxY) / 2) * scale);

        var light = Vector3.Normalize(new Vector3(-0.4f, 0.8f, 0.5f));
        var line = Math.Clamp(scale / 30, 0.35, 0.9);
        // Far faces first, so near ones cover them.
        foreach (var (points, part) in faces.OrderBy(f => f.Points.Average(p => p.Z)))
        {
            var normal = Normal(points);
            if (normal.Z < 0) normal = -normal;
            var lit = Math.Max(0, Vector3.Dot(normal, light));
            var edge = Math.Pow(1 - normal.Z, 2);
            var glows = part == MeshPart.Engine;
            var tone = 0.05 + 0.26 * lit + 0.42 * edge + (part == MeshPart.Glass ? 0.2 : 0);
            shapes.Add(new Shape(
                new PolylineGeometry(points.Append(points[0]).Select(Place), true),
                new ImmutableSolidColorBrush(glows ? highlight : Mix(shade, accent, tone, 0.92)),
                new ImmutablePen(new ImmutableSolidColorBrush(glows ? highlight : Mix(accent, highlight, 0.1 + 0.6 * edge, 0.8)), line)));
        }
    }

    private static Vector3 Normal(Vector3[] p)
    {
        var n = Vector3.Cross(p[1] - p[0], p[2] - p[0]);
        if (n.LengthSquared() < 1e-9f && p.Length > 3) n = Vector3.Cross(p[2] - p[1], p[3] - p[1]);
        return n.LengthSquared() < 1e-9f ? Vector3.UnitZ : Vector3.Normalize(n);
    }
}

/// <summary>What a face belongs to, for its colour.</summary>
internal enum MeshPart { Hull, Glass, Engine }

/// <summary>One flat face. X is right, Y up, Z towards the nose.</summary>
internal readonly record struct MeshFace(Vector3[] Points, MeshPart Part);

/// <summary>The two ships, built once from cross-sections joined along their length.</summary>
internal static class ShipMeshes
{
    private static readonly Lazy<IReadOnlyList<MeshFace>> Interceptor = new(BuildInterceptor);
    private static readonly Lazy<IReadOnlyList<MeshFace>> Explorer = new(BuildExplorer);

    public static IReadOnlyList<MeshFace> Get(HologramShipModel model)
        => model == HologramShipModel.Explorer ? Explorer.Value : Interceptor.Value;

    private static List<MeshFace> BuildInterceptor()
    {
        var faces = new List<MeshFace>();
        (float Z, float W, float Up, float Down)[] hull =
        [
            (6.4f, .12f, .08f, .1f), (5.6f, .42f, .26f, .28f), (4.4f, .72f, .44f, .42f), (3f, .95f, .62f, .52f), (1.5f, 1.12f, .74f, .6f),
            (0, 1.25f, .78f, .66f), (-1.6f, 1.3f, .74f, .66f), (-3.2f, 1.15f, .62f, .58f), (-4.2f, .85f, .46f, .44f),
        ];
        Loft(faces, hull.Select(s => Ring(0, 0, s.Z, s.W, s.Up, s.Down)));
        (float Z, float W, float Up, float Y)[] canopy = [(3.9f, .2f, .1f, .42f), (3.2f, .42f, .42f, .5f), (2.2f, .5f, .62f, .6f), (1.1f, .46f, .56f, .66f), (0, .3f, .24f, .7f)];
        Loft(faces, canopy.Select(s => Ring(0, s.Y, s.Z, s.W, s.Up, .1f, 8, .8f)), MeshPart.Glass);

        var side = new List<MeshFace>();
        (float Z, float W, float H)[] nacelle = [(1.6f, .34f, .36f), (1.1f, .5f, .48f), (-.6f, .6f, .56f), (-2.6f, .6f, .54f), (-4f, .5f, .46f), (-4.7f, .42f, .38f)];
        Loft(side, nacelle.Select(s => Ring(1.75f, -.12f, s.Z, s.W, s.H, s.H)));
        Loft(side, [Ring(1.75f, -.12f, -4.7f, .32f, .32f, .32f), Ring(1.75f, -.12f, -5.1f, .26f, .26f, .26f)], MeshPart.Engine);
        Slab(side, new(2.1f, -.12f, 1), new(2.1f, -.12f, -2.9f), new(5.6f, -.62f, -2.2f), new(5.6f, -.62f, -3.7f), .17f, .05f, 5);
        Slab(side, new(1, .05f, 4), new(1, .05f, 2.4f), new(2.5f, 0, 2.5f), new(2.5f, 0, 1.9f), .09f, .03f, 2);
        Slab(side, new(1.7f, .35f, -2), new(1.7f, .35f, -4.2f), new(2.35f, 1.9f, -3.7f), new(2.35f, 1.9f, -4.7f), .09f, .03f, 3);
        (float Z, float W)[] gun = [(1.6f, .05f), (1.5f, .07f), (-.8f, .09f), (-1f, .16f), (-2.4f, .16f)];
        Loft(side, gun.Select(s => Ring(4.1f, -.55f, s.Z, s.W, s.W, s.W, 6)));
        AddBothSides(faces, side);
        return faces;
    }

    private static List<MeshFace> BuildExplorer()
    {
        var faces = new List<MeshFace>();
        (float Z, float W, float Up, float Down)[] hull =
        [
            (6f, .5f, .12f, .12f), (5f, 1.15f, .4f, .3f), (3.5f, 1.7f, .66f, .45f), (1.6f, 2.1f, .86f, .55f),
            (-.6f, 2.4f, .92f, .62f), (-2.8f, 2.35f, .86f, .62f), (-4.4f, 1.9f, .66f, .55f),
        ];
        Loft(faces, hull.Select(s => Ring(0, 0, s.Z, s.W, s.Up, s.Down, 12, .5f)));
        (float Z, float W, float Up, float Y)[] canopy = [(4.4f, .5f, .1f, .45f), (3.6f, .85f, .42f, .5f), (2.4f, .95f, .62f, .62f), (1.2f, .8f, .5f, .78f), (.4f, .5f, .2f, .85f)];
        Loft(faces, canopy.Select(s => Ring(0, s.Y, s.Z, s.W, s.Up, .1f, 10, .7f)), MeshPart.Glass);

        var side = new List<MeshFace>();
        Slab(side, new(2.1f, 0, 2.6f), new(2.1f, 0, -3.6f), new(4.4f, -.25f, .4f), new(4.4f, -.25f, -3.2f), .3f, .2f, 3);
        (float Z, float W, float H)[] pod = [(1.6f, .16f, .14f), (1f, .42f, .34f), (-1f, .55f, .44f), (-3.4f, .55f, .44f), (-4.6f, .42f, .34f)];
        Loft(side, pod.Select(s => Ring(4.6f, -.25f, s.Z, s.W, s.H, s.H)));
        Loft(side, [Ring(4.6f, -.25f, -4.6f, .3f, .3f, .3f), Ring(4.6f, -.25f, -5f, .24f, .24f, .24f)], MeshPart.Engine);
        Loft(side, [Ring(1, 0, -4.4f, .4f, .4f, .4f), Ring(1, 0, -5f, .32f, .32f, .32f)], MeshPart.Engine);
        Slab(side, new(1.5f, .7f, -2.2f), new(1.5f, .7f, -4.2f), new(1.9f, 1.9f, -3.8f), new(1.9f, 1.9f, -4.9f), .1f, .04f, 3);
        AddBothSides(faces, side);
        return faces;
    }

    /// <summary>A closed cross-section at <paramref name="z"/>; a lower <paramref name="power"/> makes it boxier.</summary>
    private static Vector3[] Ring(float x, float y, float z, float width, float up, float down, int count = 10, float power = .62f)
    {
        var points = new Vector3[count];
        for (var i = 0; i < count; i++)
        {
            var (s, c) = MathF.SinCos(MathF.Tau * (i + .5f) / count);
            points[i] = new Vector3(
                x + width * MathF.CopySign(MathF.Pow(MathF.Abs(c), power), c),
                y + (s > 0 ? up : down) * MathF.CopySign(MathF.Pow(MathF.Abs(s), power), s),
                z);
        }
        return points;
    }

    /// <summary>Join cross-sections into a skin, closed at both ends.</summary>
    private static void Loft(List<MeshFace> faces, IEnumerable<Vector3[]> sections, MeshPart part = MeshPart.Hull)
    {
        var rings = sections.ToList();
        for (var r = 1; r < rings.Count; r++)
        {
            var (a, b) = (rings[r - 1], rings[r]);
            for (var i = 0; i < a.Length; i++)
            {
                var j = (i + 1) % a.Length;
                faces.Add(new MeshFace([a[i], a[j], b[j], b[i]], part));
            }
        }
        faces.Add(new MeshFace(rings[0], part));
        faces.Add(new MeshFace(rings[^1], part));
    }

    /// <summary>A thin wing or fin from its root's leading and trailing points to its tip's.</summary>
    private static void Slab(List<MeshFace> faces, Vector3 rootFront, Vector3 rootBack, Vector3 tipFront, Vector3 tipBack,
        float rootThickness, float tipThickness, int segments)
    {
        var span = tipFront - rootFront;
        var up = MathF.Abs(span.X) > MathF.Abs(span.Y) ? Vector3.UnitY : Vector3.UnitX;
        Loft(faces, Enumerable.Range(0, segments + 1).Select(i =>
        {
            var f = i / (float)segments;
            var (front, back) = (Vector3.Lerp(rootFront, tipFront, f), Vector3.Lerp(rootBack, tipBack, f));
            var thickness = float.Lerp(rootThickness, tipThickness, f);
            var (thick, thin) = (Vector3.Lerp(front, back, .38f), Vector3.Lerp(front, back, .75f));
            return new[] { front, thick + up * thickness, thin + up * thickness * .8f, back, thin - up * thickness * .8f, thick - up * thickness };
        }));
    }

    private static void AddBothSides(List<MeshFace> faces, List<MeshFace> side)
    {
        faces.AddRange(side);
        faces.AddRange(side.Select(f => f with { Points = f.Points.Select(p => p with { X = -p.X }).ToArray() }));
    }
}
