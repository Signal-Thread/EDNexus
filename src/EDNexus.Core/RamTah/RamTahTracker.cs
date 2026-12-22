using System.Globalization;
using System.Text;
using System.Text.Json;
using SignalThread.Elite.Journal;
using EDNexus.Core.State;

namespace EDNexus.Core.RamTah;

/// <summary>
/// Feature service for the Ram Tah mission helper. It follows the mission events for Ram Tah's
/// missions through their whole life (accepted, completed, failed, abandoned), adds up what the active
/// ones ask for against what the commander holds, and records where Guardian sites and obelisk data
/// were found from the commander's own play. It owns its own derived state and only ever reads
/// <see cref="CommanderState"/>, which <see cref="StateTracker"/> alone writes.
/// </summary>
/// <remarks>
/// <para>
/// Unlike <see cref="Missions.MissionTracker"/>, which drops a mission the moment it ends, this keeps a
/// short history of ended missions so the card can show how each one finished.
/// </para>
/// <para>
/// Guardian sites come from <c>ApproachSettlement</c>, which carries the site's own latitude and
/// longitude, so <see cref="LoadHistory"/> can recover them from every journal on disk. Obelisk data
/// positions come from the live <c>Status.json</c> surface position at the moment of the pick-up; the
/// journal does not log a position with <c>MaterialCollected</c>, so these are recorded live only.
/// </para>
/// <para>Thread-safe: bus handlers, the history sweep and <see cref="Snapshot"/> may run on different threads.</para>
/// </remarks>
public sealed class RamTahTracker
{
    /// <summary>How many ended missions are kept for the card.</summary>
    public const int EndedHistory = 10;

    /// <summary>How many obelisk data pick-ups are kept.</summary>
    public const int MaxScans = 200;

    /// <summary>How many Guardian sites are kept.</summary>
    public const int MaxSites = 200;

    private static readonly string[] Events =
    {
        "MissionAccepted", "MissionCompleted", "MissionFailed", "MissionAbandoned", "MissionRedirected", "Missions",
        "Docked", "Undocked", "Location", "FSDJump", "CarrierJump", "ApproachSettlement", "MaterialCollected",
    };

    private static readonly HashSet<string> EventSet = new(Events, StringComparer.Ordinal);

    private readonly CommanderState? _state;
    private readonly Func<bool>? _isSuppressed;
    private readonly object _gate = new();
    private readonly Dictionary<long, RamTahMission> _missions = new();
    private readonly Dictionary<string, GuardianSite> _sites = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ObeliskScan> _scans = new();

    // Where the commander is, from this tracker's own view of the journal, so the history sweep and the
    // live stream are judged the same way (CommanderState only knows "now").
    private string? _system;
    private string? _dockedStation;

    /// <summary>Raised after anything the card shows has changed.</summary>
    public event Action? Changed;

    /// <param name="bus">The journal bus.</param>
    /// <param name="state">
    /// Commander state, read for the live surface position (obelisk data positions) and the inventory
    /// in <see cref="Snapshot"/>. Null records no obelisk positions and reports nothing held.
    /// </param>
    /// <param name="isSuppressed">While true (developer mode) <see cref="LoadHistory"/> does nothing.</param>
    public RamTahTracker(JournalEventBus bus, CommanderState? state = null, Func<bool>? isSuppressed = null)
    {
        _state = state;
        _isSuppressed = isSuppressed;
        foreach (var name in Events) bus.Subscribe(name, e => { if (Apply(e)) Changed?.Invoke(); });
    }

    /// <summary>Ram Tah missions still held, newest first.</summary>
    public IReadOnlyList<RamTahMission> Active
    {
        get { lock (_gate) return _missions.Values.Where(m => m.IsActive).OrderByDescending(m => m.Accepted).ToList(); }
    }

    /// <summary>Recently ended Ram Tah missions, newest first.</summary>
    public IReadOnlyList<RamTahMission> Ended
    {
        get { lock (_gate) return EndedLocked(); }
    }

    /// <summary>Guardian sites the commander has approached, most recent first.</summary>
    public IReadOnlyList<GuardianSite> Sites
    {
        get { lock (_gate) return _sites.Values.OrderByDescending(s => s.LastVisited).ToList(); }
    }

    /// <summary>Obelisk data pick-ups with a recorded position, most recent first.</summary>
    public IReadOnlyList<ObeliskScan> Scans
    {
        get { lock (_gate) return _scans.OrderByDescending(s => s.When).ToList(); }
    }

    /// <summary>Everything the card shows, with held counts read from <paramref name="state"/> (or the tracker's own state).</summary>
    public RamTahSnapshot Snapshot(CommanderState? state = null)
    {
        state ??= _state;
        List<RamTahMission> active;
        IReadOnlyList<RamTahMission> ended;
        List<GuardianSite> sites;
        List<ObeliskScan> scans;
        lock (_gate)
        {
            active = _missions.Values.Where(m => m.IsActive).OrderByDescending(m => m.Accepted).ToList();
            ended = EndedLocked();
            sites = _sites.Values.OrderByDescending(s => s.LastVisited).ToList();
            scans = _scans.OrderByDescending(s => s.When).ToList();
        }

        return new RamTahSnapshot(
            active, ended, Needs(active, state),
            state is null ? Array.Empty<GuardianHolding>() : RamTahRules.Holdings(state),
            sites, scans);
    }

    /// <summary>
    /// Add up what <paramref name="missions"/> ask for, merging the same item across missions, and set
    /// each total against what <paramref name="state"/> holds. Pure: exposed for tests and the CLI.
    /// </summary>
    public static IReadOnlyList<RamTahNeed> Needs(IEnumerable<RamTahMission> missions, CommanderState? state)
    {
        var totals = new Dictionary<string, (string Symbol, string Name, int Required)>(StringComparer.Ordinal);
        foreach (var m in missions)
        {
            if (!m.IsActive) continue;
            foreach (var r in m.Requirements)
            {
                var key = RamTahRules.Key(r.Symbol.Length > 0 ? r.Symbol : r.DisplayName);
                if (key.Length == 0) continue;
                totals[key] = totals.TryGetValue(key, out var t)
                    ? (t.Symbol, t.Name, t.Required + r.Required)
                    : (r.Symbol, r.DisplayName, r.Required);
            }
        }

        return totals.Values
            .Select(t =>
            {
                var (held, source) = state is null ? (0, RamTahItemSource.None) : RamTahRules.Held(state, t.Symbol, t.Name);
                return new RamTahNeed(t.Symbol, t.Name, t.Required, held, source);
            })
            .OrderBy(n => n.IsMet)
            .ThenBy(n => n.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Read every journal on disk, oldest first, so missions accepted and sites approached in earlier
    /// sessions are known (the start-up replay reads only the newest journal). Applying the newest file
    /// again during the replay is harmless: every handler sets state from the event, in order. A failure
    /// reading one file skips it. Returns the number of events applied.
    /// </summary>
    public int LoadHistory(string journalDir, CancellationToken ct = default)
    {
        if (_isSuppressed?.Invoke() == true) return 0;

        FileInfo[] files;
        try { files = new DirectoryInfo(journalDir).GetFiles("Journal.*.log"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException) { return 0; }

        var ordered = files
            .Select(f => (File: f, Key: JournalWatcher.SortKey(f)))
            .OrderBy(x => x.Key.WhenUtc)
            .ThenBy(x => x.Key.Part)
            .ThenBy(x => x.File.Name, StringComparer.Ordinal)
            .Select(x => x.File.FullName);

        var applied = 0;
        var changed = false;
        foreach (var path in ordered)
        {
            // Each file is a session of its own: where the commander is carries over only through its events.
            lock (_gate) { _system = null; _dockedStation = null; }
            foreach (var line in Lines(path))
            {
                ct.ThrowIfCancellationRequested();
                if (!IsCandidate(line)) continue;
                if (!JournalEntry.TryParse(line, historical: true, out var e) || !EventSet.Contains(e.Event)) continue;
                applied++;
                changed |= Apply(e);
            }
        }

        // The replay that follows starts the newest session again from its own first events.
        lock (_gate) { _system = null; _dockedStation = null; }
        if (changed) Changed?.Invoke();
        return applied;
    }

    /// <summary>Forget everything — used by "reset to live data".</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _missions.Clear();
            _sites.Clear();
            _scans.Clear();
            _system = null;
            _dockedStation = null;
        }

        Changed?.Invoke();
    }

    /// <summary>Apply one event. Returns whether anything the card shows changed.</summary>
    private bool Apply(JournalEntry e)
    {
        lock (_gate)
        {
            return e.Event switch
            {
                "MissionAccepted" => OnAccepted(e),
                "MissionCompleted" => OnEnded(e, RamTahMissionStatus.Completed),
                "MissionFailed" => OnEnded(e, RamTahMissionStatus.Failed),
                "MissionAbandoned" => OnEnded(e, RamTahMissionStatus.Abandoned),
                "MissionRedirected" => OnRedirected(e),
                "Missions" => OnSnapshot(e),
                "Docked" => OnDocked(e),
                "Undocked" => SetDocked(null),
                "Location" => OnLocation(e),
                "FSDJump" or "CarrierJump" => OnJump(e),
                "ApproachSettlement" => OnApproachSettlement(e),
                "MaterialCollected" => OnMaterialCollected(e),
                _ => false,
            };
        }
    }

    private bool OnAccepted(JournalEntry e)
    {
        if (e.GetInt64("MissionID") is not long id) return false;
        var name = e.GetString("Name");
        var localised = e.GetString("LocalisedName");
        var faction = e.GetString("Faction");
        var destStation = e.GetString("DestinationStation");
        var destSystem = e.GetString("DestinationSystem");
        if (!RamTahRules.IsRamTahMission(name, localised, faction, _dockedStation, _system, destStation, destSystem))
            return false;

        _missions[id] = new RamTahMission(
            MissionId: id,
            Title: localised ?? name ?? "Ram Tah mission",
            Faction: faction,
            Requirements: ReadRequirements(e),
            DestinationSystem: destSystem,
            DestinationStation: destStation,
            Expiry: ReadTime(e, "Expiry"),
            Reward: e.GetInt64("Reward") ?? 0,
            Accepted: e.Timestamp,
            Status: RamTahMissionStatus.Active);
        return true;
    }

    /// <summary>
    /// Ends a known mission. A Ram Tah mission whose acceptance the tracker never saw (a journal that
    /// starts after it) is still recorded from what the end event says, so it is not silently lost.
    /// </summary>
    private bool OnEnded(JournalEntry e, RamTahMissionStatus status)
    {
        if (e.GetInt64("MissionID") is not long id) return false;

        if (_missions.TryGetValue(id, out var mission))
        {
            _missions[id] = mission with
            {
                Status = status,
                Ended = e.Timestamp,
                Reward = e.GetInt64("Reward") ?? mission.Reward,
            };
            TrimEnded();
            return true;
        }

        var name = e.GetString("Name");
        var localised = e.GetString("LocalisedName");
        var faction = e.GetString("Faction");
        var destStation = e.GetString("DestinationStation");
        var destSystem = e.GetString("DestinationSystem");
        if (!RamTahRules.IsRamTahMission(name, localised, faction, _dockedStation, _system, destStation, destSystem))
            return false;

        _missions[id] = new RamTahMission(
            id, localised ?? name ?? "Ram Tah mission", faction, ReadRequirements(e), destSystem, destStation,
            Expiry: null, Reward: e.GetInt64("Reward") ?? 0, Accepted: e.Timestamp, Status: status, Ended: e.Timestamp);
        TrimEnded();
        return true;
    }

    private bool OnRedirected(JournalEntry e)
    {
        if (e.GetInt64("MissionID") is not long id || !_missions.TryGetValue(id, out var mission)) return false;
        _missions[id] = mission with
        {
            DestinationSystem = e.GetString("NewDestinationSystem") ?? mission.DestinationSystem,
            DestinationStation = e.GetString("NewDestinationStation") ?? mission.DestinationStation,
        };
        return true;
    }

    /// <summary>
    /// The start-up snapshot lists what the game still holds. An active mission missing from it ended
    /// while EDNexus was not watching; one listed under <c>Failed</c> has failed. Only acted on when the
    /// snapshot actually carries an <c>Active</c> list.
    /// </summary>
    private bool OnSnapshot(JournalEntry e)
    {
        if (!e.Raw.TryGetProperty("Active", out var activeArr) || activeArr.ValueKind != JsonValueKind.Array) return false;

        var live = new HashSet<long>();
        var failed = new HashSet<long>();
        Collect(activeArr, live);
        if (e.Raw.TryGetProperty("Complete", out var complete) && complete.ValueKind == JsonValueKind.Array) Collect(complete, live);
        if (e.Raw.TryGetProperty("Failed", out var failedArr) && failedArr.ValueKind == JsonValueKind.Array) Collect(failedArr, failed);

        var changed = false;
        foreach (var mission in _missions.Values.Where(m => m.IsActive).ToList())
        {
            if (live.Contains(mission.MissionId)) continue;
            var status = failed.Contains(mission.MissionId) ? RamTahMissionStatus.Failed : RamTahMissionStatus.Gone;
            _missions[mission.MissionId] = mission with { Status = status, Ended = e.Timestamp };
            changed = true;
        }

        if (changed) TrimEnded();
        return changed;

        static void Collect(JsonElement arr, HashSet<long> into)
        {
            foreach (var item in arr.EnumerateArray())
                if (item.ValueKind == JsonValueKind.Object
                    && item.TryGetProperty("MissionID", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var id))
                    into.Add(id);
        }
    }

    private bool OnDocked(JournalEntry e)
    {
        _system = e.GetString("StarSystem") ?? _system;
        return SetDocked(e.GetString("StationName"));
    }

    private bool OnLocation(JournalEntry e)
    {
        _system = e.GetString("StarSystem") ?? _system;
        return SetDocked(e.GetBool("Docked") == true ? e.GetString("StationName") : null);
    }

    private bool OnJump(JournalEntry e)
    {
        _system = e.GetString("StarSystem") ?? _system;
        return SetDocked(null);
    }

    /// <summary>Docking alone changes nothing on the card, so this always reports "no change".</summary>
    private bool SetDocked(string? station)
    {
        _dockedStation = string.IsNullOrWhiteSpace(station) ? null : station;
        return false;
    }

    /// <summary>
    /// A Guardian site approach. The game names Guardian sites with an <c>$Ancient…</c> symbol; the
    /// localised name is checked too in case the symbol changes. Needs a body and in-range coordinates.
    /// </summary>
    private bool OnApproachSettlement(JournalEntry e)
    {
        var symbol = e.GetString("Name");
        var localised = e.GetString("Name_Localised");
        if (!IsGuardianSite(symbol, localised)) return false;
        if (e.GetString("BodyName") is not { Length: > 0 } body) return false;
        if (e.GetDouble("Latitude") is not double lat || e.GetDouble("Longitude") is not double lon) return false;
        if (!double.IsFinite(lat) || !double.IsFinite(lon) || Math.Abs(lat) > 90 || Math.Abs(lon) > 180) return false;

        var system = e.GetString("StarSystem") ?? _system;
        var name = localised ?? symbol ?? "Guardian site";
        var key = $"{system}|{body}|{symbol ?? name}";
        if (!_sites.ContainsKey(key) && _sites.Count >= MaxSites)
            _sites.Remove(_sites.MinBy(kv => kv.Value.LastVisited).Key);
        _sites[key] = new GuardianSite(system, body, name, lat, lon, e.Timestamp);
        return true;
    }

    /// <summary>True when an <c>ApproachSettlement</c> name marks a Guardian site.</summary>
    public static bool IsGuardianSite(string? symbol, string? localised)
    {
        if (symbol is { } s && s.TrimStart().StartsWith("$Ancient", StringComparison.OrdinalIgnoreCase)) return true;
        var key = RamTahRules.Key(localised);
        return key.Contains("guardian", StringComparison.Ordinal) || key.Contains("ancientruins", StringComparison.Ordinal);
    }

    /// <summary>
    /// Obelisk data picked up live while the game reports a surface position: record where. A replayed
    /// pick-up is skipped, since the position on hand then is today's, not the one at the time.
    /// </summary>
    private bool OnMaterialCollected(JournalEntry e)
    {
        if (e.IsHistorical || _state?.Position is not { } pos) return false;
        var symbol = e.GetString("Name");
        if (!RamTahRules.IsObeliskData(symbol)) return false;

        var material = RamTahRules.NormaliseSymbol(symbol);
        var lat = Math.Round(pos.Latitude, 4);
        var lon = Math.Round(pos.Longitude, 4);
        var system = _state.StarSystem ?? _system;
        if (_scans.Any(s => s.Material == material && s.Latitude == lat && s.Longitude == lon
                            && string.Equals(s.Body, pos.BodyName, StringComparison.OrdinalIgnoreCase)))
            return false;

        if (_scans.Count >= MaxScans) _scans.RemoveAt(0);
        _scans.Add(new ObeliskScan(
            system, pos.BodyName, lat, lon, material,
            e.GetString("Name_Localised") ?? RamTahRules.MaterialName(material) ?? material, e.Timestamp));
        return true;
    }

    /// <summary>The item a mission asks for: <c>Commodity</c> (+ <c>_Localised</c>) and <c>Count</c>, when present.</summary>
    private static IReadOnlyList<RamTahRequirement> ReadRequirements(JournalEntry e)
    {
        var raw = e.GetString("Commodity");
        var localised = e.GetString("Commodity_Localised");
        if (string.IsNullOrWhiteSpace(raw) && string.IsNullOrWhiteSpace(localised)) return Array.Empty<RamTahRequirement>();

        var symbol = RamTahRules.NormaliseSymbol(raw);
        var count = e.GetInt64("Count") is long c && c > 0 ? (int)Math.Min(c, int.MaxValue) : 1;
        var display = localised ?? RamTahRules.MaterialName(symbol) ?? symbol;
        return new[] { new RamTahRequirement(symbol, display, count) };
    }

    private IReadOnlyList<RamTahMission> EndedLocked()
        => _missions.Values.Where(m => !m.IsActive).OrderByDescending(m => m.Ended ?? m.Accepted).ToList();

    /// <summary>Keep only the newest <see cref="EndedHistory"/> ended missions.</summary>
    private void TrimEnded()
    {
        var excess = _missions.Values.Where(m => !m.IsActive)
            .OrderByDescending(m => m.Ended ?? m.Accepted)
            .Skip(EndedHistory)
            .Select(m => m.MissionId)
            .ToList();
        foreach (var id in excess) _missions.Remove(id);
    }

    private static DateTimeOffset? ReadTime(JournalEntry e, string prop)
        => e.GetString(prop) is { Length: > 0 } s
           && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) ? parsed : null;

    private static IEnumerable<string> Lines(string path)
    {
        StreamReader reader;
        try
        {
            reader = new StreamReader(
                new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            yield break;
        }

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

    /// <summary>Cheap pre-filter so the sweep parses only the events it handles.</summary>
    private static bool IsCandidate(string line)
    {
        var at = line.IndexOf("\"event\"", StringComparison.Ordinal);
        if (at < 0) return false;
        var i = at + 7;
        while (i < line.Length && (line[i] == ' ' || line[i] == ':')) i++;
        if (i >= line.Length || line[i] != '"') return true;
        var end = line.IndexOf('"', i + 1);
        if (end < 0) return true;
        return EventSet.Contains(line.Substring(i + 1, end - i - 1));
    }
}
