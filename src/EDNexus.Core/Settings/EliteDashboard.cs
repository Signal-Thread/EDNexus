using Nexus.Core.Dashboard;

namespace EDNexus.Core.Settings;

/// <summary>The Elite dashboard's own inputs to the shared layout code in <see cref="Nexus.Core.Dashboard"/>.</summary>
public static class EliteDashboard
{
    /// <summary>Cards EDNexus has folded into others: Location became part of the Exploration card ("exobio").</summary>
    public static IReadOnlyList<RetiredCard> RetiredCards { get; } = [new("location", "exobio")];

    /// <summary>
    /// Cards that start collapsed on a new install's Main page: reference and long-running progress, not needed to
    /// decide what to do next. Mode tabs, and any layout the commander has saved, ignore this.
    /// </summary>
    public static IReadOnlySet<string> SecondaryCards { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "engineers", "ramtah", "community-goals", "ranks", "stats", "powerplay", "factions", "galnet", "radio", "survey",
    };

    /// <summary>EDNexus's exported layout file: kind <c>ednexus.dashboard-layout</c>, <c>ednexus-dashboard-layout.json</c>.</summary>
    public static DashboardLayoutFile LayoutFile { get; } = DashboardLayoutFile.For(EDNexusApp.Identity);
}
