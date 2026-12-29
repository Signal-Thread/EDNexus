using System.Text.Json;
using SignalThread.Elite.Journal;
using EDNexus.Core.State;

namespace EDNexus.Core.Exobio;

/// <summary>
/// Feature service that turns the scanner and sampler events into a live exobiology picture: which
/// bodies carry biological signals, how far each three-sample run has progressed, and what the
/// session has earned or is still carrying. It owns its own derived state — it never mutates
/// <see cref="CommanderState"/>, only reads it to name the body when an event omits one.
/// </summary>
public sealed class ExobiologyTracker
{
    private readonly CommanderState? _state;
    private readonly ExobiologyCatalog _catalog;
    private readonly object _gate = new();

    // Kept apart per commander, not dropped on a switch: unsold samples are still theirs when they come back.
    private readonly PerCommander<Notebook> _notebooks = new(() => new Notebook());
    private Notebook Mine => _notebooks.Current;

    // What every sale so far paid, whoever made it. Never goes down, so the ledger can take differences.
    private long _soldEver;

    /// <summary>Everything one commander has scanned, sampled and sold.</summary>
    private sealed class Notebook
    {
        public readonly Dictionary<BodyKey, BodyBioSignals> Signals = new();
        public readonly Dictionary<(BodyKey Body, string Species), OrganicScan> Scans = new();
        public readonly Dictionary<BodyKey, string> BodyNames = new();
        public readonly Dictionary<BodyKey, BodyEnvironment> Environments = new();
        public readonly IdentifiedSpecies Identified = new();

        /// <summary>Finished samples already sold: gone from the pending list, but still collected.</summary>
        public readonly IdentifiedSpecies Sold = new();

        /// <summary>
        /// Bodies sampled while nobody had set foot on them. A later scan may report footfall (by then the
        /// commander has walked there), which must not take the bonus away from what they sampled.
        /// </summary>
        public readonly HashSet<BodyKey> SampledFirst = new();

        public BodyKey? CurrentBody;
        public long SoldValue;
        public long SoldBonus;
        public int SoldCount;
        public int NewDiscoveries;
    }

    /// <summary>Raised after any scanner/sampler event changes the tracked picture.</summary>
    public event Action? Changed;

    public ExobiologyTracker(JournalEventBus bus, CommanderState? state = null, ExobiologyCatalog? catalog = null)
    {
        _state = state;
        _catalog = catalog ?? ExobiologyCatalog.Default;

        bus.SubscribeAny(OnAny);
        bus.Subscribe("Scan", OnScan);
        bus.Subscribe("SAASignalsFound", OnSaaSignals);
        bus.Subscribe("FSSBodySignals", OnFssSignals);
        bus.Subscribe("ScanOrganic", OnScanOrganic);
        bus.Subscribe("SellOrganicData", OnSellOrganicData);
        bus.Subscribe("CodexEntry", OnCodexEntry);
        bus.Subscribe("ApproachBody", OnApproachBody);
        bus.Subscribe("Touchdown", OnApproachBody);
        bus.Subscribe("Location", OnLocation);
        bus.Subscribe("LeaveBody", OnLeaveBody);
        bus.Subscribe("Died", OnDied);
    }

    /// <summary>Every body known to carry biological signals, richest estimate first.</summary>
    public IReadOnlyList<BodyBioSignals> Bodies
    {
        get
        {
            lock (_gate)
                return Mine.Signals.Values
                    .Where(b => b.SignalCount > 0)
                    .OrderByDescending(b => b.ValueRange?.Max ?? 0)
                    .ThenBy(b => b.BodyName, StringComparer.OrdinalIgnoreCase)
                    .ToList();
        }
    }

    /// <summary>
    /// Signals for the body the commander is currently at — the "bio signals here" summary. Null
    /// when away from a body, or when the body has been neither FSS- nor DSS-scanned.
    /// </summary>
    public BodyBioSignals? CurrentBody
    {
        get
        {
            lock (_gate)
                return Mine.CurrentBody is BodyKey k && Mine.Signals.TryGetValue(k, out var b) ? b : null;
        }
    }

    /// <summary>Sample runs in progress or finished, most recently touched first.</summary>
    public IReadOnlyList<OrganicScan> Scans
    {
        get { lock (_gate) return Mine.Scans.Values.OrderByDescending(s => s.Updated).Select(Priced).ToList(); }
    }

    /// <summary>The run currently under way — the one the suit is part-way through.</summary>
    public OrganicScan? ActiveScan
    {
        get
        {
            lock (_gate)
                return Mine.Scans.Values
                    .Where(s => !s.Complete)
                    .OrderByDescending(s => s.Updated)
                    .Select(Priced)
                    .FirstOrDefault();
        }
    }

    /// <summary>This session's earnings: analysed-but-unsold data, and what selling has paid.</summary>
    public ExobiologySession Session
    {
        get
        {
            lock (_gate)
                return new ExobiologySession(
                    Mine.Scans.Values.Where(s => s.Complete).Select(Priced).OrderByDescending(s => s.Value).ToList(),
                    Mine.SoldValue, Mine.SoldBonus, Mine.SoldCount);
        }
    }

    /// <summary>What every sale seen has paid, across commanders and sessions, for taking differences.</summary>
    internal long SoldEver { get { lock (_gate) return _soldEver; } }

    private void OnAny(JournalEntry e)
    {
        bool switched;
        lock (_gate) switched = _notebooks.Observe(e);
        if (switched) Changed?.Invoke();
    }

    // --- Scanners: which bodies carry signals. ---

    /// <summary>
    /// A body scan. For planets it records the physics — class, atmosphere, gravity, temperature,
    /// volcanism and whether anyone discovered it first — so the catalog can predict what grows
    /// there. The FSS usually logs a body's signals just before its scan, so a body already carrying
    /// signals has its predictions filled in here.
    /// </summary>
    private void OnScan(JournalEntry e)
    {
        if (KeyOf(e) is not BodyKey key) return;
        if (e.GetString("PlanetClass") is not { Length: > 0 } planetClass) return;   // stars, belts

        var env = ReadEnvironment(e, planetClass);

        bool changed;
        lock (_gate)
        {
            if (Mine.SampledFirst.Contains(key))
                env = env with { WasFootfalled = false };
            Mine.Environments[key] = env;
            if (e.GetString("BodyName") is { Length: > 0 } name)
                Mine.BodyNames[key] = name;

            // Most scanned planets carry no biology; only redraw when one that does gains its physics.
            changed = Mine.Signals.TryGetValue(key, out var existing);
            if (changed)
                Mine.Signals[key] = WithPredictions(existing! with { Environment = env });
            // A sample taken before this scan was seen is priced from it now.
            var sampled = Mine.Identified.On(key).Count > 0;
            if (sampled && env.FirstFootfallLikely) Mine.SampledFirst.Add(key);
            changed |= sampled;
        }
        if (changed) Changed?.Invoke();
    }

    /// <summary>The journal reports surface gravity in m/s²; the spawn rules are written in g.</summary>
    private const double StandardGravity = 9.80665;

    /// <summary>A planet <c>Scan</c>'s physics, in the terms the spawn rules use. Shared with the system survey.</summary>
    internal static BodyEnvironment ReadEnvironment(JournalEntry e, string planetClass) => new(
        PlanetClass: planetClass,
        Atmosphere: e.GetString("Atmosphere") ?? "",
        AtmosphereType: e.GetString("AtmosphereType"),
        SurfaceGravityG: (e.GetDouble("SurfaceGravity") ?? 0) / StandardGravity,
        SurfaceTemperatureK: e.GetDouble("SurfaceTemperature") ?? 0,
        Landable: e.GetBool("Landable") ?? false,
        // Absent on pre-3.3 journals; assume discovered rather than promise a bonus.
        WasDiscovered: e.GetBool("WasDiscovered") ?? true,
        Volcanism: e.GetString("Volcanism"),
        // Absent before the game started logging footfall; null keeps the WasDiscovered fallback.
        WasFootfalled: e.GetBool("WasFootfalled"));

    /// <summary>
    /// A surface (DSS) mapping. Unlike the FSS pass this names the genera present, which is the
    /// first point at which the body's biology can be valued.
    /// </summary>
    private void OnSaaSignals(JournalEntry e)
    {
        if (KeyOf(e) is not BodyKey key) return;

        var genera = new List<BioGenus>();
        if (e.Raw.TryGetProperty("Genuses", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var item in arr.EnumerateArray())
                if (_catalog.Genus(ReadString(item, "Genus")) is { } genus)
                    genera.Add(genus);

        Record(key, e, BiologicalCount(e), genera, mapped: true);
    }

    /// <summary>An FSS pass: a signal count only, with no clue which genera they are.</summary>
    private void OnFssSignals(JournalEntry e)
    {
        if (KeyOf(e) is not BodyKey key) return;
        var count = BiologicalCount(e);
        if (count == 0) return;

        lock (_gate)
        {
            // Never let an FSS count overwrite genera a DSS pass already established.
            if (Mine.Signals.TryGetValue(key, out var existing) && existing.Mapped) return;
        }

        Record(key, e, count, Array.Empty<BioGenus>(), mapped: false);
    }

    private void Record(BodyKey key, JournalEntry e, int count, IReadOnlyList<BioGenus> genera, bool mapped)
    {
        var name = e.GetString("BodyName") ?? _state?.Body ?? "Unknown body";
        lock (_gate)
        {
            Mine.BodyNames[key] = name;
            Mine.Signals[key] = WithPredictions(new BodyBioSignals(
                key, name, count, genera, mapped, Environment: Mine.Environments.GetValueOrDefault(key)));
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// With the physics known, predict — narrowed to the genera when a DSS pass named them, and to the
    /// species the commander has sampled. Call under <c>_gate</c>.
    /// </summary>
    private BodyBioSignals WithPredictions(BodyBioSignals body)
    {
        var identified = Mine.Identified.On(body.Key);
        return body with
        {
            Identified = identified,
            Sold = Mine.Sold.On(body.Key),
            Predictions = body.Environment is { } env
                ? _catalog.Predict(env, body.Genera, identified)
                : Array.Empty<BioPrediction>(),
        };
    }

    /// <summary>A run with the first-footfall bonus applied where its body earns it. Call under <c>_gate</c>.</summary>
    private OrganicScan Priced(OrganicScan scan)
        => scan with { FirstFootfall = Mine.Environments.GetValueOrDefault(scan.Key)?.FirstFootfallLikely == true };

    /// <summary>The biological entry in a signals array, or 0 when the body has none.</summary>
    private static int BiologicalCount(JournalEntry e)
    {
        if (!e.Raw.TryGetProperty("Signals", out var arr) || arr.ValueKind != JsonValueKind.Array) return 0;

        foreach (var item in arr.EnumerateArray())
        {
            var type = ReadString(item, "Type");
            if (type is null || !type.Contains("Biological", StringComparison.OrdinalIgnoreCase)) continue;
            if (item.TryGetProperty("Count", out var c) && c.TryGetInt32(out var n)) return n;
        }
        return 0;
    }

    // --- Sampler: the three-scan progression. ---

    /// <summary>
    /// One press of the sampler. The suit takes three samples before the data is complete, and the
    /// journal names the stage rather than numbering it: <c>Log</c> opens the run, <c>Sample</c> is
    /// the middle, and <c>Analyse</c> closes it. A run can be restarted on a different body, so the
    /// progression is tracked per body-and-species rather than globally.
    /// </summary>
    private void OnScanOrganic(JournalEntry e)
    {
        if (KeyOf(e) is not BodyKey key) return;

        var speciesSymbol = e.GetString("Species");
        var speciesName = e.GetLocalised("Species") ?? speciesSymbol ?? "Unknown species";
        var species = _catalog.Resolve(speciesSymbol, e.GetLocalised("Species"));
        var genusName = e.GetLocalised("Genus") ?? species?.Genus ?? "";
        // How far to walk before the next sample counts. Unknown (0) rather than a guess for a new genus.
        var sampleDistance = _catalog.Genus(e.GetString("Genus"))?.SampleDistanceMeters
            ?? species?.SampleDistanceMeters
            ?? 0;

        var samples = e.GetString("ScanType")?.ToLowerInvariant() switch
        {
            "log" => 1,
            "sample" => 2,
            "analyse" or "analyze" => 3,
            _ => 1,
        };

        var indexKey = (key, speciesSymbol ?? speciesName);
        lock (_gate)
        {
            // "Sample" repeats when a run is resumed, so never let a later event walk progress back.
            var prior = Mine.Scans.GetValueOrDefault(indexKey);
            var reached = Math.Max(samples, prior?.Samples ?? 0);

            Mine.Scans[indexKey] = new OrganicScan(
                key,
                BodyNameFor(key),
                species,
                species?.Name ?? speciesName,
                genusName,
                reached,
                e.Timestamp,
                sampleDistance,
                SpeciesKey: indexKey.Item2);

            if (species is not null)
            {
                Mine.Identified.Add(key, species);
                if (Mine.Environments.GetValueOrDefault(key)?.FirstFootfallLikely == true) Mine.SampledFirst.Add(key);
                if (Mine.Signals.TryGetValue(key, out var body)) Mine.Signals[key] = WithPredictions(body);
            }
        }
        Changed?.Invoke();
    }

    // --- Vista Genomics: what the data actually paid. ---

    /// <summary>
    /// Data sold. The event reports what each sample fetched, including the first-logged bonus, so
    /// the session tally uses real credits rather than the catalog estimate. Sold scans leave the
    /// pending list.
    /// </summary>
    private void OnSellOrganicData(JournalEntry e)
    {
        if (!e.Raw.TryGetProperty("BioData", out var arr) || arr.ValueKind != JsonValueKind.Array) return;

        var soldSpecies = new List<string>();
        long value = 0, bonus = 0;
        var count = 0;

        foreach (var item in arr.EnumerateArray())
        {
            value += ReadInt64(item, "Value");
            bonus += ReadInt64(item, "Bonus");
            count++;
            if (ReadString(item, "Species") is { } s) soldSpecies.Add(s);
        }

        lock (_gate)
        {
            _soldEver += value + bonus;
            Mine.SoldValue += value + bonus;
            Mine.SoldBonus += bonus;
            Mine.SoldCount += count;

            foreach (var symbol in soldSpecies)
                foreach (var k in Mine.Scans.Where(kv => kv.Value.Complete && kv.Key.Species == symbol).Select(kv => kv.Key).ToList())
                {
                    if (Mine.Scans[k].Species is { } species) Mine.Sold.Add(k.Body, species);
                    Mine.Scans.Remove(k);
                    if (Mine.Signals.TryGetValue(k.Body, out var body)) Mine.Signals[k.Body] = WithPredictions(body);
                }
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// A codex entry. It carries no value, but <c>IsNewEntry</c> is the journal's own word on
    /// whether this was a first discovery — worth surfacing because it is what the five-times
    /// bonus is paid for.
    /// </summary>
    private void OnCodexEntry(JournalEntry e)
    {
        if (e.GetBool("IsNewEntry") is not true) return;
        if (e.GetString("SubCategory") is not { } sub || !sub.Contains("Organic", StringComparison.OrdinalIgnoreCase))
            return;

        lock (_gate) Mine.NewDiscoveries++;
        Changed?.Invoke();
    }

    /// <summary>First-discovery codex entries seen this session — each one earns the bonus when sold.</summary>
    public int NewDiscoveries { get { lock (_gate) return Mine.NewDiscoveries; } }

    // --- Where the commander is, so the card can lead with "signals here". ---

    private void OnApproachBody(JournalEntry e)
    {
        if (KeyOf(e) is not BodyKey key) return;
        lock (_gate)
        {
            Mine.CurrentBody = key;
            if (e.GetString("Body") is { Length: > 0 } name) Mine.BodyNames[key] = name;
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// A session that starts on or near a body: no approach or touchdown is replayed, so this is the
    /// only word on where the commander is.
    /// </summary>
    private void OnLocation(JournalEntry e)
    {
        if (string.Equals(e.GetString("BodyType"), "Planet", StringComparison.OrdinalIgnoreCase)) OnApproachBody(e);
        else OnLeaveBody(e);
    }

    private void OnLeaveBody(JournalEntry e)
    {
        lock (_gate) Mine.CurrentBody = null;
        Changed?.Invoke();
    }

    /// <summary>
    /// The commander died. Biological samples are carried on the suit, and (per the game's rules as
    /// documented by Frontier and the community) dying forfeits everything unsold: runs part-way through
    /// and finished-but-unsold data alike. Without this they would sit in the pending list, and in the
    /// "carrying" total on the stream card, until the next sale that could never happen. The sold
    /// tally is untouched: that money was already banked.
    /// </summary>
    private void OnDied(JournalEntry e)
    {
        lock (_gate)
        {
            Mine.Scans.Clear();
            Mine.CurrentBody = null;
        }
        Changed?.Invoke();
    }

    // --- Helpers. ---

    /// <summary>
    /// Build the body key an event refers to. Bio events name the body two ways: the scanners use
    /// <c>BodyID</c>, the sampler uses <c>Body</c> for the same number.
    /// </summary>
    private static BodyKey? KeyOf(JournalEntry e)
    {
        if (e.GetInt64("SystemAddress") is not long system) return null;
        var bodyId = e.GetInt64("BodyID") ?? e.GetInt64("Body");
        return bodyId is long id ? new BodyKey(system, (int)id) : null;
    }

    private string BodyNameFor(BodyKey key)
        => Mine.BodyNames.GetValueOrDefault(key) ?? _state?.Body ?? "Unknown body";

    private static string? ReadString(JsonElement item, string prop)
        => item.TryGetProperty(prop, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;

    private static long ReadInt64(JsonElement item, string prop)
        => item.TryGetProperty(prop, out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var v) ? v : 0;
}
