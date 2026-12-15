using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;

namespace EDNexus.App.Services;

/// <summary>
/// Switches the app between the Elite Dangerous palette (Themes/Theme.axaml) and the EXPERIMENTAL Star
/// Citizen one (Themes/Theme.StarCitizen.axaml) at runtime. Views take brushes as StaticResource, so they
/// all hold the same brush instances; recolouring those instances repaints every open window at once.
/// Must run on the UI thread.
/// </summary>
public static class AppTheme
{
    private static readonly Uri StarCitizenPalette = new("avares://EDNexus.App/Themes/Theme.StarCitizen.axaml");
    private static Dictionary<string, Color>? _elite;
    private static Dictionary<string, Color>? _starCitizen;

    /// <summary>True while the Star Citizen palette is applied.</summary>
    public static bool IsStarCitizen { get; private set; }

    /// <summary>Applies the Star Citizen palette (<paramref name="starCitizen"/>) or restores the Elite one.</summary>
    public static void Apply(bool starCitizen)
    {
        if (Application.Current is not { } app) return;
        var live = LiveBrushes(app.Resources);
        _elite ??= live.ToDictionary(kv => kv.Key, kv => kv.Value.Color);
        var target = starCitizen ? (_starCitizen ??= LoadStarCitizen()) : _elite;
        foreach (var (key, brush) in live)
        {
            if (target.TryGetValue(key, out var color)) brush.Color = color;
            else if (_elite.TryGetValue(key, out var elite)) brush.Color = elite;
        }
        IsStarCitizen = starCitizen;
    }

    /// <summary>The Star Citizen palette's colours by key (also used by tests).</summary>
    internal static Dictionary<string, Color> LoadStarCitizen()
    {
        var include = new ResourceInclude(StarCitizenPalette) { Source = StarCitizenPalette };
        return Brushes(include.Loaded);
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
