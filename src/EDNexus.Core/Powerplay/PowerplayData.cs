using System.Globalization;
using System.Text.Json;

namespace EDNexus.Core.Powerplay;

/// <summary>
/// The Powerplay 2.0 rank ladder: merits needed for each rank. Frontier does not publish a table, so
/// the numbers live in <c>Powerplay/Data/powerplay-ranks.json</c> with their sources and verification
/// status in <c>Powerplay/Data/SOURCES.md</c>, never in code.
/// </summary>
/// <remarks>
/// The data lists the first ranks explicitly and then a fixed merit step per rank beyond the table.
/// </remarks>
public sealed class PowerplayRankTable
{
    private readonly long[] _table;   // index 0 = rank 1

    /// <param name="table">Merits each rank starts at, rank 1 first. Must start at rank 1 and be non-empty.</param>
    /// <param name="stepAfterTable">Merits per rank after the last listed rank.</param>
    /// <param name="maxRank">The top rank, or null for an open-ended ladder.</param>
    public PowerplayRankTable(IReadOnlyList<long> table, long stepAfterTable, int? maxRank)
    {
        if (table.Count == 0) throw new ArgumentException("The rank table needs at least rank 1.", nameof(table));
        _table = table.ToArray();
        StepAfterTable = Math.Max(1, stepAfterTable);
        MaxRank = maxRank;
    }

    /// <summary>Merits per rank once past the explicitly listed ranks.</summary>
    public long StepAfterTable { get; }

    /// <summary>The highest rank, or null when the ladder is treated as open-ended.</summary>
    public int? MaxRank { get; }

    /// <summary>The ladder shipped with EDNexus.</summary>
    public static PowerplayRankTable Default => LazyDefault.Value;

    private static readonly Lazy<PowerplayRankTable> LazyDefault = new(() => PowerplayDataFiles.LoadRanks());

    /// <summary>Total merits at which <paramref name="rank"/> begins. Ranks below 1 are treated as rank 1.</summary>
    public long MeritsFor(int rank)
    {
        if (rank <= 1) return _table[0];
        if (rank <= _table.Length) return _table[rank - 1];
        return _table[^1] + (rank - _table.Length) * StepAfterTable;
    }

    /// <summary>
    /// Progress from the game's own <paramref name="rank"/> towards the next one. The game's rank is
    /// trusted over the merit total: the table could be wrong, the rank the journal reports is not.
    /// </summary>
    public PowerplayRankProgress Progress(int rank, long merits)
    {
        rank = Math.Max(1, rank);
        var atTop = MaxRank is { } max && rank >= max;
        return new PowerplayRankProgress(
            rank, merits, MeritsFor(rank),
            atTop ? null : rank + 1,
            atTop ? null : MeritsFor(rank + 1));
    }
}

/// <summary>
/// When the Powerplay week ticks over. Loaded from <c>Powerplay/Data/powerplay-cycle.json</c>; see
/// <c>SOURCES.md</c> for where the day and time come from.
/// </summary>
/// <param name="Day">Day of the week the cycle ends, in UTC.</param>
/// <param name="TimeOfDayUtc">Time of day (UTC) the cycle ends.</param>
public sealed record PowerplayCycleSchedule(DayOfWeek Day, TimeSpan TimeOfDayUtc)
{
    /// <summary>The schedule shipped with EDNexus.</summary>
    public static PowerplayCycleSchedule Default => LazyDefault.Value;

    private static readonly Lazy<PowerplayCycleSchedule> LazyDefault = new(() => PowerplayDataFiles.LoadCycle());

    /// <summary>The start of the cycle that <paramref name="now"/> falls in (the most recent tick at or before it).</summary>
    public DateTimeOffset CycleStart(DateTimeOffset now)
    {
        var utc = now.ToUniversalTime();
        var daysBack = ((int)utc.DayOfWeek - (int)Day + 7) % 7;
        var candidate = new DateTimeOffset(utc.Date, TimeSpan.Zero).AddDays(-daysBack) + TimeOfDayUtc;
        return candidate > utc ? candidate.AddDays(-7) : candidate;
    }

    /// <summary>The next tick strictly after <paramref name="now"/>.</summary>
    public DateTimeOffset NextTick(DateTimeOffset now) => CycleStart(now).AddDays(7);
}

/// <summary>Reads the embedded Powerplay data files.</summary>
internal static class PowerplayDataFiles
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static PowerplayRankTable LoadRanks()
    {
        var dto = Read<RanksDto>("powerplay-ranks.json");
        var ranks = (dto.Ranks ?? new()).OrderBy(r => r.Rank).ToList();
        if (ranks.Count == 0 || ranks[0].Rank != 1 || ranks.Where((r, i) => r.Rank != i + 1).Any())
            throw new InvalidOperationException("powerplay-ranks.json must list consecutive ranks starting at 1.");
        return new PowerplayRankTable(ranks.Select(r => r.Merits).ToList(), dto.MeritsPerRankAfterTable, dto.MaxRank);
    }

    public static PowerplayCycleSchedule LoadCycle()
    {
        var dto = Read<CycleDto>("powerplay-cycle.json");
        if (!Enum.TryParse<DayOfWeek>(dto.TickDayOfWeek, ignoreCase: true, out var day))
            throw new InvalidOperationException($"powerplay-cycle.json: unknown day '{dto.TickDayOfWeek}'.");
        if (!TimeSpan.TryParse(dto.TickTimeUtc, CultureInfo.InvariantCulture, out var time) || time < TimeSpan.Zero || time >= TimeSpan.FromDays(1))
            throw new InvalidOperationException($"powerplay-cycle.json: bad time '{dto.TickTimeUtc}'.");
        return new PowerplayCycleSchedule(day, time);
    }

    private static T Read<T>(string fileName)
    {
        var asm = typeof(PowerplayDataFiles).Assembly;
        var name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("." + fileName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Embedded Powerplay resource '{fileName}' not found.");
        using var stream = asm.GetManifestResourceStream(name)!;
        return JsonSerializer.Deserialize<T>(stream, Options)
            ?? throw new InvalidOperationException($"Powerplay resource '{fileName}' deserialized to null.");
    }

    private sealed record RankDto(int Rank, long Merits, bool Verified);
    private sealed record RanksDto(List<RankDto>? Ranks, long MeritsPerRankAfterTable, int? MaxRank);
    private sealed record CycleDto(string? TickDayOfWeek, string? TickTimeUtc, bool Verified);
}
