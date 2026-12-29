using System.Text.Json;
using EDNexus.Core.State;
using SignalThread.Elite.Journal;
using EDNexus.Core.Session;

namespace EDNexus.Core.Exploration;

/// <summary>
/// Feature service behind the Exploration Session card: what this session's scanning and mapping is
/// estimated to be worth (across systems, and in the current one), how far the commander has jumped,
/// and the facts about the body they last scanned or approached. It owns its own derived state and
/// never writes <see cref="State.CommanderState"/>.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Session boundaries come from <see cref="PlaySession"/>: a relog inside its gap keeps the totals,
/// a <c>LoadGame</c> after a <c>Shutdown</c>, a long silence or a commander switch clears them.</item>
/// <item>Each body is valued once per run of the tracker, keyed by <c>SystemAddress</c> and <c>BodyID</c>,
/// and counted in the session it was first scanned (or mapped) in. A rescan, the FSS after an auto-scan,
/// or a journal file read twice adds nothing.</item>
/// <item>A jump only counts when its timestamp is later than the last jump counted, so a replayed stretch
/// of journal never adds distance twice.</item>
/// <item>Values come from <see cref="CartographyValue"/> (see <c>Exploration/SOURCES.md</c>). Nav-beacon
/// scans fill in body details but are not valued: that data is not sold to Universal Cartographics.</item>
/// </list>
/// </remarks>
public sealed class ExplorationTracker
{
    /// <summary>The journal reports surface gravity in m/s².</summary>
    private const double StandardGravity = 9.80665;

    /// <summary>The journal reports surface pressure in pascals.</summary>
    private const double PascalsPerAtmosphere = 101_325;

    private readonly Lock _gate = new();
    private readonly PlaySession _session;

    // Every valued body this run, and the session number it was counted in.
    private readonly Dictionary<(long, int), ScanRecord> _scans = new();
    private readonly Dictionary<(long, int), MapRecord> _maps = new();
    private int _sessionNumber;

    // This session's travel.
    private readonly HashSet<string> _visited = new(StringComparer.Ordinal);
    private readonly HashSet<long> _fullyScanned = new();
    private int _jumps;
    private double _distance;
    private double _longest;
    private DateTimeOffset? _lastJumpAt;

    // The current system.
    private long? _address;
    private string _name = "";
    private int? _bodyCount;
    private bool _allFound;
    private readonly Dictionary<int, BodyState> _bodies = new();
    private int? _focus;

    /// <summary>Raised (on the journal thread) after anything changes.</summary>
    public event Action? Changed;

    /// <param name="bus">Journal events.</param>
    /// <param name="session">The play session the totals reset with.</param>
    public ExplorationTracker(JournalEventBus bus, PlaySession session)
    {
        _session = session;
        session.Started += _ => OnSessionStarted();
        _ = new CommanderSwitch(bus, ForgetCommander);

        bus.Subscribe("FSDJump", OnFsdJump);
        bus.Subscribe("CarrierJump", OnCarrierJump);
        bus.Subscribe("Location", e => Notify(EnterSystem(e, e.GetString("StarSystem"))));
        bus.Subscribe("FSSDiscoveryScan", OnHonk);
        bus.Subscribe("FSSAllBodiesFound", OnAllBodiesFound);
        bus.Subscribe("Scan", OnScan);
        bus.Subscribe("SAAScanComplete", OnMapped);
        bus.Subscribe("FSSBodySignals", OnSignals);
        bus.Subscribe("SAASignalsFound", OnSignals);
        bus.Subscribe("ApproachBody", OnBodyReached);
        bus.Subscribe("Touchdown", OnBodyReached);
    }

    /// <summary>The current picture.</summary>
    public ExplorationSnapshot Snapshot
    {
        get
        {
            var startedAt = _session.Current?.StartedAt;
            lock (_gate)
            {
                var session = Tally(s => s.Session == _sessionNumber, m => m.Session == _sessionNumber);
                var travel = new TravelTally(_jumps, _distance, _visited.Count, _longest);
                ExplorationSystem? system = null;
                if (_address is long address)
                {
                    var here = Tally(s => s.Address == address, m => m.Address == address);
                    system = new ExplorationSystem(address, _name, _bodyCount, _allFound, here);
                }
                var focus = _focus is int id && _bodies.TryGetValue(id, out var body) ? Details(body) : null;
                return new ExplorationSnapshot(startedAt, session, travel, system, focus, _fullyScanned.Count);
            }
        }
    }

    // --- Session. ---

    private void OnSessionStarted()
    {
        lock (_gate)
        {
            _sessionNumber++;
            _visited.Clear();
            _fullyScanned.Clear();
            _jumps = 0;
            _distance = 0;
            _longest = 0;
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// A different commander: their system, and which bodies they have scanned or mapped, start empty (a
    /// body the last one scanned would otherwise never count for this one). The session starts with their
    /// <c>LoadGame</c>.
    /// </summary>
    private void ForgetCommander()
    {
        lock (_gate)
        {
            _scans.Clear();
            _maps.Clear();
            _address = null;
            ClearSystemLocked();
        }
        OnSessionStarted();
    }

    private void ClearSystemLocked()
    {
        _name = "";
        _bodyCount = null;
        _allFound = false;
        _bodies.Clear();
        _focus = null;
    }

    // --- Travel. ---

    private void OnFsdJump(JournalEntry e)
    {
        lock (_gate)
        {
            // History read twice (a truncated or re-read journal) must not add the same jumps again.
            if (e.Timestamp != default)
            {
                if (_lastJumpAt is { } last && e.Timestamp <= last) { EnterSystemLocked(e, e.GetString("StarSystem")); return; }
                _lastJumpAt = e.Timestamp;
            }

            _jumps++;
            if (e.GetDouble("JumpDist") is double d && double.IsFinite(d) && d > 0)
            {
                _distance += d;
                _longest = Math.Max(_longest, d);
            }
            if (VisitKey(e) is { } key) _visited.Add(key);
            EnterSystemLocked(e, e.GetString("StarSystem"));
        }
        Changed?.Invoke();
    }

    /// <summary>A carrier jump moves the commander to a new system, but it is not their jump.</summary>
    private void OnCarrierJump(JournalEntry e)
    {
        lock (_gate)
        {
            // CarrierJump is also logged while merely docked on a carrier that jumps: either way the
            // commander is now in that system.
            if (VisitKey(e) is { } key) _visited.Add(key);
            EnterSystemLocked(e, e.GetString("StarSystem"));
        }
        Changed?.Invoke();
    }

    private static string? VisitKey(JournalEntry e)
        => e.GetInt64("SystemAddress") is long a ? "a:" + a
         : e.GetString("StarSystem") is { Length: > 0 } n ? "n:" + n
         : null;

    // --- The current system. ---

    private bool EnterSystem(JournalEntry e, string? name)
    {
        lock (_gate) return EnterSystemLocked(e, name);
    }

    /// <summary>Makes the event's system current, clearing per-system state on a change. Under <c>_gate</c>.</summary>
    private bool EnterSystemLocked(JournalEntry e, string? name)
    {
        if (e.GetInt64("SystemAddress") is not long address) return false;
        if (_address != address)
        {
            _address = address;
            ClearSystemLocked();
        }
        if (name is { Length: > 0 }) _name = name;
        return true;
    }

    private void OnHonk(JournalEntry e)
    {
        lock (_gate)
        {
            if (!EnterSystemLocked(e, e.GetString("SystemName"))) return;
            if (e.GetInt64("BodyCount") is long count && count >= 0) _bodyCount = (int)count;
        }
        Changed?.Invoke();
    }

    private void OnAllBodiesFound(JournalEntry e)
    {
        lock (_gate)
        {
            if (!EnterSystemLocked(e, e.GetString("SystemName"))) return;
            if (e.GetInt64("Count") is long count && count >= 0) _bodyCount = (int)count;
            _allFound = true;
            _fullyScanned.Add(_address!.Value);
        }
        Changed?.Invoke();
    }

    // --- Bodies. ---

    private void OnScan(JournalEntry e)
    {
        var starType = e.GetString("StarType");
        var planetClass = e.GetString("PlanetClass");
        var isStar = starType is { Length: > 0 };
        if (!isStar && planetClass is not { Length: > 0 }) return;   // belt clusters, rings
        if (e.GetInt64("BodyID") is not long rawId || rawId < 0 || rawId > int.MaxValue) return;
        var id = (int)rawId;

        lock (_gate)
        {
            if (!EnterSystemLocked(e, e.GetString("StarSystem"))) return;
            var address = _address!.Value;
            var body = Body(id, e.GetString("BodyName"));

            body.Scanned = true;
            body.IsStar = isStar;
            body.Class = isStar ? starType! : planetClass!;
            body.StarSubclass = isStar && e.GetInt64("Subclass") is long sub and >= 0 and <= 9 ? (int)sub : null;
            body.Luminosity = isStar && e.GetString("Luminosity") is { Length: > 0 } lum ? lum : null;
            body.DistanceLs = e.GetDouble("DistanceFromArrivalLS");
            body.Mass = isStar ? e.GetDouble("StellarMass") : e.GetDouble("MassEM");
            body.RadiusKm = e.GetDouble("Radius") is double r ? r / 1000 : null;
            body.GravityG = !isStar && e.GetDouble("SurfaceGravity") is double g ? g / StandardGravity : null;
            body.TemperatureK = e.GetDouble("SurfaceTemperature");
            body.PressureAtm = !isStar && e.GetDouble("SurfacePressure") is double p ? p / PascalsPerAtmosphere : null;
            body.Atmosphere = isStar ? null : e.GetLocalised("Atmosphere");
            body.Volcanism = isStar ? null : e.GetLocalised("Volcanism");
            body.Landable = isStar ? null : e.GetBool("Landable");
            body.Terraformable = CartographyValue.IsTerraformable(e.GetString("TerraformState"));
            body.WasDiscovered = e.GetBool("WasDiscovered");
            body.WasMapped = e.GetBool("WasMapped");
            body.WasFootfalled = e.GetBool("WasFootfalled");

            // Nav-beacon data fills in the facts but is not sold, and a beacon dump should not steal focus.
            var navBeacon = string.Equals(e.GetString("ScanType"), "NavBeaconDetail", StringComparison.OrdinalIgnoreCase);
            if (!navBeacon)
            {
                _focus = id;
                var key = (address, id);
                if (!_scans.ContainsKey(key))
                {
                    // Absent on old journals: assume discovered and mapped rather than promise a bonus.
                    var scan = new ScanRecord(address, _sessionNumber, isStar, body.Class, body.Mass ?? 0, body.Terraformable,
                        FirstDiscovery: body.WasDiscovered == false, FirstMapped: body.WasMapped == false);
                    _scans[key] = scan with { Value = ScanValue(scan) };
                    // A map logged before its scan (rare) is valued now that the scan is known.
                    if (_maps.TryGetValue(key, out var map) && map.Extra is null)
                        _maps[key] = map with { Extra = MappingExtra(scan, map.Efficient) };
                }
            }
        }
        Changed?.Invoke();
    }

    private void OnMapped(JournalEntry e)
    {
        if (e.GetInt64("BodyID") is not long rawId || rawId < 0 || rawId > int.MaxValue) return;
        var id = (int)rawId;
        lock (_gate)
        {
            if (!EnterSystemLocked(e, null)) return;
            var address = _address!.Value;
            var body = Body(id, e.GetString("BodyName"));
            body.MappedByMe = true;
            _focus = id;

            var key = (address, id);
            if (!_maps.ContainsKey(key))
            {
                var efficient = e.GetInt64("ProbesUsed") is long used && e.GetInt64("EfficiencyTarget") is long target && used <= target;
                long? extra = _scans.TryGetValue(key, out var scan) ? MappingExtra(scan, efficient) : null;
                _maps[key] = new MapRecord(address, _sessionNumber, efficient, extra);
            }
        }
        Changed?.Invoke();
    }

    /// <summary>FSS signal counts, or the DSS pass's fuller list: either replaces what the body had.</summary>
    private void OnSignals(JournalEntry e)
    {
        if (e.GetInt64("BodyID") is not long rawId || rawId < 0 || rawId > int.MaxValue) return;
        var signals = ReadSignals(e);
        lock (_gate)
        {
            if (!EnterSystemLocked(e, null)) return;
            var body = Body((int)rawId, e.GetString("BodyName"));
            body.Signals = signals;
            _focus = (int)rawId;
        }
        Changed?.Invoke();
    }

    /// <summary>Approaching or landing on a body makes it the one the card describes.</summary>
    private void OnBodyReached(JournalEntry e)
    {
        if (e.GetInt64("BodyID") is not long rawId || rawId < 0 || rawId > int.MaxValue) return;
        if (e.Event == "Touchdown" && e.GetBool("OnStation") == true) return;
        lock (_gate)
        {
            if (!EnterSystemLocked(e, e.GetString("StarSystem"))) return;
            Body((int)rawId, e.GetString("Body"));
            _focus = (int)rawId;
        }
        Changed?.Invoke();
    }

    // --- Helpers. ---

    /// <summary>The body's working state, created on first mention. Under <c>_gate</c>.</summary>
    private BodyState Body(int id, string? name)
    {
        if (!_bodies.TryGetValue(id, out var body))
            _bodies[id] = body = new BodyState { Id = id };
        if (name is { Length: > 0 }) body.Name = name;
        return body;
    }

    private static IReadOnlyList<BodySignal> ReadSignals(JournalEntry e)
    {
        if (!e.Raw.TryGetProperty("Signals", out var arr) || arr.ValueKind != JsonValueKind.Array) return [];
        var list = new List<BodySignal>();
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var type = Str(item, "Type_Localised") ?? Str(item, "Type");
            if (type is not { Length: > 0 }) continue;
            var count = item.TryGetProperty("Count", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var n) ? n : 0;
            list.Add(new BodySignal(type, Math.Max(0, count)));
        }
        return list;

        static string? Str(JsonElement o, string name)
            => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    /// <summary>What mapping adds over the scan: nothing for stars, which cannot be mapped.</summary>
    private static long MappingExtra(ScanRecord s, bool efficient)
        => s.IsStar ? 0
         : CartographyValue.PlanetMapped(s.Class, s.Terraformable, s.Mass, s.FirstDiscovery, s.FirstMapped, efficient)
           - CartographyValue.PlanetScan(s.Class, s.Terraformable, s.Mass, s.FirstDiscovery);

    private static long ScanValue(ScanRecord s)
        => s.IsStar
            ? CartographyValue.Star(s.Class, s.Mass, s.FirstDiscovery)
            : CartographyValue.PlanetScan(s.Class, s.Terraformable, s.Mass, s.FirstDiscovery);

    /// <summary>Sums the scans and maps that match. Under <c>_gate</c>.</summary>
    private CartographyTally Tally(Func<ScanRecord, bool> scans, Func<MapRecord, bool> maps)
    {
        int scanned = 0, mapped = 0, firstDiscoveries = 0, firstMapped = 0, efficient = 0;
        long scanValue = 0, mapValue = 0;
        foreach (var s in _scans.Values)
        {
            if (!scans(s)) continue;
            scanned++;
            scanValue += s.Value;
            if (s.FirstDiscovery) firstDiscoveries++;
        }
        foreach (var (key, m) in _maps)
        {
            // Only a map whose scan was seen has a value; stars never get here (they cannot be mapped).
            if (!maps(m) || m.Extra is not long extra || !_scans.TryGetValue(key, out var s) || s.IsStar) continue;
            mapped++;
            mapValue += extra;
            if (s.FirstMapped) firstMapped++;
            if (m.Efficient) efficient++;
        }
        return new CartographyTally(scanned, scanValue, mapped, mapValue, firstDiscoveries, firstMapped, efficient);
    }

    /// <summary>The snapshot of one body. Under <c>_gate</c>.</summary>
    private BodyDetails Details(BodyState b)
    {
        long scan = 0, mappedValue = 0;
        if (b.Scanned && b.Class.Length > 0)
        {
            var fd = b.WasDiscovered == false;
            if (b.IsStar)
            {
                scan = mappedValue = CartographyValue.Star(b.Class, b.Mass ?? 0, fd);
            }
            else
            {
                scan = CartographyValue.PlanetScan(b.Class, b.Terraformable, b.Mass ?? 0, fd);
                var efficient = _address is long a && _maps.TryGetValue((a, b.Id), out var m) ? m.Efficient : true;
                mappedValue = CartographyValue.PlanetMapped(b.Class, b.Terraformable, b.Mass ?? 0, fd, b.WasMapped == false, efficient);
            }
        }

        return new BodyDetails(
            _address ?? 0, b.Id, b.Name, b.IsStar, b.Class, b.StarSubclass, b.Luminosity, b.DistanceLs, b.Mass, b.RadiusKm,
            b.GravityG, b.TemperatureK, b.PressureAtm, b.Atmosphere, b.Volcanism, b.Landable, b.Terraformable,
            b.WasDiscovered, b.WasMapped, b.WasFootfalled, b.Signals, b.MappedByMe, scan, mappedValue);
    }

    private void Notify(bool changed)
    {
        if (changed) Changed?.Invoke();
    }

    /// <summary>A valued scan; <see cref="Value"/> is set when it is recorded.</summary>
    private sealed record ScanRecord(
        long Address, int Session, bool IsStar, string Class, double Mass, bool Terraformable,
        bool FirstDiscovery, bool FirstMapped)
    {
        public long Value { get; init; }
    }

    /// <summary>A surface map. <see cref="Extra"/> is null until the body's scan is known.</summary>
    private sealed record MapRecord(long Address, int Session, bool Efficient, long? Extra);

    /// <summary>Mutable working state for one body in the current system; only touched under <c>_gate</c>.</summary>
    private sealed class BodyState
    {
        public int Id;
        public string Name = "";
        public bool Scanned;
        public bool IsStar;
        public string Class = "";
        public int? StarSubclass;
        public string? Luminosity;
        public double? DistanceLs;
        public double? Mass;
        public double? RadiusKm;
        public double? GravityG;
        public double? TemperatureK;
        public double? PressureAtm;
        public string? Atmosphere;
        public string? Volcanism;
        public bool? Landable;
        public bool Terraformable;
        public bool? WasDiscovered;
        public bool? WasMapped;
        public bool? WasFootfalled;
        public IReadOnlyList<BodySignal> Signals = [];
        public bool MappedByMe;
    }
}
