using Nexus.Core.Telemetry;
using SignalThread.Elite.Journal;

namespace EDNexus.Core.Factions;

/// <summary>
/// Feature service behind the Factions card: the minor factions in the current system, their influence,
/// states and trend, from the journal's own arrival events and (when the commander opts in) EliteBGS.
/// It owns its own derived state and never touches <c>CommanderState</c>.
/// </summary>
/// <remarks>
/// <para>
/// The journal comes first (see <see cref="FactionMerger"/>): <c>FSDJump</c>, <c>Location</c> and
/// <c>CarrierJump</c> list every faction with influence and states, so the card is useful with EliteBGS
/// off or down. Every system's last two distinct journal snapshots are kept in memory, which is where
/// the influence trend comes from.
/// </para>
/// <para>
/// EliteBGS is looked up by system name on a live arrival or docking, debounced: a burst of events in
/// one system makes one request, and jumping on before the delay has passed cancels it. At most one
/// successful lookup is made per visit (the client caches it too). The replay never looks anything up;
/// the engine calls <see cref="RequestLookup"/> once it is done. A failure (EliteBGS has answered with
/// HTTP 500s for long stretches) is shown as <see cref="EliteBgsLookupStatus.Unavailable"/> and never
/// throws; the next docking, arrival or <see cref="RefreshLookup"/> tries again.
/// </para>
/// </remarks>
public sealed class FactionInfluenceTracker : IDisposable
{
    /// <summary>How long to wait after an arrival or docking before asking EliteBGS.</summary>
    public static readonly TimeSpan DefaultDebounce = TimeSpan.FromSeconds(2);

    /// <summary>Systems whose snapshots are remembered for the trend; the oldest are forgotten beyond this.</summary>
    public const int MaxRememberedSystems = 512;

    private readonly IFactionInfluenceSource? _source;
    private readonly Func<bool> _lookupEnabled;
    private readonly TimeProvider _time;
    private readonly TimeSpan _debounce;
    private readonly CancellationToken _ct;
    private readonly object _gate = new();

    private sealed class History(FactionReport latest)
    {
        public FactionReport Latest { get; set; } = latest;
        public FactionReport? Previous { get; set; }
        public long Touched { get; set; }
    }

    private readonly Dictionary<string, History> _history = new(StringComparer.OrdinalIgnoreCase);
    private long _touch;

    private string? _system;
    private long? _address;
    private FactionReport? _remote;
    private EliteBgsLookupStatus _status = EliteBgsLookupStatus.Off;
    private string? _error;
    private bool _settled;     // EliteBGS answered (found or not) for this visit
    private bool _live;        // the replay is over: lookups may run
    private int _generation;   // bumped on every system change, so a stale answer is dropped
    private CancellationTokenSource? _pending;
    private Task? _lookupTask;
    private bool _disposed;

    /// <summary>Raised after anything on the card changes. May fire on a background thread.</summary>
    public event Action? Changed;

    /// <param name="bus">The journal bus.</param>
    /// <param name="source">Online faction data; null for none (the CLI without <c>--elitebgs</c>, tests).</param>
    /// <param name="lookupEnabled">The opt-in, read before every lookup so a settings change applies straight away.</param>
    /// <param name="time">Clock for the debounce; tests pass a manual one.</param>
    /// <param name="debounce">Delay before a lookup; <see cref="DefaultDebounce"/> when null.</param>
    /// <param name="ct">Cancels any lookup in flight (the engine's lifetime).</param>
    public FactionInfluenceTracker(
        JournalEventBus bus,
        IFactionInfluenceSource? source = null,
        Func<bool>? lookupEnabled = null,
        TimeProvider? time = null,
        TimeSpan? debounce = null,
        CancellationToken ct = default)
    {
        _source = source;
        _lookupEnabled = lookupEnabled ?? (() => true);
        _time = time ?? TimeProvider.System;
        var delay = debounce ?? DefaultDebounce;
        _debounce = delay > TimeSpan.Zero ? delay : TimeSpan.Zero;
        _ct = ct;

        bus.Subscribe("FSDJump", OnArrival);
        bus.Subscribe("CarrierJump", OnArrival);
        bus.Subscribe("Location", OnArrival);
        bus.Subscribe("Docked", OnDocked);
    }

    /// <summary>The current system's factions, or null before the journal names a system.</summary>
    public SystemFactionsSnapshot? Current
    {
        get
        {
            var enabled = _source is not null && LookupEnabled();
            lock (_gate)
            {
                if (_system is not { } system) return null;
                _history.TryGetValue(system, out var h);
                var remote = enabled ? _remote : null;
                var merged = FactionMerger.Merge(h?.Latest, remote, h?.Previous);
                var conflicts = h?.Latest.Conflicts ?? Array.Empty<FactionConflictInfo>();
                return new SystemFactionsSnapshot(
                    system, _address, merged.ControllingFaction, h?.Latest.At, remote?.At, merged.TrendSince,
                    merged.Factions, conflicts,
                    enabled ? _status : EliteBgsLookupStatus.Off,
                    enabled && _status == EliteBgsLookupStatus.Unavailable ? _error : null);
            }
        }
    }

    /// <summary>
    /// The replay is over: look the current system up on EliteBGS, if the commander opted in. Returns at
    /// once; <see cref="WhenLookupSettledAsync"/> completes when the answer is in.
    /// </summary>
    public void RequestLookup()
    {
        lock (_gate) _live = true;
        Schedule();
    }

    /// <summary>
    /// Try EliteBGS again for the current system (after a failure, or once the opt-in is switched on).
    /// A no-op before <see cref="RequestLookup"/>, so it cannot fire mid-replay, and once this visit has
    /// an answer.
    /// </summary>
    public void RefreshLookup()
    {
        lock (_gate)
            if (!_live) return;
        Schedule();
    }

    /// <summary>Completes when the most recent lookup has settled (or been dropped).</summary>
    public Task WhenLookupSettledAsync()
    {
        lock (_gate) return _lookupTask ?? Task.CompletedTask;
    }

    // --- Journal. ---

    private void OnArrival(JournalEntry e)
    {
        if (JournalFactionParser.Parse(e) is not { } report) return;
        lock (_gate)
        {
            EnterSystem(report.SystemName, report.SystemAddress);
            if (report.Factions.Count > 0) Record(report);
        }
        Changed?.Invoke();
        if (!e.IsHistorical) Live();
    }

    private void OnDocked(JournalEntry e)
    {
        if (e.GetString("StarSystem") is not { Length: > 0 } system) return;
        lock (_gate) EnterSystem(system, e.GetInt64("SystemAddress"));
        Changed?.Invoke();
        if (!e.IsHistorical) Live();
    }

    private void Live()
    {
        lock (_gate) _live = true;
        Schedule();
    }

    /// <summary>Move to <paramref name="name"/>; a different system drops the last one's EliteBGS answer. Under the lock.</summary>
    private void EnterSystem(string name, long? address)
    {
        var changed = address is long a && _address is long b
            ? a != b
            : !string.Equals(name, _system, StringComparison.OrdinalIgnoreCase);
        if (changed)
        {
            _remote = null;
            _status = EliteBgsLookupStatus.Off;
            _error = null;
            _settled = false;
            _generation++;
            CancelPending();
            _address = address;
        }
        else
        {
            _address ??= address;
        }
        _system = name;
    }

    /// <summary>Remember a journal snapshot; a changed one pushes the last into "previous" for the trend. Under the lock.</summary>
    private void Record(FactionReport report)
    {
        if (_history.TryGetValue(report.SystemName, out var h))
        {
            if (!FactionMerger.SameInfluences(h.Latest, report)) h.Previous = h.Latest;
            h.Latest = report;
        }
        else
        {
            if (_history.Count >= MaxRememberedSystems)
            {
                var oldest = _history.MinBy(kv => kv.Value.Touched).Key;
                _history.Remove(oldest);
            }
            _history[report.SystemName] = h = new History(report);
        }
        h.Touched = ++_touch;
    }

    // --- EliteBGS. ---

    private bool LookupEnabled()
    {
        try { return _lookupEnabled(); }
        catch (Exception ex) { Failures.Report("Faction lookup: read setting", ex); return false; }   // a throwing opt-in reads as "off"
    }

    private void Schedule()
    {
        if (_source is null || !LookupEnabled()) return;
        string system;
        int generation;
        CancellationToken token;
        lock (_gate)
        {
            if (_disposed || !_live || _system is null || _settled || _status == EliteBgsLookupStatus.Pending) return;
            CancelPending();
            _pending = CancellationTokenSource.CreateLinkedTokenSource(_ct);
            token = _pending.Token;
            system = _system;
            generation = _generation;
            _status = EliteBgsLookupStatus.Pending;
            _error = null;
        }
        Changed?.Invoke();
        var task = LookupAsync(system, generation, token);
        lock (_gate)
            if (generation == _generation) _lookupTask = task;
    }

    private async Task LookupAsync(string system, int generation, CancellationToken token)
    {
        FactionLookupResult result;
        try
        {
            if (_debounce > TimeSpan.Zero) await Task.Delay(_debounce, _time, token).ConfigureAwait(false);
            result = await _source!.GetSystemAsync(system, token).ConfigureAwait(false)
                     ?? new FactionLookupResult(FactionLookupStatus.Unavailable, Error: "no answer");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;   // moved on, or shutting down; whoever cancelled has reset the status
        }
        catch (Exception ex)
        {
            Failures.Report("Faction lookup: look up", ex);
            result = new FactionLookupResult(FactionLookupStatus.Unavailable, Error: ex.Message);
        }

        lock (_gate)
        {
            if (generation != _generation || _disposed) return;   // a stale answer for a system already left
            switch (result.Status)
            {
                case FactionLookupStatus.Found when result.Report is not null:
                    _remote = result.Report;
                    _status = EliteBgsLookupStatus.Found;
                    _settled = true;
                    break;
                case FactionLookupStatus.Found:
                case FactionLookupStatus.NotFound:
                    _remote = null;
                    _status = EliteBgsLookupStatus.NotFound;
                    _settled = true;
                    break;
                default:
                    _status = EliteBgsLookupStatus.Unavailable;
                    _error = string.IsNullOrWhiteSpace(result.Error) ? "unavailable" : result.Error;
                    break;
            }
        }
        Changed?.Invoke();
    }

    /// <summary>Under the lock.</summary>
    private void CancelPending()
    {
        if (_pending is null) return;
        try { _pending.Cancel(); } catch (ObjectDisposedException) { }
        _pending.Dispose();
        _pending = null;
    }

    /// <summary>Cancel any lookup in flight.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            CancelPending();
        }
    }
}
