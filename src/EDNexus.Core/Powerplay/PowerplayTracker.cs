using System.Text;
using System.Text.RegularExpressions;
using SignalThread.Elite.Journal;

namespace EDNexus.Core.Powerplay;

/// <summary>
/// Feature service tallying the Powerplay merits a commander earns this session and this weekly
/// cycle, broken down by the activity that earned them. It owns its own derived state and never
/// mutates <see cref="State.CommanderState"/>; the pledge itself (power, rank, total merits) is the
/// <see cref="State.StateTracker"/>'s job.
/// </summary>
/// <remarks>
/// <para><b>Attribution.</b> <c>PowerplayMerits</c> says how many merits were granted, never what for.
/// Each grant is attributed to the nearest merit-earning event (see <see cref="ActivityFor"/>) in time:</para>
/// <list type="bullet">
/// <item>the latest such event up to <see cref="LookbackWindow"/> <em>before</em> the grant; or</item>
/// <item>one up to <see cref="FollowWindow"/> <em>after</em> it, if that is strictly closer. Real
/// journals often write the grant a second before the event that caused it (mission hand-ins and
/// exploration sales in particular), so a grant is provisional until the follow window has passed.</item>
/// </list>
/// <para>A grant with neither is counted as <see cref="PowerplayActivity.Other"/>. Kills of enemy-power
/// ships that carry no bounty have no journal event at all, so those land in Other too.</para>
/// <para><b>Session vs cycle.</b> Only grants observed live (not replayed history) count towards the
/// session. Cycle totals include history, from the last weekly tick (<see cref="PowerplayCycleSchedule"/>)
/// on; the start-up replay only covers the newest journal, so <see cref="LoadCycleHistory"/> reads
/// older files from the current cycle first. Grants are de-duplicated, so overlap with the replay is harmless.</para>
/// <para>Merits are summed from <c>MeritsGained</c>, not the change in <c>TotalMerits</c>: real journals
/// show grants whose total does not move, and totals that move by less than the grant.</para>
/// </remarks>
public sealed partial class PowerplayTracker
{
    /// <summary>How far back a merit-earning event may be to claim a grant.</summary>
    public static readonly TimeSpan LookbackWindow = TimeSpan.FromSeconds(10);

    /// <summary>How long after a grant a merit-earning event may still claim it.</summary>
    public static readonly TimeSpan FollowWindow = TimeSpan.FromSeconds(5);

    private static readonly IReadOnlyDictionary<string, PowerplayActivity> EarningEvents =
        new Dictionary<string, PowerplayActivity>(StringComparer.Ordinal)
        {
            ["MarketSell"] = PowerplayActivity.Trade,
            ["MarketBuy"] = PowerplayActivity.Trade,
            ["Bounty"] = PowerplayActivity.Combat,
            ["FactionKillBond"] = PowerplayActivity.Combat,
            ["CapShipBond"] = PowerplayActivity.Combat,
            ["PVPKill"] = PowerplayActivity.Combat,
            ["RedeemVoucher"] = PowerplayActivity.Combat,
            ["MissionCompleted"] = PowerplayActivity.Missions,
            ["SellExplorationData"] = PowerplayActivity.Exploration,
            ["MultiSellExplorationData"] = PowerplayActivity.Exploration,
            ["SellOrganicData"] = PowerplayActivity.Exobiology,
            ["PowerplayDeliver"] = PowerplayActivity.PowerplayGoods,
            ["PowerplayCollect"] = PowerplayActivity.PowerplayGoods,
            ["DeliverPowerMicroResources"] = PowerplayActivity.PowerplayGoods,
            ["SellMicroResources"] = PowerplayActivity.OnFoot,
            ["DataScanned"] = PowerplayActivity.OnFoot,
            ["HoloscreenHacked"] = PowerplayActivity.OnFoot,
            ["SearchAndRescue"] = PowerplayActivity.Rescue,
        };

    private readonly object _gate = new();
    private readonly TimeProvider _time;
    private readonly PowerplayCycleSchedule _schedule;
    // Each commander keeps their own cycle history, so switching to another commander and back doesn't
    // lose what the first one earned earlier in the cycle; _grants/_seen point at the active one's.
    private readonly Dictionary<string, (List<Grant> Grants, HashSet<(DateTimeOffset, long, long?)> Seen)> _histories =
        new(StringComparer.OrdinalIgnoreCase);
    private List<Grant> _grants = new();
    private HashSet<(DateTimeOffset, long, long?)> _seen = new();
    private (PowerplayActivity Activity, DateTimeOffset At)? _lastEarning;
    private string? _commander;

    /// <summary>Raised after a grant is recorded or re-attributed.</summary>
    public event Action? Changed;

    /// <param name="bus">The journal bus.</param>
    /// <param name="time">Clock for the cycle boundary; the system clock when null.</param>
    /// <param name="schedule">The weekly tick; <see cref="PowerplayCycleSchedule.Default"/> when null.</param>
    public PowerplayTracker(JournalEventBus bus, TimeProvider? time = null, PowerplayCycleSchedule? schedule = null)
    {
        _time = time ?? TimeProvider.System;
        _schedule = schedule ?? PowerplayCycleSchedule.Default;

        bus.Subscribe("PowerplayMerits", OnMerits);
        bus.Subscribe("Commander", e => OnCommander(e.GetString("Name")));
        bus.Subscribe("LoadGame", e => OnCommander(e.GetString("Commander")));
        foreach (var name in EarningEvents.Keys) bus.Subscribe(name, OnEarning);
    }

    /// <summary>The activity a merit-earning event stands for, or null for any other event.</summary>
    public static PowerplayActivity? ActivityFor(string eventName)
        => EarningEvents.TryGetValue(eventName, out var a) ? a : null;

    /// <summary>The weekly schedule this tracker measures cycles against.</summary>
    public PowerplayCycleSchedule Schedule => _schedule;

    /// <summary>True once any merit grant has been seen (live or in history) in the current cycle.</summary>
    public bool HasData
    {
        get { lock (_gate) return _grants.Count > 0; }
    }

    /// <summary>Session and cycle tallies as of <paramref name="now"/> (the tracker's clock when null).</summary>
    public PowerplaySummary Summary(DateTimeOffset? now = null)
    {
        var at = now ?? _time.GetUtcNow();
        var start = _schedule.CycleStart(at);
        var session = new Dictionary<PowerplayActivity, long>();
        var cycle = new Dictionary<PowerplayActivity, long>();
        long sessionTotal = 0, cycleTotal = 0;

        lock (_gate)
        {
            foreach (var g in _grants)
            {
                if (g.Live)
                {
                    sessionTotal += g.Merits;
                    session[g.Activity] = session.GetValueOrDefault(g.Activity) + g.Merits;
                }
                if (g.At >= start && g.At <= at)
                {
                    cycleTotal += g.Merits;
                    cycle[g.Activity] = cycle.GetValueOrDefault(g.Activity) + g.Merits;
                }
            }
        }

        return new PowerplaySummary(sessionTotal, cycleTotal, Ordered(session), Ordered(cycle), start, start.AddDays(7), at);
    }

    private static IReadOnlyList<PowerplayActivityTally> Ordered(Dictionary<PowerplayActivity, long> tally) =>
        tally.Where(kv => kv.Value != 0)
            // "Other" always last: it is the leftovers, not an activity.
            .OrderBy(kv => kv.Key == PowerplayActivity.Other)
            .ThenByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key)
            .Select(kv => new PowerplayActivityTally(kv.Key, kv.Value))
            .ToList();

    // --- cycle history -----------------------------------------------------------------------

    [GeneratedRegex("\"event\"\\s*:\\s*\"(?<name>[A-Za-z]+)\"", RegexOptions.CultureInvariant)]
    private static partial Regex EventNameRegex();

    /// <summary>
    /// Read the journal files written since the start of the current cycle and fold their merit grants
    /// into the cycle tally (never the session). Call before the start-up replay; overlapping files
    /// are harmless. Unreadable files are skipped; this never throws for a bad journal.
    /// </summary>
    public void LoadCycleHistory(string journalDir)
    {
        var start = _schedule.CycleStart(_time.GetUtcNow());
        IReadOnlyList<string> files;
        try { files = FilesFrom(journalDir, start); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return; }

        foreach (var path in files)
        {
            foreach (var line in Lines(path))
            {
                // Cheap pre-filter: only the events this tracker reads get fully parsed.
                var m = EventNameRegex().Match(line);
                if (!m.Success) continue;
                var name = m.Groups["name"].Value;
                if (name != "PowerplayMerits" && name != "Commander" && name != "LoadGame" && !EarningEvents.ContainsKey(name))
                    continue;
                if (!JournalEntry.TryParse(line, historical: true, out var e)) continue;

                switch (e.Event)
                {
                    case "PowerplayMerits": OnMerits(e); break;
                    case "Commander": OnCommander(e.GetString("Name")); break;
                    case "LoadGame": OnCommander(e.GetString("Commander")); break;
                    default: OnEarning(e); break;
                }
            }
        }
    }

    /// <summary>Journal files from the one the cycle start falls in onwards, oldest first.</summary>
    private static IReadOnlyList<string> FilesFrom(string journalDir, DateTimeOffset start)
    {
        var ordered = new DirectoryInfo(journalDir).GetFiles("Journal.*.log")
            .Select(f => (File: f, Key: JournalWatcher.SortKey(f)))
            .OrderBy(x => x.Key.WhenUtc)
            .ThenBy(x => x.Key.Part)
            .ThenBy(x => x.File.Name, StringComparer.Ordinal)
            .ToList();
        var first = ordered.FindLastIndex(x => x.Key.WhenUtc <= start.UtcDateTime);
        return ordered.Skip(Math.Max(0, first)).Select(x => x.File.FullName).ToList();
    }

    private static IEnumerable<string> Lines(string path)
    {
        StreamReader reader;
        try
        {
            reader = new StreamReader(
                new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { yield break; }

        using (reader)
        {
            while (true)
            {
                string? line;
                try { line = reader.ReadLine(); }
                catch (IOException) { yield break; }
                if (line is null) yield break;
                yield return line;
            }
        }
    }

    // --- event handlers ------------------------------------------------------------------------

    /// <summary>
    /// Switch to <paramref name="name"/>'s own history. Another commander's merits never count towards
    /// this one's tally, but each commander's cycle grants are kept, so a switch away and back during
    /// the cycle loses nothing. A switch ends the session: the outgoing commander's grants stop
    /// counting as this session's when they are switched back to.
    /// </summary>
    private void OnCommander(string? name)
    {
        if (string.IsNullOrEmpty(name)) return;
        var changed = false;
        lock (_gate)
        {
            if (_commander is { Length: > 0 } previous && !string.Equals(previous, name, StringComparison.OrdinalIgnoreCase))
            {
                foreach (var g in _grants) g.Live = false;
                _histories[previous] = (_grants, _seen);
                changed = _grants.Count > 0;

                if (_histories.Remove(name, out var history)) (_grants, _seen) = history;
                else (_grants, _seen) = (new List<Grant>(), new HashSet<(DateTimeOffset, long, long?)>());
                changed |= _grants.Count > 0;
                _lastEarning = null;
                Prune();
            }
            _commander = name;
        }
        if (changed) Changed?.Invoke();
    }

    private void OnEarning(JournalEntry e)
    {
        if (ActivityFor(e.Event) is not { } activity || e.Timestamp == default) return;
        var changed = false;
        lock (_gate)
        {
            _lastEarning = (activity, e.Timestamp);

            // Claim recent grants this event is closer to than whatever they were attributed to.
            for (var i = _grants.Count - 1; i >= 0; i--)
            {
                var g = _grants[i];
                var distance = e.Timestamp - g.At;
                if (distance > FollowWindow) break;   // grants are in arrival order; older ones are further away
                if (distance < TimeSpan.Zero) continue;
                if (g.Activity == PowerplayActivity.Other || distance < g.Distance)
                {
                    changed |= g.Activity != activity;
                    g.Activity = activity;
                    g.Distance = distance;
                }
            }
        }
        if (changed) Changed?.Invoke();
    }

    private void OnMerits(JournalEntry e)
    {
        if (e.GetInt64("MeritsGained") is not { } gained || gained <= 0) return;
        var at = e.Timestamp;
        // A grant with no usable time can't be placed in a cycle or attributed, and stored first it
        // would stop the attribution scan in OnEarning from reaching valid grants before it.
        if (at == default) return;

        lock (_gate)
        {
            // The same grant read once by LoadCycleHistory and again by the replay.
            if (!_seen.Add((at, gained, e.GetInt64("TotalMerits")))) return;

            var grant = new Grant { At = at, Merits = gained, Live = !e.IsHistorical, Activity = PowerplayActivity.Other, Distance = TimeSpan.MaxValue };
            if (_lastEarning is { } last && at - last.At is var d && d >= TimeSpan.Zero && d <= LookbackWindow)
            {
                grant.Activity = last.Activity;
                grant.Distance = d;
            }
            _grants.Add(grant);
            Prune();
        }
        Changed?.Invoke();
    }

    /// <summary>Drop grants from before the previous cycle: neither tally can need them again.</summary>
    private void Prune()
    {
        var keepFrom = _schedule.CycleStart(_time.GetUtcNow()).AddDays(-7);
        var removed = _grants.RemoveAll(g => !g.Live && g.At < keepFrom);
        if (removed > 0) _seen.RemoveWhere(k => k.Item1 < keepFrom);
    }

    private sealed class Grant
    {
        public DateTimeOffset At;
        public long Merits;
        public bool Live;
        public PowerplayActivity Activity;
        public TimeSpan Distance;
    }
}
