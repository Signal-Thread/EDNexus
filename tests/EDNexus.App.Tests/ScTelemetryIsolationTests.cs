using System.Text.RegularExpressions;
using System.Xml.Linq;
using EDNexus.Core.Twitch;

namespace EDNexus.App.Tests;

/// <summary>
/// Guard (#384, Star Citizen Developer Terms §5): Star Citizen telemetry stays on the player's PC, so nothing
/// that publishes to Twitch viewers (the Twitch card in EDNexus.Core and the EBS) may even see a Star Citizen
/// type. Checked three ways: project references, the built assembly's references, and the source text.
/// </summary>
public class ScTelemetryIsolationTests
{
    /// <summary>Namespaces of the Star Citizen libraries and of the vendored official telemetry schema.</summary>
    private static readonly Regex StarCitizenReference = new(
        @"\bStarCitizen\.(Telemetry|GameLog|Community)\b|\bSc\.Game\.Telemetry\b|\bScTelemetry\w*|\bScVehicle\b|\bScActor\b|\bStarCitizenSession\b",
        RegexOptions.CultureInvariant);

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "EDNexus.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("EDNexus.slnx not found above the test output.");
    }

    [Theory]
    [InlineData("EDNexus.Core")]
    [InlineData("EDNexus.Ebs")]
    public void TwitchProjects_DoNotReferenceStarCitizenProjects(string project)
    {
        var csproj = XDocument.Load(Path.Combine(RepoRoot(), "src", project, project + ".csproj"));
        var references = csproj.Descendants("ProjectReference")
            .Select(r => (string?)r.Attribute("Include") ?? "")
            .Concat(csproj.Descendants("PackageReference").Select(r => (string?)r.Attribute("Include") ?? ""))
            .Where(r => r.Contains("StarCitizen", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.Empty(references);
    }

    [Fact]
    public void TwitchCardAssembly_DoesNotLoadStarCitizenAssemblies()
    {
        var referenced = typeof(StreamCardMapper).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? "")
            .Where(n => n.StartsWith("StarCitizen", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.Empty(referenced);
    }

    [Fact]
    public void TwitchAndEbsSources_NeverMentionStarCitizenTypes()
    {
        var root = RepoRoot();
        var files = Directory.EnumerateFiles(Path.Combine(root, "src", "EDNexus.Core", "Twitch"), "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "src", "EDNexus.Ebs"), "*.cs", SearchOption.AllDirectories))
            // Anything else in the app named after Twitch (none today) is held to the same rule.
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "src", "EDNexus.App"), "*Twitch*.cs", SearchOption.AllDirectories))
            .Where(f => !IsBuildOutput(f))
            .ToList();
        Assert.NotEmpty(files);

        var offenders = files
            .Where(f => StarCitizenReference.IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(root, f))
            .ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void Pattern_CatchesTheStarCitizenNamespaces()
    {
        Assert.Matches(StarCitizenReference, "using StarCitizen.Telemetry;");
        Assert.Matches(StarCitizenReference, "Sc.Game.Telemetry.V1.TelemetryFrame f;");
        Assert.Matches(StarCitizenReference, "ScTelemetrySnapshot? s");
        Assert.DoesNotMatch(StarCitizenReference, "// works with Star Citizen too");
    }

    private static bool IsBuildOutput(string path) =>
        path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(p => p is "bin" or "obj");
}
