using System.Collections.Concurrent;
using EDNexus.Core.Settings;
using Nexus.Core.Telemetry;

namespace EDNexus.Core.Twitch;

/// <summary>What a <see cref="PendingEbsCleanup"/> asks the EBS to do.</summary>
public enum EbsCleanupKind
{
    /// <summary><c>DELETE /api/update-state</c>: forget the channel's card and tell viewers it is offline.</summary>
    ClearCard,

    /// <summary><c>POST /oauth/revoke</c>: revoke the token, which also clears the card.</summary>
    Revoke,
}

/// <summary>
/// A request the EBS has not yet acknowledged, persisted in <see cref="TwitchSettings.PendingCleanups"/>
/// so that neither a network failure nor an app restart leaves a card public after the broadcaster
/// switched it off or signed out.
/// </summary>
public sealed class PendingEbsCleanup
{
    public EbsCleanupKind Kind { get; set; }

    /// <summary>Full URL to call: the update-state or revoke endpoint of the EBS the card was on.</summary>
    public string Endpoint { get; set; } = string.Empty;

    /// <summary>The EBS token the card was published with. Already on disk as <see cref="TwitchSettings.Token"/> until now.</summary>
    public string Token { get; set; } = string.Empty;

    /// <summary>When the request was first queued.</summary>
    public DateTimeOffset QueuedAt { get; set; }

    /// <summary>
    /// Position in this run's queueing order (0 for an entry loaded from a previous run). Not
    /// persisted: it only lets <see cref="EbsCleanupQueue.Discard"/> tell a clear queued before a
    /// publish started from one queued while it was in flight.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public long Sequence { get; set; }

    /// <summary>
    /// When the EBS confirmed the snapshot was removed but could not tell viewers already watching,
    /// for <see cref="EbsCleanupQueue.MaxOfflineNotifyRetry"/>. Null until then.
    /// </summary>
    public DateTimeOffset? SnapshotRemovedAt { get; set; }
}

/// <summary>
/// Retries card clears and token revokes until the EBS acknowledges them. The EBS keeps snapshots
/// durably, so a clear that fails once would otherwise leave the card served to new viewers until
/// the EBS's own age limit expires it.
/// </summary>
/// <remarks>
/// Entries survive restarts via <see cref="TwitchSettings.PendingCleanups"/>. The list is replaced
/// rather than mutated, so another thread serializing the settings never sees it change mid-write.
/// The file is the whole settings document, so it is only written on the thread that edits the settings
/// (the constructor's <c>onSettingsThread</c>): the retry loop could otherwise write a Save that is half
/// applied. A write that fails is retried on the spot, and again on every later round while it is owed.
/// </remarks>
public sealed class EbsCleanupQueue : IDisposable
{
    /// <summary>Waits between retry rounds while something is pending; the last value repeats.</summary>
    public static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromSeconds(30),
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(10),
    ];

    /// <summary>
    /// How long a clear keeps retrying once the EBS has confirmed the snapshot is gone and only the
    /// offline broadcast to viewers already watching is failing. Until that confirmation a clear is
    /// retried indefinitely: the app cannot know whether the EBS expires snapshots on its own
    /// (<c>Ebs:ChannelStateMaxAgeHours</c> may be 0). Revokes are never dropped either.
    /// </summary>
    public static readonly TimeSpan MaxOfflineNotifyRetry = TimeSpan.FromHours(24);

    private readonly AppSettings _settings;
    private readonly SettingsStore _store;
    private readonly IStreamStateApiClient _stateClient;
    private readonly IEbsAuthApiClient _authClient;
    private readonly TimeProvider _time;
    private readonly Action<Action> _onSettingsThread;
    private readonly bool _ownsStateClient;
    private readonly bool _ownsAuthClient;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _enqueued = new(0, 1);
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;

    /// <summary>Immediate attempts at one save before it is left for the next retry round.</summary>
    private const int SaveAttempts = 3;

    /// <summary>True while the on-disk queue is behind the in-memory one: a write is on its way, or every attempt failed.</summary>
    private bool _saveOwed;

    /// <summary>Completes when the write on its way has been tried; null when there is none.</summary>
    private TaskCompletionSource? _write;

    /// <param name="onSettingsThread">
    /// Runs an action on the thread that edits the settings: at once when called there, posted otherwise.
    /// Without one, each write is made on the calling thread.
    /// </param>
    public EbsCleanupQueue(
        AppSettings settings,
        SettingsStore store,
        IStreamStateApiClient? stateClient = null,
        IEbsAuthApiClient? authClient = null,
        TimeProvider? time = null,
        Action<Action>? onSettingsThread = null)
    {
        _onSettingsThread = onSettingsThread ?? (static action => action());
        _time = time ?? TimeProvider.System;
        _settings = settings;
        _store = store;
        _ownsStateClient = stateClient is null;
        _ownsAuthClient = authClient is null;
        _stateClient = stateClient ?? new StreamStateApiClient();
        _authClient = authClient ?? new EbsAuthApiClient();
    }

    /// <summary>Requests not yet acknowledged by the EBS.</summary>
    public IReadOnlyList<PendingEbsCleanup> Pending
    {
        get { lock (_gate) return _settings.Twitch.PendingCleanups.ToArray(); }
    }

    /// <summary>
    /// Starts the background retry loop. Anything left over from a previous run is retried straight
    /// away, since the app may have been closed before the EBS acknowledged it.
    /// </summary>
    public void Start()
    {
        if (_loop is not null) return;
        _loop = Task.Run(() => LoopAsync(_cts.Token));
    }

    private long _sequence;

    /// <summary>The queueing position so far; pass it to <see cref="Discard"/> to leave later entries alone.</summary>
    public long Mark() => Interlocked.Read(ref _sequence);

    /// <summary>One per EBS endpoint used in this run, so the map stays at a handful of entries.</summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _turns = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Waits for this app's turn to change the card at <paramref name="endpoint"/>; dispose the result to end it.
    /// The EBS applies requests as they arrive, so a retried clear and a publish must not be on the wire together:
    /// the older of the two could land last. Per endpoint, so an EBS that hangs does not hold up the card on another.
    /// Never wait for a turn with <see cref="_gate"/> held; taking <see cref="_gate"/> during a turn is fine.
    /// </summary>
    internal async Task<IDisposable> EnterAsync(string endpoint, CancellationToken ct)
    {
        var turn = _turns.GetOrAdd(endpoint, static _ => new SemaphoreSlim(1, 1));
        await turn.WaitAsync(ct).ConfigureAwait(false);
        return new Turn(turn);
    }

    private sealed class Turn(SemaphoreSlim semaphore) : IDisposable
    {
        private SemaphoreSlim? _semaphore = semaphore;
        public void Dispose() => Interlocked.Exchange(ref _semaphore, null)?.Release();
    }

    /// <summary>
    /// Records a request and persists it, so a crash cannot lose it. It is on disk when this returns if called on the
    /// settings thread; from any other, await <see cref="WhenWrittenAsync"/> before sending it. Asking again for one
    /// already queued replaces its entry, so completing the earlier request leaves the later one queued.
    /// </summary>
    public PendingEbsCleanup Enqueue(EbsCleanupKind kind, string endpoint, string token)
    {
        PendingEbsCleanup entry;
        lock (_gate)
        {
            var existing = _settings.Twitch.PendingCleanups
                .FirstOrDefault(p => p.Kind == kind && p.Endpoint == endpoint && p.Token == token);
            if (existing is not null)
            {
                // Asked for again: it counts as queued now, so a publish already in flight cannot discard it. That
                // the card before was removed says nothing about the one up now, so SnapshotRemovedAt starts over.
                entry = NewEntry(existing.QueuedAt);
                _settings.Twitch.PendingCleanups =
                    _settings.Twitch.PendingCleanups.Select(p => ReferenceEquals(p, existing) ? entry : p).ToList();
                if (existing.SnapshotRemovedAt is not null || _saveOwed) Persist(); // otherwise the file already says this
                return entry;
            }

            entry = NewEntry(_time.GetUtcNow());
            _settings.Twitch.PendingCleanups = [.. _settings.Twitch.PendingCleanups, entry];
            Persist();
        }

        PendingEbsCleanup NewEntry(DateTimeOffset queuedAt) => new()
        {
            Kind = kind, Endpoint = endpoint, Token = token, QueuedAt = queuedAt,
            Sequence = Interlocked.Increment(ref _sequence),
        };

        try { _enqueued.Release(); }
        catch (SemaphoreFullException) { /* the loop is already due to look */ }
        catch (ObjectDisposedException) { /* shutting down; the entry is on disk for next launch */ }
        return entry;
    }

    /// <summary>
    /// Drops every pending clear for this EBS and token. Called when the card is put back on the air
    /// on purpose, since a clear that is still waiting to be retried would otherwise take the new card
    /// down. Revokes are never dropped this way.
    /// </summary>
    /// <param name="upToSequence">
    /// When given (a <see cref="Mark"/> taken before the publish began), only clears queued up to then
    /// are dropped: one queued while the publish was in flight asks for the card to come down after it,
    /// and must keep its persisted retry.
    /// </param>
    public void Discard(EbsCleanupKind kind, string endpoint, string token, long? upToSequence = null)
    {
        if (kind == EbsCleanupKind.Revoke) return;

        lock (_gate)
        {
            var remaining = _settings.Twitch.PendingCleanups
                .Where(p => !(p.Kind == kind && p.Endpoint == endpoint && p.Token == token
                              && (upToSequence is null || p.Sequence <= upToSequence)))
                .ToList();
            if (remaining.Count == _settings.Twitch.PendingCleanups.Count) return;
            _settings.Twitch.PendingCleanups = remaining;
            Persist();
        }
    }

    /// <summary>
    /// Drops an entry the caller has already seen acknowledged, e.g. by a clear sent directly
    /// through the card service. Accepts the result so the caller need not know what counts as done.
    /// </summary>
    public void Complete(PendingEbsCleanup entry, StreamStatePublishResult result)
    {
        if (Record(entry, result)) Remove(entry);
    }

    /// <summary>Whether there is network or persistence work left, even if the last remote request succeeded.</summary>
    internal bool HasPendingWork
    {
        get { lock (_gate) return _saveOwed || _settings.Twitch.PendingCleanups.Count > 0; }
    }

    /// <summary>Drops an acknowledged revoke; a newer queued request for the same token is left alone.</summary>
    internal void CompleteRevoke(PendingEbsCleanup entry)
    {
        if (entry.Kind == EbsCleanupKind.Revoke) Remove(entry);
    }

    /// <summary>Sends every pending request once. Returns how many are still pending afterwards.</summary>
    public async Task<int> RetryPendingAsync(CancellationToken ct = default)
    {
        PendingEbsCleanup[] entries;
        Task written;
        lock (_gate)
        {
            if (_saveOwed && _write is null) Persist();
            // Snapshot the requests and their write together. Entries enqueued after this point
            // belong to a later round and must not be sent under this write's acknowledgement.
            entries = _settings.Twitch.PendingCleanups.ToArray();
            written = _write?.Task.WaitAsync(ct) ?? Task.CompletedTask;
        }
        await written.ConfigureAwait(false);

        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();
            if (await SendAsync(entry, ct).ConfigureAwait(false)) Remove(entry);
        }

        return Pending.Count;
    }

    /// <summary>
    /// True once retrying a clear can achieve nothing more: the EBS acknowledged it, or rejected the
    /// token, meaning it was revoked or replaced by a newer sign-in (either of which clears the card)
    /// or never issued by this EBS.
    /// </summary>
    public static bool IsSettled(StreamStatePublishResult result) => result.IsSuccess || result.RequiresReauth;

    private async Task<bool> SendAsync(PendingEbsCleanup entry, CancellationToken ct)
    {
        // Never send the token in cleartext. Publishing refuses the same addresses, so a card was
        // never put on the air there and there is nothing to clear.
        if (!TwitchOAuthOptions.IsSecureEbsUrl(entry.Endpoint)) return true;

        if (entry.SnapshotRemovedAt is { } removedAt && _time.GetUtcNow() - removedAt > MaxOfflineNotifyRetry) return true;

        try
        {
            switch (entry.Kind)
            {
                case EbsCleanupKind.ClearCard:
                    using (await EnterAsync(entry.Endpoint, ct).ConfigureAwait(false))
                    {
                        // Put back on the air, cleared or asked for afresh while this waited: no longer ours to send.
                        if (!IsQueued(entry)) return true;

                        return Record(entry, await _stateClient.ClearAsync(entry.Endpoint, entry.Token, ct).ConfigureAwait(false));
                    }

                case EbsCleanupKind.Revoke:
                    // Throws when the EBS is unreachable or failed; answers 200 even for a token it
                    // no longer knows, so returning means there is nothing left to do.
                    if (!IsQueued(entry)) return true;
                    await _authClient.RevokeAsync(entry.Endpoint, entry.Token, ct).ConfigureAwait(false);
                    return true;

                default:
                    return true; // unknown kind from a newer build: drop rather than retry forever
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            Failures.Report("Twitch: clean up", ex);
            return false;
        }
    }

    /// <summary>Notes a confirmed removal on the entry; returns whether the clear is settled.</summary>
    private bool Record(PendingEbsCleanup entry, StreamStatePublishResult result)
    {
        if (IsSettled(result)) return true;

        if (result.Status == StreamStatePublishStatus.ClearedNotDelivered && entry.SnapshotRemovedAt is null)
        {
            lock (_gate)
            {
                // The UI may serialize the old list concurrently. Replace rather than mutate
                // the entry, and never persist an acknowledgement for a superseded request.
                var current = _settings.Twitch.PendingCleanups.FirstOrDefault(p => SameRequest(p, entry));
                if (current is null || current.SnapshotRemovedAt is not null) return false;
                var updated = new PendingEbsCleanup
                {
                    Kind = entry.Kind,
                    Endpoint = entry.Endpoint,
                    Token = entry.Token,
                    QueuedAt = entry.QueuedAt,
                    Sequence = entry.Sequence,
                    SnapshotRemovedAt = _time.GetUtcNow(),
                };
                _settings.Twitch.PendingCleanups =
                    _settings.Twitch.PendingCleanups.Select(p => ReferenceEquals(p, current) ? updated : p).ToList();
                Persist();
            }
        }

        return false;
    }

    // Sequence changes only when the user asks again, not when a metadata update replaces
    // an otherwise unchanged entry. Loaded entries have sequence zero, so also match their key.
    private static bool SameRequest(PendingEbsCleanup a, PendingEbsCleanup b) =>
        a.Sequence == b.Sequence && a.Kind == b.Kind && a.Endpoint == b.Endpoint && a.Token == b.Token;

    private bool IsQueued(PendingEbsCleanup entry)
    {
        lock (_gate) return _settings.Twitch.PendingCleanups.Any(p => SameRequest(p, entry));
    }

    private void Remove(PendingEbsCleanup entry)
    {
        lock (_gate)
        {
            var remaining = _settings.Twitch.PendingCleanups.Where(p => !SameRequest(p, entry)).ToList();
            if (remaining.Count == _settings.Twitch.PendingCleanups.Count) return;
            _settings.Twitch.PendingCleanups = remaining;
            Persist();
        }
    }

    /// <summary>Has the settings written on their own thread. Call with <see cref="_gate"/> held.</summary>
    private void Persist()
    {
        _saveOwed = true;
        _write ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Also when a write is already on its way: on the settings thread this one is made at once, and the
        // one that then comes later finds nothing owed.
        try { _onSettingsThread(SavePending); }
        catch (Exception ex)
        {
            // A dispatcher that is going away may reject the post. Do not leave sends waiting
            // on a callback that cannot run; leave the save owed for shutdown or another round.
            Failures.Report("Twitch: schedule cleanup save", ex);
            _write?.TrySetResult();
            _write = null;
        }
    }

    /// <summary>
    /// Completes once a write on its way has been tried. One that failed completes it too: the request is then
    /// better sent than held back.
    /// </summary>
    internal Task WhenWrittenAsync(CancellationToken ct)
    {
        lock (_gate) return _write?.Task.WaitAsync(ct) ?? Task.CompletedTask;
    }

    /// <summary>
    /// Writes the settings file if the queue has changes that are not on disk, trying again if the write fails.
    /// A write that still fails is logged and retried at the start of the next retry round. Call on the settings
    /// thread; the app does so once more as it closes, when a posted write may no longer run.
    /// </summary>
    public void SavePending()
    {
        lock (_gate)
        {
            try
            {
                if (!_saveOwed) return;
                for (var attempt = 1; attempt <= SaveAttempts; attempt++)
                {
                    if (_store.TrySave(_settings))
                    {
                        _saveOwed = false;
                        return;
                    }

                    if (attempt < SaveAttempts) Thread.Sleep(15);
                }

                System.Diagnostics.Trace.TraceWarning("Twitch: could not save the pending EBS cleanup queue; will retry.");
            }
            finally
            {
                _write?.TrySetResult();
                _write = null;
            }
        }
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        try
        {
            var attempt = 0;
            if (HasPendingWork)
            {
                await RetryPendingAsync(ct).ConfigureAwait(false);
                if (HasPendingWork) attempt = 1;
            }

            while (!ct.IsCancellationRequested)
            {
                var wait = HasPendingWork
                    ? RetryDelays[Math.Min(attempt, RetryDelays.Length - 1)]
                    : Timeout.InfiniteTimeSpan;

                // A new entry restarts the backoff but is not sent at once: the caller usually sends
                // it directly first, and a second request racing that one gains nothing.
                if (await _enqueued.WaitAsync(wait, ct).ConfigureAwait(false))
                {
                    attempt = 0;
                    continue;
                }

                await RetryPendingAsync(ct).ConfigureAwait(false);
                attempt = HasPendingWork ? attempt + 1 : 0;
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _loop?.Wait(TimeSpan.FromSeconds(2)); }
        catch (AggregateException) { /* cancellation */ }

        if (_ownsStateClient) (_stateClient as IDisposable)?.Dispose();
        if (_ownsAuthClient) (_authClient as IDisposable)?.Dispose();
        _cts.Dispose();
    }
}
