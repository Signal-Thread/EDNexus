using Nexus.Core;
using Nexus.Core.Dashboard;

namespace VerseNexus.App;

/// <summary>The Star Citizen app's identity: the one place its product name is declared for the shared libraries (ADR 0001).</summary>
public static class VerseNexusApp
{
    /// <summary>
    /// VerseNexus: <c>VerseNexus-&lt;version&gt;-setup.exe</c> assets, <c>VerseNexus-*</c> user agents, the
    /// <c>VerseNexus</c> data folder (next to EDNexus's) and single-instance key / AUMID, released from
    /// <see cref="AppIdentity.DefaultRepository"/>.
    /// </summary>
    public static AppIdentity Identity { get; } = new("VerseNexus");

    /// <summary>
    /// The dashboard layout export format (<c>versenexus.dashboard-layout</c>); another app's layout file is refused.
    /// Ready for a layout import/export in VerseNexus's Settings, which the Star Citizen dashboard never had.
    /// </summary>
    public static DashboardLayoutFile LayoutFile { get; } = DashboardLayoutFile.For(Identity);

    /// <summary>
    /// The independence disclaimer the Star Citizen Developer Terms require (#371), as shown in About. The
    /// wording is fixed: keep it identical to <c>StarCitizenStrings.Disclaimer</c> and the README.
    /// </summary>
    public static string Disclaimer => Resources.StarCitizenStrings.Disclaimer;
}
