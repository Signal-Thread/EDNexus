using System.Text.Json;
using SignalThread.Elite.Journal;

namespace EDNexus.Core.Powerplay;

/// <summary>
/// What earned a Powerplay merit grant, as far as <see cref="PowerplayTracker"/> can tell.
/// <c>PowerplayMerits</c> never says, so this is a heuristic attribution (see
/// <see cref="PowerplayTracker"/>); anything it cannot pin to an activity is <see cref="Other"/>.
/// </summary>
public enum PowerplayActivity
{
    /// <summary>No merit-earning event close enough in time to the grant.</summary>
    Other,

    /// <summary>Buying or selling commodities on a market.</summary>
    Trade,

    /// <summary>Bounties, combat bonds, player kills, and redeeming their vouchers.</summary>
    Combat,

    /// <summary>Handing in a mission.</summary>
    Missions,

    /// <summary>Selling cartographic data.</summary>
    Exploration,

    /// <summary>Selling organic (exobiology) data.</summary>
    Exobiology,

    /// <summary>Collecting or delivering Powerplay goods, in a ship or on foot.</summary>
    PowerplayGoods,

    /// <summary>On-foot data and goods: selling them, scanning data ports, hacking holoscreens.</summary>
    OnFoot,

    /// <summary>Handing in search-and-rescue salvage.</summary>
    Rescue,
}

/// <summary>One rival power's progress in a contested system, from <c>PowerplayConflictProgress[]</c>.</summary>
/// <param name="Power">The power's name.</param>
/// <param name="Progress">Its conflict progress as the journal reports it (a 0–1 fraction; can exceed 1).</param>
public sealed record PowerplayConflict(string Power, double Progress);

/// <summary>
/// The Powerplay picture of a star system, read from <c>FSDJump</c>, <c>Location</c> or
/// <c>CarrierJump</c>. Every field is optional: unoccupied systems carry none of them and the game
/// only writes the progress fields for some states, so a missing field is null (or empty) rather
/// than zero.
/// </summary>
/// <param name="ControllingPower">The power controlling the system, or null when none does.</param>
/// <param name="Powers">Every power with a presence in the system.</param>
/// <param name="State">The system's Powerplay state as the journal writes it (e.g. "Exploited", "Fortified", "Stronghold", "Unoccupied").</param>
/// <param name="ControlProgress">The controlling power's progress in its current state (fraction; the game can report above 1).</param>
/// <param name="Reinforcement">Reinforcement merits logged against the system this cycle.</param>
/// <param name="Undermining">Undermining merits logged against the system this cycle.</param>
/// <param name="Conflicts">Rival powers' acquisition progress, for a contested system.</param>
public sealed record SystemPowerplay(
    string? ControllingPower,
    IReadOnlyList<string> Powers,
    string? State,
    double? ControlProgress,
    long? Reinforcement,
    long? Undermining,
    IReadOnlyList<PowerplayConflict> Conflicts)
{
    /// <summary>
    /// The Powerplay fields of a jump or location event, or null when the event carries none of
    /// them (a system outside Powerplay, or a journal written before Powerplay 2.0). Never throws:
    /// wrongly typed fields are skipped.
    /// </summary>
    public static SystemPowerplay? From(JournalEntry e)
    {
        var raw = e.Raw;
        if (raw.ValueKind != JsonValueKind.Object) return null;

        var controlling = e.GetString("ControllingPower");
        var state = e.GetString("PowerplayState");
        var progress = e.GetDouble("PowerplayStateControlProgress");
        var reinforcement = e.GetInt64("PowerplayStateReinforcement");
        var undermining = e.GetInt64("PowerplayStateUndermining");

        var powers = new List<string>();
        if (raw.TryGetProperty("Powers", out var p) && p.ValueKind == JsonValueKind.Array)
            foreach (var item in p.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } name)
                    powers.Add(name);

        var conflicts = new List<PowerplayConflict>();
        if (raw.TryGetProperty("PowerplayConflictProgress", out var c) && c.ValueKind == JsonValueKind.Array)
            foreach (var item in c.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                if (!item.TryGetProperty("Power", out var pw) || pw.ValueKind != JsonValueKind.String) continue;
                if (!item.TryGetProperty("ConflictProgress", out var cp) || cp.ValueKind != JsonValueKind.Number) continue;
                if (pw.GetString() is { Length: > 0 } power && cp.TryGetDouble(out var value))
                    conflicts.Add(new PowerplayConflict(power, value));
            }

        if (controlling is null && state is null && progress is null && reinforcement is null
            && undermining is null && powers.Count == 0 && conflicts.Count == 0)
            return null;

        return new SystemPowerplay(controlling, powers, state, progress, reinforcement, undermining, conflicts);
    }
}

/// <summary>Merits earned in one activity bucket.</summary>
/// <param name="Activity">The activity.</param>
/// <param name="Merits">Merits attributed to it.</param>
public sealed record PowerplayActivityTally(PowerplayActivity Activity, long Merits);

/// <summary>
/// The commander's merits this session and this weekly cycle, by activity, and when the cycle ticks.
/// An immutable snapshot from <see cref="PowerplayTracker.Summary"/>.
/// </summary>
/// <param name="SessionMerits">Merits earned since EDNexus went live (replayed history never counts).</param>
/// <param name="CycleMerits">Merits earned since the last weekly tick, including history.</param>
/// <param name="Session">Session merits by activity, largest first; activities with none are left out.</param>
/// <param name="Cycle">Cycle merits by activity, largest first; activities with none are left out.</param>
/// <param name="CycleStart">When the current cycle began.</param>
/// <param name="NextTick">When the current cycle ends.</param>
/// <param name="Now">The time the snapshot was taken at.</param>
public sealed record PowerplaySummary(
    long SessionMerits,
    long CycleMerits,
    IReadOnlyList<PowerplayActivityTally> Session,
    IReadOnlyList<PowerplayActivityTally> Cycle,
    DateTimeOffset CycleStart,
    DateTimeOffset NextTick,
    DateTimeOffset Now)
{
    /// <summary>Time left until the weekly tick.</summary>
    public TimeSpan UntilTick => NextTick > Now ? NextTick - Now : TimeSpan.Zero;
}

/// <summary>Where a commander stands on the Powerplay rank ladder.</summary>
/// <param name="Rank">The rank the game reports.</param>
/// <param name="Merits">Total merits the game reports.</param>
/// <param name="RankMerits">Merits the current rank starts at.</param>
/// <param name="NextRank">The next rank, or null at the top of the ladder.</param>
/// <param name="NextRankMerits">Merits the next rank starts at, or null at the top of the ladder.</param>
public sealed record PowerplayRankProgress(int Rank, long Merits, long RankMerits, int? NextRank, long? NextRankMerits)
{
    /// <summary>Merits still needed for the next rank (0 when already there or at the top).</summary>
    public long MeritsToNext => NextRankMerits is { } next ? Math.Max(0, next - Merits) : 0;

    /// <summary>Progress through the current rank as a 0–1 fraction (1 at the top of the ladder).</summary>
    public double Fraction
    {
        get
        {
            if (NextRankMerits is not { } next) return 1;
            var span = next - RankMerits;
            return span <= 0 ? 1 : Math.Clamp((Merits - RankMerits) / (double)span, 0, 1);
        }
    }
}
