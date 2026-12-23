using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Nexus.UI.Tests;

/// <summary>
/// The palettes are read as XML: what matters is that every palette defines the same keys (so an app can start
/// on any of them and AppTheme can switch between them), and that colours only ever come from a palette.
/// </summary>
public class PaletteTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string Themes => Path.Combine(ArchitectureTests.RepoRoot(), "src", "Nexus.UI", "Themes");

    private static Dictionary<string, string> Palette(string name)
        => XDocument.Load(Path.Combine(Themes, "Palettes", name + ".axaml")).Root!.Elements()
            .ToDictionary(e => (string)e.Attribute(X + "Key")!, e => (string?)e.Attribute("Color") ?? e.Value);

    [Fact]
    public void Every_palette_defines_the_same_keys()
    {
        var orange = Palette("Orange");
        var blue = Palette("Blue");
        Assert.Equal(orange.Keys.Order(), blue.Keys.Order());
    }

    [Fact]
    public void Status_colours_mean_the_same_in_every_palette()
    {
        var orange = Palette("Orange");
        var blue = Palette("Blue");
        foreach (var key in new[] { "Good", "Bad", "BadChipBg", "Warning", "OverlayWarnFill", "OverlayGoodFill", "Alarm", "AlarmChipBg" })
            Assert.Equal(orange[key], blue[key]);
    }

    [Fact]
    public void The_brand_accent_differs_between_palettes()
        => Assert.NotEqual(Palette("Orange")["AmberBrush"], Palette("Blue")["AmberBrush"]);

    [Fact]
    public void Nothing_outside_the_palettes_uses_a_literal_colour()
    {
        var literal = new Regex("\"#[0-9A-Fa-f]{6,8}\"");
        var root = Path.Combine(ArchitectureTests.RepoRoot(), "src", "Nexus.UI");
        var offenders = Directory.EnumerateFiles(root, "*.axaml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}Palettes{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => literal.IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(root, f))
            .ToList();
        Assert.Empty(offenders);
    }
}
