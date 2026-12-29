using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using SignalThread.Internal;

namespace SignalThread.Elite.Eddn;

/// <summary>
/// The result of a single upload attempt, surfaced to the optional observer for logging.
/// <paramref name="Message"/> identifies which queued message the result belongs to (dropped messages
/// report too, so observers that pair results with payloads stay in step);
/// <paramref name="RetryAfter"/> is the relay's <c>Retry-After</c> hint, when it sent one.
/// </summary>
/// <param name="Success">Whether the relay accepted the message.</param>
/// <param name="Status">The HTTP status, or null when there was no answer or the message was dropped unsent.</param>
/// <param name="SchemaRef">The message's schema.</param>
/// <param name="Error">Why it failed or was dropped; null on success.</param>
/// <param name="Message">The message this result belongs to.</param>
/// <param name="RetryAfter">The relay's <c>Retry-After</c> hint, when it sent one.</param>
public sealed record EddnUploadResult(bool Success, HttpStatusCode? Status, string SchemaRef, string? Error,
    EddnMessage? Message = null, TimeSpan? RetryAfter = null)
{
    /// <summary>
    /// The application called it off, through <see cref="EddnUploader.CancelPending"/> or
    /// <see cref="EddnUploader.MaySend"/>. It says nothing about the relay, and is never retried.
    /// </summary>
    public bool Cancelled { get; init; }

    /// <summary>The request was already under way when it was called off, so the relay may have the message.</summary>
    public bool OutcomeUnknown { get; init; }
}

/// <summary>
/// Uploads <see cref="EddnMessage"/> envelopes to the EDDN relay off the caller's thread. Messages
/// are sent one at a time in submission order from a bounded queue (<see cref="EddnClientOptions.MaxQueueLength"/>,
/// oldest dropped first) so a slow or unreachable relay neither blocks the journal pump nor piles up
/// unbounded, hours-stale uploads. Follows the EDDN retry rules: a 400/426 is a permanent reject
/// (dropped, never retried); other failures get one retry after <see cref="EddnClientOptions.RetryDelay"/>
/// (or the relay's <c>Retry-After</c> on 429/503, bounded) before being dropped. A message waiting for
/// its retry is set aside, so it never holds up the messages queued behind it. Disposal cancels any
/// in-flight send or retry wait, so it never races the shared <see cref="HttpClient"/>.
/// Backlog messages (<see cref="EnqueueBacklog"/>) are sent only when nothing live is waiting, one per
/// <see cref="EddnClientOptions.BacklogInterval"/>, and are exempt from the live queue's cap and age limit.
/// When the user withdraws permission to upload, set <see cref="MaySend"/> to refuse and call
/// <see cref="CancelPending"/>: no request starts after that.
/// </summary>
public sealed class EddnUploader : IAsyncDisposable
{
    private readonly record struct Item(EddnMessage Message, byte[] Body, DateTimeOffset Queued, bool Backlog = false);

    private readonly EddnClientOptions _options;
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly object _gate = new();
    private readonly Queue<Item> _queue = new();
    private readonly Queue<Item> _backlog = new();
    private DateTimeOffset _nextBacklogAt;

    // Messages whose first attempt failed transiently, each with the time its single retry is due.
    private readonly List<(Item Item, DateTimeOffset Due)> _retries = new();

    // Completed to wake a worker that is waiting for a retry to fall due when a new message arrives.
    private TaskCompletionSource? _wake;
    private readonly CancellationTokenSource _cts = new();
    private Task _worker = Task.CompletedTask;
    private bool _running;
    private bool _disposed;

    // Replaced by each CancelPending. A message taken from a queue keeps the one of that moment, so it is
    // known to have been called off even if sending is allowed again by the time that is looked at.
    private CancellationTokenSource _called = new();

    /// <summary>
    /// Asked right before every request, retries and backlog included, on the sending thread. When it
    /// returns false (or throws) the message is dropped and reported as <see cref="EddnUploadResult.Cancelled"/>.
    /// Null allows everything. It must be quick, and must not wait for the thread that uses this uploader.
    /// </summary>
    public Func<EddnMessage, bool>? MaySend { get; set; }

    /// <summary>The clock for retries, pacing and age limits (tests).</summary>
    internal TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Raised after every attempt (success or failure) and for dropped messages. Never throws back into the pump.</summary>
    public event Action<EddnUploadResult>? Completed;

    /// <summary>Creates the uploader. Sending starts with the first message queued.</summary>
    /// <param name="options">The sending application's identity and the queue and retry limits.</param>
    /// <param name="http">Your own <see cref="HttpClient"/>, which stays yours to dispose; null to let this one create and own it.</param>
    public EddnUploader(EddnClientOptions options, HttpClient? http = null)
    {
        _options = options;
        _ownsHttp = http is null;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
    }

    /// <summary>Queues a message for upload. Returns immediately; the send happens in the background.</summary>
    public void Enqueue(EddnMessage message)
    {
        var item = new Item(message, message.ToUtf8Bytes(), Time.GetUtcNow());
        Item? dropped = null;
        lock (_gate)
        {
            if (_disposed) return;
            if (_queue.Count + LiveRetries() >= Math.Max(1, _options.MaxQueueLength))
                dropped = DropOldest();
            _queue.Enqueue(item);
            StartOrWake();
        }

        if (dropped is { } d)
            Raise(new EddnUploadResult(false, null, d.Message.SchemaRef, "dropped: upload queue full", d.Message));
    }

    /// <summary>
    /// Queues an old message (catching up on events logged while the app was closed). It goes out only
    /// when no live message is waiting, paced by <see cref="EddnClientOptions.BacklogInterval"/>, and is
    /// never dropped for age or for the live queue being full. Its result is raised like any other.
    /// Returns false once the uploader is disposed.
    /// </summary>
    public bool EnqueueBacklog(EddnMessage message)
    {
        var item = new Item(message, message.ToUtf8Bytes(), Time.GetUtcNow(), Backlog: true);
        lock (_gate)
        {
            if (_disposed) return false;
            _backlog.Enqueue(item);
            StartOrWake();
            return true;
        }
    }

    /// <summary>
    /// Drops everything not sent yet (queued, waiting for a retry, backlog) and cancels a request under
    /// way. Each message is still reported through <see cref="Completed"/>, as
    /// <see cref="EddnUploadResult.Cancelled"/>. Messages queued after this call are sent as usual.
    /// </summary>
    public void CancelPending()
    {
        List<Item> dropped;
        CancellationTokenSource called;
        lock (_gate)
        {
            dropped = [.. _retries.Select(r => r.Item), .. _queue, .. _backlog];
            ClearHeld();
            called = _called;
            _called = new CancellationTokenSource();
            _wake?.TrySetResult();   // it may be waiting for a retry that is gone
        }

        // Marked cancelled before this returns; what follows from it runs on the thread pool, not here.
        _ = called.CancelAsync();
        foreach (var item in dropped) Raise(CalledOff(item));
    }

    private static EddnUploadResult CalledOff(Item item, bool underWay = false)
        => new(false, null, item.Message.SchemaRef, underWay ? "cancelled while being sent" : "dropped: sending was called off", item.Message)
        {
            Cancelled = true,
            OutcomeUnknown = underWay,
        };

    /// <summary>Caller holds <see cref="_gate"/>.</summary>
    private void StartOrWake()
    {
        if (!_running)
        {
            _running = true;
            _worker = Task.Run(WorkerAsync);
        }
        else
        {
            _wake?.TrySetResult();
        }
    }

    /// <summary>Retries of live messages; backlog retries don't count against the live cap. Caller holds <see cref="_gate"/>.</summary>
    private int LiveRetries()
    {
        var n = 0;
        foreach (var r in _retries) if (!r.Item.Backlog) n++;
        return n;
    }

    /// <summary>Removes the oldest held message, queued or awaiting a retry. Caller holds <see cref="_gate"/>.</summary>
    private Item DropOldest()
    {
        var oldestRetry = -1;
        for (var i = 0; i < _retries.Count; i++)
            if (!_retries[i].Item.Backlog
                && (oldestRetry < 0 || _retries[i].Item.Queued < _retries[oldestRetry].Item.Queued)) oldestRetry = i;

        if (oldestRetry >= 0 && (_queue.Count == 0 || _retries[oldestRetry].Item.Queued <= _queue.Peek().Queued))
        {
            var item = _retries[oldestRetry].Item;
            _retries.RemoveAt(oldestRetry);
            return item;
        }
        return _queue.Dequeue();
    }

    /// <summary>Awaits the currently-queued uploads, retries included (used on shutdown and in tests).</summary>
    public Task FlushAsync()
    {
        lock (_gate) return _worker;
    }

    private async Task WorkerAsync()
    {
        var ct = _cts.Token;

        // Whether this worker has already told Enqueue it is idle. See the empty-queue branch below.
        var idle = false;
        try
        {
            while (true)
            {
                Item item;
                bool isRetry;
                CancellationTokenSource called;
                Task? wait = null;
                lock (_gate)
                {
                    called = _called;
                    var now = Time.GetUtcNow();
                    if (ct.IsCancellationRequested || (_queue.Count == 0 && _retries.Count == 0 && _backlog.Count == 0))
                    {
                        // "Nothing left" and "I am idle" have to be ONE decision under this lock. When
                        // the idle flag was cleared later, in the finally block's own lock, an Enqueue in
                        // between saw a worker still running and started none, and this worker then
                        // returned without the new message: it sat unsent until the next upload, and was
                        // lost altogether if the app closed first.
                        _running = false;
                        idle = true;
                        if (ct.IsCancellationRequested) ClearHeld();
                        return;
                    }

                    // A retry that has fallen due goes first; otherwise new messages are not held up by
                    // one still waiting out its retry delay. The backlog only gets what is left, paced.
                    var due = NextRetry();
                    if (due >= 0 && _retries[due].Due <= now)
                    {
                        item = _retries[due].Item;
                        _retries.RemoveAt(due);
                        isRetry = true;
                    }
                    else if (_queue.Count > 0)
                    {
                        item = _queue.Dequeue();
                        isRetry = false;
                    }
                    else if (_backlog.Count > 0 && _nextBacklogAt <= now)
                    {
                        item = _backlog.Dequeue();
                        isRetry = false;
                        _nextBacklogAt = now + _options.BacklogInterval;
                    }
                    else
                    {
                        // Nothing ready yet: sleep until the next retry or backlog slot, or a new message arrives.
                        var wakeAt = DateTimeOffset.MaxValue;
                        if (due >= 0) wakeAt = _retries[due].Due;
                        if (_backlog.Count > 0 && _nextBacklogAt < wakeAt) wakeAt = _nextBacklogAt;
                        _wake = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        wait = Task.WhenAny(_wake.Task, Task.Delay(wakeAt - now, Time, ct));
                        item = default;
                        isRetry = false;
                    }
                }

                if (wait is not null)
                {
                    await wait.ConfigureAwait(false);
                    lock (_gate) _wake = null;
                    ct.ThrowIfCancellationRequested();
                    continue;
                }

                if (!item.Backlog && Time.GetUtcNow() - item.Queued > _options.MaxMessageAge)
                {
                    Raise(new EddnUploadResult(false, null, item.Message.SchemaRef, "dropped: message too old to upload", item.Message));
                    continue;
                }

                var result = await TrySendAsync(item, called.Token, ct).ConfigureAwait(false);
                if (!isRetry && IsRetryable(result))
                {
                    lock (_gate)
                    {
                        if (called == _called)
                        {
                            _retries.Add((item, Time.GetUtcNow() + RetryDelayFor(result)));
                            continue;   // reported once, after its retry
                        }
                    }
                    result = CalledOff(item, underWay: result.Status is null);   // while it was being sent: no retry
                }
                Raise(result);
            }
        }
        catch (OperationCanceledException)
        {
            // Disposal: abandon whatever is left.
        }
        finally
        {
            // Only for an exit that did not go through the empty-queue branch (cancellation mid-send, or
            // an unexpected fault). After a normal exit the flag already belongs to whichever worker an
            // Enqueue has since started: clearing it here would let a second worker run at the same time.
            if (!idle)
            {
                lock (_gate)
                {
                    _running = false;
                    if (ct.IsCancellationRequested) ClearHeld();
                }
            }
        }
    }

    private void Raise(EddnUploadResult result)
    {
        try { Completed?.Invoke(result); } catch (Exception ex) { LibraryFaults.Report("EDDN: upload result handler", ex); /* observer must never break the pump */ }
    }

    /// <summary>Index of the retry due soonest, or -1 when none is waiting. Caller holds <see cref="_gate"/>.</summary>
    private int NextRetry()
    {
        var next = -1;
        for (var i = 0; i < _retries.Count; i++)
            if (next < 0 || _retries[i].Due < _retries[next].Due) next = i;
        return next;
    }

    private void ClearHeld()
    {
        _queue.Clear();
        _retries.Clear();
        _backlog.Clear();
    }

    /// <summary>Success, or a 400/426 permanent reject that EDDN forbids retrying, is final; anything else gets one retry.</summary>
    private static bool IsRetryable(EddnUploadResult result)
        => !result.Success && !result.Cancelled && result.Status is not (HttpStatusCode.BadRequest or HttpStatusCode.UpgradeRequired);

    /// <summary>The configured retry delay (EDDN asks for at least a minute), or the relay's longer, bounded <c>Retry-After</c>.</summary>
    private TimeSpan RetryDelayFor(EddnUploadResult first)
    {
        var delay = _options.RetryDelay;
        if (first.RetryAfter is { } hint && hint > delay)
            delay = hint > _options.MaxRetryAfter ? _options.MaxRetryAfter : hint;
        return delay;
    }

    /// <summary>Whether the application still lets this message go out.</summary>
    private bool IsAllowed(EddnMessage message)
    {
        try { return MaySend?.Invoke(message) ?? true; }
        catch (Exception ex)
        {
            LibraryFaults.Report("EDDN: may it be sent", ex);
            return false;
        }
    }

    private async Task<EddnUploadResult> TrySendAsync(Item item, CancellationToken called, CancellationToken ct)
    {
        var schemaRef = item.Message.SchemaRef;
        var underWay = false;
        try
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(called, ct);
            using var content = BuildContent(item.Body);
            using var request = new HttpRequestMessage(HttpMethod.Post, _options.UploadEndpoint)
            {
                Version = HttpVersion.Version11,
                Content = content,
            };
            // Nothing waits between these checks and the request; a CancelPending from here on cancels it.
            ct.ThrowIfCancellationRequested();
            if (!IsAllowed(item.Message) || called.IsCancellationRequested) return CalledOff(item);
            underWay = true;
            using var response = await _http.SendAsync(request, stop.Token).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
                return new EddnUploadResult(true, response.StatusCode, schemaRef, null, item.Message);

            TimeSpan? retryAfter = null;
            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
                retryAfter = ReadRetryAfter(response.Headers.RetryAfter);
            var answer = await response.Content.ReadAsStringAsync(stop.Token).ConfigureAwait(false);
            // Without the answer: a schema error quotes the journal value it refused, and a fault may leave the PC.
            // Whoever listens to Completed gets it.
            LibraryFaults.ReportStatus($"EDDN: upload ({schemaRef})", response.StatusCode);
            return new EddnUploadResult(false, response.StatusCode, schemaRef, answer, item.Message, retryAfter);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw; // disposal, not a timeout
        }
        catch (OperationCanceledException) when (called.IsCancellationRequested)
        {
            return CalledOff(item, underWay);
        }
        catch (Exception ex)
        {
            LibraryFaults.Report("EDDN: upload", ex);
            return new EddnUploadResult(false, null, schemaRef, ex.Message, item.Message);
        }
    }

    private static TimeSpan? ReadRetryAfter(RetryConditionHeaderValue? header)
    {
        if (header?.Delta is { } delta && delta >= TimeSpan.Zero) return delta;
        if (header?.Date is { } date)
        {
            var wait = date - DateTimeOffset.UtcNow;
            return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        }
        return null;
    }

    private HttpContent BuildContent(byte[] body)
    {
        if (!_options.UseGzip)
        {
            var raw = new ByteArrayContent(body);
            raw.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            return raw;
        }

        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            gz.Write(body, 0, body.Length);
        var content = new ByteArrayContent(ms.ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        content.Headers.ContentEncoding.Add("gzip");
        return content;
    }

    /// <summary>
    /// Lets already-queued messages drain for <see cref="EddnClientOptions.DisposeGrace"/>, then cancels
    /// any in-flight send / retry wait and waits for the worker to stop before releasing the HTTP client.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        Task worker;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            worker = _worker;

            // Unsent backlog is not worth delaying shutdown for: the catch-up mark has not moved past it,
            // so the next start sends it. Only backlog retries already set aside stay for the grace period.
            _backlog.Clear();
            _wake?.TrySetResult();
        }

        try { await Task.WhenAny(worker, Task.Delay(_options.DisposeGrace)).ConfigureAwait(false); }
        catch (Exception ex) { LibraryFaults.Report("EDDN: stop", ex); /* best effort */ }

        try { _cts.Cancel(); } catch { }
        try { await worker.ConfigureAwait(false); }
        catch (Exception ex) { LibraryFaults.Report("EDDN: stop", ex); /* best effort */ }

        _cts.Dispose();
        if (_ownsHttp) _http.Dispose();
    }
}
