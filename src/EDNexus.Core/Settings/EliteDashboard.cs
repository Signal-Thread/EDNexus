using Nexus.Core.Dashboard;

namespace EDNexus.Core.Settings;

/// <summary>The Elite dashboard's own inputs to the shared layout code in <see cref="Nexus.Core.Dashboard"/>.</summary>
public static class EliteDashboard
{
    /// <summary>Cards EDNexus has folded into others: Location became part of the Exploration card ("exobio").</summary>
    public static IReadOnlyList<RetiredCard> RetiredCards { get; } = [new("location", "exobio")];

    /// <summary>EDNexus's exported layout file: kind <c>ednexus.dashboard-layout</c>, <c>ednexus-dashboard-layout.json</c>.</summary>
    public static DashboardLayoutFile LayoutFile { get; } = DashboardLayoutFile.For(EDNexusApp.Identity);
}
