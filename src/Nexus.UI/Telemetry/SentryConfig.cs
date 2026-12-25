using System.Reflection;
using Nexus.Core;

namespace Nexus.UI.Telemetry;

/// <summary>Where an app's Sentry DSN comes from. It is never committed, so a plain source build has none.</summary>
public static class SentryConfig
{
    /// <summary>Assembly-metadata key the release build bakes the DSN into (see src/CrashReporting.targets).</summary>
    public const string DsnMetadataKey = "SentryDsn";

    /// <summary>
    /// Dev/local override: set this environment variable to a DSN to enable reporting without a release build.
    /// One per app (<c>EDNEXUS_SENTRY_DSN</c>, <c>ORBITOS_SENTRY_DSN</c>), so each can be
    /// turned on, or moved to another Sentry project, by itself.
    /// </summary>
    public static string DsnEnvVar(AppIdentity identity) => identity.Name.ToUpperInvariant() + "_SENTRY_DSN";

    /// <summary>
    /// Resolve the app's DSN: the environment variable (dev), then the metadata of <paramref name="app"/>, injected
    /// at release build time from a CI secret. <c>null</c>: none, so reporting stays disabled.
    /// </summary>
    public static string? ResolveDsn(AppIdentity identity, Assembly app)
    {
        var fromEnv = Environment.GetEnvironmentVariable(DsnEnvVar(identity));
        if (!string.IsNullOrWhiteSpace(fromEnv)) return fromEnv.Trim();

        var meta = app.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == DsnMetadataKey);
        return string.IsNullOrWhiteSpace(meta?.Value) ? null : meta.Value.Trim();
    }
}
