using System.Xml.Linq;
using EDNexus.Core.Settings;

namespace EDNexus.App.Tests;

/// <summary>
/// ADR 0001: Star Citizen lives in its own app, OrbitOS. The Elite Dangerous app (EDNexus.App, EDNexus.Core,
/// EDNexus.Cli) must not reach any Star Citizen or OrbitOS code, directly or through a shared library.
/// Checked three ways: the project graph, the built assemblies (and what is copied next to them), and the source.
/// </summary>
public class ArchitectureTests
{
    private static readonly string[] ForbiddenPrefixes = ["StarCitizen", "SignalThread.Orbit", "OrbitOS", "Sc.Game.Telemetry"];

    /// <summary>The Elite Dangerous projects the rule covers.</summary>
    public static TheoryData<string> EliteProjects => new() { "EDNexus.Core", "EDNexus.App", "EDNexus.Cli" };

    [Theory]
    [MemberData(nameof(EliteProjects))]
    public void Elite_project_graph_has_no_Star_Citizen_or_OrbitOS_reference(string project)
    {
        var offenders = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>();
        pending.Push(Path.Combine(RepoRoot(), "src", project, project + ".csproj"));

        // Walks the project references transitively, so a shared library that picked up a game reference counts too.
        while (pending.Count > 0)
        {
            var csproj = Path.GetFullPath(pending.Pop());
            if (!seen.Add(csproj)) continue;
            var doc = XDocument.Load(csproj);
            foreach (var include in doc.Descendants("ProjectReference").Select(r => (string?)r.Attribute("Include") ?? ""))
            {
                var path = include.Replace('\\', Path.DirectorySeparatorChar);
                if (IsForbidden(Path.GetFileNameWithoutExtension(path))) offenders.Add($"{Path.GetFileName(csproj)} -> {include}");
                else pending.Push(Path.Combine(Path.GetDirectoryName(csproj)!, path));
            }
            offenders.AddRange(doc.Descendants("PackageReference")
                .Select(r => (string?)r.Attribute("Include") ?? "")
                .Where(p => IsForbidden(p) || p.StartsWith("Grpc", StringComparison.OrdinalIgnoreCase))
                .Select(p => $"{Path.GetFileName(csproj)} -> package {p}"));
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void Elite_assemblies_reference_no_Star_Citizen_or_OrbitOS_assembly()
    {
        var offenders = new[] { typeof(App).Assembly, typeof(AppSettings).Assembly }
            .SelectMany(a => a.GetReferencedAssemblies().Select(r => $"{a.GetName().Name} -> {r.Name}"))
            .Where(r => IsForbidden(r[(r.IndexOf("-> ", StringComparison.Ordinal) + 3)..]))
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void No_Star_Citizen_OrbitOS_or_gRPC_library_is_copied_next_to_EDNexus()
    {
        // The test output holds EDNexus.App's whole dependency closure. gRPC and Protobuf only ever came in
        // through the Star Citizen telemetry client; EDNexus's THIRD-PARTY-NOTICES.txt no longer lists them.
        var offenders = Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll")
            .Select(Path.GetFileNameWithoutExtension)
            .Where(n => IsForbidden(n!) || n!.StartsWith("Grpc", StringComparison.OrdinalIgnoreCase)
                || n.StartsWith("Google.Protobuf", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.Empty(offenders);
    }

    [Theory]
    [MemberData(nameof(EliteProjects))]
    public void Elite_sources_name_no_Star_Citizen_or_OrbitOS_namespace(string project)
    {
        // Catches a type reached through XAML (clr-namespace / using:) as well as through code.
        var root = Path.Combine(RepoRoot(), "src", project);
        var offenders = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".axaml", StringComparison.Ordinal))
            .Where(f => !IsBuildOutput(f))
            .Where(f => File.ReadLines(f).Any(l => ForbiddenPrefixes.Any(p =>
                l.Contains($"using {p}", StringComparison.Ordinal) || l.Contains($"using static {p}", StringComparison.Ordinal)
                || l.Contains($"global::{p}", StringComparison.Ordinal) || l.Contains($"namespace:{p}", StringComparison.Ordinal)
                || l.Contains($"using:{p}", StringComparison.Ordinal) || l.Contains($"assembly={p}", StringComparison.Ordinal))))
            .Select(f => Path.GetRelativePath(root, f))
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void The_forbidden_list_catches_the_Star_Citizen_assemblies_but_not_the_Elite_ones()
    {
        Assert.True(IsForbidden("SignalThread.Orbit.Telemetry"));
        Assert.True(IsForbidden("SignalThread.Orbit.GameLog"));
        Assert.True(IsForbidden("OrbitOS"));
        Assert.True(IsForbidden("OrbitOS.Cli"));
        Assert.False(IsForbidden("EDNexus.Core"));
        Assert.False(IsForbidden("Nexus.Core"));
        Assert.False(IsForbidden("Nexus.UI"));
        Assert.False(IsForbidden("SignalThread.Elite"));
    }

    private static bool IsForbidden(string name)
        => ForbiddenPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    private static bool IsBuildOutput(string path) =>
        path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(p => p is "bin" or "obj");

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "EDNexus.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("EDNexus.slnx not found above the test output.");
    }
}
