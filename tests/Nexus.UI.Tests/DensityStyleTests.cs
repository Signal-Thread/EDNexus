using System.Globalization;
using System.Xml.Linq;

namespace Nexus.UI.Tests;

/// <summary>
/// The dashboard styles are read as XML. Compact density may tighten a card but must not touch what decides the
/// columns, the colours, or the type scale; and a collapsed card's line must have a fixed height.
/// </summary>
public class DensityStyleTests
{
    private static readonly List<(string Selector, string Property, string Value)> Setters =
        XDocument.Load(Path.Combine(ArchitectureTests.RepoRoot(), "src", "Nexus.UI", "Themes", "DashboardStyles.axaml"))
            .Descendants().Where(e => e.Name.LocalName == "Setter" && e.Parent?.Name.LocalName == "Style")
            .Select(e => ((string)e.Parent!.Attribute("Selector")!, (string)e.Attribute("Property")!, (string?)e.Attribute("Value") ?? ""))
            .ToList();

    private static List<(string Selector, string Property, string Value)> Compact
        => Setters.Where(s => s.Selector.Contains(".compact", StringComparison.Ordinal)).ToList();

    [Fact]
    public void Compact_changes_only_spacing_and_text_size_of_things_inside_a_card()
    {
        Assert.NotEmpty(Compact);
        Assert.All(Compact, s =>
        {
            Assert.Contains(s.Property, new[] { "Margin", "Padding", "FontSize" });
            // Inside the host, never the host itself: its width decides how many columns fit.
            Assert.StartsWith("ItemsControl.compact ", s.Selector, StringComparison.Ordinal);
            Assert.DoesNotContain("Panel", s.Selector, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Compact_text_stays_on_the_type_scale_and_is_smaller_than_comfortable()
    {
        static double Size(string value) => double.Parse(value, CultureInfo.InvariantCulture);
        // The design system's type scale: micro, label/header, body, value, title, wordmark, stat.
        double[] scale = [10, 12, 13, 15, 17, 18, 22];
        var usual = Setters.Except(Compact).Where(s => s.Property == "FontSize").ToList();

        foreach (var (selector, _, value) in Compact.Where(s => s.Property == "FontSize"))
        {
            Assert.Contains(Size(value), scale);
            var comfortable = usual.First(s => s.Selector == selector["ItemsControl.compact ".Length..]);
            Assert.True(Size(value) < Size(comfortable.Value), selector);
        }
    }

    [Fact]
    public void The_collapsed_line_has_a_fixed_height_and_is_trimmed()
    {
        var line = Setters.Where(s => s.Selector == "TextBlock.cardSummary").ToDictionary(s => s.Property, s => s.Value);
        Assert.True(double.Parse(line["Height"], CultureInfo.InvariantCulture) > 0);
        Assert.Equal("NoWrap", line["TextWrapping"]);
        Assert.Equal("CharacterEllipsis", line["TextTrimming"]);
        Assert.Equal("{StaticResource Ink}", line["Foreground"]);
    }
}
