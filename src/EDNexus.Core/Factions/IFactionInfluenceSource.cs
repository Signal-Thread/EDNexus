using SignalThread.Elite.EliteBgs;

namespace EDNexus.Core.Factions;

/// <summary>Outcome of an online faction lookup.</summary>
public enum FactionLookupStatus
{
    /// <summary>The source answered with the system.</summary>
    Found,

    /// <summary>The source answered but does not know the system.</summary>
    NotFound,

    /// <summary>The source could not be reached, refused, or answered with something unreadable.</summary>
    Unavailable,
}

/// <summary>The result of <see cref="IFactionInfluenceSource.GetSystemAsync"/>.</summary>
/// <param name="Status">What happened.</param>
/// <param name="Report">The system's factions when <see cref="FactionLookupStatus.Found"/>.</param>
/// <param name="Error">Why it was unavailable; null otherwise.</param>
public sealed record FactionLookupResult(FactionLookupStatus Status, FactionReport? Report = null, string? Error = null);

/// <summary>
/// Online faction influence for a system: EliteBGS in the app, an offline sample in developer mode, a
/// stub in tests. Implementations must not throw for network or parse problems; they report
/// <see cref="FactionLookupStatus.Unavailable"/> instead (the tracker also guards against a throw).
/// </summary>
public interface IFactionInfluenceSource
{
    /// <summary>Shown to the commander, e.g. "EliteBGS".</summary>
    string SourceName { get; }

    /// <summary>Look the system up by name.</summary>
    Task<FactionLookupResult> GetSystemAsync(string systemName, CancellationToken ct = default);
}

/// <summary>
/// The <see cref="IFactionInfluenceSource"/> over the reusable <see cref="EliteBgsClient"/>, which owns
/// the in-memory cache, the rate-limit cool-down and the consent gate. This adapter only maps its
/// records to the engine's.
/// </summary>
public sealed class EliteBgsFactionSource(EliteBgsClient client) : IFactionInfluenceSource
{
    /// <inheritdoc />
    public string SourceName => "EliteBGS";

    /// <inheritdoc />
    public async Task<FactionLookupResult> GetSystemAsync(string systemName, CancellationToken ct = default)
    {
        EliteBgsResult<BgsSystem> result;
        try
        {
            result = await client.GetSystemAsync(systemName, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)   // the client promises not to throw; this keeps a broken promise contained
        {
            return new FactionLookupResult(FactionLookupStatus.Unavailable, Error: ex.Message);
        }

        if (!result.IsOk)
            return new FactionLookupResult(FactionLookupStatus.Unavailable, Error: result.Error ?? "unknown error");
        return result.Value is { } system
            ? new FactionLookupResult(FactionLookupStatus.Found, Map(system))
            : new FactionLookupResult(FactionLookupStatus.NotFound);
    }

    /// <summary>Map an EliteBGS system to a <see cref="FactionReport"/> (influence is already a normalised fraction).</summary>
    public static FactionReport Map(BgsSystem system)
    {
        var factions = system.Factions.Select(f =>
        {
            var active = States(f.ActiveStates);
            if (active.Count == 0 && FactionStateEntry.Canonical(f.State) is { } single)
                active = new[] { new FactionStateEntry(single) };
            return new FactionStanding(
                f.Name, f.Influence, null, null, null, null,
                active, States(f.PendingStates), States(f.RecoveringStates),
                IsControlling: system.ControllingFaction is { } c && string.Equals(c, f.Name, StringComparison.OrdinalIgnoreCase),
                MyReputation: null, FactionDataSource.EliteBgs);
        }).ToList();
        return new FactionReport(system.Name, null, system.UpdatedAt, system.ControllingFaction,
            factions.AsReadOnly(), Array.Empty<FactionConflictInfo>());
    }

    private static IReadOnlyList<FactionStateEntry> States(IReadOnlyList<BgsState> states)
        => states
            .Select(s => FactionStateEntry.Canonical(s.State) is { } key ? new FactionStateEntry(key, s.Trend) : null)
            .OfType<FactionStateEntry>()
            .DistinctBy(s => s.Key)
            .ToList()
            .AsReadOnly();
}
