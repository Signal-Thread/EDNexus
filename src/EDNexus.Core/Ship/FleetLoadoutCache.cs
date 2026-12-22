using System.Text;
using System.Text.Json;
using SignalThread.Elite.Journal;

namespace EDNexus.Core.Ship;

/// <summary>One ship in the commander's fleet, as last seen in the journal.</summary>
/// <param name="ShipId">The game's per-commander ship id.</param>
/// <param name="ShipType">Journal ship symbol, lower-cased; null if never seen.</param>
/// <param name="ShipTypeName">The ship type for display (localised where the journal gave one).</param>
/// <param name="Name">The commander's name for the ship, or null.</param>
/// <param name="Ident">The ship's ident, or null.</param>
/// <param name="StarSystem">Where it is stored, when known.</param>
/// <param name="StationName">The station it is stored at, when known.</param>
/// <param name="InTransit">True when the game last listed it as in transit.</param>
/// <param name="TransferArrives">When an ordered transfer completes, if one was.</param>
/// <param name="IsCurrent">True for the ship the commander is flying.</param>
/// <param name="LoadoutSeen">Journal time of the cached loadout.</param>
/// <param name="LoadoutJson">The latest <c>Loadout</c> event for the ship, verbatim; null until flown.</param>
public sealed record FleetShip(
    long ShipId,
    string? ShipType,
    string? ShipTypeName,
    string? Name,
    string? Ident,
    string? StarSystem,
    string? StationName,
    bool InTransit,
    DateTimeOffset? TransferArrives,
    bool IsCurrent,
    DateTimeOffset? LoadoutSeen,
    string? LoadoutJson)
{
    /// <summary>True when a loadout with modules is cached, so the ship can be exported.</summary>
    public bool HasLoadout => LoadoutJson is not null;
}

/// <summary>
/// Remembers the latest <c>Loadout</c> of every ship the commander has flown, keyed by
/// <c>ShipID</c>, plus where each stored ship is (from <c>StoredShips</c> and the shipyard events), so
/// any ship — not only the current one — can be opened in a planner. Sold ships are dropped.
/// </summary>
/// <remarks>
/// <para>
/// A feature service: it owns its own state and never writes to <c>CommanderState</c>. The fleet is
/// kept per commander and, when a <see cref="FleetLoadoutStore"/> is supplied, saved to disk (debounced)
/// so it survives a restart. <see cref="SweepHistory"/> fills it from every journal file on disk.
/// </para>
/// <para>
/// Every update is guarded by journal time, so history can be applied in any order relative to the
/// saved file and the live journal: an older event never overwrites a newer one, and a ship removed at
/// time T is not resurrected by an event from before T.
/// </para>
/// <para>Thread-safe: bus handlers, the sweep and <see cref="Snapshot"/> may run on different threads.</para>
/// </remarks>
public sealed class FleetLoadoutCache : IDisposable
{
    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(1);

    /// <summary>Fleets of commanders seen while developer mode fabricates events are kept apart, and never saved.</summary>
    private const string DevPrefix = "\u0001dev:";

    private static readonly string[] Events =
    {
        "Fileheader", "Commander", "LoadGame", "Loadout", "StoredShips", "ShipyardSwap", "ShipyardTransfer",
        "ShipyardSell", "SellShipOnRebuy", "SetUserShipName", "ShipyardBuy", "ShipyardNew",
        // Not fleet events, but they say which station a swapped-out or transferred ship ends up at.
        "Docked", "Undocked", "Location", "FSDJump", "CarrierJump",
    };

    private static readonly HashSet<string> EventSet = new(Events, StringComparer.Ordinal);

    private readonly FleetLoadoutStore? _store;
    private readonly Func<bool>? _isSuppressed;
    private readonly object _gate = new();
    private readonly Dictionary<string, Fleet> _fleets = new(StringComparer.OrdinalIgnoreCase);
    private readonly Context _live = new();
    private readonly Timer _timer;
    private int _version;
    private bool _disposed;

    /// <param name="bus">The bus to follow live events on.</param>
    /// <param name="store">Where to persist fleets; null keeps them in memory only (the CLI).</param>
    /// <param name="isSuppressed">
    /// While true (developer mode) events go to a separate in-memory fleet, nothing is loaded or saved
    /// and the history sweep does nothing, so fabricated ships never reach a real commander's file.
    /// </param>
    public FleetLoadoutCache(JournalEventBus bus, FleetLoadoutStore? store = null, Func<bool>? isSuppressed = null)
    {
        _store = store;
        _isSuppressed = isSuppressed;
        _timer = new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
        foreach (var name in Events) bus.Subscribe(name, OnLive);
    }

    /// <summary>Raised (on the thread that applied the event) whenever the current commander's fleet changes.</summary>
    public event Action? Changed;

    /// <summary>Bumped on every change, so a poller can skip rebuilding when nothing moved.</summary>
    public int Version => Volatile.Read(ref _version);

    private bool Suppressed => _isSuppressed?.Invoke() == true;

    /// <summary>
    /// The current commander's fleet: the ship being flown first, then ships with a cached loadout
    /// (most recently flown first), then the rest by name. Empty until a commander is known.
    /// </summary>
    public IReadOnlyList<FleetShip> Snapshot()
    {
        lock (_gate)
        {
            if (_live.Key is null || !_fleets.TryGetValue(_live.Key, out var fleet)) return Array.Empty<FleetShip>();
            return fleet.Ships.Values
                .Select(r => ToShip(r, fleet.CurrentShipId))
                .OrderByDescending(s => s.IsCurrent)
                .ThenByDescending(s => s.HasLoadout)
                .ThenByDescending(s => s.LoadoutSeen ?? DateTimeOffset.MinValue)
                .ThenBy(s => s.Name ?? s.ShipTypeName ?? "", StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(s => s.ShipId)
                .ToList();
        }
    }

    /// <summary>
    /// Reads every <c>Journal.*.log</c> in <paramref name="journalDir"/>, oldest first, and folds the
    /// fleet events into the cache (without publishing them on the bus). Safe to repeat; files that are
    /// locked or gone are skipped. Does nothing while suppressed.
    /// </summary>
    /// <returns>How many fleet events were applied.</returns>
    public int SweepHistory(string journalDir, CancellationToken ct = default)
    {
        if (Suppressed) return 0;

        FileInfo[] files;
        try { files = new DirectoryInfo(journalDir).GetFiles("Journal.*.log"); }
        catch { return 0; }

        var ordered = files
            .Select(f => (File: f, Key: JournalWatcher.SortKey(f)))
            .OrderBy(x => x.Key.WhenUtc)
            .ThenBy(x => x.Key.Part)
            .ThenBy(x => x.File.Name, StringComparer.Ordinal)
            .Select(x => x.File.FullName);

        var applied = 0;
        var changed = false;
        var ctx = new Context();
        foreach (var path in ordered)
        {
            // Each file is a session of its own: who and where carry over only through its own events.
            ctx.Reset();
            foreach (var line in Lines(path))
            {
                ct.ThrowIfCancellationRequested();
                if (!IsCandidate(line)) continue;
                if (!JournalEntry.TryParse(line, historical: true, out var e) || !EventSet.Contains(e.Event)) continue;
                applied++;
                lock (_gate)
                {
                    if (_disposed) return applied;
                    changed |= Apply(e, ctx, suppressed: false);
                }
            }
        }

        if (changed)
        {
            lock (_gate)
            {
                Interlocked.Increment(ref _version);
                ScheduleSaveLocked();
            }
            Changed?.Invoke();
        }
        return applied;
    }

    /// <summary>Writes any pending change now.</summary>
    public void Flush()
    {
        lock (_gate) FlushLocked();
    }

    /// <summary>Flushes pending changes and stops listening for the save timer.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            FlushLocked();
            _disposed = true;
            _timer.Dispose();
        }
    }

    private void OnLive(JournalEntry e)
    {
        bool changed;
        lock (_gate)
        {
            if (_disposed) return;
            var suppressed = Suppressed;
            // While developer mode runs, nothing may land in a real commander's fleet: only the
            // fabricated commander events (which switch to a dev-only fleet) are let through.
            if (suppressed && e.Event is not ("Commander" or "LoadGame") && _live.Key?.StartsWith(DevPrefix, StringComparison.Ordinal) != true)
                return;
            changed = Apply(e, _live, suppressed);
            if (changed)
            {
                Interlocked.Increment(ref _version);
                ScheduleSaveLocked();
            }
        }
        if (changed) Changed?.Invoke();
    }

    // ---- event folding (always called under _gate) ----

    private bool Apply(JournalEntry e, Context ctx, bool suppressed)
    {
        var ts = e.Timestamp == default ? DateTimeOffset.UtcNow : e.Timestamp;
        switch (e.Event)
        {
            case "Fileheader":
                ctx.Reset();
                return false;
            case "Commander":
                SetCommander(ctx, e.GetString("Name"), suppressed);
                return false;
            case "LoadGame":
                return OnLoadGame(e, ctx, ts, suppressed);
            case "Loadout":
                return OnLoadout(e, ctx, ts);
            case "StoredShips":
                return OnStoredShips(e, ctx, ts);
            case "ShipyardSwap":
                return OnShipyardSwap(e, ctx, ts);
            case "ShipyardBuy":
                return OnShipyardBuy(e, ctx, ts);
            case "ShipyardNew":
                return OnShipyardNew(e, ctx, ts);
            case "ShipyardTransfer":
                return OnShipyardTransfer(e, ctx, ts);
            case "ShipyardSell":
                return Remove(FleetFor(ctx), e.GetInt64("SellShipID"), ts);
            case "SellShipOnRebuy":
                // Frontier's docs spell it SellShipId here, unlike ShipyardSell; accept either.
                return Remove(FleetFor(ctx), e.GetInt64("SellShipId") ?? e.GetInt64("SellShipID"), ts);
            case "SetUserShipName":
                return OnSetUserShipName(e, ctx, ts);
            case "Docked":
                ctx.StarSystem = e.GetString("StarSystem") ?? ctx.StarSystem;
                ctx.StationName = e.GetString("StationName");
                return false;
            case "Undocked":
                ctx.StationName = null;
                return false;
            case "Location":
            case "CarrierJump":
                ctx.StarSystem = e.GetString("StarSystem") ?? ctx.StarSystem;
                ctx.StationName = e.GetBool("Docked") == true ? e.GetString("StationName") : null;
                return false;
            case "FSDJump":
                ctx.StarSystem = e.GetString("StarSystem") ?? ctx.StarSystem;
                ctx.StationName = null;
                return false;
            default:
                return false;
        }
    }

    private void SetCommander(Context ctx, string? name, bool suppressed)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        var key = suppressed ? DevPrefix + name : name;
        if (!string.Equals(ctx.Key, key, StringComparison.OrdinalIgnoreCase)) ctx.CurrentShipId = null;
        ctx.Key = key;
        FleetFor(ctx);   // load what was saved for this commander now, so it shows before any fleet event
    }

    private bool OnLoadGame(JournalEntry e, Context ctx, DateTimeOffset ts, bool suppressed)
    {
        SetCommander(ctx, e.GetString("Commander"), suppressed);
        // Started on foot or in an SRV, LoadGame names the suit or SRV here instead of the ship.
        var symbol = e.GetString("Ship");
        if (!ShipCatalog.IsKnownShip(symbol) || e.GetInt64("ShipID") is not long id) return false;
        var fleet = FleetFor(ctx);
        if (fleet is null || ShipRecord(fleet, id, ts) is not { } ship) return false;

        SetCurrent(fleet, ctx, id, ts);
        if (ts >= ship.Updated)
        {
            SetType(ship, symbol, e.GetString("Ship_Localised"));
            SetText(e.Raw, "ShipName", v => ship.Name = v);
            SetText(e.Raw, "ShipIdent", v => ship.Ident = v);
            ship.Updated = ts;
        }
        return true;
    }

    private bool OnLoadout(JournalEntry e, Context ctx, DateTimeOffset ts)
    {
        if (e.GetInt64("ShipID") is not long id) return false;
        var fleet = FleetFor(ctx);
        if (fleet is null || ShipRecord(fleet, id, ts) is not { } ship) return false;

        SetCurrent(fleet, ctx, id, ts);
        if (ts >= ship.Updated)
        {
            SetType(ship, e.GetString("Ship"), null);
            SetText(e.Raw, "ShipName", v => ship.Name = v);
            SetText(e.Raw, "ShipIdent", v => ship.Ident = v);
            ship.InTransit = false;
            ship.TransferArrives = null;
            ship.Updated = ts;
        }

        // A Loadout with no module list can't be imported anywhere; keep the last good one instead.
        if (HasModules(e.Raw) && ts >= (ship.LoadoutSeen ?? DateTimeOffset.MinValue))
        {
            ship.LoadoutJson = e.Raw.GetRawText();
            ship.LoadoutSeen = ts;
        }
        return true;
    }

    private bool OnStoredShips(JournalEntry e, Context ctx, DateTimeOffset ts)
    {
        var fleet = FleetFor(ctx);
        if (fleet is null) return false;

        var station = e.GetString("StationName");
        var system = e.GetString("StarSystem");
        var listed = new HashSet<long>();
        var any = false;

        foreach (var item in Items(e.Raw, "ShipsHere"))
        {
            if (Long(item, "ShipID") is not long id) continue;
            listed.Add(id);
            if (ShipRecord(fleet, id, ts) is not { } ship || ts < ship.Updated) continue;
            SetType(ship, Str(item, "ShipType"), Str(item, "ShipType_Localised"));
            SetText(item, "Name", v => ship.Name = v);
            ship.StarSystem = system;
            ship.StationName = station;
            ship.InTransit = false;
            ship.TransferArrives = null;
            ship.Updated = ts;
            any = true;
        }

        foreach (var item in Items(e.Raw, "ShipsRemote"))
        {
            if (Long(item, "ShipID") is not long id) continue;
            listed.Add(id);
            if (ShipRecord(fleet, id, ts) is not { } ship || ts < ship.Updated) continue;
            SetType(ship, Str(item, "ShipType"), Str(item, "ShipType_Localised"));
            SetText(item, "Name", v => ship.Name = v);
            if (item.TryGetProperty("InTransit", out var t) && t.ValueKind == JsonValueKind.True)
            {
                ship.InTransit = true;
                ship.StarSystem = ship.StationName = null;
            }
            else
            {
                var remoteSystem = Str(item, "StarSystem");
                // The remote list names only the system; keep a station we already knew there.
                if (!string.Equals(remoteSystem, ship.StarSystem, StringComparison.OrdinalIgnoreCase))
                    ship.StationName = null;
                ship.StarSystem = remoteSystem;
                ship.InTransit = false;
            }
            ship.Updated = ts;
            any = true;
        }

        // StoredShips lists every ship the commander owns bar the one in use, so anything else we hold
        // (and heard nothing newer about) is gone — sold while EDNexus wasn't watching, say. "The one in
        // use" is this stream's, as of this event: unknown (on foot at login, say) means no pruning.
        if (ctx.CurrentShipId is long current)
        {
            foreach (var gone in fleet.Ships.Values
                         .Where(s => s.ShipId != current && !listed.Contains(s.ShipId) && s.Updated < ts)
                         .Select(s => s.ShipId).ToList())
                any |= Remove(fleet, gone, ts);
        }
        return any;
    }

    private bool OnShipyardSwap(JournalEntry e, Context ctx, DateTimeOffset ts)
    {
        var fleet = FleetFor(ctx);
        if (fleet is null) return false;
        var any = false;

        if (e.GetInt64("ShipID") is long id && ShipRecord(fleet, id, ts) is { } ship)
        {
            SetCurrent(fleet, ctx, id, ts);
            if (ts >= ship.Updated)
            {
                SetType(ship, e.GetString("ShipType"), e.GetString("ShipType_Localised"));
                ship.Updated = ts;
            }
            any = true;
        }

        any |= StoreHere(fleet, ctx, e.GetInt64("StoreShipID"), e.GetString("StoreOldShip"), ts);
        any |= Remove(fleet, e.GetInt64("SellShipID"), ts);
        return any;
    }

    private bool OnShipyardBuy(JournalEntry e, Context ctx, DateTimeOffset ts)
    {
        var fleet = FleetFor(ctx);
        if (fleet is null) return false;
        var any = StoreHere(fleet, ctx, e.GetInt64("StoreShipID"), e.GetString("StoreOldShip"), ts);
        any |= Remove(fleet, e.GetInt64("SellShipID"), ts);
        return any;
    }

    private bool OnShipyardNew(JournalEntry e, Context ctx, DateTimeOffset ts)
    {
        var fleet = FleetFor(ctx);
        if (fleet is null || e.GetInt64("NewShipID") is not long id || ShipRecord(fleet, id, ts) is not { } ship) return false;
        SetCurrent(fleet, ctx, id, ts);
        if (ts >= ship.Updated)
        {
            SetType(ship, e.GetString("ShipType"), e.GetString("ShipType_Localised"));
            ship.Updated = ts;
        }
        return true;
    }

    private bool OnShipyardTransfer(JournalEntry e, Context ctx, DateTimeOffset ts)
    {
        // Ordered from the destination shipyard: the ship is on its way to where the commander is docked.
        var fleet = FleetFor(ctx);
        if (fleet is null || e.GetInt64("ShipID") is not long id || ShipRecord(fleet, id, ts) is not { } ship) return false;
        if (ts < ship.Updated) return false;
        SetType(ship, e.GetString("ShipType"), e.GetString("ShipType_Localised"));
        ship.StarSystem = ctx.StarSystem;
        ship.StationName = ctx.StationName;
        ship.InTransit = false;
        ship.TransferArrives = e.GetDouble("TransferTime") is double secs && secs > 0 && double.IsFinite(secs)
            ? ts.AddSeconds(Math.Min(secs, TimeSpan.FromDays(30).TotalSeconds))
            : null;
        ship.Updated = ts;
        return true;
    }

    private bool OnSetUserShipName(JournalEntry e, Context ctx, DateTimeOffset ts)
    {
        var fleet = FleetFor(ctx);
        if (fleet is null || e.GetInt64("ShipID") is not long id || ShipRecord(fleet, id, ts) is not { } ship) return false;
        if (ts < ship.Updated) return false;
        SetType(ship, e.GetString("Ship"), null);
        SetText(e.Raw, "UserShipName", v => ship.Name = v);
        SetText(e.Raw, "UserShipId", v => ship.Ident = v);
        ship.Updated = ts;
        return true;
    }

    private static bool StoreHere(Fleet fleet, Context ctx, long? id, string? type, DateTimeOffset ts)
    {
        if (id is not long shipId || ShipRecord(fleet, shipId, ts) is not { } ship || ts < ship.Updated) return false;
        SetType(ship, type, null);
        ship.StarSystem = ctx.StarSystem;
        ship.StationName = ctx.StationName;
        ship.InTransit = false;
        ship.TransferArrives = null;
        ship.Updated = ts;
        return true;
    }

    private static bool Remove(Fleet? fleet, long? id, DateTimeOffset ts)
    {
        if (fleet is null || id is not long shipId) return false;
        var had = fleet.Ships.Remove(shipId);
        if (!fleet.Removed.TryGetValue(shipId, out var at) || at < ts) fleet.Removed[shipId] = ts;
        if (fleet.CurrentShipId == shipId) fleet.CurrentShipId = null;
        return had;
    }

    private static void SetCurrent(Fleet fleet, Context ctx, long id, DateTimeOffset ts)
    {
        // The stream's own idea of the ship in use is always "as of this event", even when the fleet
        // already knows a newer one (a history sweep running behind the saved file).
        ctx.CurrentShipId = id;
        if (ts < fleet.CurrentSince) return;
        fleet.CurrentShipId = id;
        fleet.CurrentSince = ts;
    }

    /// <summary>The record for <paramref name="id"/>, created if new; null when it was removed at or after <paramref name="ts"/>.</summary>
    private static FleetShipRecord? ShipRecord(Fleet fleet, long id, DateTimeOffset ts)
    {
        if (fleet.Removed.TryGetValue(id, out var removedAt))
        {
            if (ts <= removedAt) return null;
            fleet.Removed.Remove(id);   // something newer says it exists after all
        }
        if (!fleet.Ships.TryGetValue(id, out var ship))
            fleet.Ships[id] = ship = new FleetShipRecord { ShipId = id, Updated = DateTimeOffset.MinValue };
        return ship;
    }

    private static void SetType(FleetShipRecord ship, string? symbol, string? localised)
    {
        if (!string.IsNullOrWhiteSpace(symbol)) ship.ShipType = symbol.ToLowerInvariant();
        // "$ExplorationSuit_Class1_Name;"-style keys are untranslated placeholders, not names.
        if (!string.IsNullOrWhiteSpace(localised) && !localised.StartsWith('$')) ship.ShipTypeLocalised = localised;
    }

    /// <summary>Applies a text field when present: an empty string clears it (an unnamed ship), absence keeps it.</summary>
    private static void SetText(JsonElement obj, string prop, Action<string?> set)
    {
        if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String)
        {
            var s = v.GetString();
            set(string.IsNullOrWhiteSpace(s) ? null : s);
        }
    }

    private static bool HasModules(JsonElement raw)
        => raw.TryGetProperty("Modules", out var m) && m.ValueKind == JsonValueKind.Array && m.GetArrayLength() > 0;

    private static IEnumerable<JsonElement> Items(JsonElement raw, string prop)
    {
        if (!raw.TryGetProperty(prop, out var arr) || arr.ValueKind != JsonValueKind.Array) yield break;
        foreach (var item in arr.EnumerateArray())
            if (item.ValueKind == JsonValueKind.Object) yield return item;
    }

    private static string? Str(JsonElement obj, string prop)
        => obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long? Long(JsonElement obj, string prop)
        => obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;

    private static FleetShip ToShip(FleetShipRecord r, long? current) => new(
        r.ShipId,
        r.ShipType,
        r.ShipTypeLocalised ?? ShipCatalog.DisplayName(r.ShipType),
        r.Name,
        r.Ident,
        r.StarSystem,
        r.StationName,
        r.InTransit,
        r.TransferArrives,
        r.ShipId == current,
        r.LoadoutSeen,
        r.LoadoutJson);

    // ---- fleets and persistence (under _gate) ----

    private Fleet? FleetFor(Context ctx)
    {
        if (ctx.Key is not { } key) return null;
        if (_fleets.TryGetValue(key, out var fleet)) return fleet;

        var persist = _store is not null && !key.StartsWith(DevPrefix, StringComparison.Ordinal);
        fleet = new Fleet(key, persist);
        if (persist) fleet.Restore(_store!.Load(key));
        _fleets[key] = fleet;
        return fleet;
    }

    private void ScheduleSaveLocked()
    {
        if (_disposed || _store is null) return;
        var any = false;
        foreach (var f in _fleets.Values)
            if (f.Persist) { f.Dirty = true; any = true; }
        if (any) _timer.Change(SaveDelay, Timeout.InfiniteTimeSpan);
    }

    private void FlushLocked()
    {
        if (_store is null) return;
        var retry = false;
        foreach (var f in _fleets.Values)
        {
            if (!f.Dirty || !f.Persist) continue;
            if (_store.TrySave(f.Commander, f.ToData())) f.Dirty = false;
            else retry = true;
        }
        if (retry && !_disposed) _timer.Change(SaveDelay * 5, Timeout.InfiniteTimeSpan);   // try again rather than lose it
    }

    /// <summary>Reads a file lazily with shared access; a file that is gone or locked yields nothing.</summary>
    private static IEnumerable<string> Lines(string path)
    {
        StreamReader reader;
        try
        {
            reader = new StreamReader(
                new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), Encoding.UTF8);
        }
        catch
        {
            yield break;
        }

        using (reader)
        {
            while (true)
            {
                string? line;
                try { line = reader.ReadLine(); }
                catch { yield break; }
                if (line is null) yield break;
                yield return line;
            }
        }
    }

    /// <summary>
    /// Cheap pre-filter so the sweep only parses lines that could matter: reads the event name straight
    /// from the text when it is where the game writes it, and parses anything it can't tell about.
    /// </summary>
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

    /// <summary>Who the events belong to and where the commander is docked, per event stream.</summary>
    private sealed class Context
    {
        public string? Key;
        public string? StarSystem;
        public string? StationName;

        /// <summary>The ship in use as of the last event in this stream (not the fleet's newest knowledge).</summary>
        public long? CurrentShipId;

        public void Reset()
        {
            Key = null;
            StarSystem = StationName = null;
            CurrentShipId = null;
        }
    }

    /// <summary>One commander's fleet.</summary>
    private sealed class Fleet
    {
        public Fleet(string commander, bool persist)
        {
            Commander = commander;
            Persist = persist;
        }

        public string Commander { get; }
        public bool Persist { get; }
        public bool Dirty;
        public long? CurrentShipId;
        public DateTimeOffset CurrentSince = DateTimeOffset.MinValue;
        public readonly Dictionary<long, FleetShipRecord> Ships = new();
        public readonly Dictionary<long, DateTimeOffset> Removed = new();

        public void Restore(FleetLoadoutData data)
        {
            CurrentShipId = data.CurrentShipId;
            CurrentSince = data.CurrentSince;
            foreach (var r in data.Removed ?? [])
                if (r is not null) Removed[r.ShipId] = r.At;
            foreach (var s in data.Ships ?? [])
            {
                if (s is null || Removed.ContainsKey(s.ShipId)) continue;
                // A hand-edited or damaged loadout must not reach a planner link.
                if (s.LoadoutJson is not null && LoadoutLinkEncoding.ImportableLoadout(s.LoadoutJson) is null)
                {
                    s.LoadoutJson = null;
                    s.LoadoutSeen = null;
                }
                Ships[s.ShipId] = s;
            }
        }

        public FleetLoadoutData ToData() => new()
        {
            CurrentShipId = CurrentShipId,
            CurrentSince = CurrentSince,
            Ships = Ships.Values.Select(s => (FleetShipRecord?)s).ToList(),
            Removed = Removed.Select(kv => (FleetRemovedRecord?)new FleetRemovedRecord { ShipId = kv.Key, At = kv.Value }).ToList(),
        };
    }
}
