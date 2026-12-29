using System.Text.Json;
using Nexus.Core.Telemetry;
using SignalThread.Elite.Journal;
using EDNexus.Core.Settings;
using EDNexus.Core.State;
using SignalThread.Elite.Inara;

namespace EDNexus.Core.Reporting;

/// <summary>
/// Connects the journal event bus to the reusable <see cref="SignalThread.Elite.Inara"/> client, honouring
/// Inara's "don't spam us" guidance: events are accumulated into a batch and the batch is only sent on
/// the moments that matter — <b>session start</b> (LoadGame), <b>docking</b>, <b>FSD jump</b>, and
/// <b>session end</b> (Shutdown / dispose) — and never more than two requests in any rolling minute. It captures commander
/// identity from historical replay too, but only ever transmits live events, and only while enabled.
/// </summary>
/// <remarks>
/// Every event belongs to the <see cref="Scope"/> it was captured in: one commander, one API key, one
/// unbroken permission to send. When any of those changes the scope ends, and what it still holds
/// (pending, waiting its turn, or up for a retry) is dropped, never sent under the next one. That is
/// checked again after every wait and right before each request; a change of the settings also cancels a
/// request already under way.
/// </remarks>
public sealed class InaraBridge : IAsyncDisposable
{
    private static readonly TimeSpan SessionStartDebounce = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan MinInterval = SignalThread.Elite.Inara.InaraRateLimits.MinRequestInterval;
    private static readonly TimeSpan RetryBackoff = TimeSpan.FromMinutes(1);

    // A batch that hits transport/5xx errors is re-queued with exponential backoff up to this many times,
    // then dropped; the pending list is also capped so a long outage cannot grow it without bound.
    private const int MaxRetries = 3;
    private const int MaxPending = 200;

    /// <summary>The <see cref="UserPrompts"/> key of "Inara refused your API key".</summary>
    internal const string RefusedPrompt = "Inara: update refused";

    // Inara allows two requests per minute at most: MaxSendsPerWindow sends per (MinInterval * MaxSendsPerWindow).
    private const int MaxSendsPerWindow = 2;
    private static readonly TimeSpan DisposeMaxWait = TimeSpan.FromSeconds(5);

    private readonly AppSettings _settings;
    private readonly InaraClient _client;
    private readonly ReportingConsent _consent;
    private readonly ReportingChoice _watched;
    private readonly TimeSpan _debounceDelay;
    private readonly TimeSpan _minInterval;
    private readonly TimeSpan _retryBackoff;
    private readonly IReportingLog? _log;
    private readonly object _gate = new();

    // Captured identity (from any event, incl. historical) so we can attribute live sends. The bridge has
    // no CommanderState, so it follows the same events with the same rule.
    private CommanderEpochTracker _commander = new();
    private Known _known = new();
    private Scope _scope;

    /// <summary>What the current commander's own events have said, to fill in what later ones leave out.</summary>
    private sealed class Known
    {
        public string? ShipType;
        public long? ShipId;
        public string? ShipName;
        public string? ShipIdent;
        public string? System;
        public readonly Dictionary<string, int> RankValues = new(StringComparer.Ordinal);
        public readonly Dictionary<string, double> RankProgress = new(StringComparer.Ordinal);
    }

    /// <summary>One commander, one API key and one unbroken permission to send, with the events captured under them.</summary>
    private sealed class Scope(string apiKey, ReportingConsent.Verdict consent)
    {
        public string ApiKey => apiKey;
        public ReportingConsent.Verdict Consent => consent;
        public bool Allowed => consent.Allowed && !string.IsNullOrWhiteSpace(apiKey);
        public bool Suppressed => consent.Suppressed;
        public bool IsStill(string key, ReportingConsent.Verdict now) => consent == now && string.Equals(apiKey, key, StringComparison.Ordinal);

        /// <summary>
        /// Events observed since the last flush. Set-events are deduped by name; travel events accumulate.
        /// </summary>
        public readonly List<InaraEvent> Pending = new();

        /// <summary>Consecutive transient send failures of the current batch.</summary>
        public int Failures;

        /// <summary>Why it ended, or null while it is the current one.</summary>
        public string? EndedBecause;

        /// <summary>Cancelled when it ends: a batch waiting its turn need not wait any longer.</summary>
        public readonly CancellationTokenSource Ended = new();

        /// <summary>
        /// Cancelled when it ends because permission or the key changed, which also stops a request under
        /// way. A commander switch does not: that request is the previous commander's own.
        /// </summary>
        public readonly CancellationTokenSource Withdrawn = new();
    }

    private Task _tail = Task.CompletedTask;
    private CancellationTokenSource? _debounce;
    private Task _debounceTask = Task.CompletedTask;
    private readonly TimeProvider _time;
    private DateTimeOffset? _rateLimitedAt;   // when Inara last refused us for rate limiting; null once a send is accepted
    private readonly Queue<DateTimeOffset> _sendTimes = new();   // start time of recent requests (rolling window)
    private readonly CancellationTokenSource _disposeCts = new();
    private string? _refusedKey;   // the API key of the last hard error; nothing is sent with it until Inara is switched off and on
    private bool _disposing; // final flush in progress: no throttle wait, no re-queue

    public InaraBridge(JournalEventBus bus, AppSettings settings, InaraClient client, Func<bool>? isSuppressed = null, IReportingLog? log = null)
        : this(bus, settings, client, SessionStartDebounce, MinInterval, isSuppressed, log) { }

    /// <summary>
    /// Test-only constructor allowing the debounce/throttle windows to be shortened, and the clock that
    /// drives them and the retry backoff to be replaced.
    /// </summary>
    internal InaraBridge(JournalEventBus bus, AppSettings settings, InaraClient client, TimeSpan debounceDelay, TimeSpan minInterval, Func<bool>? isSuppressed = null, IReportingLog? log = null, TimeSpan? retryBackoff = null, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _retryBackoff = retryBackoff ?? RetryBackoff;
        _settings = settings;
        _client = client;
        _consent = new ReportingConsent(() => (settings.Reporting.Inara.Choice, settings.Reporting.Inara.Enabled), isSuppressed);
        _scope = new Scope(settings.Reporting.Inara.ApiKey, _consent.Look());
        _watched = settings.Reporting.Inara.Choice;
        _watched.Changed += OnConsentChanged;
        _debounceDelay = debounceDelay;
        _minInterval = minInterval;
        _log = log;

        // In the any-event phase: the switch is made before any handler below runs for the same event.
        bus.SubscribeAny(e => { if (CommanderEpochTracker.Identifies(e)) FollowCommander(e); });
        bus.Subscribe("LoadGame", OnLoadGame);
        bus.Subscribe("Loadout", OnLoadout);
        bus.Subscribe("Rank", OnRank);
        bus.Subscribe("Progress", OnProgress);
        bus.Subscribe("Reputation", OnReputation);
        bus.Subscribe("Location", e => Capture(() => TrackLocation(e)));
        bus.Subscribe("CarrierJump", e => Capture(() => TrackLocation(e)));
        bus.Subscribe("Docked", OnDocked);
        bus.Subscribe("FSDJump", OnFsdJump);
        // Only a live Shutdown ends a session worth reporting. A replayed one (EDNexus opened after the game
        // was closed) must not push the last session snapshot to Inara.
        bus.Subscribe("Shutdown", e => { if (!e.IsHistorical) FlushImmediate(); });
    }

    /// <summary>Shown in the reporting log and the Settings window when Inara refuses us for exceeding its limit.</summary>
    public const string RateLimitAdvice =
        "Inara's request limit is per API key and EDNexus stays within two requests a minute, so another " +
        "application may be updating the same Inara profile. Check whether other tools are using this API key.";

    /// <summary>When Inara last rejected an update for exceeding the rate limit; null if the latest send was accepted.</summary>
    public DateTimeOffset? RateLimitedAt { get { lock (_gate) return _rateLimitedAt; } }

    /// <summary>Raised (on a worker thread) when <see cref="RateLimitedAt"/> flips between set and cleared.</summary>
    public event Action? RateLimitChanged;

    // --- Scope: whose events these are, and whether they may be sent. ---

    /// <summary>
    /// Looks at the consent, key and suppression now, and drops what they no longer cover. Call it when one
    /// may have changed, so queued and running requests stop at once; without the call they are still
    /// stopped before the next request.
    /// </summary>
    public void OnConsentChanged()
    {
        lock (_gate) Sync();
    }

    /// <summary>The scope that holds now, ending the previous one if it no longer does. Caller holds <see cref="_gate"/>.</summary>
    private Scope Sync()
    {
        var key = _settings.Reporting.Inara.ApiKey;
        var now = _consent.Look();
        if (_scope.IsStill(key, now)) return _scope;

        var old = _scope;
        StartScope(key, now,
            now.Suppressed ? "developer mode is on"
            : !now.Allowed ? "Inara reporting was switched off"
            : !string.Equals(old.ApiKey, key, StringComparison.Ordinal) ? "the Inara API key changed"
            : "Inara reporting was switched off in between");
        old.Withdrawn.Cancel();
        if (!now.Allowed && !now.Suppressed)
        {
            _refusedKey = null;   // switching Inara off clears any prior hard-error stop
            UserPrompts.Clear(RefusedPrompt);
        }
        return _scope;
    }

    /// <summary>Caller holds <see cref="_gate"/>.</summary>
    private void StartScope(string key, ReportingConsent.Verdict consent, string because)
    {
        var old = _scope;
        old.EndedBecause = because;
        _scope = new Scope(key, consent);
        _debounce?.Cancel();
        old.Ended.Cancel();
        if (old.Pending.Count > 0) LogDropped(old.Pending, because);
        old.Pending.Clear();
    }

    private void FollowCommander(JournalEntry e)
    {
        lock (_gate)
        {
            if (Sync().Suppressed)
            {
                // A fabricated commander. Whoever plays when that ends is unknown until the game says so.
                _commander = new CommanderEpochTracker();
                _known = new Known();
                return;
            }

            if (!_commander.Observe(e)) return;
            _known = new Known();
            StartScope(_scope.ApiKey, _scope.Consent, "a different commander logged in");
        }
    }

    // --- Identity / stat capture (accumulate; no send on its own). ---

    private void OnLoadGame(JournalEntry e) => Capture(() =>
    {
        TrackLocation(e);
        if (e.IsHistorical) return;   // identity only: replayed history is never reported
        if (e.GetInt64("Credits") is long credits)
            AddOrReplaceSet(InaraEvent.SetCommanderCredits(e.Timestamp, credits, e.GetInt64("Loan")));

        // Session start: give the immediately-following Rank/Reputation/Loadout events a moment to
        // land, then send the assembled snapshot.
        ScheduleFlush(_debounceDelay);
    });

    private void OnLoadout(JournalEntry e) => Capture(() =>
    {
        _known.ShipType = e.GetString("Ship") ?? _known.ShipType;
        _known.ShipId = e.GetInt64("ShipID") ?? _known.ShipId;
        _known.ShipName = e.GetString("ShipName") ?? _known.ShipName;
        _known.ShipIdent = e.GetString("ShipIdent") ?? _known.ShipIdent;
        if (_known.ShipType is not null && !e.IsHistorical)
            AddOrReplaceSet(InaraEvent.SetCommanderShip(e.Timestamp, _known.ShipType, _known.ShipId, _known.ShipName, _known.ShipIdent));
    });

    private void OnRank(JournalEntry e) => Capture(() =>
    {
        foreach (var name in RankNames)
            if (e.GetInt64(name) is long v) _known.RankValues[name.ToLowerInvariant()] = (int)v;
        if (!e.IsHistorical) AddRanks(e.Timestamp);
    });

    private void OnProgress(JournalEntry e) => Capture(() =>
    {
        foreach (var name in RankNames)
            if (e.GetInt64(name) is long p) _known.RankProgress[name.ToLowerInvariant()] = p / 100.0;
        if (!e.IsHistorical) AddRanks(e.Timestamp);
    });

    private void OnReputation(JournalEntry e) => Capture(() =>
    {
        if (e.IsHistorical) return;
        var factions = new List<(string, double)>();
        foreach (var f in new[] { "Empire", "Federation", "Alliance", "Independent" })
            if (e.GetDouble(f) is double rep) factions.Add((f.ToLowerInvariant(), rep));
        if (factions.Count > 0)
            AddOrReplaceSet(InaraEvent.SetCommanderReputationMajorFaction(e.Timestamp, factions));
    });

    // --- Flush triggers. ---

    private void OnDocked(JournalEntry e) => Capture(() =>
    {
        TrackLocation(e);
        if (!e.IsHistorical && _known.System is not null && e.GetString("StationName") is string station)
        {
            Add(InaraEvent.AddCommanderTravelDock(e.Timestamp, _known.System, station, e.GetInt64("MarketID"), _known.ShipType));
            Add(InaraEvent.SetCommanderTravelLocation(e.Timestamp, _known.System, station, e.GetInt64("MarketID")));
            FlushImmediate();
        }
    });

    private void OnFsdJump(JournalEntry e) => Capture(() =>
    {
        TrackLocation(e);
        if (!e.IsHistorical && _known.System is not null)
        {
            Add(InaraEvent.AddCommanderTravelFSDJump(e.Timestamp, _known.System, e.GetDouble("JumpDist") ?? 0, _known.ShipType));
            Add(InaraEvent.SetCommanderTravelLocation(e.Timestamp, _known.System));
            FlushImmediate();
        }
    });

    // --- Batch plumbing. ---

    private void TrackLocation(JournalEntry e) => _known.System = e.GetString("StarSystem") ?? _known.System;

    private void AddRanks(DateTimeOffset ts)
    {
        if (_known.RankValues.Count == 0) return;
        var ranks = _known.RankValues.Select(kv => (kv.Key, kv.Value, _known.RankProgress.GetValueOrDefault(kv.Key)));
        AddOrReplaceSet(InaraEvent.SetCommanderRankPilot(ts, ranks));
    }

    /// <summary>Adds a "set" event, replacing any earlier one of the same name so we never send stale dupes.</summary>
    private void AddOrReplaceSet(InaraEvent ev)
    {
        _scope.Pending.RemoveAll(p => p.EventName == ev.EventName);
        Add(ev);
    }

    /// <summary>Queues an event, unless nothing may be sent now: it must not go out later either.</summary>
    private void Add(InaraEvent ev)
    {
        if (_scope.Allowed) _scope.Pending.Add(ev);
    }

    private void Capture(Action mutate)
    {
        // While developer mode fabricates events, don't capture or batch them — this keeps synthetic
        // data out of the Inara profile. Real capture/sends resume once dev mode is switched off.
        lock (_gate)
            if (!Sync().Suppressed) mutate();
    }

    private void ScheduleFlush(TimeSpan delay)
    {
        lock (_gate)
        {
            _debounce?.Cancel();
            var cts = new CancellationTokenSource();
            _debounce = cts;
            _debounceTask = Task.Run(async () =>
            {
                try { await Task.Delay(delay, _time, cts.Token).ConfigureAwait(false); }
                catch (TaskCanceledException) { return; }
                FlushNow();
            });
        }
    }

    /// <summary>
    /// Test hook: completes once no debounced or retry flush is waiting and the send chain has finished,
    /// i.e. the bridge will send nothing more until a new journal event arrives.
    /// </summary>
    internal async Task WhenSettledAsync()
    {
        while (true)
        {
            Task debounce, tail;
            lock (_gate) (debounce, tail) = (_debounceTask, _tail);
            await debounce.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await tail.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            lock (_gate)
                if (debounce == _debounceTask && tail == _tail) return;
        }
    }

    private void FlushImmediate()
    {
        lock (_gate)
        {
            _debounce?.Cancel();
            FlushNow();
        }
    }

    /// <summary>Snapshots the batch and chains an async send. Runs whatever thread triggered it.</summary>
    private void FlushNow()
    {
        lock (_gate)
        {
            var scope = Sync();
            var commander = _commander.Current;
            if (!scope.Allowed || _refusedKey == scope.ApiKey || scope.Pending.Count == 0 || commander.Name is null) return;

            var identity = new InaraIdentity
            {
                ApiKey = scope.ApiKey,
                CommanderName = commander.Name,
                CommanderFrontierID = commander.FrontierId,
            };
            var batch = new List<InaraEvent>(scope.Pending);
            scope.Pending.Clear();

            _tail = SendAsync(_tail, scope, identity, batch);
        }
    }

    private async Task SendAsync(Task previous, Scope scope, InaraIdentity identity, List<InaraEvent> batch)
    {
        try { await previous.ConfigureAwait(false); } catch (Exception ex) { Failures.Report("Inara: send", ex); }

        // "As requested by the site": never more than MaxSendsPerWindow requests in any rolling window,
        // session-end flushes included. Only app exit (dispose) refuses to stall: it waits a few seconds
        // at most, then gives up on the batch rather than breaking the limit or hanging shutdown.
        while (true)
        {
            TimeSpan wait;
            lock (_gate)
            {
                Sync();
                if (scope.EndedBecause is { } because)
                {
                    LogDropped(batch, because);
                    return;
                }

                // Nothing else waits between this check and the request, and a change of the settings from
                // here on cancels the token the request is made with.
                wait = TimeUntilSendAllowed();
                if (wait <= TimeSpan.Zero)
                {
                    _sendTimes.Enqueue(_time.GetUtcNow());
                    break;
                }
            }

            if (_disposing && wait > DisposeMaxWait)
            {
                LogUpload(batch, InaraResponse.TransportError("not sent: Inara rate limit reached at shutdown"));
                return;
            }

            using var stop = CancellationTokenSource.CreateLinkedTokenSource(
                scope.Ended.Token, _disposing ? CancellationToken.None : _disposeCts.Token);
            try { await Task.Delay(wait, _time, stop.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { }   // the scope ended, or dispose began: look again
        }

        var response = await _client.SendAsync(identity, batch, scope.Withdrawn.Token).ConfigureAwait(false);

        LogUpload(batch, response);
        TrackRateLimit(response);

        if (response.IsHardError)
        {
            lock (_gate) _refusedKey = identity.ApiKey;   // e.g. invalid API key: stop until it is changed or re-enabled
            Failures.Prompt(RefusedPrompt,
                $"Inara refused the update ({response.StatusText}), so nothing more is sent. Check your Inara API key in Settings > Online & privacy.");
            return;
        }
        if (response.IsOk) UserPrompts.Clear(RefusedPrompt);

        if (response.IsTransient)
            RequeueOrDrop(scope, batch, response);
        else
            lock (_gate) scope.Failures = 0;
    }

    /// <summary>
    /// Remembers that Inara refused us for exceeding the limit, and clears that once a send is accepted.
    /// The limit is per API key, so being refused while we stay under our own cap means another program
    /// is updating the same profile.
    /// </summary>
    private void TrackRateLimit(InaraResponse response)
    {
        DateTimeOffset? next;
        if (response.IsRateLimited) next = _time.GetUtcNow();
        else if (response.IsOk) next = null;
        else return;   // some other failure says nothing about the limit either way

        bool changed;
        lock (_gate)
        {
            changed = _rateLimitedAt.HasValue != next.HasValue;
            _rateLimitedAt = next;
        }
        if (changed) RateLimitChanged?.Invoke();
    }

    /// <summary>How long until another request fits in the rolling window; zero or less means send now.</summary>
    private TimeSpan TimeUntilSendAllowed()
    {
        var window = _minInterval * MaxSendsPerWindow;
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            while (_sendTimes.Count > 0 && now - _sendTimes.Peek() >= window) _sendTimes.Dequeue();
            return _sendTimes.Count < MaxSendsPerWindow ? TimeSpan.Zero : _sendTimes.Peek() + window - now;
        }
    }

    /// <summary>
    /// A transport / 5xx failure means Inara (as far as we can tell) never recorded the batch. Put it back at the front of the
    /// pending list (set-events superseded by newer ones are collapsed) and retry after a backoff, up to
    /// <see cref="MaxRetries"/> times; after that the batch is dropped so a long outage cannot pile up.
    /// </summary>
    private void RequeueOrDrop(Scope scope, List<InaraEvent> batch, InaraResponse response)
    {
        TimeSpan delay;
        lock (_gate)
        {
            Sync();
            if (scope.EndedBecause is { } because)
            {
                LogDropped(batch, because);   // whatever became of it, it is not sent again as someone else's
                return;
            }

            if (_disposing || ++scope.Failures > MaxRetries)
            {
                scope.Failures = 0;
                return;
            }

            scope.Pending.InsertRange(0, batch);
            CollapseAndCap();
            delay = _retryBackoff * Math.Pow(2, scope.Failures - 1);
            if (response.RetryAfter is { } wait && wait > delay) delay = wait;
            if (delay > TimeSpan.FromMinutes(10)) delay = TimeSpan.FromMinutes(10);
            ScheduleFlush(delay);
        }
    }

    /// <summary>Keeps only the newest of each "set" event and bounds the list. Caller holds <see cref="_gate"/>.</summary>
    private void CollapseAndCap()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = _scope.Pending.Count - 1; i >= 0; i--)
        {
            var name = _scope.Pending[i].EventName;
            if (name.StartsWith("set", StringComparison.Ordinal) && !seen.Add(name))
                _scope.Pending.RemoveAt(i);
        }
        if (_scope.Pending.Count > MaxPending)
            _scope.Pending.RemoveRange(0, _scope.Pending.Count - MaxPending);
    }

    /// <summary>Records events that will not be sent because the scope they were captured in ended.</summary>
    private void LogDropped(List<InaraEvent> batch, string because) => _log?.Record(new ReportingUpload(
        _time.GetUtcNow(), ReportingTarget.Inara,
        $"{batch.Count} event(s): {string.Join(", ", batch.Select(e => e.EventName))}",
        Success: false, Status: $"dropped: {because}"));

    /// <summary>Record the batch we just sent (and Inara's verdict) to the reporting log, if attached.</summary>
    private void LogUpload(List<InaraEvent> batch, InaraResponse response)
    {
        if (_log is null) return;

        var summary = $"{batch.Count} event(s): {string.Join(", ", batch.Select(e => e.EventName))}";
        var status = response.IsRateLimited
            ? $"rate limited: {response.StatusText}"
            : response.Status == 0
                ? $"transport error: {response.StatusText}"
                : $"{response.Status} {response.StatusText}".TrimEnd();

        // Payload logging serialises only the events (eventName/eventData) — never the request header,
        // which carries the commander's Inara API key.
        var payload = _settings.Reporting.LogPayloads ? SerializeEvents(batch) : null;

        _log.Record(new ReportingUpload(
            _time.GetUtcNow(), ReportingTarget.Inara, summary, response.IsOk, status,
            Error: response.IsOk ? null
                 : response.IsRateLimited ? $"{response.StatusText}. {RateLimitAdvice}"
                 : (response.StatusText ?? "error"),
            Payload: payload));
    }

    private static string? SerializeEvents(List<InaraEvent> batch)
    {
        try
        {
            return JsonSerializer.Serialize(batch.Select(e => new
            {
                eventName = e.EventName,
                eventTimestamp = e.EventTimestamp.UtcDateTime,
                eventData = e.EventData,
            }));
        }
        catch (Exception ex)
        {
            Failures.Report("Inara: log an upload", ex);
            return null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        _disposing = true;
        _disposeCts.Cancel();
        FlushImmediate();
        Task tail;
        lock (_gate) tail = _tail;
        try { await tail.ConfigureAwait(false); } catch (Exception ex) { Failures.Report("Inara: send", ex); }
        _watched.Changed -= OnConsentChanged;   // the settings outlive this
        _client.Dispose();   // _disposeCts is left undisposed: DisposeAsync may legitimately run twice
    }

    private static readonly string[] RankNames =
        { "Combat", "Trade", "Explore", "Soldier", "Exobiologist", "Empire", "Federation", "CQC" };
}
