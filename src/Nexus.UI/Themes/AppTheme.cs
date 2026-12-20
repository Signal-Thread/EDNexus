using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;

namespace Nexus.UI.Themes;

/// <summary>
/// The shared palettes, and runtime switching between them. An app merges its base palette in
/// <c>App.axaml</c> (<c>&lt;ResourceInclude Source="avares://Nexus.UI/Themes/Palettes/Orange.axaml" /&gt;</c>);
/// views take brushes as StaticResource, so they all hold the same brush instances, and <see cref="Apply"/>
/// recolours those instances to repaint every open window at once. Must run on the UI thread.
/// </summary>
/// <remarks>
/// Compiled resource dictionaries hold deferred entries until first use, so the dictionaries are walked by key
/// and each entry resolved with <c>TryGetResource</c> (which also yields the one shared instance) rather than
/// enumerated as values.
/// </remarks>
public static class AppTheme
{
    /// <summary>The orange-on-black palette (EDNexus).</summary>
    public static Uri Orange { get; } = new("avares://Nexus.UI/Themes/Palettes/Orange.axaml");

    /// <summary>The blue-on-black palette (the Star Citizen look).</summary>
    public static Uri Blue { get; } = new("avares://Nexus.UI/Themes/Palettes/Blue.axaml");

    private static Dictionary<string, Color>? _base;
    private static readonly Dictionary<Uri, Dictionary<string, Color>> Loaded = new();

    /// <summary>The palette applied over the base one, or null while the base palette shows.</summary>
    public static Uri? Current { get; private set; }

    /// <summary>
    /// Recolour the live brushes to <paramref name="palette"/>, or back to the palette the app started with when
    /// it is null. A key the palette lacks keeps its base colour.
    /// </summary>
    public static void Apply(Uri? palette)
    {
        if (Application.Current is not { } app) return;
        var live = LiveBrushes(app.Resources);
        _base ??= live.ToDictionary(kv => kv.Key, kv => kv.Value.Color, StringComparer.Ordinal);
        var target = palette is null ? _base : Load(palette);
        foreach (var (key, brush) in live)
        {
            if (target.TryGetValue(key, out var color)) brush.Color = color;
            else if (_base.TryGetValue(key, out var original)) brush.Color = original;
        }
        Current = palette;
    }

    /// <summary>A palette's brush colours by key.</summary>
    public static IReadOnlyDictionary<string, Color> Colors(Uri palette) => Load(palette);

    private static Dictionary<string, Color> Load(Uri palette)
    {
        if (Loaded.TryGetValue(palette, out var cached)) return cached;
        var include = new ResourceInclude(palette) { Source = palette };
        return Loaded[palette] = Brushes(include.Loaded);
    }

    private static Dictionary<string, SolidColorBrush> LiveBrushes(IResourceDictionary root)
    {
        var result = new Dictionary<string, SolidColorBrush>(StringComparer.Ordinal);
        void Walk(IResourceDictionary d)
        {
            // Compiled dictionaries hold deferred entries until first use; TryGetResource resolves them to
            // the one shared instance the views get from StaticResource.
            foreach (var key in d.Keys.OfType<string>().ToList())
                if (d.TryGetResource(key, null, out var value) && value is SolidColorBrush b) result[key] = b;
            foreach (var merged in d.MergedDictionaries)
            {
                if (merged is IResourceDictionary md) Walk(md);
                else if (merged is ResourceInclude ri && ri.Loaded is IResourceDictionary loaded) Walk(loaded);
            }
        }
        Walk(root);
        return result;
    }

    private static Dictionary<string, Color> Brushes(IResourceDictionary d)
    {
        var result = new Dictionary<string, Color>(StringComparer.Ordinal);
        foreach (var key in d.Keys.OfType<string>().ToList())
            if (d.TryGetResource(key, null, out var value) && value is ISolidColorBrush b) result[key] = b.Color;
        return result;
    }
}
