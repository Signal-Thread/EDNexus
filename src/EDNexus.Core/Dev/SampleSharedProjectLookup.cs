using EDNexus.Core.Colonisation;
using SignalThread.Elite.RavenColonial;

namespace EDNexus.Core.Dev;

/// <summary>
/// An offline <see cref="ISharedProjectLookup"/> for developer mode, so the Colonisation card's shared
/// block and the adopt-by-id path work without the network. Every answer is derived from a stable hash
/// of the id, so the same build id always gives the same project.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Any well-formed build id resolves to a fabricated project, except ids starting
/// <see cref="UnknownPrefix"/> (answered "no such project") and <see cref="FailurePrefix"/> (answered with
/// a lookup failure), so the card's error states can be exercised too.</item>
/// <item>By depot, a third of market ids have a shared project.</item>
/// </list>
/// </remarks>
public sealed class SampleSharedProjectLookup : ISharedProjectLookup
{
    /// <summary>Build ids starting with this are unknown to the sample tracker.</summary>
    public const string UnknownPrefix = "dead";

    /// <summary>Build ids starting with this fail as if the tracker were unreachable.</summary>
    public const string FailurePrefix = "fa11";

    /// <summary>Build ids that resolve, for a developer to paste into the card.</summary>
    public static IReadOnlyList<string> ExampleBuildIds { get; } = new[]
    {
        "6f1c2a9e-3b7d-4e0a-9c41-2d8f5e7a1b30",
        "a4e0d9b2-71c5-4f3e-8a6d-9b2c0e4f7d18",
        "1d7b3e5f-c2a4-4b9e-b0f1-6e8d2a3c5f94",
    };

    /// <summary>A build id the sample tracker does not know.</summary>
    public const string ExampleUnknownBuildId = "dead0000-0000-4000-8000-000000000000";

    /// <inheritdoc />
    public string SourceName => "Raven Colonial (dev)";

    /// <inheritdoc />
    public Task<SharedProject?> GetForDepotAsync(string systemName, long marketId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(systemName) || marketId <= 0 || marketId % 3 != 0)
            return Task.FromResult<SharedProject?>(null);
        var buildId = new Guid((int)(marketId & 0x7fffffff), 0x4e0a, unchecked((short)0x9c41), 1, 2, 3, 4, 5, 6, 7, 8).ToString("D");
        return Task.FromResult<SharedProject?>(Fabricate(buildId, systemName.Trim(), marketId));
    }

    /// <inheritdoc />
    public Task<SharedProjectResult> GetByIdAsync(string buildId, CancellationToken ct = default)
    {
        if (!RavenBuildId.TryParse(buildId, out var id) || id.StartsWith(UnknownPrefix, StringComparison.Ordinal))
            return Task.FromResult(new SharedProjectResult(null));
        if (id.StartsWith(FailurePrefix, StringComparison.Ordinal))
            return Task.FromResult(new SharedProjectResult(null, "HTTP 503 (sample)"));

        var seed = StableHash(id);
        var system = SamplePools.Systems[(int)(seed % SamplePools.Systems.Length)];
        // Adopted-by-link projects are usually ones the commander has not docked at, so no market id
        // half the time; the other half match nothing local unless the dev docks a sample depot there.
        long? market = seed % 2 == 0 ? 3_700_000_000L + seed % 99_999_999 : null;
        return Task.FromResult(new SharedProjectResult(Fabricate(id, system, market)));
    }

    private SharedProject Fabricate(string buildId, string system, long? marketId)
    {
        var seed = StableHash(buildId);
        var rng = new Random((int)seed);
        var site = SamplePools.ConstructionSites[rng.Next(SamplePools.ConstructionSites.Length)];
        var picks = SamplePools.PickDistinct(rng, SamplePools.Construction, rng.Next(5, 10));

        var remaining = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var maxNeed = 0;
        foreach (var (sym, _) in picks)
        {
            var need = rng.Next(50, 6_000);
            maxNeed += need;
            var left = rng.Next(0, need + 1);
            if (left > 0) remaining[CommodityName.Canonicalize(sym)] = left;
        }
        var sum = remaining.Values.Sum();

        var contributors = SamplePools.PickDistinct(rng, new[] { "Jameson", "Arcanonn", "Salomé", "Duval", "Kruger", "Obsidian" }, rng.Next(0, 4));
        return new SharedProject(
            BuildName: site,
            SystemName: system,
            Remaining: remaining,
            SumRemaining: sum,
            MaxNeed: maxNeed,
            Complete: sum == 0,
            Architect: contributors.Count > 0 ? contributors[0] : null,
            Contributors: contributors,
            SourceName: SourceName,
            BuildId: buildId,
            MarketId: marketId);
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
/// Picks the sample shared-project lookup while developer mode is on and the live one otherwise, so
/// fabricated depots and pasted test ids are never sent to Raven Colonial.
/// </summary>
public sealed class DevSwitchingSharedProjectLookup(ISharedProjectLookup live, ISharedProjectLookup sample, Func<bool> devMode)
    : ISharedProjectLookup
{
    private ISharedProjectLookup Active => FeatureFlags.DeveloperTools && devMode() ? sample : live;

    /// <inheritdoc />
    public string SourceName => Active.SourceName;

    /// <inheritdoc />
    public Task<SharedProject?> GetForDepotAsync(string systemName, long marketId, CancellationToken ct = default)
        => Active.GetForDepotAsync(systemName, marketId, ct);

    /// <inheritdoc />
    public Task<SharedProjectResult> GetByIdAsync(string buildId, CancellationToken ct = default)
        => Active.GetByIdAsync(buildId, ct);
}
