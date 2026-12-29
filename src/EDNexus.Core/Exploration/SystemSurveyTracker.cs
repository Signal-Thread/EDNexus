using System.Text.Json;
using EDNexus.Core.Exobio;
using Nexus.Core.Telemetry;
using EDNexus.Core.State;
using SignalThread.Elite.Journal;

namespace EDNexus.Core.Exploration;

/// <summary>
/// Feature service behind the Exploration card's system section: every body known in the current
/// system, from the commander's own scans and (optionally) an online source, each valued for
/// cartography and exobiology. It owns its own derived state and never touches <c>CommanderState</c>.
/// </summary>
/// <remarks>
/// The journal always wins: a body the commander scanned is never overwritten by online data, and a
/// later scan replaces an online row. The online lookup runs at most once per system visit, only for a
/// live arrival or an explicit <see cref="RequestLookup"/> (the engine calls it once replay is done),
/// so replaying a long journal never sends a request per historical jump.
/// </remarks>
public sealed class SystemSurveyTracker
{
    private readonly ISystemBodySource? _source;
    private readonly Func<bool> _lookupEnabled;
    private readonly ExobiologyCatalog _catalog;
    private readonly CancellationToken _ct;
    private readonly object _gate = new();

    private readonly List<BodyState> _bodies = new();
    private readonly IdentifiedSpecies _identified = new();   // kept across visits, not across commanders
    private long? _address;
    private string _name = "";
    private int? _bodyCount;
    private int? _honkBodyCount;    // from FSSDiscoveryScan / FSSAllBodiesFound only, never from the source
    private int? _remoteKnown;      // bodies the source listed; 0 when it did not know the system
    private int? _remoteBodyCount;  // the source's own body count
    private LookupStatus _lookup = LookupStatus.Off;
    private bool _lookupAttempted;
    private Task? _lookupTask;

    /// <summary>Raised after anything in the survey changes. May fire on a background thread.</summary>
    public event Action? Changed;

    /// <param name="source">Online body data; null for no lookups (the CLI, tests).</param>
    /// <param name="lookupEnabled">Read before each lookup, so a settings change applies at the next arrival.</param>
    public SystemSurveyTracker(
        JournalEventBus bus,
        ISystemBodySource? source = null,
        Func<bool>? lookupEnabled = null,
        ExobiologyCatalog? catalog = null,
        CancellationToken ct = default)
    {
        _source = source;
        _lookupEnabled = lookupEnabled ?? (() => true);
        _catalog = catalog ?? ExobiologyCatalog.Default;
        _ct = ct;

        _ = new CommanderSwitch(bus, ForgetCommander);
        bus.Subscribe("FSDJump", OnArrival);
        bus.Subscribe("CarrierJump", OnArrival);
        bus.Subscribe("Location", OnArrival);
        bus.Subscribe("FSSDiscoveryScan", OnHonk);
        bus.Subscribe("FSSAllBodiesFound", OnAllBodiesFound);
        bus.Subscribe("Scan", OnScan);
        bus.Subscribe("FSSBodySignals", OnSignals);
        bus.Subscribe("SAASignalsFound", OnSignals);
        bus.Subscribe("SAAScanComplete", OnMapped);
        bus.Subscribe("ScanOrganic", OnScanOrganic);
    }

    /// <summary>The current system, or null before the journal names one.</summary>
    public SystemSurvey? Current
    {
        get
        {
            lock (_gate)
            {
                if (_address is not long address) return null;
                var bodies = _bodies
                    .Select(Snapshot)
                    .OrderByDescending(b => b.Terraformable)
                    .ThenByDescending(b => b.MapValue + (b.BioRange?.Max ?? 0))
                    .ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                return new SystemSurvey(address, _name, _bodyCount, bodies, _lookup)
                {
                    Discovery = Discovery(),
                    UnreportedBodies = _remoteKnown is int known && _honkBodyCount is int honk ? Math.Max(0, honk - known) : null,
                };
            }
        }
    }

    /// <summary>
    /// Look the current system up online, if that is switched on and has not been done this visit.
    /// Returns at once; <see cref="WhenLookupSettledAsync"/> completes when the answer is merged.
    /// </summary>
    public void RequestLookup()
    {
        long address;
        lock (_gate)
        {
            if (_address is not long a || _lookupAttempted) return;
            if (_source is null || !_lookupEnabled())
            {
                _lookup = LookupStatus.Off;
                return;
            }
            _lookupAttempted = true;
            _lookup = LookupStatus.Pending;
            address = a;
        }
        Changed?.Invoke();
        var task = LookupAsync(address);
        lock (_gate) _lookupTask = task;
    }

    /// <summary>Completes when the most recent lookup has been merged (or dropped).</summary>
    public Task WhenLookupSettledAsync()
    {
        lock (_gate) return _lookupTask ?? Task.CompletedTask;
    }

    private async Task LookupAsync(long address)
    {
        LookupStatus status;
        RemoteSystem? remote = null;
        try
        {
            remote = await _source!.GetAsync(address, _ct).ConfigureAwait(false);
            status = remote is null ? LookupStatus.NotFound : LookupStatus.Found;
        }
        catch (OperationCanceledException) when (_ct.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            Failures.Report("System bodies: look up", ex);
            status = LookupStatus.Failed;
        }

        lock (_gate)
        {
            if (_address != address) return;   // the commander has moved on; this answer is stale
            _lookup = status;
            _remoteKnown = status switch
            {
                LookupStatus.NotFound => 0,
                LookupStatus.Found => remote?.Bodies?.Count ?? 0,
                _ => null,
            };
            if (status == LookupStatus.Found) _remoteBodyCount = remote?.BodyCount;
            if (remote is not null)
            {
                try { Merge(remote); }
                catch (Exception ex)   // a reply whose shape drifted must not leave the card on "Checking"
                {
                    Failures.Report("System bodies: merge", ex);
                    _lookup = LookupStatus.Failed;
                    _remoteKnown = null;
                }
            }
        }
        Changed?.Invoke();
    }

    // --- Journal. ---

    /// <summary>A different commander: their system, scans and samples are not the last one's. Their <c>Location</c> starts it again.</summary>
    private void ForgetCommander()
    {
        lock (_gate)
        {
            _identified.Clear();
            _address = null;
            _name = "";
            ClearSystemLocked();
        }
        Changed?.Invoke();
    }

    private void ClearSystemLocked()
    {
        _bodies.Clear();
        _bodyCount = null;
        _honkBodyCount = null;
        _remoteKnown = null;
        _remoteBodyCount = null;
        _lookup = LookupStatus.Off;
        _lookupAttempted = false;
    }

    private void OnArrival(JournalEntry e) => EnterSystem(e, e.GetString("StarSystem"));

    /// <summary>
    /// The FSS honk names the system it was made in. Normally that is the one the last arrival named;
    /// if not (a journal that starts mid-visit, developer mode), the honk itself is the arrival.
    /// </summary>
    private void OnHonk(JournalEntry e)
    {
        if (!IsCurrent(e)) EnterSystem(e, e.GetString("SystemName"));
        if (!IsCurrent(e)) return;
        if (e.GetInt64("BodyCount") is long count)
            lock (_gate) _bodyCount = _honkBodyCount = (int)count;
        Changed?.Invoke();
    }

    private void EnterSystem(JournalEntry e, string? name)
    {
        if (e.GetInt64("SystemAddress") is not long address) return;
        lock (_gate)
        {
            if (_address != address)
            {
                _address = address;
                ClearSystemLocked();
            }
            _name = name ?? _name;
        }
        Changed?.Invoke();
        if (!e.IsHistorical) RequestLookup();
    }

    private void OnAllBodiesFound(JournalEntry e)
    {
        if (!IsCurrent(e)) return;
        if (e.GetInt64("Count") is long count)
            lock (_gate) _bodyCount = _honkBodyCount = (int)count;
        Changed?.Invoke();
    }

    private void OnScan(JournalEntry e)
    {
        if (!IsCurrent(e) || e.GetString("BodyName") is not { Length: > 0 } name) return;

        var starType = e.GetString("StarType");
        var planetClass = e.GetString("PlanetClass");
        if (starType is not { Length: > 0 } && planetClass is not { Length: > 0 }) return;   // belts, rings

        var id = (int?)e.GetInt64("BodyID");
        var isStar = starType is { Length: > 0 };
        var scanned = new BodyState
        {
            Id = id,
            Name = name,
            Source = BodySource.Journal,
            IsStar = isStar,
            Class = isStar ? starType! : planetClass!,
            DistanceLs = e.GetDouble("DistanceFromArrivalLS"),
            Mass = isStar ? e.GetDouble("StellarMass") : e.GetDouble("MassEM"),
            Terraformable = CartographyValue.IsTerraformable(e.GetString("TerraformState")),
            WasDiscovered = e.GetBool("WasDiscovered") ?? true,
            WasMapped = e.GetBool("WasMapped") ?? true,
            Environment = isStar ? null : ExobiologyTracker.ReadEnvironment(e, planetClass!),
            ScannedByMe = true,
        };

        lock (_gate)
        {
            // A journal scan replaces whatever was there, keeping what other events already learned.
            if (Find(id, name) is { } existing)
            {
                scanned.BioSignals = existing.BioSignals;
                scanned.Genera = existing.Genera;
                scanned.GeneraFromApi = existing.GeneraFromApi;
                scanned.MappedByMe = existing.MappedByMe;
                scanned.Efficient = existing.Efficient;
                _bodies.Remove(existing);
            }
            _bodies.Add(scanned);
        }
        Changed?.Invoke();
    }

    /// <summary>FSS signal counts, or a DSS pass that also names the genera.</summary>
    private void OnSignals(JournalEntry e)
    {
        if (!IsCurrent(e) || e.GetString("BodyName") is not { Length: > 0 } name) return;
        var id = (int?)e.GetInt64("BodyID");

        var count = BiologicalCount(e);
        var genera = new List<BioGenus>();
        if (e.Raw.TryGetProperty("Genuses", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var item in arr.EnumerateArray())
                if (item.TryGetProperty("Genus", out var g) && g.ValueKind == JsonValueKind.String &&
                    _catalog.Genus(g.GetString()) is { } genus)
                    genera.Add(genus);

        if (count == 0 && genera.Count == 0) return;

        lock (_gate)
        {
            var body = Find(id, name) ?? AddPartial(id, name);
            if (count > 0) body.BioSignals = count;
            if (genera.Count > 0)
            {
                body.Genera = genera;
                body.GeneraFromApi = false;
            }
        }
        Changed?.Invoke();
    }

    private void OnMapped(JournalEntry e)
    {
        if (!IsCurrent(e) || e.GetString("BodyName") is not { Length: > 0 } name) return;
        var id = (int?)e.GetInt64("BodyID");
        lock (_gate)
        {
            var body = Find(id, name) ?? AddPartial(id, name);
            body.MappedByMe = true;
            if (e.GetInt64("ProbesUsed") is long used && e.GetInt64("EfficiencyTarget") is long target)
                body.Efficient = used <= target;
        }
        Changed?.Invoke();
    }

    /// <summary>A sample settles which species of its genus grows on that body, narrowing its estimate.</summary>
    private void OnScanOrganic(JournalEntry e)
    {
        if (e.GetInt64("SystemAddress") is not long address || e.GetInt64("Body") is not long body) return;
        if (_catalog.Resolve(e.GetString("Species"), e.GetLocalised("Species")) is not { } species) return;
        lock (_gate) _identified.Add(new BodyKey(address, (int)body), species);
        Changed?.Invoke();
    }

    // --- Online data. ---

    private void Merge(RemoteSystem remote)
    {
        _bodyCount ??= remote.BodyCount;

        foreach (var r in remote.Bodies)
        {
            var genera = r.GenusSymbols.Select(_catalog.Genus).OfType<BioGenus>().ToList();
            var existing = Find(r.BodyId, r.Name);
            if (existing is { Class.Length: 0 })
            {
                // The journal only knows this body from its signals or mapping (its Scan predates the
                // current journal): take the physical data from Spansh, keep what the journal learned.
                var filled = FromRemote(r, genera);
                filled.BioSignals = existing.BioSignals > 0 ? existing.BioSignals : r.BioSignals;
                if (existing.Genera.Count > 0) { filled.Genera = existing.Genera; filled.GeneraFromApi = existing.GeneraFromApi; }
                filled.MappedByMe = existing.MappedByMe;
                filled.Efficient = existing.Efficient;
                _bodies.Remove(existing);
                _bodies.Add(filled);
                continue;
            }
            if (existing is not null)
            {
                // The journal wins, but a body the commander only FSS-scanned can still learn its
                // genera from someone else's DSS.
                if (existing.Genera.Count == 0 && genera.Count > 0)
                {
                    existing.Genera = genera;
                    existing.GeneraFromApi = true;
                }
                if (existing.BioSignals == 0) existing.BioSignals = r.BioSignals;
                continue;
            }

            _bodies.Add(FromRemote(r, genera));
        }
    }

    private static BodyState FromRemote(RemoteBody r, List<BioGenus> genera)
    {
        var planetClass = r.PlanetClass ?? "";
        return new BodyState
        {
            Id = r.BodyId,
            Name = r.Name,
            Source = BodySource.Spansh,
            IsStar = r.IsStar,
            Class = r.IsStar ? r.StarType ?? "" : planetClass,
            DistanceLs = r.DistanceLs,
            Mass = r.IsStar ? r.SolarMasses : r.MassEm,
            Terraformable = CartographyValue.IsTerraformable(r.TerraformState),
            // Someone reported it, so it is discovered; whether it was mapped or walked on is unknown.
            WasDiscovered = true,
            WasMapped = true,
            Environment = r.IsStar ? null : new BodyEnvironment(
                // Spansh spells "Metal-rich body"; the spawn rules read "metal rich".
                PlanetClass: planetClass.Replace('-', ' '),
                Atmosphere: r.Atmosphere ?? "",
                AtmosphereType: null,
                SurfaceGravityG: r.GravityG ?? 0,
                SurfaceTemperatureK: r.TemperatureK ?? 0,
                Landable: r.Landable,
                WasDiscovered: true,
                Volcanism: r.Volcanism,
                WasFootfalled: null),
            BioSignals = r.BioSignals,
            Genera = genera,
            GeneraFromApi = genera.Count > 0,
        };
    }

    // --- Snapshot. ---

    private SurveyBody Snapshot(BodyState b)
    {
        long scan = 0, map = 0;
        var firstDiscovery = b.Source == BodySource.Journal && !b.WasDiscovered;
        if (b.IsStar && b.Class.Length > 0)
        {
            scan = map = CartographyValue.Star(b.Class, b.Mass ?? 0, firstDiscovery);
        }
        else if (!b.IsStar && b.Class.Length > 0)
        {
            scan = CartographyValue.PlanetScan(b.Class, b.Terraformable, b.Mass ?? 0, firstDiscovery);
            map = CartographyValue.PlanetMapped(
                b.Class, b.Terraformable, b.Mass ?? 0, firstDiscovery,
                firstMapped: b.Source == BodySource.Journal && !b.WasMapped,
                // Until the commander maps it, show what an efficient map would pay.
                efficient: b.Efficient ?? true);
        }

        return new SurveyBody(
            b.Id, b.Name, b.Source, b.IsStar, b.Class, b.DistanceLs, b.Terraformable,
            Landable: b.Environment?.Landable ?? false,
            scan, map,
            b.BioSignals, b.Genera, BioRange(b),
            FirstDiscovery: firstDiscovery,
            FirstFootfall: b.Source == BodySource.Journal && b.Environment is { Landable: true } env && env.FirstFootfallLikely,
            b.ScannedByMe, b.MappedByMe, b.GeneraFromApi,
            // Only the commander's own Scan carries WasFootfalled; until then, say so rather than guess.
            FootfallUnknown: b.Source != BodySource.Journal && b.Environment is { Landable: true });
    }

    /// <summary>The pre-scan picture from the online source. Under <c>_gate</c>.</summary>
    private SystemDiscovery Discovery()
    {
        if (_remoteKnown is not int known) return SystemDiscovery.NotChecked;
        if (known == 0) return SystemDiscovery.Undiscovered;
        var count = _honkBodyCount ?? _remoteBodyCount;
        return count is int c && known >= c ? SystemDiscovery.Known : SystemDiscovery.PartlyKnown;
    }

    private (long Min, long Max)? BioRange(BodyState b)
    {
        if (b.BioSignals <= 0 && b.Genera.Count == 0) return null;

        var identified = _address is long address && b.Id is int id
            ? _identified.On(new BodyKey(address, id))
            : Array.Empty<BioSpecies>();

        (long Min, long Max)? RangeFor(BodyEnvironment? env)
        {
            var predictions = env is null ? Array.Empty<BioPrediction>() : _catalog.Predict(env, b.Genera, identified);
            return new BodyBioSignals(default, b.Name, b.BioSignals, b.Genera, b.Genera.Count > 0, predictions, env, identified).ValueRange;
        }

        // Footfall unknown (online data): run from the plain base value up to the 5x first-footfall value.
        if (b.Environment is { WasFootfalled: null } env && b.Source == BodySource.Spansh)
        {
            var low = RangeFor(env with { WasFootfalled = true });
            var high = RangeFor(env with { WasFootfalled = false });
            return low is { } l && high is { } h ? (l.Min, h.Max) : null;
        }
        return RangeFor(b.Environment);
    }

    // --- Helpers. ---

    private bool IsCurrent(JournalEntry e)
    {
        lock (_gate) return _address is long a && e.GetInt64("SystemAddress") == a;
    }

    private BodyState? Find(int? id, string name)
        => (id is int i ? _bodies.FirstOrDefault(b => b.Id == i) : null)
           ?? _bodies.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));

    private BodyState AddPartial(int? id, string name)
    {
        var body = new BodyState { Id = id, Name = name, Source = BodySource.Journal };
        _bodies.Add(body);
        return body;
    }

    private static int BiologicalCount(JournalEntry e)
    {
        if (!e.Raw.TryGetProperty("Signals", out var arr) || arr.ValueKind != JsonValueKind.Array) return 0;
        foreach (var item in arr.EnumerateArray())
        {
            if (!item.TryGetProperty("Type", out var t) || t.ValueKind != JsonValueKind.String ||
                t.GetString()?.Contains("Biological", StringComparison.OrdinalIgnoreCase) != true) continue;
            if (item.TryGetProperty("Count", out var c) && c.TryGetInt32(out var n)) return n;
        }
        return 0;
    }

    /// <summary>Mutable working state for one body; only ever touched under <c>_gate</c>.</summary>
    private sealed class BodyState
    {
        public int? Id;
        public string Name = "";
        public BodySource Source;
        public bool IsStar;
        public string Class = "";
        public double? DistanceLs;
        public double? Mass;
        public bool Terraformable;
        public bool WasDiscovered = true;
        public bool WasMapped = true;
        public BodyEnvironment? Environment;
        public int BioSignals;
        public IReadOnlyList<BioGenus> Genera = Array.Empty<BioGenus>();
        public bool GeneraFromApi;
        public bool ScannedByMe;
        public bool MappedByMe;
        public bool? Efficient;
    }
}
