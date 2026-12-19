namespace EDNexus.Ebs.Tests;

/// <summary>
/// Guard (#384, Star Citizen Developer Terms §5): the EBS serves Twitch viewers, so it must never be able to
/// see Star Citizen telemetry. The built assembly references no Star Citizen library.
/// </summary>
public class ScTelemetryIsolationTests
{
    [Fact]
    public void Ebs_assembly_references_no_Star_Citizen_library()
    {
        var referenced = typeof(Program).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? "")
            .Where(n => n.StartsWith("StarCitizen", StringComparison.OrdinalIgnoreCase)
                        || n.StartsWith("Sc.Game", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.Empty(referenced);
    }
}
