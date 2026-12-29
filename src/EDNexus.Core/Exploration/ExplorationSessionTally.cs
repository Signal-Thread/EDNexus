using EDNexus.Core.Exobio;
using EDNexus.Core.State;
using SignalThread.Elite.Journal;

namespace EDNexus.Core.Exploration;

/// <summary>
/// Decides when a play session starts, by the rule in the Session ledger issue (#304): a session starts
/// at the first <c>LoadGame</c> after the game was closed, meaning a <c>Shutdown</c>, or a gap with no
/// journal events longer than <see cref="Gap"/> (default 30 minutes). A relog inside the gap (a mode
/// switch, a crash) continues the same session, unless a different commander loads.
/// </summary>
/// <remarks>
/// TODO(#304): replace with the shared <c>PlaySession</c> once the Session ledger lands, so every
/// feature agrees on one session boundary.
/// </remarks>
public sealed class LocalSessionBoundary
{
    private readonly CommanderEpochTracker _commander = new();
    private DateTimeOffset? _last;
    private bool _closed = true;   // nothing seen yet counts as "the game was closed"

    /// <param name="gap">Silence that ends a session; 30 minutes when null.</param>
    public LocalSessionBoundary(TimeSpan? gap = null) => Gap = gap ?? TimeSpan.FromMinutes(30);

    /// <summary>Silence longer than this ends a session.</summary>
    public TimeSpan Gap { get; }

    /// <summary>When the current session started, or null before the first one.</summary>
    public DateTimeOffset? StartedAt { get; private set; }

    /// <summary>The game was shut down (or went quiet) since the session started.</summary>
    public bool Ended(DateTimeOffset now) => _closed || (_last is { } last && now - last > Gap);

    /// <summary>Feed every journal event in order; returns true when <paramref name="e"/> starts a new session.</summary>
    public bool Observe(JournalEntry e)
    {
        var ts = e.Timestamp;
        var gapped = _last is { } last && ts != default && ts - last > Gap;
        if (ts != default) _last = ts;

        if (_commander.Observe(e)) _closed = true;   // someone else's LoadGame never continues a session
        if (e.Event == "Shutdown") { _closed = true; return false; }
        if (gapped) _closed = true;
        if (e.Event != "LoadGame" || !_closed) return false;

        _closed = false;
        StartedAt = ts == default ? null : ts;
        return true;
    }
}

/// <summary>This session's first discoveries, first mapped bodies and first footfalls, with what they add.</summary>
/// <param name="FirstDiscoveryBonus">What the first-discovery multiplier adds to those scans, unsold.</param>
/// <param name="FirstMappedBonus">What first mapping adds over mapping an already-mapped body.</param>
/// <param name="FirstFootfallBonus">The 5× first-logged exobiology bonus (four times the base) on samples analysed on those bodies.</param>
/// <param name="Ended">The session is over (Shutdown, or the journal went quiet); a new one starts at the next LoadGame.</param>
public sealed record ExplorationSessionSummary(
    DateTimeOffset? StartedAt,
    int FirstDiscoveries,
    long FirstDiscoveryBonus,
    int FirstMapped,
    long FirstMappedBonus,
    int FirstFootfalls,
    long FirstFootfallBonus,
    bool Ended)
{
    /// <summary>All three bonuses together.</summary>
    public long TotalBonus => FirstDiscoveryBonus + FirstMappedBonus + FirstFootfallBonus;

    /// <summary>Whether there is anything to show.</summary>
    public bool IsEmpty => FirstDiscoveries == 0 && FirstMapped == 0 && FirstFootfalls == 0;
}

/// <summary>
/// Feature service: counts the first discoveries (<c>Scan</c> with <c>WasDiscovered: false</c>), first
/// mapped bodies (<c>SAAScanComplete</c> on a body whose <c>Scan</c> said <c>WasMapped: false</c>) and
/// first footfalls (<c>Disembark</c> on a body whose <c>Scan</c> said <c>WasFootfalled: false</c>) this
/// session, each once per body. Rebuilds from the replayed journal; owns its own state.
/// </summary>
/// <remarks>
/// Footfall counts on <c>Disembark</c>, not <c>Touchdown</c>: setting a ship down is not setting foot
/// on the body. Only an explicit <c>WasFootfalled: false</c> counts; a body whose footfall is unknown
/// (older scans, online data) never does.
/// </remarks>
public sealed class ExplorationSessionTally
{
    private readonly object _gate = new();
    private readonly LocalSessionBoundary _boundary;
    private readonly ExobiologyCatalog _catalog;
    private readonly Func<DateTimeOffset> _now;

    private readonly Dictionary<(long, int), ScannedBody> _scanned = new();
    private readonly HashSet<(long, int)> _discovered = new();
    private readonly HashSet<(long, int)> _mapped = new();
    private readonly HashSet<(long, int)> _footfalls = new();
    private readonly HashSet<(long, int, string)> _analysed = new();
    private long _discoveryBonus, _mappedBonus, _footfallBonus;

    /// <summary>Raised after the tally changes.</summary>
    public event Action? Changed;

    public ExplorationSessionTally(JournalEventBus bus, ExobiologyCatalog? catalog = null, TimeSpan? sessionGap = null, Func<DateTimeOffset>? now = null)
    {
        _boundary = new LocalSessionBoundary(sessionGap);
        _catalog = catalog ?? ExobiologyCatalog.Default;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        bus.SubscribeAny(OnAny);
    }

    /// <summary>The tally so far.</summary>
    public ExplorationSessionSummary Current
    {
        get
        {
            lock (_gate)
                return new ExplorationSessionSummary(
                    _boundary.StartedAt,
                    _discovered.Count, _discoveryBonus,
                    _mapped.Count, _mappedBonus,
                    _footfalls.Count, _footfallBonus,
                    _boundary.Ended(_now()));
        }
    }

    private void OnAny(JournalEntry e)
    {
        bool changed;
        lock (_gate)
        {
            if (_boundary.Observe(e)) Reset();
            changed = e.Event switch
            {
                "Scan" => OnScan(e),
                "SAAScanComplete" => OnMapped(e),
                "Disembark" => OnDisembark(e),
                "ScanOrganic" => OnScanOrganic(e),
                _ => false,
            };
        }
        if (changed) Changed?.Invoke();
    }

    private void Reset()
    {
        _scanned.Clear();
        _discovered.Clear();
        _mapped.Clear();
        _footfalls.Clear();
        _analysed.Clear();
        _discoveryBonus = _mappedBonus = _footfallBonus = 0;
    }

    private bool OnScan(JournalEntry e)
    {
        if (e.GetInt64("SystemAddress") is not long address || e.GetInt64("BodyID") is not long id) return false;
        var starType = e.GetString("StarType");
        var planetClass = e.GetString("PlanetClass");
        if (starType is not { Length: > 0 } && planetClass is not { Length: > 0 }) return false;   // belts, rings

        var body = new ScannedBody(
            starType, planetClass,
            starType is { Length: > 0 } ? e.GetDouble("StellarMass") ?? 0 : e.GetDouble("MassEM") ?? 0,
            CartographyValue.IsTerraformable(e.GetString("TerraformState")),
            FirstDiscovery: e.GetBool("WasDiscovered") == false,
            FirstMapped: e.GetBool("WasMapped") == false,
            FirstFootfall: e.GetBool("WasFootfalled") == false);
        var key = (address, (int)id);
        _scanned[key] = body;

        if (!body.FirstDiscovery || !_discovered.Add(key)) return true;
        _discoveryBonus += body.StarType is { } star
            ? CartographyValue.Star(star, body.Mass, true) - CartographyValue.Star(star, body.Mass, false)
            : CartographyValue.PlanetScan(body.PlanetClass!, body.Terraformable, body.Mass, true)
              - CartographyValue.PlanetScan(body.PlanetClass!, body.Terraformable, body.Mass, false);
        return true;
    }

    private bool OnMapped(JournalEntry e)
    {
        if (e.GetInt64("SystemAddress") is not long address || e.GetInt64("BodyID") is not long id) return false;
        var key = (address, (int)id);
        if (!_scanned.TryGetValue(key, out var body) || !body.FirstMapped || body.PlanetClass is null) return false;
        if (!_mapped.Add(key)) return false;

        var efficient = e.GetInt64("ProbesUsed") is long used && e.GetInt64("EfficiencyTarget") is long target && used <= target;
        _mappedBonus += CartographyValue.PlanetMapped(body.PlanetClass, body.Terraformable, body.Mass, body.FirstDiscovery, true, efficient)
                        - CartographyValue.PlanetMapped(body.PlanetClass, body.Terraformable, body.Mass, body.FirstDiscovery, false, efficient);
        return true;
    }

    private bool OnDisembark(JournalEntry e)
    {
        if (e.GetBool("OnPlanet") != true || e.GetBool("OnStation") == true) return false;
        if (e.GetInt64("SystemAddress") is not long address || e.GetInt64("BodyID") is not long id) return false;
        var key = (address, (int)id);
        return _scanned.TryGetValue(key, out var body) && body.FirstFootfall && _footfalls.Add(key);
    }

    /// <summary>A completed sample on a first-footfall body earns the first-logged bonus: four more times its base.</summary>
    private bool OnScanOrganic(JournalEntry e)
    {
        if (e.GetString("ScanType") != "Analyse") return false;
        if (e.GetInt64("SystemAddress") is not long address || e.GetInt64("Body") is not long id) return false;
        if (!_footfalls.Contains((address, (int)id))) return false;
        if (_catalog.Resolve(e.GetString("Species"), e.GetLocalised("Species")) is not { } species) return false;
        if (!_analysed.Add((address, (int)id, species.Symbol))) return false;
        _footfallBonus += species.Value * 4;
        return true;
    }

    private sealed record ScannedBody(
        string? StarType, string? PlanetClass, double Mass, bool Terraformable,
        bool FirstDiscovery, bool FirstMapped, bool FirstFootfall);
}
