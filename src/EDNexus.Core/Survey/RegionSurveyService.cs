using System.Text;
using System.Text.RegularExpressions;
using SignalThread.Elite.Journal;
using EDNexus.Core.Navigation;

namespace EDNexus.Core.Survey;

/// <summary>
/// Feature service behind the Region Survey card: the commander's surveys (a sphere around a system, or
/// one boxel), which of their systems have been visited or fully scanned, how many remain, and the
/// nearest one still to do. It owns its own derived state and never touches <c>CommanderState</c>.
/// </summary>
/// <remarks>
/// <para>Arrivals (<c>FSDJump</c>, <c>CarrierJump</c>, <c>Location</c>) mark a system visited and move the
/// commander's position (from <c>StarPos</c>); <c>FSSAllBodiesFound</c> marks it scanned. Systems are
/// matched by <c>SystemAddress</c>, falling back to the name for events that lack one.</para>
/// <para>A new survey starts with what is already known: every arrival and scan seen since start-up, and,
/// when a journal folder is given, every one in the journals on disk (swept on a worker thread after the
/// survey is created, so a large history never blocks the caller).</para>
/// <para>Surveys are saved through a <see cref="RegionSurveyStore"/>, debounced so a burst of replayed
/// jumps writes once, and never while <c>suppressed</c> says developer mode is fabricating events.</para>
/// <para>Thread-safety: bus handlers run on the watcher thread, <see cref="CreateAsync"/> completes on a
/// worker; everything is guarded by one lock and <see cref="Changed"/> is raised outside it.</para>
/// </remarks>
public sealed partial class RegionSurveyService : IDisposable
{
    /// <summary>The most systems one survey lists by default.</summary>
    public const int DefaultMaxSystems = 5_000;

    private readonly IRegionSystemSource? _source;
    private readonly RegionSurveyStore? _store;
    private readonly Func<bool> _suppressed;
    private readonly string? _journalDirectory;
    private readonly TimeProvider _time;
    private readonly TimeSpan _saveDelay;
    private readonly int _maxSystems;
    private readonly object _gate = new();
    private readonly Timer? _saveTimer;

    private readonly List<Survey> _surveys = new();
    // Arrivals and scans seen since start-up, so a survey created later starts with them.
    private readonly Dictionary<long, Seen> _seenByAddress = new();
    private readonly Dictionary<string, Seen> _seenByName = new(StringComparer.OrdinalIgnoreCase);
    private SystemCoords? _position;
    private string? _currentSystem;
    private string? _selectedId;
    private int _version;
    private bool _dirty;
    private bool _disposed;
    private Task _historyTask = Task.CompletedTask;
    private IReadOnlyList<RegionSurveySummary>? _summaries;
    private int _summariesVersion = -1;

    /// <summary>Raised after anything changes. May fire on a background thread.</summary>
    public event Action? Changed;

    /// <param name="bus">The journal bus.</param>
    /// <param name="source">Where region listings come from; null for none (creating a survey then fails).</param>
    /// <param name="store">Where surveys are saved; null keeps them in memory only (the CLI, tests).</param>
    /// <param name="suppressed">While true, nothing is saved (developer mode).</param>
    /// <param name="journalDirectory">When given, a new survey is filled from every journal on disk.</param>
    /// <param name="time">Clock for creation stamps.</param>
    /// <param name="saveDelay">How long to wait for more changes before writing (default 2 s).</param>
    /// <param name="maxSystems">The most systems one survey lists.</param>
    public RegionSurveyService(
        JournalEventBus bus,
        IRegionSystemSource? source = null,
        RegionSurveyStore? store = null,
        Func<bool>? suppressed = null,
        string? journalDirectory = null,
        TimeProvider? time = null,
        TimeSpan? saveDelay = null,
        int maxSystems = DefaultMaxSystems)
    {
        _source = source;
        _store = store;
        _suppressed = suppressed ?? (() => false);
        _journalDirectory = journalDirectory;
        _time = time ?? TimeProvider.System;
        _saveDelay = saveDelay ?? TimeSpan.FromSeconds(2);
        _maxSystems = Math.Max(1, maxSystems);

        if (_store is not null)
        {
            _saveTimer = new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
            Restore(_store.Load());
        }

        bus.Subscribe("FSDJump", OnArrival);
        bus.Subscribe("CarrierJump", OnArrival);
        bus.Subscribe("Location", OnArrival);
        bus.Subscribe("FSSAllBodiesFound", OnAllBodiesFound);
    }

    /// <summary>True when an online source is wired, so surveys can be created.</summary>
    public bool CanCreate => _source is not null;

    /// <summary>The data source's name ("Spansh"), or empty without one.</summary>
    public string SourceName => _source?.SourceName ?? "";

    /// <summary>Bumped on every change; a UI can skip work while it is unchanged.</summary>
    public int Version
    {
        get { lock (_gate) return _version; }
    }

    /// <summary>The commander's last known galactic position, from <c>StarPos</c>.</summary>
    public SystemCoords? Position
    {
        get { lock (_gate) return _position; }
    }

    /// <summary>The system the commander was last seen in.</summary>
    public string? CurrentSystem
    {
        get { lock (_gate) return _currentSystem; }
    }

    /// <summary>The survey the card shows; persisted. Setting an unknown id is ignored.</summary>
    public string? SelectedId
    {
        get { lock (_gate) return _selectedId; }
        set
        {
            lock (_gate)
            {
                if (value == _selectedId || (value is not null && Find(value) is null)) return;
                _selectedId = value;
                TouchLocked();
            }
            Changed?.Invoke();
        }
    }

    /// <summary>Every survey's progress, oldest first. Cached until the next change.</summary>
    public IReadOnlyList<RegionSurveySummary> Surveys
    {
        get
        {
            lock (_gate)
            {
                if (_summaries is null || _summariesVersion != _version)
                {
                    _summaries = _surveys.Select(SummarizeLocked).ToList();
                    _summariesVersion = _version;
                }
                return _summaries;
            }
        }
    }

    /// <summary>One survey's progress, or null for an unknown id.</summary>
    public RegionSurveySummary? Get(string id) => Surveys.FirstOrDefault(s => s.Id == id);

    /// <summary>
    /// Up to <paramref name="max"/> of the survey's unfinished systems, nearest to the commander first
    /// (to the region centre while the commander's position is unknown).
    /// </summary>
    public IReadOnlyList<SurveyTarget> Remaining(string id, int max)
    {
        lock (_gate)
        {
            if (Find(id) is not { } s) return Array.Empty<SurveyTarget>();
            var from = FromLocked(s, out _);
            return SurveyPlanner.NearestFirst(s.Systems.Where(e => !e.IsDone(s.Goal)), e => e.Coords, from, max)
                .Select(x => x.Item.ToTarget(x.DistanceLy))
                .ToList();
        }
    }

    /// <summary>
    /// A visiting order for up to <paramref name="max"/> unfinished systems, starting from the commander:
    /// each next stop is the nearest one left. The distance on each target is the leg to it.
    /// </summary>
    public IReadOnlyList<SurveyTarget> Tour(string id, int max)
    {
        lock (_gate)
        {
            if (Find(id) is not { } s) return Array.Empty<SurveyTarget>();
            var from = FromLocked(s, out _);
            return SurveyPlanner.GreedyTour(s.Systems.Where(e => !e.IsDone(s.Goal)), e => e.Coords, from, max)
                .Select(x => x.Item.ToTarget(x.LegLy))
                .ToList();
        }
    }

    /// <summary>
    /// List the region's systems through the source and add the survey. Returns once it is added (or
    /// failed); filling it from the journals on disk carries on in the background.
    /// </summary>
    public async Task<SurveyCreateResult> CreateAsync(SurveyRegion region, SurveyGoal goal, string? label = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(region);
        if (_source is null) return SurveyCreateResult.Failure(SurveyCreateError.NoSource);

        var listing = await _source.ListAsync(region, _maxSystems, ct).ConfigureAwait(false);
        if (!listing.IsOk) return SurveyCreateResult.Failure(SurveyCreateError.ListingFailed, listing.Error);
        if (listing.Systems.Count == 0) return SurveyCreateResult.Failure(SurveyCreateError.NoSystems);

        var survey = new Survey(
            Guid.NewGuid().ToString("N"), (label ?? "").Trim(), region, goal, _time.GetUtcNow(),
            string.IsNullOrEmpty(listing.Source) ? _source.SourceName : listing.Source, listing.Truncated, listing.Centre);
        foreach (var s in listing.Systems)
            if (s.SystemAddress > 0 && !string.IsNullOrWhiteSpace(s.Name))
                survey.Add(new Entry(s.SystemAddress, s.Name, s.Coords, s.BodyCount));

        RegionSurveySummary summary;
        lock (_gate)
        {
            foreach (var e in survey.Systems)
            {
                var seen = _seenByAddress.GetValueOrDefault(e.Address) ?? _seenByName.GetValueOrDefault(e.Name);
                if (seen is not null) e.Mark(seen.Visited, seen.Scanned);
            }
            _surveys.Add(survey);
            _selectedId = survey.Id;
            TouchLocked();
            summary = SummarizeLocked(survey);
        }
        Changed?.Invoke();
        StartHistorySweep(survey.Id);
        return SurveyCreateResult.Ok(summary);
    }

    /// <summary>Remove a survey. Returns false for an unknown id.</summary>
    public bool Remove(string id)
    {
        lock (_gate)
        {
            var index = _surveys.FindIndex(s => s.Id == id);
            if (index < 0) return false;
            _surveys.RemoveAt(index);
            if (_selectedId == id) _selectedId = _surveys.Count > 0 ? _surveys[^1].Id : null;
            TouchLocked();
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>Change what finishes a system for a survey. Returns false for an unknown id.</summary>
    public bool SetGoal(string id, SurveyGoal goal)
    {
        lock (_gate)
        {
            if (Find(id) is not { } s) return false;
            if (s.Goal == goal) return true;
            s.Goal = goal;
            TouchLocked();
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Replace the surveys with saved ones (unusable records are dropped). Progress seen since start-up is
    /// applied on top. Does not save.
    /// </summary>
    public void Restore(RegionSurveyData data)
    {
        lock (_gate)
        {
            _surveys.Clear();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in data.Surveys ?? [])
            {
                if (FromRecord(r) is not { } s || !ids.Add(s.Id)) continue;
                foreach (var e in s.Systems)
                {
                    var seen = _seenByAddress.GetValueOrDefault(e.Address) ?? _seenByName.GetValueOrDefault(e.Name);
                    if (seen is not null) e.Mark(seen.Visited, seen.Scanned);
                }
                _surveys.Add(s);
            }
            _selectedId = data.SelectedId is { } sel && ids.Contains(sel) ? sel : _surveys.LastOrDefault()?.Id;
            _version++;
        }
        Changed?.Invoke();
    }

    /// <summary>The surveys in their on-disk form.</summary>
    public RegionSurveyData Export()
    {
        lock (_gate) return ExportLocked();
    }

    /// <summary>Write pending changes now (a no-op without a store, without changes, or in developer mode).</summary>
    public void Flush()
    {
        RegionSurveyData data;
        lock (_gate)
        {
            if (!_dirty || _store is null) return;
            _dirty = false;
            if (_suppressed()) return;
            data = ExportLocked();
        }
        if (!_store.TrySave(data))
            System.Diagnostics.Trace.TraceWarning($"Region survey: could not save {_store.Path}.");
    }

    /// <summary>Completes when the latest journal-history sweep has been applied (tests, the CLI).</summary>
    public Task WhenHistorySweptAsync()
    {
        lock (_gate) return _historyTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _saveTimer?.Dispose();
        Flush();
    }

    // --- journal events ---------------------------------------------------------------------------

    private void OnArrival(JournalEntry e)
    {
        var address = e.GetInt64("SystemAddress");
        var name = e.GetString("StarSystem");
        var pos = ReadStarPos(e);
        bool changed;
        lock (_gate)
        {
            changed = false;
            if (pos is not null && pos != _position) { _position = pos; changed = true; }
            if (name is { Length: > 0 } && name != _currentSystem) { _currentSystem = name; changed = true; }
            changed |= RecordLocked(address, name, e.Timestamp, scanned: false);
            if (changed) _version++;
        }
        if (changed) Changed?.Invoke();
    }

    private void OnAllBodiesFound(JournalEntry e)
    {
        bool changed;
        lock (_gate)
        {
            changed = RecordLocked(e.GetInt64("SystemAddress"), e.GetString("SystemName"), e.Timestamp, scanned: true);
            if (changed) _version++;
        }
        if (changed) Changed?.Invoke();
    }

    /// <summary>Remember an arrival or scan and mark it in every survey. True when a survey changed.</summary>
    private bool RecordLocked(long? address, string? name, DateTimeOffset at, bool scanned)
    {
        if (address is not > 0 && string.IsNullOrWhiteSpace(name)) return false;
        DateTimeOffset? visited = at;
        DateTimeOffset? scan = scanned ? at : null;

        var seen = address is > 0 ? Seen.Get(_seenByAddress, address.Value) : Seen.Get(_seenByName, name!);
        seen.Mark(visited, scan);
        if (address is > 0 && !string.IsNullOrWhiteSpace(name)) Seen.Get(_seenByName, name).Mark(visited, scan);

        var changed = false;
        foreach (var s in _surveys)
            if (s.Match(address, name) is { } entry && entry.Mark(visited, scan)) changed = true;
        if (changed) MarkDirtyLocked();
        return changed;
    }

    private static SystemCoords? ReadStarPos(JournalEntry e)
    {
        if (!e.Raw.TryGetProperty("StarPos", out var p) || p.ValueKind != System.Text.Json.JsonValueKind.Array || p.GetArrayLength() != 3)
            return null;
        var v = new double[3];
        for (var i = 0; i < 3; i++)
        {
            var el = p[i];
            if (el.ValueKind != System.Text.Json.JsonValueKind.Number || !el.TryGetDouble(out v[i]) || !double.IsFinite(v[i])) return null;
        }
        return new SystemCoords(v[0], v[1], v[2]);
    }

    // --- journal history --------------------------------------------------------------------------

    private void StartHistorySweep(string surveyId)
    {
        if (_journalDirectory is null) return;
        var dir = _journalDirectory;
        lock (_gate)
        {
            var previous = _historyTask;
            _historyTask = Task.Run(async () =>
            {
                await previous.ConfigureAwait(false);
                try { SweepHistory(dir, surveyId); }
                catch (Exception ex) { System.Diagnostics.Trace.TraceWarning($"Region survey: journal history sweep failed: {ex.Message}"); }
            });
        }
    }

    /// <summary>Apply every arrival and scan in the journals on disk to one survey. Never throws for a bad file.</summary>
    private void SweepHistory(string dir, string surveyId)
    {
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(dir, "Journal.*.log").ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return; }

        var changed = false;
        foreach (var file in files)
        {
            lock (_gate)
                if (_disposed || Find(surveyId) is null) return;

            var marks = new List<(long? Address, string? Name, DateTimeOffset At, bool Scanned)>();
            foreach (var line in Lines(file))
            {
                var m = EventNameRegex().Match(line);
                if (!m.Success) continue;
                var ev = m.Groups["name"].Value;
                var scan = ev == "FSSAllBodiesFound";
                if (!scan && ev is not ("FSDJump" or "CarrierJump" or "Location")) continue;
                if (!JournalEntry.TryParse(line, historical: true, out var e)) continue;
                marks.Add((e.GetInt64("SystemAddress"), e.GetString(scan ? "SystemName" : "StarSystem"), e.Timestamp, scan));
            }
            if (marks.Count == 0) continue;

            lock (_gate)
            {
                if (Find(surveyId) is not { } s) return;
                var fileChanged = false;
                foreach (var (address, name, at, scanned) in marks)
                    if (s.Match(address, name) is { } entry && entry.Mark(at, scanned ? at : null)) fileChanged = true;
                if (fileChanged)
                {
                    changed = true;
                    TouchLocked();
                }
            }
        }
        if (changed) Changed?.Invoke();
    }

    private static IEnumerable<string> Lines(string path)
    {
        StreamReader reader;
        try
        {
            reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), Encoding.UTF8);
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

    // --- helpers ----------------------------------------------------------------------------------

    private Survey? Find(string id) => _surveys.FirstOrDefault(s => s.Id == id);

    private void TouchLocked()
    {
        _version++;
        MarkDirtyLocked();
    }

    private void MarkDirtyLocked()
    {
        if (_store is null || _disposed) return;
        _dirty = true;
        try { _saveTimer?.Change(_saveDelay, Timeout.InfiniteTimeSpan); }
        catch (ObjectDisposedException) { }
    }

    private SystemCoords FromLocked(Survey s, out bool fromCentre)
    {
        fromCentre = _position is null;
        return _position ?? s.Centre ?? s.Systems.FirstOrDefault()?.Coords ?? new SystemCoords(0, 0, 0);
    }

    private RegionSurveySummary SummarizeLocked(Survey s)
    {
        int visited = 0, scanned = 0, remaining = 0;
        foreach (var e in s.Systems)
        {
            if (e.Visited is not null) visited++;
            if (e.Scanned is not null) scanned++;
            if (!e.IsDone(s.Goal)) remaining++;
        }
        var from = FromLocked(s, out var fromCentre);
        var (next, distance) = SurveyPlanner.Nearest(s.Systems.Where(e => !e.IsDone(s.Goal)), e => e.Coords, from);
        return new RegionSurveySummary
        {
            Id = s.Id,
            Label = s.Label,
            Region = s.Region,
            Goal = s.Goal,
            Created = s.Created,
            Total = s.Systems.Count,
            Visited = visited,
            Scanned = scanned,
            Remaining = remaining,
            Next = next?.ToTarget(distance),
            DistancesFromCentre = fromCentre,
            Source = s.Source,
            Truncated = s.Truncated,
        };
    }

    private RegionSurveyData ExportLocked() => new()
    {
        SelectedId = _selectedId,
        Surveys = _surveys.Select(s => (RegionSurveyRecord?)new RegionSurveyRecord
        {
            Id = s.Id,
            Label = s.Label,
            Kind = s.Region.Kind,
            Centre = s.Region.Centre,
            RadiusLy = s.Region.RadiusLy,
            Goal = s.Goal,
            Created = s.Created,
            Source = s.Source,
            Truncated = s.Truncated,
            CentreX = s.Centre?.X,
            CentreY = s.Centre?.Y,
            CentreZ = s.Centre?.Z,
            Systems = s.Systems.Select(e => (RegionSurveySystemRecord?)new RegionSurveySystemRecord
            {
                Address = e.Address,
                Name = e.Name,
                X = e.Coords.X,
                Y = e.Coords.Y,
                Z = e.Coords.Z,
                BodyCount = e.BodyCount,
                Visited = e.Visited,
                Scanned = e.Scanned,
            }).ToList(),
        }).ToList(),
    };

    private static Survey? FromRecord(RegionSurveyRecord? r)
    {
        if (r is null || string.IsNullOrWhiteSpace(r.Id) || string.IsNullOrWhiteSpace(r.Centre)) return null;
        SurveyRegion? region = r.Kind switch
        {
            SurveyRegionKind.Sphere => SurveyRegion.Sphere(r.Centre, r.RadiusLy),
            SurveyRegionKind.Boxel => BoxelName.TryParseBoxel(r.Centre, out var b) ? SurveyRegion.ForBoxel(b) : null,
            _ => null,
        };
        if (region is null) return null;

        SystemCoords? centre = r.CentreX is { } cx && r.CentreY is { } cy && r.CentreZ is { } cz &&
                               double.IsFinite(cx) && double.IsFinite(cy) && double.IsFinite(cz)
            ? new SystemCoords(cx, cy, cz)
            : null;
        var goal = Enum.IsDefined(r.Goal) ? r.Goal : SurveyGoal.Visit;
        var s = new Survey(r.Id, r.Label ?? "", region, goal, r.Created, r.Source ?? "", r.Truncated, centre);
        foreach (var x in r.Systems ?? [])
        {
            if (x is null || x.Address <= 0 || string.IsNullOrWhiteSpace(x.Name) ||
                !double.IsFinite(x.X) || !double.IsFinite(x.Y) || !double.IsFinite(x.Z)) continue;
            var e = new Entry(x.Address, x.Name, new SystemCoords(x.X, x.Y, x.Z), x.BodyCount is >= 0 ? x.BodyCount : null);
            e.Mark(x.Visited, x.Scanned);
            s.Add(e);
        }
        return s.Systems.Count > 0 ? s : null;
    }

    /// <summary>One survey; mutated only under the gate.</summary>
    private sealed class Survey(string id, string label, SurveyRegion region, SurveyGoal goal, DateTimeOffset created, string source, bool truncated, SystemCoords? centre)
    {
        private readonly Dictionary<long, Entry> _byAddress = new();
        private readonly Dictionary<string, Entry> _byName = new(StringComparer.OrdinalIgnoreCase);

        public string Id { get; } = id;
        public string Label { get; } = label;
        public SurveyRegion Region { get; } = region;
        public SurveyGoal Goal { get; set; } = goal;
        public DateTimeOffset Created { get; } = created;
        public string Source { get; } = source;
        public bool Truncated { get; } = truncated;
        public SystemCoords? Centre { get; } = centre;
        public List<Entry> Systems { get; } = new();

        /// <summary>Add a system; a repeated address is ignored.</summary>
        public void Add(Entry e)
        {
            if (!_byAddress.TryAdd(e.Address, e)) return;
            _byName.TryAdd(e.Name, e);
            Systems.Add(e);
        }

        /// <summary>The system an event names: by address, else (only when it has none) by name.</summary>
        public Entry? Match(long? address, string? name)
        {
            if (address is > 0) return _byAddress.GetValueOrDefault(address.Value);
            return name is { Length: > 0 } ? _byName.GetValueOrDefault(name) : null;
        }
    }

    /// <summary>One system of a survey; mutated only under the gate.</summary>
    private sealed class Entry(long address, string name, SystemCoords coords, int? bodyCount)
    {
        public long Address { get; } = address;
        public string Name { get; } = name;
        public SystemCoords Coords { get; } = coords;
        public int? BodyCount { get; } = bodyCount;
        public DateTimeOffset? Visited { get; private set; }
        public DateTimeOffset? Scanned { get; private set; }

        public bool IsDone(SurveyGoal goal) => goal == SurveyGoal.Scan ? Scanned is not null : Visited is not null;

        /// <summary>Record a visit and/or scan, keeping the earliest of each (a scan implies a visit). True when anything changed.</summary>
        public bool Mark(DateTimeOffset? visited, DateTimeOffset? scanned)
        {
            visited ??= scanned;
            var changed = false;
            if (visited is { } v && (Visited is null || v < Visited)) { Visited = v; changed = true; }
            if (scanned is { } sc && (Scanned is null || sc < Scanned)) { Scanned = sc; changed = true; }
            return changed;
        }

        public SurveyTarget ToTarget(double distanceLy) => new(Address, Name, distanceLy, BodyCount, Visited, Scanned);
    }

    /// <summary>The earliest arrival and scan seen for one system since start-up.</summary>
    private sealed class Seen
    {
        public DateTimeOffset? Visited;
        public DateTimeOffset? Scanned;

        public void Mark(DateTimeOffset? visited, DateTimeOffset? scanned)
        {
            visited ??= scanned;
            if (visited is { } v && (Visited is null || v < Visited)) Visited = v;
            if (scanned is { } s && (Scanned is null || s < Scanned)) Scanned = s;
        }

        public static Seen Get<TKey>(Dictionary<TKey, Seen> map, TKey key) where TKey : notnull
        {
            if (!map.TryGetValue(key, out var seen)) map[key] = seen = new Seen();
            return seen;
        }
    }
}
