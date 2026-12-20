using Nexus.Core;

namespace EDNexus.Core;

/// <summary>The Elite Dangerous app's identity: the one place its product name is declared for the shared libraries (ADR 0001).</summary>
public static class EDNexusApp
{
    /// <summary>
    /// EDNexus: <c>EDNexus-&lt;version&gt;-setup.exe</c> assets, <c>EDNexus-*</c> user agents, the <c>EDNexus</c>
    /// data folder and single-instance key, released from <see cref="AppIdentity.DefaultRepository"/>.
    /// </summary>
    public static AppIdentity Identity { get; } = new("EDNexus");
}
