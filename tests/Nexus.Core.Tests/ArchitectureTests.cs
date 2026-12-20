using System.Reflection;
using Nexus.Core.Settings;

namespace Nexus.Core.Tests;

/// <summary>
/// Enforces the dependency rule of ADR 0001: the shared library knows neither game nor any UI, so both
/// apps can build on it.
/// </summary>
public class ArchitectureTests
{
    private static readonly string[] ForbiddenPrefixes = ["EDNexus", "VerseNexus", "StarCitizen", "EliteDangerous", "Avalonia"];

    private static Assembly NexusCore => typeof(NexusSettings).Assembly;

    [Fact]
    public void NexusCore_references_no_game_or_ui_assembly()
    {
        var offenders = NexusCore.GetReferencedAssemblies()
            .Select(a => a.Name ?? "")
            .Where(IsForbidden)
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void NexusCore_types_all_live_in_the_Nexus_Core_namespace()
    {
        var strays = NexusCore.GetTypes()
            .Where(t => t.Namespace is not null && !t.Namespace.StartsWith("Nexus.Core", StringComparison.Ordinal)
                && !t.Namespace.StartsWith("System", StringComparison.Ordinal)
                && !t.Namespace.StartsWith("Microsoft", StringComparison.Ordinal))
            .Select(t => t.FullName)
            .ToList();

        Assert.Empty(strays);
    }

    [Fact]
    public void The_forbidden_list_catches_the_game_and_ui_assemblies()
    {
        Assert.True(IsForbidden("EDNexus.Core"));
        Assert.True(IsForbidden("StarCitizen.GameLog"));
        Assert.True(IsForbidden("EliteDangerous.Spansh"));
        Assert.True(IsForbidden("Avalonia.Base"));
        Assert.False(IsForbidden("Nexus.Core"));
        Assert.False(IsForbidden("LibVLCSharp"));
    }

    private static bool IsForbidden(string name)
        => ForbiddenPrefixes.Any(p => name.Equals(p, StringComparison.OrdinalIgnoreCase)
            || name.StartsWith(p + ".", StringComparison.OrdinalIgnoreCase));
}
