using System.Xml.Linq;

namespace VerseNexus.App.Tests;

/// <summary>
/// ADR 0001: VerseNexus is built on Nexus.Core, Nexus.UI and StarCitizen.* only. It must never reference
/// EDNexus.* or EliteDangerous.*, neither as a project nor through the built assembly.
/// </summary>
public class ArchitectureTests
{
    private static readonly string[] Forbidden = ["EDNexus", "EliteDangerous"];

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "EDNexus.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("EDNexus.slnx not found above the test output.");
    }

    [Fact]
    public void Project_references_no_Elite_projects()
    {
        var csproj = XDocument.Load(Path.Combine(RepoRoot(), "src", "VerseNexus.App", "VerseNexus.App.csproj"));
        var references = csproj.Descendants("ProjectReference")
            .Select(r => Path.GetFileNameWithoutExtension(((string?)r.Attribute("Include") ?? "").Replace('\\', '/')))
            .ToList();
        Assert.NotEmpty(references);
        Assert.DoesNotContain(references, r => Forbidden.Any(f => r.StartsWith(f, StringComparison.OrdinalIgnoreCase)));
        Assert.All(references, r => Assert.True(
            r.StartsWith("Nexus.", StringComparison.Ordinal) || r.StartsWith("StarCitizen.", StringComparison.Ordinal),
            $"Unexpected reference {r}: VerseNexus.App builds on Nexus.* and StarCitizen.* only."));
    }

    [Fact]
    public void Assembly_loads_no_Elite_assemblies()
    {
        var referenced = typeof(VerseNexusApp).Assembly.GetReferencedAssemblies().Select(a => a.Name ?? "").ToList();
        Assert.Contains("Nexus.Core", referenced);
        Assert.DoesNotContain(referenced, n => Forbidden.Any(f => n.StartsWith(f, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Assembly_is_named_VerseNexus_and_its_public_types_live_in_its_namespace()
    {
        var assembly = typeof(VerseNexusApp).Assembly;
        Assert.Equal("VerseNexus", assembly.GetName().Name);
        // Public types only: generators (XAML, MVVM toolkit) add internal helpers in namespaces of their own.
        var stray = assembly.GetExportedTypes()
            .Where(t => t.Namespace is not { } ns || !(ns.StartsWith("VerseNexus.App", StringComparison.Ordinal) || ns == "CompiledAvaloniaXaml"))
            .Select(t => t.FullName)
            .ToList();
        Assert.Empty(stray);
    }

    [Fact]
    public void Sources_never_use_an_Elite_namespace()
    {
        var root = Path.Combine(RepoRoot(), "src", "VerseNexus.App");
        var offenders = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".axaml", StringComparison.Ordinal))
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p is "obj" or "bin"))
            .Where(f =>
            {
                var text = File.ReadAllText(f);
                return text.Contains("using EDNexus", StringComparison.Ordinal)
                       || text.Contains("EDNexus.Core.", StringComparison.Ordinal)
                       || text.Contains("EDNexus.App.", StringComparison.Ordinal)
                       || text.Contains("EliteDangerous.", StringComparison.Ordinal);
            })
            .Select(f => Path.GetRelativePath(root, f))
            .ToList();
        Assert.Empty(offenders);
    }
}
