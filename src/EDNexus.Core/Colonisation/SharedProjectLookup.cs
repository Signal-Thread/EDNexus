using SignalThread.Elite.RavenColonial;

namespace EDNexus.Core.Colonisation;

/// <summary>
/// The shared state of a construction project, as squadmates have left it — what the local depot
/// snapshot cannot tell a commander on its own.
/// </summary>
/// <param name="BuildName">Name the project was given on the shared tracker.</param>
/// <param name="SystemName">System the site sits in.</param>
/// <param name="Remaining">
/// Canonical commodity symbol (see <see cref="CommodityName"/>) to tons still needed, net of every
/// contributor's deliveries.
/// </param>
/// <param name="SumRemaining">Total tons still needed across all commodities.</param>
/// <param name="MaxNeed">Total tons the build needed to begin with.</param>
/// <param name="Complete">Whether the shared tracker considers the build finished.</param>
/// <param name="Architect">Commander who started the build, when named.</param>
/// <param name="Contributors">Commanders known to be working the project.</param>
/// <param name="SourceName">Where this came from, for the card footer.</param>
/// <param name="BuildId">The tracker's own id for the project; empty when the source has none.</param>
/// <param name="MarketId">The construction depot's market id, when the tracker knows it.</param>
public sealed record SharedProject(
    string BuildName,
    string SystemName,
    IReadOnlyDictionary<string, int> Remaining,
    int SumRemaining,
    int MaxNeed,
    bool Complete,
    string? Architect,
    IReadOnlyList<string> Contributors,
    string SourceName,
    string BuildId = "",
    long? MarketId = null)
{
    /// <summary>
    /// What the squadron still owes, as a depot-shaped snapshot so the usual shopping-list logic (hold
    /// and carrier cross-reference) applies. The tracker gives only what is still needed per commodity,
    /// so each line is "required = remaining, nothing provided yet".
    /// </summary>
    /// <param name="known">
    /// Local depots to borrow display names from: theirs are the game's localised names. A commodity no
    /// local depot lists is shown under the tracker's key, capitalised.
    /// </param>
    public ColonisationSite ToOwedSite(IEnumerable<ColonisationSite>? known = null)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var site in known ?? [])
            foreach (var r in site.Resources)
                if (r.Symbol.Length > 0) names.TryAdd(r.Symbol, r.Name);

        var resources = new List<ColonisationResource>();
        foreach (var (symbol, units) in Remaining)
        {
            if (units <= 0 || symbol.Length == 0) continue;
            var name = names.TryGetValue(symbol, out var localised) ? localised
                : char.ToUpperInvariant(symbol[0]) + symbol[1..];
            resources.Add(new ColonisationResource(name, symbol, units, 0, 0));
        }

        return new ColonisationSite
        {
            MarketId = MarketId ?? 0,
            StationName = BuildName,
            StarSystem = SystemName,
            Complete = Complete,
            Resources = resources,
        };
    }
}

/// <summary>
/// The outcome of looking a shared project up by its id. A null <see cref="Project"/> with a null
/// <see cref="Error"/> is a definite "no such project"; a non-null <see cref="Error"/> means the
/// tracker could not be asked (offline, refused, unparseable) and the question may be asked again.
/// </summary>
public sealed record SharedProjectResult(SharedProject? Project, string? Error = null);

/// <summary>
/// Looks up the shared, multi-commander view of a construction project. Backed by Raven Colonial in
/// the app; an interface so the colonisation card can be exercised without the network.
/// </summary>
public interface ISharedProjectLookup
{
    /// <summary>Human-readable source name for the card footer.</summary>
    string SourceName { get; }

    /// <summary>
    /// The shared project registered against a construction depot, or null when the depot is not
    /// tracked (which is the common case — most builds are solo and never registered).
    /// </summary>
    /// <remarks>
    /// Keyed by system name rather than the game's id64 because that is what the depot snapshot
    /// carries; the market id is what actually identifies the site within the system.
    /// </remarks>
    Task<SharedProject?> GetForDepotAsync(string systemName, long marketId, CancellationToken ct = default);

    /// <summary>
    /// The shared project with a given id, which is how a commander adopts a project they were sent a
    /// link to rather than waiting to dock at its depot. Never throws for network problems: those come
    /// back as <see cref="SharedProjectResult.Error"/>.
    /// </summary>
    /// <param name="buildId">The tracker's project id (for Raven Colonial, already parsed by <see cref="RavenBuildId"/>).</param>
    Task<SharedProjectResult> GetByIdAsync(string buildId, CancellationToken ct = default);
}

/// <summary>
/// The engine-side <see cref="ISharedProjectLookup"/> adapter over the reusable
/// <see cref="RavenColonialClient"/>. It maps Raven-shaped records onto the engine's
/// <see cref="SharedProject"/>, normalising commodity keys through <see cref="CommodityName"/> so
/// they line up with the depot's own resource symbols.
/// </summary>
/// <remarks>
/// Read-only on purpose. The API declares no authentication, so a delivery pushed up would be
/// attributed by nothing more than a commander name in the URL — writing under that model is a
/// decision for the commander, not a detail to slip into a read-side adapter. The opt-in write lives
/// in <see cref="RavenColonialContributor"/> and <see cref="RavenContributionSync"/>.
/// </remarks>
public sealed class RavenColonialProjectLookup : ISharedProjectLookup
{
    private readonly RavenColonialClient _client;

    public string SourceName => "Raven Colonial";

    public RavenColonialProjectLookup(RavenColonialClient client) => _client = client;

    public async Task<SharedProject?> GetForDepotAsync(
        string systemName, long marketId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(systemName) || marketId <= 0) return null;

        var found = await RavenProjectMatcher.FindAsync(_client, systemName, marketId, ct).ConfigureAwait(false);
        return found.Project is { } project ? Map(project) : null;
    }

    public async Task<SharedProjectResult> GetByIdAsync(string buildId, CancellationToken ct = default)
    {
        if (!RavenBuildId.TryParse(buildId, out var id)) return new SharedProjectResult(null);

        var result = await _client.GetProjectAsync(id, ct).ConfigureAwait(false);
        if (!result.IsOk) return new SharedProjectResult(null, result.Error ?? "lookup failed");
        return new SharedProjectResult(result.Value is { } project ? Map(project) : null);
    }

    private SharedProject Map(RavenProject project)
    {
        var remaining = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (commodity, units) in project.Remaining)
        {
            // Raven keys commodities by the journal symbol; fold them through the same normaliser the
            // depot lines use so a caller can join the two without knowing either spelling.
            var key = CommodityName.Canonicalize(commodity);
            if (key.Length == 0) continue;
            remaining[key] = remaining.TryGetValue(key, out var already) ? already + units : units;
        }

        return new SharedProject(
            BuildName: project.BuildName,
            SystemName: project.SystemName,
            Remaining: remaining,
            SumRemaining: project.SumRemaining,
            MaxNeed: project.MaxNeed,
            Complete: project.Complete,
            Architect: project.Architect,
            Contributors: project.Contributors,
            SourceName: SourceName,
            BuildId: project.BuildId,
            MarketId: project.MarketId);
    }
}
