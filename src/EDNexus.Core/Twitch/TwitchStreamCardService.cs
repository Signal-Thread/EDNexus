using System.ComponentModel;
using EDNexus.Core.State;
using Nexus.Core.Telemetry;

namespace EDNexus.Core.Twitch;

/// <summary>
/// Background feature module that mirrors the live commander picture onto the broadcaster's Twitch
/// extension, by publishing <see cref="StreamCardSnapshot"/>s to the EBS. A read-only consumer of
/// <see cref="CommanderState"/> — like every feature module it never mutates state, only
/// <c>StateTracker</c> does that (see AGENTS.md, "one writer").
/// </summary>
/// <remarks>
/// A journal burst (one jump touches system, body, fuel and cargo) far outpaces Twitch's PubSub
/// quota, so changes are coalesced rather than dropped: they mark the card dirty and one pump
/// publishes the newest snapshot per <see cref="MinInterval"/>. A <c>401</c> stops publishing and
/// raises <see cref="ReauthRequired"/> — a revoked grant never recovers by retrying — and resumes
/// once a different token appears.
/// <para>
/// The card is a live picture, not a record: while the game runs an unchanged card is republished
/// every <see cref="DefaultRefreshInterval"/> as a heartbeat (the viewer-side extension treats a card
/// that has gone quiet for longer as stale), and it is taken off the air when the game exits
/// (<see cref="GameExited"/>) and when the app does (<see cref="TakeOffAirForExit"/>) — a stale
/// "Docked at X" must not stay public after the commander has stopped playing.
/// </para>
/// </remarks>
public sealed class TwitchStreamCardService : IDisposable
{
    /// <summary>
    /// Floor between two publishes. The EBS allows one every two seconds; five leaves headroom and is
    /// still faster than a viewer can read the card.
    /// </summary>
    public static readonly TimeSpan DefaultMinInterval = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Retries after a failed publish. The pump only wakes on a state change, so without this an EBS
    /// that was not yet listening at startup silences the card for the whole session. Bounded, so one
    /// that is simply down is not polled forever.
    /// </summary>
    public const int MaxPublishRetries = 5;

    /// <summary>
    /// How often an unchanged card is republished while the game is running and the card is on the
    /// air — a heartbeat that keeps the snapshot's <c>at</c> timestamp fresh. The viewer-side
    /// extension treats a card as stale after 25 minutes without one, so a card that simply has not
    /// changed (docked and idle) stays live, while one whose publisher has gone away fades out on its
    /// own. The EBS also stops serving a snapshot it has not heard about for
    /// <c>Ebs:ChannelStateMaxAgeHours</c>; this period is far inside any sensible value of that.
    /// </summary>
    public static readonly TimeSpan DefaultRefreshInterval = TimeSpan.FromMinutes(10);

    /// <summary>Longest <c>Retry-After</c> honoured. The EBS's own windows are a minute at most.</summary>
    public static readonly TimeSpan MaxRetryAfter = TimeSpan.FromMinutes(2);

    /// <summary>Cannot occur in a URL, token or JSON, so no two key part combinations collide.</summary>
    private const string KeySeparator = "\u001f";

    /// <summary>Not every property: <c>LastUpdated</c> ticks on virtually every journal line.</summary>
    private static readonly string[] RelevantProperties =
    {
        nameof(CommanderState.Name),
        nameof(CommanderState.Balance),
        nameof(CommanderState.Ship),
        nameof(CommanderState.ShipName),
        nameof(CommanderState.ShipIdent),
        nameof(CommanderState.StarSystem),
        nameof(CommanderState.Body),
        nameof(CommanderState.Docked),
        nameof(CommanderState.Flight),
        nameof(CommanderState.JumpDestination),
        nameof(CommanderState.StationName),
        nameof(CommanderState.StationType),
        nameof(CommanderState.CarrierName),
        nameof(CommanderState.CarrierCallsign),
        nameof(CommanderState.CarrierFuel),
        nameof(CommanderState.CarrierJumpRange),
        nameof(CommanderState.CarrierPendingSystem),
        nameof(CommanderState.CarrierPendingDeparture),
        nameof(CommanderState.FuelMain),
        nameof(CommanderState.FuelCapacity),
        nameof(CommanderState.CargoTons),
        nameof(CommanderState.Fsd),
    };

    private readonly CommanderState _state;
    private readonly StreamCardSources _sources;
    private readonly IStreamStateApiClient _client;
    private readonly Func<string> _endpoint;
    private readonly Func<string?> _token;
    private readonly Func<StreamCardVisibility> _visibility;
    private readonly Func<bool> _isSuppressed;
    private readonly Func<DateTimeOffset> _clock;
    private readonly TimeProvider _time;
    private readonly EbsCleanupQueue? _cleanup;
    private readonly TimeSpan _minInterval;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _dirty = new(0, 1);
    /// <summary>
    /// Serialises this service's publishes and clears, so a publish already in flight cannot land after a clear.
    /// The cleanup queue's own retries are kept apart by <see cref="EbsCleanupQueue.EnterAsync"/>, always taken second.
    /// </summary>
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private readonly Task _pump;

    private readonly TimeSpan _refreshInterval;
    private string? _lastPublishedKey;
    private DateTimeOffset _lastPublishedAt;
    private int _consecutiveFailures;
    private bool _stoppedForReauth;
    /// <summary>The token that earned the 401, so a later login with a different one can resume.</summary>
    private string? _rejectedToken;
    /// <summary>1 once disposed. Read from journal threads and the pump, so never a plain field.</summary>
    private int _disposed;
    /// <summary>1 once the host has asked for a first publish; until then state changes (a journal replay) publish nothing.</summary>
    private int _armed;
    /// <summary>1 once <see cref="TakeOffAirForExit"/> has begun: a publish after it would leave a card up with nobody to take it down.</summary>
    private int _exiting;
    /// <summary>0 after a <c>Shutdown</c> journal event until the game starts again. Starts at 1: no event means no evidence of an exit.</summary>
    private int _gameRunning = 1;
    /// <summary>True once the card has been taken off the air for the current closed-game period, so it is not cleared again on every wake. Read and written from the pump, journal and UI threads: use <see cref="ClosedCleared"/>.</summary>
    private bool _closedCleared;
    private bool ClosedCleared { get => Volatile.Read(ref _closedCleared); set => Volatile.Write(ref _closedCleared, value); }

    private bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    /// <summary>
    /// Held while an event is raised and while <see cref="Dispose"/> sets <see cref="_disposed"/>, so
    /// once Dispose returns no handler is running or about to run. Handlers must not block on the
    /// thread that disposes the service (the app's only Post to the UI thread).
    /// </summary>
    private readonly Lock _notifyGate = new();

    /// <summary>Raised after every publish attempt, successful or not, for the UI's status line and logs.</summary>
    public event Action<StreamStatePublishResult>? PublishCompleted;

    /// <summary>
    /// Raised when the EBS rejects the token. Publishing stays stopped until a different token is
    /// offered, so the UI should use this to prompt the commander to log in again.
    /// </summary>
    public event Action? ReauthRequired;

    /// <param name="state">The live commander picture to mirror. Never written to.</param>
    /// <param name="sources">Feature trackers the richer card sections are drawn from.</param>
    /// <param name="client">Transport to the EBS.</param>
    /// <remarks>
    /// The endpoint, token and visibility are callbacks rather than values so signing in, switching
    /// the card off or repointing the EBS takes effect without rebuilding the service; a blank token
    /// simply leaves the pump idle. <paramref name="isSuppressed"/> is wired to developer mode, so
    /// fabricated sample data never reaches a real audience. <paramref name="cleanup"/> is where a
    /// clear the EBS did not acknowledge (the game exited, the app is closing) is recorded, so it is
    /// retried, across restarts if need be, until the card really is off the air.
    /// </remarks>
    public TwitchStreamCardService(
        CommanderState state,
        StreamCardSources sources,
        IStreamStateApiClient client,
        Func<string> updateStateEndpoint,
        Func<string?> token,
        Func<StreamCardVisibility>? visibility = null,
        Func<bool>? isSuppressed = null,
        EbsCleanupQueue? cleanup = null)
        : this(state, sources, client, updateStateEndpoint, token, visibility, isSuppressed, DefaultMinInterval, null, null, cleanup) { }

    /// <summary>
    /// Test-only constructor: a shortened publish interval and/or a controllable clock.
    /// <paramref name="time"/> drives the pump's waits (the rate-limit floor and the heartbeat) as well
    /// as the clock when <paramref name="clock"/> is null.
    /// </summary>
    internal TwitchStreamCardService(
        CommanderState state,
        StreamCardSources sources,
        IStreamStateApiClient client,
        Func<string> updateStateEndpoint,
        Func<string?> token,
        Func<StreamCardVisibility>? visibility,
        Func<bool>? isSuppressed,
        TimeSpan minInterval,
        Func<DateTimeOffset>? clock,
        TimeSpan? refreshInterval = null,
        EbsCleanupQueue? cleanup = null,
        TimeProvider? time = null)
    {
        _cleanup = cleanup;
        _time = time ?? TimeProvider.System;
        _refreshInterval = refreshInterval ?? DefaultRefreshInterval;
        _state = state;
        _sources = sources;
        _client = client;
        _endpoint = updateStateEndpoint;
        _token = token;
        _visibility = visibility ?? (static () => StreamCardVisibility.Default);
        _isSuppressed = isSuppressed ?? (static () => false);
        _clock = clock ?? _time.GetUtcNow;
        _minInterval = minInterval;

        _state.PropertyChanged += OnStateChanged;
        _state.CargoChanged += MarkDirty;
        if (_sources.Ranks is { } ranks) ranks.Changed += MarkDirty;
        if (_sources.Exobiology is { } exo) exo.Changed += MarkDirty;
        if (_sources.Mining is { } mining) mining.Changed += MarkDirty;
        if (_sources.Missions is { } missions) missions.Changed += MarkDirty;

        _pump = Task.Run(() => PumpAsync(_cts.Token));

        // No publish here: constructed before the journal replay, so this would make "In the black"
        // the EBS's initial state. The host calls RequestPublish() once the replay is done.
    }

    /// <summary>
    /// How long to wait between retries while the backend's Twitch credentials are being refused:
    /// 24 times the publish floor, capped at <see cref="MaxRetryAfter"/> (so two minutes at the default
    /// five-second floor). Scaled from the floor rather than fixed so a test with a tiny floor does not
    /// have to wait minutes.
    /// </summary>
    internal TimeSpan BackendFaultRetryInterval =>
        TimeSpan.FromTicks(Math.Min(MaxRetryAfter.Ticks, _minInterval.Ticks * 24));

    /// <summary>The floor between two publishes this service was built with.</summary>
    public TimeSpan MinInterval => _minInterval;

    /// <summary>
    /// True once a <c>401</c> has stopped publishing. Clears itself the first time a different token
    /// is offered — i.e. once the commander has logged in again.
    /// </summary>
    public bool StoppedForReauth => Volatile.Read(ref _stoppedForReauth);

    /// <summary>
    /// Publish without waiting for a journal event. Signing in or switching the card on changes what
    /// would be published without changing the commander picture, and with the game closed no journal
    /// event is coming — so the caller has to ask.
    /// </summary>
    public void RequestPublish()
    {
        Volatile.Write(ref _armed, 1);
        MarkDirty();
    }

    /// <summary>
    /// A feature tracker the card reads (beyond <c>CommanderState</c>) has changed, e.g. the session
    /// ledger recorded a payout. Republishes like a state change would: not before the host's first
    /// <see cref="RequestPublish"/>, so a replay still cannot put a half-warmed card on the air.
    /// </summary>
    public void NotifySourcesChanged() => MarkDirty();

    /// <summary>
    /// The game has exited (a <c>Shutdown</c> journal event, live or at the end of a replayed
    /// journal). Takes the card off the air and keeps it off until <see cref="GameStarted"/>, so the
    /// last "Docked at X" is not left public once the commander has stopped playing.
    /// </summary>
    public void GameExited()
    {
        if (Interlocked.Exchange(ref _gameRunning, 0) == 0) return;
        ClosedCleared = false;
        MarkDirty();
    }

    /// <summary>
    /// A game session has started (or been seen to be running): publishing resumes. Called on the
    /// first events of a new journal; harmless while the game is already known to be running.
    /// </summary>
    public void GameStarted()
    {
        if (Interlocked.Exchange(ref _gameRunning, 1) == 1) return;
        MarkDirty();
    }

    /// <summary>False between a <c>Shutdown</c> event and the next session's first events.</summary>
    public bool GameRunning => Volatile.Read(ref _gameRunning) != 0;

    /// <summary>
    /// The snapshot this service would publish right now. Exposed for the settings UI's "what viewers
    /// will see" preview, and for diagnostics — computing one has no side effects.
    /// </summary>
    /// <param name="visibility">
    /// Sections to map against, for previewing a choice the commander has not saved yet. Defaults to
    /// the visibility currently in force.
    /// </param>
    public StreamCardSnapshot Preview(StreamCardVisibility? visibility = null) =>
        StreamCardMapper.Map(_state, _sources, visibility ?? _visibility(), _clock());

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is { } name && Array.IndexOf(RelevantProperties, name) >= 0) MarkDirty();
    }

    /// <summary>
    /// Marks the card as needing a republish. Called from journal-processing threads, so it does no
    /// work beyond releasing the pump's signal — never any I/O, and no lock but one held only to set a
    /// flag alongside that release.
    /// </summary>
    private void MarkDirty()
    {
        // A service stopped for reauth stays asleep until the commander logs in again — at which
        // point the token they are publishing with is a different one, and the pump can resume.
        if (IsDisposed || (StoppedForReauth && _token() == Volatile.Read(ref _rejectedToken))) return;
        // A journal replay changes state property by property before the host asks for the first
        // publish; reacting to those would put a half-warmed card (and, with the game closed, its last
        // location) on the air.
        if (Volatile.Read(ref _armed) == 0) return;
        // A parked pump handed this signal is no longer idle, even though the semaphore count reads 0
        // until its continuation runs. The gate is only ever held for a flag and this release.
        lock (_idleGate)
        {
            _parked = false;
            try { _dirty.Release(); }
            catch (SemaphoreFullException) { /* already dirty — the pump will pick up the newest state */ }
            catch (ObjectDisposedException) { /* raced with Dispose */ }
        }
    }

    private async Task PumpAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            bool changed;
            try { changed = await WaitForChangeAsync(NextHeartbeatIn(), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }

            // A quiet interval is a refresh, which only applies once something is on the air: before
            // the host has replayed the journal there is nothing that should go out.
            if (!changed && _lastPublishedKey is null) continue;

            var backoff = _minInterval;
            var retry = false;
            try
            {
                var published = await PublishIfChangedAsync(ct).ConfigureAwait(false);
                if (published is { Status: StreamStatePublishStatus.RateLimited or StreamStatePublishStatus.Failed
                    or StreamStatePublishStatus.BackendRejectedByTwitch })
                {
                    // Give a struggling EBS (or a tighter-than-expected rate limit) room to recover
                    // rather than retrying at the floor interval.
                    backoff = _minInterval * 2;
                    // The EBS says exactly how long its window has left; retrying sooner is a wasted 429.
                    // Capped, so a misconfigured proxy's header cannot silence the card for the session.
                    if (published.RetryAfter is { } wait && wait > backoff)
                        backoff = wait < MaxRetryAfter ? wait : MaxRetryAfter;
                    if (published.Status == StreamStatePublishStatus.BackendRejectedByTwitch)
                    {
                        // A backend fault lasts as long as it takes an operator to fix a secret: minutes or
                        // hours, not the seconds a bounded retry covers. The warning on screen promises it keeps
                        // retrying, and with no earlier success even the heartbeat wake is skipped, so giving up
                        // would leave an idle commander's card stale until something changed. So retry for as long
                        // as it takes, slowly (one small request every BackendFaultRetryInterval), and outside
                        // the bounded budget that stops a dead EBS from being polled forever.
                        if (backoff < BackendFaultRetryInterval) backoff = BackendFaultRetryInterval;
                        retry = true;
                    }
                    else
                    {
                        retry = ++_consecutiveFailures <= MaxPublishRetries;
                    }
                }
                else if (published is not null)
                {
                    _consecutiveFailures = 0;
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception) when (IsDisposed) { return; }
            catch (Exception ex)
            {
                // Best-effort telemetry: never let a card failure take down the engine's task.
                Failures.Report("Twitch card: send", ex);
                Raise(new StreamStatePublishResult(StreamStatePublishStatus.Failed, ex.Message));
                retry = ++_consecutiveFailures <= MaxPublishRetries;
            }

            // Rate-limit floor. Any change arriving during this wait has already re-armed the signal,
            // so the next iteration publishes the newest state immediately after it elapses.
            try { await Task.Delay(backoff, _time, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }

            // Nothing else will wake the pump for a retry: MarkDirty only fires on journal activity,
            // and a commander configuring this typically has the game closed.
            if (retry) MarkDirty();
        }
    }

    /// <summary>
    /// Waits for <see cref="MarkDirty"/> or for <paramref name="timeout"/> to pass on <see cref="_time"/>,
    /// whichever comes first. True when the card was marked dirty.
    /// </summary>
    private async Task<bool> WaitForChangeAsync(TimeSpan timeout, CancellationToken ct)
    {
        try
        {
            // The heartbeat timer exists before the pump reports itself idle, so a test that advances
            // the clock once idle is reported always reaches it.
            using var heartbeat = new CancellationTokenSource(timeout, _time);
            using var either = CancellationTokenSource.CreateLinkedTokenSource(ct, heartbeat.Token);
            // Like MarkDirty, a heartbeat falling due ends the idle state at once, not when the pump's
            // continuation gets to run.
            using var unpark = heartbeat.Token.Register(static s => ((TwitchStreamCardService)s!).Unpark(), this);
            lock (_idleGate)
            {
                // Take a change that is already pending without parking: were the pump parked first, it would
                // look idle between taking the signal and clearing the flag, with that change still unhandled.
                ct.ThrowIfCancellationRequested();
                if (_dirty.Wait(0, CancellationToken.None)) return true;

                // A heartbeat that fell due before this point has already run Unpark; parking now
                // would report idle with that heartbeat still to be handled.
                if (!heartbeat.IsCancellationRequested)
                {
                    _parked = true;
                    _idle?.TrySetResult();
                }
            }
            try
            {
                await _dirty.WaitAsync(either.Token).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return false;   // the heartbeat fell due
            }
        }
        finally
        {
            lock (_idleGate) _parked = false;
        }
    }

    private void Unpark()
    {
        lock (_idleGate) _parked = false;
    }

    private readonly Lock _idleGate = new();
    private bool _parked;
    private TaskCompletionSource? _idle;

    /// <summary>
    /// Test hook: completes once the pump is parked waiting for a change with none pending, i.e. it
    /// will do nothing more until something marks the card dirty or the heartbeat falls due.
    /// </summary>
    internal Task WhenIdleAsync()
    {
        lock (_idleGate)
        {
            if (_parked && _dirty.CurrentCount == 0) return Task.CompletedTask;
            _idle ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (_idle.Task.IsCompleted) _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return _idle.Task;
        }
    }

    /// <summary>
    /// How long the pump may sleep before the card is due a heartbeat. Measured from the last publish
    /// rather than from the last wake, so an unrelated wake-up cannot keep pushing the heartbeat out.
    /// </summary>
    private TimeSpan NextHeartbeatIn()
    {
        if (_lastPublishedKey is null) return _refreshInterval;
        var remaining = _refreshInterval - (_clock() - _lastPublishedAt);
        if (remaining > _refreshInterval) return _refreshInterval;
        return remaining > _minInterval ? remaining : _minInterval;
    }

    /// <summary>Returns the publish result, or null when there was nothing to send.</summary>
    private async Task<StreamStatePublishResult?> PublishIfChangedAsync(CancellationToken ct)
    {
        if (_isSuppressed() || Volatile.Read(ref _exiting) != 0) return null;

        // Before anything this publish is decided on is read: a clear queued from here on was asked for after it
        // began and must outlive it, however long it then waits for its turn.
        var queueMark = _cleanup?.Mark() ?? 0;
        var token = _token();
        if (string.IsNullOrWhiteSpace(token)) return null;

        if (StoppedForReauth)
        {
            if (token == Volatile.Read(ref _rejectedToken)) return null;
            // A fresh login: clear the latch and give the new credential a try.
            Volatile.Write(ref _rejectedToken, null);
            Volatile.Write(ref _stoppedForReauth, false);
        }

        // The game is not running: the card is not a live picture any more, and the last one must not
        // outlive the session. Take it off the air once, then stay quiet until the game starts again.
        if (!GameRunning) return await ClearForClosedGameAsync(token!, ct).ConfigureAwait(false);

        var snapshot = StreamCardMapper.Map(_state, _sources, _visibility(), _clock());
        if (_isSuppressed()) return null;   // began while it was being built (a commander switch, say)

        // Keyed on destination and credential too: an unchanged card still has to reach a different
        // EBS, or the same one after a restart wiped its in-memory tokens.
        var endpoint = _endpoint();
        var key = string.Join(KeySeparator, endpoint, token, snapshot.ContentFingerprint());
        if (key == _lastPublishedKey && _clock() - _lastPublishedAt < _refreshInterval) return null;

        StreamStatePublishResult result;
        await _sendGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var turn = _cleanup is null ? null : await _cleanup.EnterAsync(endpoint, ct).ConfigureAwait(false);
            // The card may have been switched off while the snapshot was being built or this waited;
            // publishing now would put it back on the air straight after the clear.
            if (_token() != token || Volatile.Read(ref _exiting) != 0) return null;
            result = await _client.PublishAsync(endpoint, token!, snapshot, ct).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                _lastPublishedKey = key;
                _lastPublishedAt = _clock();
                ClosedCleared = false;
            }

            // A clear still queued for retry (the game exited, the card was switched off) is moot now that the
            // card is stored again on purpose; left alone it would take the new card down. Within the turn, so a
            // retry waiting for its own finds the clear gone.
            if (result.IsSuccess || result.Status == StreamStatePublishStatus.BackendRejectedByTwitch)
                _cleanup?.Discard(EbsCleanupKind.ClearCard, endpoint, token!, queueMark);
        }
        finally { _sendGate.Release(); }

        if (result.RequiresReauth)
        {
            Failures.Prompt(TwitchAuthService.SignInPrompt,
                "Twitch no longer accepts your sign-in, so the stream card is not updating. Sign in to Twitch again in Settings.");
            Volatile.Write(ref _rejectedToken, token);
            Volatile.Write(ref _stoppedForReauth, true);
            lock (_notifyGate)
            {
                if (!IsDisposed)
                    try { ReauthRequired?.Invoke(); } catch (Exception ex) { Failures.Report("Twitch card: notify", ex); /* never let a handler break the pump */ }
            }
        }

        Raise(result);
        return result;
    }

    private async Task<StreamStatePublishResult?> ClearForClosedGameAsync(string token, CancellationToken ct)
    {
        if (ClosedCleared) return null;

        var result = await ClearAndRecordAsync(_endpoint(), token, ct).ConfigureAwait(false);
        if (IsClearDone(result)) ClosedCleared = true;
        return result;
    }

    /// <summary>
    /// True once nothing is public to a new viewer any more: the EBS acknowledged the clear, rejected
    /// the token, or removed the snapshot and only the offline broadcast is left to retry (which the
    /// cleanup queue owns).
    /// </summary>
    private static bool IsClearDone(StreamStatePublishResult result) =>
        EbsCleanupQueue.IsSettled(result) || result.Status == StreamStatePublishStatus.ClearedNotDelivered;

    /// <summary>
    /// A clear that survives failure: recorded in the cleanup queue (and so on disk) before it is
    /// sent, and dropped from it once the EBS has acknowledged. Without a queue it is just a clear.
    /// </summary>
    private async Task<StreamStatePublishResult> ClearAndRecordAsync(string endpoint, string token, CancellationToken ct)
    {
        var entry = _cleanup?.Enqueue(EbsCleanupKind.ClearCard, endpoint, token);
        if (_cleanup is not null) await _cleanup.WhenWrittenAsync(ct).ConfigureAwait(false);
        return await SendRecordedClearAsync(entry, endpoint, token, ct).ConfigureAwait(false);
    }

    private async Task<StreamStatePublishResult> SendRecordedClearAsync(
        PendingEbsCleanup? entry, string endpoint, string token, CancellationToken ct)
    {
        var result = await TakeOffAirAsync(endpoint, token, ct).ConfigureAwait(false);
        if (entry is not null) _cleanup!.Complete(entry, result);
        return result;
    }

    /// <summary>
    /// Takes the card off the air as the app closes, waiting at most <paramref name="timeout"/> so a
    /// slow or unreachable EBS cannot hold up shutdown. A clear that does not finish in time is
    /// already in the cleanup queue (when one is wired), which retries it on the next launch.
    /// </summary>
    /// <returns>True when the card is off the air, or there was nothing to clear.</returns>
    public bool TakeOffAirForExit(TimeSpan timeout)
    {
        if (IsDisposed) return false;
        Volatile.Write(ref _exiting, 1);

        // Not gated on developer mode: a real card from before it was switched on may still be up.
        var token = _token();
        if (string.IsNullOrWhiteSpace(token)) return true;
        if (ClosedCleared && _lastPublishedKey is null) return true;

        var endpoint = _endpoint();
        // Recorded here, before the deadline starts: a busy thread pool may not run the send within it,
        // and the app exits when this returns.
        var entry = _cleanup?.Enqueue(EbsCleanupKind.ClearCard, endpoint, token);
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            // Off the caller's thread: it is the UI thread, which must not be what a continuation of
            // the clear is waiting to re-enter.
            var clear = Task.Run(() => SendRecordedClearAsync(entry, endpoint, token, cts.Token));
            return clear.Wait(timeout) && IsClearDone(clear.Result);
        }
        catch (AggregateException) { return false; }  // cancelled at the deadline, or the client threw
    }

    /// <summary>
    /// Takes the card off the air: the EBS forgets the last snapshot and tells viewers to hide it.
    /// Call it when the commander switches the card off or points it at a different EBS — merely
    /// stopping publishes would leave the last snapshot being served to every new viewer.
    /// </summary>
    /// <param name="updateStateEndpoint">The EBS the card was published to.</param>
    /// <param name="token">The token it was published with (the card's token callback may already return null).</param>
    public async Task<StreamStatePublishResult> TakeOffAirAsync(
        string updateStateEndpoint, string token, CancellationToken ct = default)
    {
        StreamStatePublishResult result;
        try
        {
            await _sendGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                using var turn = _cleanup is null ? null : await _cleanup.EnterAsync(updateStateEndpoint, ct).ConfigureAwait(false);
                result = await _client.ClearAsync(updateStateEndpoint, token, ct).ConfigureAwait(false);
                // Switching back on must republish even if the commander picture has not changed.
                _lastPublishedKey = null;
            }
            finally { _sendGate.Release(); }
        }
        catch (ObjectDisposedException)
        {
            result = new StreamStatePublishResult(StreamStatePublishStatus.Failed, "The stream card service has shut down.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Failures.Report("Twitch card: take off air", ex);
            result = new StreamStatePublishResult(StreamStatePublishStatus.Failed, ex.Message);
        }

        Raise(result);
        return result;
    }

    private void Raise(StreamStatePublishResult result)
    {
        // A publish that finishes after Dispose reports to a UI that has already let go of us. The
        // check and the call share the gate with Dispose, so Dispose cannot land between them.
        lock (_notifyGate)
        {
            if (IsDisposed) return;
            try { PublishCompleted?.Invoke(result); } catch (Exception ex) { Failures.Report("Twitch card: notify", ex); /* never let a handler break the pump */ }
        }
    }

    /// <summary>The pump's own task, so tests can see it finish cleanly after <see cref="Dispose"/>.</summary>
    internal Task Completion => _pump;

    public void Dispose()
    {
        lock (_notifyGate)
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        }

        _state.PropertyChanged -= OnStateChanged;
        _state.CargoChanged -= MarkDirty;
        if (_sources.Ranks is { } ranks) ranks.Changed -= MarkDirty;
        if (_sources.Exobiology is { } exo) exo.Changed -= MarkDirty;
        if (_sources.Mining is { } mining) mining.Changed -= MarkDirty;
        if (_sources.Missions is { } missions) missions.Changed -= MarkDirty;

        _cts.Cancel();
        try { _pump.Wait(TimeSpan.FromSeconds(2)); }
        catch (AggregateException) { /* cancellation */ }

        // A publish can still be in flight past the wait (an EBS that is slow to answer): the pump
        // releases _sendGate and reads the token when it returns, so tear down only once it has.
        if (_pump.IsCompleted) DisposeSynchronization();
        else _pump.ContinueWith(_ => DisposeSynchronization(), TaskScheduler.Default);
    }

    private void DisposeSynchronization()
    {
        _cts.Dispose();
        _dirty.Dispose();
        _sendGate.Dispose();
    }
}
