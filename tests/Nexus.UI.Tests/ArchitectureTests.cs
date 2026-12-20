using System.Reflection;
using Nexus.UI.Themes;

namespace Nexus.UI.Tests;

/// <summary>
/// Enforces the dependency rule of ADR 0001 for the shared UI library: Avalonia and Nexus.Core are fine,
/// either game's code is not, so both apps can build on it.
/// </summary>
public class ArchitectureTests
{
    private static readonly string[] ForbiddenPrefixes = ["EDNexus", "VerseNexus", "StarCitizen", "EliteDangerous"];

    private static Assembly NexusUi => typeof(AppTheme).Assembly;

    [Fact]
    public void NexusUI_references_no_game_assembly()
    {
        var offenders = NexusUi.GetReferencedAssemblies()
            .Select(a => a.Name ?? "")
            .Where(IsForbidden)
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void NexusUI_types_all_live_in_the_Nexus_UI_namespace()
    {
        // Compiled XAML and the MVVM source generator add helper types in their own namespaces; those are fine.
        var strays = NexusUi.GetTypes()
            .Where(t => t.Namespace is not null && !t.Namespace.StartsWith("Nexus.UI", StringComparison.Ordinal)
                && !t.Namespace.StartsWith("System", StringComparison.Ordinal)
                && !t.Namespace.StartsWith("Microsoft", StringComparison.Ordinal)
                && !t.Namespace.StartsWith("CompiledAvaloniaXaml", StringComparison.Ordinal)
                && !t.Namespace.StartsWith("XamlIl", StringComparison.Ordinal)
                && !t.Namespace.StartsWith("Avalonia", StringComparison.Ordinal)
                && !t.Namespace.StartsWith("CommunityToolkit.Mvvm.ComponentModel.__Internals", StringComparison.Ordinal))
            .Select(t => t.FullName)
            .ToList();

        Assert.Empty(strays);
    }

    [Fact]
    public void NexusUI_sources_name_no_game_namespace()
    {
        // Catches a game type reached through XAML (clr-namespace / x:Static) as well as through code.
        var root = Path.Combine(RepoRoot(), "src", "Nexus.UI");
        var offenders = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".axaml", StringComparison.Ordinal))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => File.ReadLines(f).Any(l => ForbiddenPrefixes.Any(p =>
                l.Contains($"using {p}", StringComparison.Ordinal) || l.Contains($"namespace:{p}", StringComparison.Ordinal)
                || l.Contains($"using:{p}", StringComparison.Ordinal) || l.Contains($"assembly={p}", StringComparison.Ordinal))))
            .Select(f => Path.GetRelativePath(root, f))
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void The_forbidden_list_catches_the_game_assemblies_but_not_the_UI_ones()
    {
        Assert.True(IsForbidden("EDNexus.Core"));
        Assert.True(IsForbidden("StarCitizen.GameLog"));
        Assert.True(IsForbidden("EliteDangerous.Spansh"));
        Assert.True(IsForbidden("VerseNexus"));
        Assert.False(IsForbidden("Nexus.Core"));
        Assert.False(IsForbidden("Avalonia.Base"));
        Assert.False(IsForbidden("CommunityToolkit.Mvvm"));
    }

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "EDNexus.slnx"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static bool IsForbidden(string name)
        => ForbiddenPrefixes.Any(p => name.Equals(p, StringComparison.OrdinalIgnoreCase)
            || name.StartsWith(p + ".", StringComparison.OrdinalIgnoreCase));
}
