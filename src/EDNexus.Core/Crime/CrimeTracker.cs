using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SignalThread.Elite.Journal;
using EDNexus.Core.Session;

namespace EDNexus.Core.Crime;

/// <summary>
/// Feature service keeping a running tally of the bounties and fines on the commander, per faction.
/// Fed by the crime events of update 4.5 (<c>CommitCrime</c> with <c>Jurisdictions</c>,
/// <c>CrimeConfirm</c>, <c>CrimeBountyPayoff</c>), with the older shapes (<c>CommitCrime</c> with a
/// top-level <c>Faction</c>, <c>PayBounties</c>, <c>PayFines</c>) still read. It owns its own derived
/// state and never mutates <see cref="State.CommanderState"/>.
/// </summary>
/// <remarks>
/// <para>Bounties outlive a game session, and the start-up replay only covers the newest journal, so
/// <see cref="LoadHistory"/> reads every journal on disk first. The replay then delivers the newest
/// journal again; those re-deliveries are counted off and skipped, so nothing is applied twice, while
/// two identical crimes in one second still both count.</para>
/// <para>A respawn after death (<c>Resurrect</c>) clears the record: real journals show its cost covering
/// the bounties and fines held. That is from journals before 4.5; it has not been seen in a 4.5 one.</para>
/// <para>Since 4.5 a jurisdiction can be a Power (<c>"Type":"Power"</c>) as well as a faction; both are
/// tallied by name.</para>
/// <para>What the journal does not say is not guessed: a bounty that lapses in-game, or one cleared by
/// a way the journal does not log, stays on the tally until a payoff event clears it.</para>
/// <para>Each commander keeps their own record, as with Powerplay.</para>
/// </remarks>
public sealed partial class CrimeTracker
{
    private static readonly HashSet<string> Events = new(StringComparer.Ordinal)
    {
        "CommitCrime", "CrimeConfirm", "CrimeBountyPayoff", "PayBounties", "PayFines", "Resurrect", "Commander", "LoadGame",
    };

    private readonly object _gate = new();
    private readonly Dictionary<string, Dictionary<string, Entry>> _records = new(StringComparer.OrdinalIgnoreCase);
    // The newest journal's events as LoadHistory applied them, by content, with how many times each
    // occurs: the start-up replay delivers that file again, and each re-delivery uses up one count.
    private readonly Dictionary<string, int> _replayPending = new(StringComparer.Ordinal);
    private Dictionary<string, Entry> _current;
    private long _sessionBounty;
    private long _sessionFines;
    private int _sessionCrimes;

    /// <summary>Raised after any event changes the tally.</summary>
    public event Action? Changed;

    /// <param name="bus">The journal bus.</param>
    /// <param name="session">
    /// The play session the "this session" counters reset on, as the session ledger does. Without one
    /// they count from start-up.
    /// </param>
    public CrimeTracker(JournalEventBus bus, PlaySession? session = null)
    {
        _current = RecordFor("");
        foreach (var name in Events) bus.Subscribe(name, OnEvent);
        if (session is not null) session.Started += _ => ResetSession();
    }

    /// <summary>
    /// Start the "this session" counters again. What is owed is kept: a new session does not settle
    /// any bounty or fine.
    /// </summary>
    private void ResetSession()
    {
        bool changed;
        lock (_gate)
        {
            changed = _sessionCrimes != 0 || _sessionBounty != 0 || _sessionFines != 0;
            _sessionCrimes = 0;
            _sessionBounty = 0;
            _sessionFines = 0;
        }
        if (changed) Changed?.Invoke();
    }

    /// <summary>True while any faction holds a bounty or fine against the commander.</summary>
    public bool HasRecord
    {
        get { lock (_gate) return _current.Count > 0; }
    }

    /// <summary>Every faction with something outstanding, largest total first.</summary>
    public IReadOnlyList<CrimeJurisdiction> Jurisdictions
    {
        get { lock (_gate) return SnapshotLocked(int.MaxValue); }
    }

    /// <summary>The <paramref name="count"/> factions with the largest totals, largest first.</summary>
    public IReadOnlyList<CrimeJurisdiction> Top(int count)
    {
        lock (_gate) return SnapshotLocked(count);
    }

    /// <summary>Bounty outstanding across every faction, in credits.</summary>
    public long TotalBounty
    {
        get { lock (_gate) return _current.Values.Sum(e => e.Bounty); }
    }

    /// <summary>Fines outstanding across every faction, in credits.</summary>
    public long TotalFines
    {
        get { lock (_gate) return _current.Values.Sum(e => e.Fine); }
    }

    /// <summary>Bounty picked up from crimes committed live this session (not replayed history).</summary>
    public long SessionBounty
    {
        get { lock (_gate) return _sessionBounty; }
    }

    /// <summary>Fines picked up from crimes committed live this session.</summary>
    public long SessionFines
    {
        get { lock (_gate) return _sessionFines; }
    }

    /// <summary>Crimes committed live this session.</summary>
    public int SessionCrimes
    {
        get { lock (_gate) return _sessionCrimes; }
    }

    /// <summary>
    /// Read the crime events from every journal on disk, oldest first. Call before the start-up replay;
    /// events the replay delivers again are skipped. Unreadable files are skipped; this never throws for
    /// a bad journal or a missing folder.
    /// </summary>
    public void LoadHistory(string journalDir)
    {
        IReadOnlyList<string> files;
        try
        {
            files = new DirectoryInfo(journalDir).GetFiles("Journal.*.log")
                .Select(f => (File: f, Key: JournalWatcher.SortKey(f)))
                .OrderBy(x => x.Key.WhenUtc)
                .ThenBy(x => x.Key.Part)
                .ThenBy(x => x.File.Name, StringComparer.Ordinal)
                .Select(x => x.File.FullName)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return; }

        lock (_gate) _replayPending.Clear();
        for (var i = 0; i < files.Count; i++)
        {
            // The newest file is the one the start-up replay reads again.
            var newest = i == files.Count - 1;
            foreach (var line in Lines(files[i]))
            {
                // Cheap pre-filter: only the events this tracker reads get fully parsed.
                var m = EventNameRegex().Match(line);
                if (!m.Success || !Events.Contains(m.Groups["name"].Value)) continue;
                if (!JournalEntry.TryParse(line, historical: true, out var e)) continue;

                if (newest && IsTally(e.Event))
                {
                    var key = KeyOf(e);
                    lock (_gate) _replayPending[key] = _replayPending.GetValueOrDefault(key) + 1;
                }
                Apply(e);
            }
        }
    }

    // --- event handling --------------------------------------------------------------------------

    /// <summary>
    /// A bus event. A replayed event that <see cref="LoadHistory"/> already applied from the newest
    /// journal is skipped; everything else is applied.
    /// </summary>
    private void OnEvent(JournalEntry e)
    {
        if (e.IsHistorical && IsTally(e.Event))
        {
            var key = KeyOf(e);
            lock (_gate)
            {
                if (_replayPending.TryGetValue(key, out var left) && left > 0)
                {
                    if (left == 1) _replayPending.Remove(key);
                    else _replayPending[key] = left - 1;
                    return;
                }
            }
        }
        Apply(e);
    }

    private void Apply(JournalEntry e)
    {
        bool changed;
        lock (_gate)
        {
            changed = e.Event switch
            {
                "Commander" => SwitchCommanderLocked(e.GetString("Name")),
                "LoadGame" => SwitchCommanderLocked(e.GetString("Commander")),
                _ => e.Event switch
                {
                    "CommitCrime" => CommitLocked(e),
                    "CrimeConfirm" => ConfirmLocked(e),
                    "CrimeBountyPayoff" => PayoffLocked(e),
                    "PayBounties" => PayLegacyLocked(e, bounties: true),
                    "PayFines" => PayLegacyLocked(e, bounties: false),
                    "Resurrect" => ClearAllLocked(),
                    _ => false,
                },
            };
        }

        if (changed) Changed?.Invoke();
    }

    private bool SwitchCommanderLocked(string? name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        var next = RecordFor(name);
        if (ReferenceEquals(next, _current)) return false;
        _current = next;
        return true;
    }

    /// <summary>The events that change the tally (not the commander switches, which are safe to repeat).</summary>
    private static bool IsTally(string eventName) => eventName is not ("Commander" or "LoadGame");

    /// <summary>An event's content, re-serialised so the file's whitespace does not matter.</summary>
    private static string KeyOf(JournalEntry e) => JsonSerializer.Serialize(e.Raw);

    private bool CommitLocked(JournalEntry e)
    {
        var live = !e.IsHistorical;
        var changed = false;

        foreach (var (faction, j) in JurisdictionsOf(e))
        {
            var bounty = Amount(j, "Bounty");
            var fine = Amount(j, "Fine");
            if (bounty <= 0 && fine <= 0) continue;

            // 4.5 marks each jurisdiction confirmed or not; the older shape has no flag and was always final.
            var confirmed = !(j.TryGetProperty("Confirmed", out var c) && c.ValueKind == JsonValueKind.False);

            var entry = EntryFor(faction);
            entry.Bounty += bounty;
            entry.Fine += fine;
            if (!confirmed)
            {
                entry.UnconfirmedBounty += bounty;
                entry.UnconfirmedFine += fine;
            }
            entry.Crimes++;
            if (e.Timestamp > entry.LastCrime) entry.LastCrime = e.Timestamp;

            if (live)
            {
                _sessionBounty += bounty;
                _sessionFines += fine;
            }
            changed = true;
        }

        if (changed && live) _sessionCrimes++;
        return changed;
    }

    private bool ConfirmLocked(JournalEntry e)
    {
        var changed = false;
        foreach (var (faction, j) in JurisdictionsOf(e))
        {
            if (!_current.TryGetValue(faction, out var entry)) continue;
            var bounty = Math.Min(Amount(j, "ConfirmedBounty"), entry.UnconfirmedBounty);
            var fine = Math.Min(Amount(j, "ConfirmedFine"), entry.UnconfirmedFine);
            if (bounty <= 0 && fine <= 0) continue;
            entry.UnconfirmedBounty -= bounty;
            entry.UnconfirmedFine -= fine;
            changed = true;
        }
        return changed;
    }

    private bool PayoffLocked(JournalEntry e)
    {
        if (e.GetInt64("WasGlobalPayoff") is > 0 || e.GetBool("WasGlobalPayoff") == true) return ClearAllLocked();

        var changed = false;
        foreach (var (faction, j) in JurisdictionsOf(e))
        {
            if (!_current.TryGetValue(faction, out var entry)) continue;
            entry.Pay(Amount(j, "Bounty"), Amount(j, "Fine"));
            RemoveIfClearLocked(faction, entry);
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// Clear the whole record. A respawn after death settles every bounty and fine: in real journals the
    /// <c>Resurrect</c> cost of a hand-in equals the bounties held, and a recover costs the fines on top.
    /// </summary>
    private bool ClearAllLocked()
    {
        if (_current.Count == 0) return false;
        _current.Clear();
        return true;
    }

    /// <summary>The pre-4.5 payment events: <c>PayBounties</c> names a faction; <c>PayFines</c> may cover all fines.</summary>
    private bool PayLegacyLocked(JournalEntry e, bool bounties)
    {
        if (!bounties && e.GetBool("AllFines") == true)
        {
            var any = false;
            foreach (var (faction, entry) in _current.ToList())
            {
                if (entry.Fine <= 0) continue;
                entry.Pay(0, entry.Fine);
                RemoveIfClearLocked(faction, entry);
                any = true;
            }
            return any;
        }

        if (e.GetString("Faction") is not { Length: > 0 } name || !_current.TryGetValue(name, out var target)) return false;
        if (bounties) target.Pay(target.Bounty, 0);
        else target.Pay(0, target.Fine);
        RemoveIfClearLocked(name, target);
        return true;
    }

    // --- helpers -----------------------------------------------------------------------------------

    /// <summary>
    /// The jurisdictions an event names: the 4.5 <c>Jurisdictions</c> array, or the older single
    /// top-level <c>Faction</c> with its amounts on the event itself.
    /// </summary>
    private static IEnumerable<(string Faction, JsonElement Item)> JurisdictionsOf(JournalEntry e)
    {
        if (e.Raw.TryGetProperty("Jurisdictions", out var list))
        {
            if (list.ValueKind != JsonValueKind.Array) yield break;
            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                if (item.TryGetProperty("Name", out var n) && n.ValueKind == JsonValueKind.String
                    && n.GetString() is { Length: > 0 } name)
                    yield return (name, item);
            }
            yield break;
        }

        if (e.GetString("Faction") is { Length: > 0 } faction) yield return (faction, e.Raw);
    }

    private static long Amount(JsonElement item, string field) =>
        item.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) && n > 0 ? n : 0;

    private Entry EntryFor(string faction)
    {
        if (!_current.TryGetValue(faction, out var entry)) _current[faction] = entry = new Entry();
        return entry;
    }

    private void RemoveIfClearLocked(string faction, Entry entry)
    {
        if (entry.Bounty <= 0 && entry.Fine <= 0) _current.Remove(faction);
    }

    private Dictionary<string, Entry> RecordFor(string commander)
    {
        if (!_records.TryGetValue(commander, out var record))
            _records[commander] = record = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        return record;
    }

    private IReadOnlyList<CrimeJurisdiction> SnapshotLocked(int count) => _current
        .Select(kv => new CrimeJurisdiction(kv.Key, kv.Value.Bounty, kv.Value.Fine,
            kv.Value.UnconfirmedBounty, kv.Value.UnconfirmedFine, kv.Value.Crimes, kv.Value.LastCrime))
        .OrderByDescending(j => j.Total)
        .ThenBy(j => j.Faction, StringComparer.OrdinalIgnoreCase)
        .Take(count)
        .ToList();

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

    [GeneratedRegex("\"event\"\\s*:\\s*\"(?<name>[A-Za-z]+)\"", RegexOptions.CultureInvariant)]
    private static partial Regex EventNameRegex();

    /// <summary>One faction's running figures, mutated only under the gate.</summary>
    private sealed class Entry
    {
        public long Bounty;
        public long Fine;
        public long UnconfirmedBounty;
        public long UnconfirmedFine;
        public int Crimes;
        public DateTimeOffset LastCrime;

        /// <summary>Take a payment off the totals; the unconfirmed parts can never exceed what is left.</summary>
        public void Pay(long bounty, long fine)
        {
            Bounty = Math.Max(0, Bounty - bounty);
            Fine = Math.Max(0, Fine - fine);
            UnconfirmedBounty = Math.Min(UnconfirmedBounty, Bounty);
            UnconfirmedFine = Math.Min(UnconfirmedFine, Fine);
            if (Bounty == 0 && Fine == 0) Crimes = 0;
        }
    }
}
