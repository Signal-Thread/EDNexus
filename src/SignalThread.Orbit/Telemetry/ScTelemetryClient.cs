using Grpc.Core;
using Sc.Game.Telemetry.V1;
using SignalThread.Internal;

namespace SignalThread.Orbit.Telemetry;

/// <summary>Connection state of an <see cref="ScTelemetryClient"/>.</summary>
public enum ScTelemetryStatus
{
    /// <summary>Not started, or stopped.</summary>
    Stopped,
    /// <summary>Trying to connect (the game may not be running).</summary>
    Connecting,
    /// <summary>Stream open; frames arrive once the player has spawned.</summary>
    Connected,
    /// <summary>The game answered but refused the passphrase (missing, wrong, or regenerated in game).</summary>
    Unauthenticated,
    /// <summary>The game answered but has no passphrase yet: Game Telemetry was never turned on in its options.</summary>
    NoPassphraseInGame,
}

/// <summary>
/// Follows Star Citizen's telemetry stream and reconnects when it drops (game restart, server hop).
/// Read-only: only TelemetryStream is called (game actions are <see cref="ScGameActions"/>).
/// </summary>
/// <remarks>
/// Threading: <see cref="StatusChanged"/>, <see cref="StaleChanged"/> and <see cref="SnapshotChanged"/> are
/// raised on thread-pool threads, one at a time and in the order the changes happened (a stale change is never
/// overtaken by an older snapshot), and never while the client holds a lock, so a handler may read the client or
/// block briefly without deadlocking it. A slow handler delays the next events; marshal to a UI thread with a
/// post (not a blocking invoke) when you can. <see cref="FrameReceived"/> is raised on the stream's reader.
/// </remarks>
public sealed class ScTelemetryClient
{
    /// <summary>Shortest wait between two connection attempts.</summary>
    public static readonly TimeSpan BackoffMin = TimeSpan.FromSeconds(1);
    /// <summary>Longest wait between two connection attempts.</summary>
    public static readonly TimeSpan BackoffMax = TimeSpan.FromSeconds(30);
    /// <summary>
    /// Wait after the game refused the passphrase. Long enough that retries never add up to the burst of
    /// wrong passphrases that locks every client out (RESOURCE_EXHAUSTED).
    /// </summary>
    public static readonly TimeSpan AuthRetry = TimeSpan.FromSeconds(3);

    /// <summary>Default for <see cref="StaleAfter"/>: StarDeck's STALE threshold.</summary>
    public static readonly TimeSpan DefaultStaleAfter = TimeSpan.FromSeconds(5);

    private readonly string _host;
    private readonly int _port;
    private readonly Func<ScTelemetryPassphrase?> _passphrase;
    private readonly object _gate = new(); // guards the stale state, Status, Snapshot and the event queue
    private readonly Queue<Action> _pending = new();
    private bool _draining;

    /// <summary>
    /// Creates a client for <paramref name="host"/>:<paramref name="port"/>; nothing connects until <see cref="RunAsync"/>.
    /// <paramref name="passphrase"/> is asked before every connection attempt (so a passphrase regenerated in
    /// game is picked up from the profile on the next try); null or a null result sends no passphrase.
    /// </summary>
    public ScTelemetryClient(string host = ScTelemetryProbe.DefaultHost, int port = ScTelemetryProbe.DefaultPort,
        Func<ScTelemetryPassphrase?>? passphrase = null)
    {
        _host = host;
        _port = port;
        _passphrase = passphrase ?? (static () => null);
    }

    /// <summary>Why the last attempt failed, in words for the player; null while connected or not yet tried.</summary>
    public string? LastError { get; private set; }

    /// <summary>Current connection state.</summary>
    public ScTelemetryStatus Status { get; private set; } = ScTelemetryStatus.Stopped;

    /// <summary>The last merged snapshot (Empty until the first frame).</summary>
    public ScTelemetrySnapshot Snapshot { get; private set; } = ScTelemetrySnapshot.Empty;

    /// <summary>Raised for every new frame with the merged snapshot (see the threading remarks on the class).</summary>
    public event Action<ScTelemetrySnapshot>? SnapshotChanged;

    /// <summary>Raised when <see cref="Status"/> changes (see the threading remarks on the class).</summary>
    public event Action<ScTelemetryStatus>? StatusChanged;

    /// <summary>
    /// Raised for every raw frame as received, before it is merged (for captures and diagnostics), on the
    /// stream's reader: a handler that blocks holds up the stream. The frame belongs to the stream: do not change it.
    /// </summary>
    public event Action<TelemetryStreamResponse>? FrameReceived;

    /// <summary>
    /// How long the frame header's sequence may stand still on an open stream before <see cref="IsStale"/> turns
    /// true (default <see cref="DefaultStaleAfter"/>). Set before <see cref="RunAsync"/>.
    /// </summary>
    public TimeSpan StaleAfter { get; init; } = DefaultStaleAfter;

    /// <summary>
    /// True while the stream is open and has delivered frames, but the game has built no new one for
    /// <see cref="StaleAfter"/>: show the last values as stale (greyed), not live. False while not connected;
    /// <see cref="Status"/> tells that story.
    /// </summary>
    public bool IsStale { get; private set; }

    /// <summary>
    /// Raised when <see cref="IsStale"/> changes, followed by <see cref="SnapshotChanged"/> with the same snapshot
    /// marked <see cref="ScTelemetrySnapshot.IsStale"/> (or no longer marked). See the threading remarks on the class.
    /// </summary>
    public event Action<bool>? StaleChanged;

    /// <summary>
    /// Streams until cancelled, reconnecting with back-off (1 s doubling to 30 s, with jitter). A refused
    /// passphrase is retried every <see cref="AuthRetry"/> with whatever the passphrase source then returns.
    /// </summary>
    public async Task RunAsync(CancellationToken ct)
    {
        var delay = BackoffMin;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (Status is not (ScTelemetryStatus.Unauthenticated or ScTelemetryStatus.NoPassphraseInGame))
                    SetStatus(ScTelemetryStatus.Connecting);
                var wait = delay;
                try
                {
                    await StreamOnceAsync(ct).ConfigureAwait(false);
                    delay = BackoffMin; // a clean end: the game closed the stream
                    wait = BackoffMin;
                    LastError = null;
                    SetStatus(ScTelemetryStatus.Connecting);
                }
                catch (RpcException ex) when (ex.StatusCode == StatusCode.Cancelled && ct.IsCancellationRequested) { break; }
                catch (RpcException ex) when (!ct.IsCancellationRequested)
                {
                    switch (Classify(ex))
                    {
                        case Refusal.Unauthenticated:
                            LastError = ScTelemetryPassphrase.Hint;
                            SetStatus(ScTelemetryStatus.Unauthenticated);
                            wait = AuthRetry;
                            delay = BackoffMin;
                            break;
                        case Refusal.LockedOut:
                            LastError = LockedOutText;
                            SetStatus(ScTelemetryStatus.Unauthenticated);
                            wait = AuthRetry;
                            break;
                        case Refusal.NoPassphraseInGame:
                            LastError = NoPassphraseText;
                            SetStatus(ScTelemetryStatus.NoPassphraseInGame);
                            wait = AuthRetry;
                            break;
                        default:
                            LibraryFaults.Report("Game telemetry: stream", Unwrap(ex));
                            LastError = null;
                            SetStatus(ScTelemetryStatus.Connecting);
                            break;
                    }
                }
                catch (HttpRequestException ex) when (!ct.IsCancellationRequested) { LibraryFaults.Report("Game telemetry: stream", ex); SetStatus(ScTelemetryStatus.Connecting); }
                catch (IOException ex) when (!ct.IsCancellationRequested) { LibraryFaults.Report("Game telemetry: stream", ex); SetStatus(ScTelemetryStatus.Connecting); }

                await Task.Delay(Jitter(wait), ct).ConfigureAwait(false);
                if (wait == delay) delay = TimeSpan.FromSeconds(Math.Min(BackoffMax.TotalSeconds, delay.TotalSeconds * 2));
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            SetStatus(ScTelemetryStatus.Stopped);
        }
    }

    private async Task StreamOnceAsync(CancellationToken ct)
    {
        using var channel = ScTelemetryProbe.CreateChannel(_host, _port);
        var client = new GameTelemetryService.GameTelemetryServiceClient(channel);
        using var call = client.TelemetryStream(new TelemetryStreamRequest(), headers: AuthHeaders(_passphrase()), cancellationToken: ct);
        var state = new ScTelemetryState();
        var stale = new ScStaleDetector(StaleAfter);
        var reader = call.ResponseStream;
        var first = true;
        // Headers can lag until the first frame; treat the open call as connected once headers or a frame arrive.
        _ = call.ResponseHeadersAsync.ContinueWith(t => { if (t.IsCompletedSuccessfully) SetStatus(ScTelemetryStatus.Connected); },
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        using var watchdogCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var watchdog = WatchStaleAsync(stale, watchdogCts.Token);
        try
        {
            while (await reader.MoveNext(ct).ConfigureAwait(false))
            {
                if (first) { LastError = null; SetStatus(ScTelemetryStatus.Connected); first = false; }
                var frame = reader.Current;
                FrameReceived?.Invoke(frame);
                var now = DateTimeOffset.Now;
                lock (_gate)
                {
                    stale.Observe(frame.Header?.Sequence, now);
                    var isStale = stale.IsStale(now);
                    var previous = state.Current;
                    var merged = state.Apply(frame, now);
                    if (isStale != IsStale)
                    {
                        IsStale = isStale;
                        Enqueue(() => StaleChanged?.Invoke(isStale));
                    }
                    else if (ReferenceEquals(merged, previous)) continue; // the same frame sent again: nothing new
                    var snapshot = Snapshot = merged with { IsStale = isStale };
                    Enqueue(() => SnapshotChanged?.Invoke(snapshot));
                }
                Drain();
            }
        }
        finally
        {
            watchdogCts.Cancel();
            try { await watchdog.ConfigureAwait(false); } catch (OperationCanceledException) { }
            UpdateStale(false);
        }
    }

    /// <summary>Checks for a stalled sequence a few times per <see cref="StaleAfter"/> while the stream is open.</summary>
    private async Task WatchStaleAsync(ScStaleDetector stale, CancellationToken ct)
    {
        var tick = TimeSpan.FromMilliseconds(Math.Clamp(StaleAfter.TotalMilliseconds / 5, 20, 1000));
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(tick, ct).ConfigureAwait(false);
            bool isStale;
            lock (_gate) isStale = stale.IsStale(DateTimeOffset.Now);
            UpdateStale(isStale);
        }
    }

    private void UpdateStale(bool isStale)
    {
        lock (_gate)
        {
            if (IsStale == isStale) return;
            IsStale = isStale;
            var snapshot = Snapshot = Snapshot with { IsStale = isStale };
            Enqueue(() => StaleChanged?.Invoke(isStale));
            Enqueue(() => SnapshotChanged?.Invoke(snapshot));
        }
        Drain();
    }

    /// <summary>Queues an event; call with <see cref="_gate"/> held, so the queue order is the order of the changes.</summary>
    private void Enqueue(Action raise) => _pending.Enqueue(raise);

    /// <summary>
    /// Raises the queued events in order, outside the lock. Only one thread drains at a time: a thread that finds
    /// another draining leaves its events to it, so handlers never run concurrently or out of order.
    /// </summary>
    private void Drain()
    {
        lock (_gate)
        {
            if (_draining) return;
            _draining = true;
        }
        try
        {
            while (true)
            {
                Action next;
                lock (_gate)
                {
                    if (_pending.Count == 0)
                    {
                        _draining = false;
                        return;
                    }
                    next = _pending.Dequeue();
                }
                next();
            }
        }
        catch
        {
            lock (_gate) _draining = false; // a throwing handler must not stop later events from being raised
            throw;
        }
    }

    /// <summary>The call metadata for <paramref name="passphrase"/>: <c>authorization: Bearer ...</c>, or none.</summary>
    internal static Metadata? AuthHeaders(ScTelemetryPassphrase? passphrase)
        => passphrase is null ? null : new Metadata { { "authorization", passphrase.AuthorizationHeader } };

    /// <summary>What to tell the player after RESOURCE_EXHAUSTED (shared with <see cref="ScGameActions"/>).</summary>
    internal const string LockedOutText = "Too many wrong passphrases; the game is refusing every client for a moment.";

    /// <summary>What to tell the player when the game has no passphrase yet (shared with <see cref="ScGameActions"/>).</summary>
    internal const string NoPassphraseText =
        "The game has no telemetry passphrase yet. Turn on Game Telemetry in Options > Comms, FOIP, VR & Head Tracking.";

    internal enum Refusal { Other, Unauthenticated, LockedOut, NoPassphraseInGame }

    /// <summary>
    /// Sorts a failed call. UNAVAILABLE counts as "no passphrase in game" only when the server itself
    /// answered (no transport exception); a refused connection is UNAVAILABLE too.
    /// </summary>
    internal static Refusal Classify(RpcException ex) => ex.StatusCode switch
    {
        StatusCode.Unauthenticated => Refusal.Unauthenticated,
        StatusCode.ResourceExhausted => Refusal.LockedOut,
        StatusCode.Unavailable when ex.Status.DebugException is null => Refusal.NoPassphraseInGame,
        _ => Refusal.Other,
    };

    /// <summary>
    /// What to announce for a failed call. A status that says client and game no longer speak the same protocol
    /// is announced as it is; any other means the game was not there to answer, which is an I/O failure.
    /// </summary>
    internal static Exception Unwrap(RpcException ex) => ex.StatusCode is StatusCode.Unimplemented or StatusCode.InvalidArgument or StatusCode.DataLoss
        ? ex
        : new IOException($"The game did not answer ({ex.StatusCode})", ex);

    private static TimeSpan Jitter(TimeSpan t) => t * (0.8 + Random.Shared.NextDouble() * 0.4);

    private void SetStatus(ScTelemetryStatus s)
    {
        lock (_gate)
        {
            if (Status == s) return;
            Status = s;
            Enqueue(() => StatusChanged?.Invoke(s));
        }
        Drain();
    }
}
