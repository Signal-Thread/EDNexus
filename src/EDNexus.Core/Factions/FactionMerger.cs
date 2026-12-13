namespace EDNexus.Core.Factions;

/// <summary>
/// Combines the journal's own faction list with EliteBGS's into what the Factions card shows. Pure
/// and side-effect free, so the rules are unit-tested directly.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><b>Journal first.</b> When the journal listed the system's factions, those rows, influences and
/// states are what is shown: the journal is first-hand and as of the commander's own arrival. EliteBGS
/// only fills fields the journal left empty (government, allegiance, happiness, a missing influence),
/// and a faction EliteBGS lists that the journal did not is left out (it has retreated, or EliteBGS is stale).</item>
/// <item><b>EliteBGS as fallback.</b> With no journal list for the system (an arrival before this journal,
/// or a journal that started docked), EliteBGS's rows are shown on their own.</item>
/// <item><b>Trend.</b> Each faction's change is measured against the previous snapshot of the same system
/// whose influences differ (an earlier visit). With none, an EliteBGS reply dated well before the
/// journal's arrival serves as the previous snapshot, since EliteBGS's own history endpoint is not used.</item>
/// </list>
/// </remarks>
public static class FactionMerger
{
    /// <summary>
    /// An EliteBGS reply must predate the journal's snapshot by at least this much to count as an earlier
    /// snapshot for the trend. Anything closer is most likely the same data relayed through EDDN.
    /// </summary>
    public static readonly TimeSpan RemoteBaselineMinAge = TimeSpan.FromHours(1);

    /// <summary>The merged rows, the controlling faction and the time the trend compares against.</summary>
    public sealed record Result(
        IReadOnlyList<FactionStanding> Factions,
        string? ControllingFaction,
        DateTimeOffset? TrendSince);

    /// <summary>Merge <paramref name="journal"/> and <paramref name="remote"/>, with trends against <paramref name="previous"/>.</summary>
    /// <param name="journal">The journal's latest report for the system, or null.</param>
    /// <param name="remote">EliteBGS's report for the system, or null when off, failed or unknown.</param>
    /// <param name="previous">An earlier journal report for the same system, or null.</param>
    public static Result Merge(FactionReport? journal, FactionReport? remote, FactionReport? previous)
    {
        var hasJournal = journal is { Factions.Count: > 0 };
        var controlling = journal?.ControllingFaction ?? remote?.ControllingFaction;

        List<FactionStanding> rows;
        if (hasJournal)
        {
            var remoteByName = Index(remote);
            rows = journal!.Factions.Select(j => remoteByName.TryGetValue(j.Name, out var r) ? Fill(j, r) : j).ToList();
        }
        else
        {
            rows = (remote?.Factions ?? Array.Empty<FactionStanding>())
                .Select(r => r with { Source = FactionDataSource.EliteBgs, InfluenceChange = null })
                .ToList();
        }

        var baseline = previous;
        if (baseline is null && hasJournal && remote is { At: { } remoteAt } && journal!.At is { } journalAt
            && journalAt - remoteAt >= RemoteBaselineMinAge)
            baseline = remote;

        var before = Index(baseline);
        rows = rows.Select(r => r with
        {
            IsControlling = controlling is not null && string.Equals(r.Name, controlling, StringComparison.OrdinalIgnoreCase),
            InfluenceChange = r.Influence is { } now && before.TryGetValue(r.Name, out var b) && b.Influence is { } then
                ? now - then
                : null,
        }).ToList();

        var ordered = rows
            .OrderByDescending(r => r.Influence ?? -1)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList()
            .AsReadOnly();
        var trendSince = ordered.Any(r => r.InfluenceChange is not null) ? baseline?.At : null;
        return new Result(ordered, controlling, trendSince);
    }

    /// <summary>
    /// True when two reports list the same factions at the same influences: a second arrival in the same
    /// tick, which must not replace the earlier visit as the trend's baseline.
    /// </summary>
    public static bool SameInfluences(FactionReport a, FactionReport b)
    {
        if (a.Factions.Count != b.Factions.Count) return false;
        var other = Index(b);
        foreach (var f in a.Factions)
        {
            if (!other.TryGetValue(f.Name, out var g)) return false;
            if (f.Influence is { } x && g.Influence is { } y ? Math.Abs(x - y) > 1e-6 : f.Influence != g.Influence)
                return false;
        }
        return true;
    }

    private static FactionStanding Fill(FactionStanding journal, FactionStanding remote) => journal with
    {
        Influence = journal.Influence ?? remote.Influence,
        Government = journal.Government ?? remote.Government,
        Allegiance = journal.Allegiance ?? remote.Allegiance,
        Happiness = journal.Happiness ?? remote.Happiness,
        Source = FactionDataSource.Both,
    };

    private static Dictionary<string, FactionStanding> Index(FactionReport? report)
    {
        var map = new Dictionary<string, FactionStanding>(StringComparer.OrdinalIgnoreCase);
        if (report is null) return map;
        foreach (var f in report.Factions) map.TryAdd(f.Name, f);
        return map;
    }
}
