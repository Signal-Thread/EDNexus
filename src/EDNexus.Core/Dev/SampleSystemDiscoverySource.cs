using EDNexus.Core.Exploration;

namespace EDNexus.Core.Dev;

/// <summary>
/// An offline <see cref="ISystemDiscoverySource"/> for developer mode: it answers from a hash of each
/// system's name or address, so the same system always gets the same mark and a route shows a mix of
/// unknown, partly known and known systems without sending anything anywhere.
/// </summary>
public sealed class SampleSystemDiscoverySource : ISystemDiscoverySource
{
    /// <inheritdoc />
    public string SourceName => "Spansh (dev)";

    /// <inheritdoc />
    public Task<IReadOnlyList<SystemDiscoveryInfo>> LookupAsync(IReadOnlyList<RouteSystem> systems, CancellationToken ct)
    {
        var found = new List<SystemDiscoveryInfo>();
        foreach (var s in systems)
        {
            var seed = StableHash(s.SystemAddress?.ToString() ?? s.Name);
            var count = 4 + (int)(seed % 20);
            var address = s.SystemAddress ?? seed;
            switch (seed % 3)
            {
                case 0: break;   // unknown: not in the answer
                case 1: found.Add(new SystemDiscoveryInfo(address, s.Name, count, 1 + (int)(seed % (count - 1)))); break;
                default: found.Add(new SystemDiscoveryInfo(address, s.Name, count, count)); break;
            }
        }
        return Task.FromResult<IReadOnlyList<SystemDiscoveryInfo>>(found);
    }

    /// <summary>A small hash that does not change between runs (string.GetHashCode does).</summary>
    private static long StableHash(string text)
    {
        ulong h = 1469598103934665603;
        foreach (var c in text) { h ^= c; h *= 1099511628211; }
        return (long)(h % 1_000_000_007);
    }
}

/// <summary>
/// An offline <see cref="ISystemBodySource"/> for developer mode: a third of systems are unknown, the
/// rest know only the main star, so the Exploration card's "Undiscovered system" and "N bodies nobody
/// has reported" states show up across reshuffles.
/// </summary>
public sealed class SampleSystemBodySource : ISystemBodySource
{
    /// <inheritdoc />
    public string SourceName => "Spansh (dev)";

    /// <inheritdoc />
    public Task<RemoteSystem?> GetAsync(long systemAddress, CancellationToken ct)
    {
        if (systemAddress % 3 == 0) return Task.FromResult<RemoteSystem?>(null);
        var star = new RemoteBody(0, "Main star", true, "K", null, 0, null, 0.8, null, false, null, null, null, null, 0, Array.Empty<string>());
        return Task.FromResult<RemoteSystem?>(new RemoteSystem(null, new[] { star }));
    }
}

/// <summary>
/// Picks the sample source while developer mode is on and the live one otherwise, so fabricated
/// systems are never sent to a real service.
/// </summary>
public sealed class DevSwitchingDiscoverySource(ISystemDiscoverySource live, ISystemDiscoverySource sample, Func<bool> devMode) : ISystemDiscoverySource
{
    private ISystemDiscoverySource Active => FeatureFlags.DeveloperTools && devMode() ? sample : live;

    /// <inheritdoc />
    public string SourceName => Active.SourceName;

    /// <inheritdoc />
    public Task<IReadOnlyList<SystemDiscoveryInfo>> LookupAsync(IReadOnlyList<RouteSystem> systems, CancellationToken ct)
        => Active.LookupAsync(systems, ct);
}

/// <summary>The <see cref="ISystemBodySource"/> counterpart of <see cref="DevSwitchingDiscoverySource"/>.</summary>
public sealed class DevSwitchingBodySource(ISystemBodySource live, ISystemBodySource sample, Func<bool> devMode) : ISystemBodySource
{
    private ISystemBodySource Active => FeatureFlags.DeveloperTools && devMode() ? sample : live;

    /// <inheritdoc />
    public string SourceName => Active.SourceName;

    /// <inheritdoc />
    public Task<RemoteSystem?> GetAsync(long systemAddress, CancellationToken ct) => Active.GetAsync(systemAddress, ct);
}
