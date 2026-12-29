using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Nexus.Core.Telemetry;
using SignalThread.Elite.Journal;
using EDNexus.Core.Settings;
using SignalThread.Elite.Eddn;

namespace EDNexus.Core.Reporting;

/// <summary>
/// Connects the journal event bus to the reusable <see cref="SignalThread.Elite.Eddn"/> client. It warms
/// the EDDN context from every event (including historical replay) so location augmentation is ready,
/// but only uploads <b>live</b> events, and only while the EDDN reporter is enabled in settings.
/// Contiguous runs of <c>FSSSignalDiscovered</c> events are coalesced into one message, as the
/// <c>fsssignaldiscovered</c> schema asks. When a <see cref="IReportingLog"/> is supplied, every upload
/// attempt is recorded for validation. With an <see cref="EddnCatchUp"/>, <see cref="StartBackfill"/> also
/// sends what the game logged while EDNexus was closed, however long ago, from the journal files.
/// </summary>
/// <remarks>
/// Nothing captured before EDDN is switched off, or developer mode is switched on, is sent afterwards, not
/// even once that is undone: what is buffered, queued, waiting for a retry or being caught up on is dropped
/// and a request under way is cancelled. For the catch-up mark the two differ. Switching EDDN off means "do
/// not share this", so the mark moves past everything dropped. Developer mode says nothing about sharing
/// what really happened, so a catch-up it interrupts continues at the next start.
/// </remarks>
public sealed class EddnBridge : IAsyncDisposable
{
    private static readonly TimeSpan DefaultFssBatchWindow = TimeSpan.FromSeconds(5);

    private readonly AppSettings _settings;
    private readonly ReportingConsent _consent;
    private readonly ReportingChoice _watched;
    private ReportingConsent.Verdict _verdict;   // as last acted on, under _gate
    private readonly EddnState _state = new();
    private readonly EddnJournalTransformer _transformer;
    private readonly EddnUploader _uploader;
    private readonly IReportingLog? _log;
    private readonly TimeSpan _fssBatchWindow;
    private readonly EddnCatchUp? _catchUp;

    // Most backfill messages handed to the uploader and not yet finished, so a months-long catch-up
    // never holds more than this in memory.
    private const int MaxBackfillInFlight = 200;
    private readonly int _maxBackfillInFlight;

    // How much of a refusal is worth logging: enough for the rule that was broken.
    private const int MaxLoggedAnswer = 500;

    // Serialises bus callbacks with the batch-flush timer; protects _state and the pending signal run.
    private readonly object _gate = new();
    private readonly List<JsonElement> _pendingSignals = new();
    private Timer? _flushTimer;
    private bool _disposed;

    // What each queued upload was captured under, and its (redacted) payload, keyed by the message so an
    // upload result (which carries its message) can be paired back with what was sent even when the uploader
    // drops messages out of order. The payload is null unless a log is attached and payload logging is on.
    private readonly ConcurrentDictionary<EddnMessage, (ReportingConsent.Verdict Consent, string? Payload)> _outbound = new();

    // The newest replayed (historical) event: where the journal stood at startup, and so where a
    // backfill stops, the live watcher taking over from there.
    private DateTimeOffset? _replayedUpTo;

    // Backfill bookkeeping, under _backfillGate. Each message sent gets a sequence number; the mark only
    // moves over the unbroken run of finished ones, so a close part-way resumes from the first unsent.
    private readonly object _backfillGate = new();
    private readonly SortedDictionary<long, (DateTimeOffset At, bool Done)> _backfillPending = new();
    private readonly Dictionary<EddnMessage, long> _backfillSeq = new(ReferenceEqualityComparer.Instance);
    private long _backfillNext;
    private bool _backfillReadDone;
    private bool _backfillStalled;
    private DateTimeOffset _backfillUpTo;
    private CancellationTokenSource? _backfillCts;
    private SemaphoreSlim? _backfillSlots;
    private Task _backfillTask = Task.CompletedTask;

    public EddnBridge(JournalEventBus bus, AppSettings settings, EddnUploader uploader,
        EddnJournalTransformer transformer, Func<bool>? isSuppressed = null, IReportingLog? log = null,
        EddnCatchUp? catchUp = null)
        : this(bus, settings, uploader, transformer, DefaultFssBatchWindow, isSuppressed, log, catchUp) { }

    /// <summary>Test-only constructor allowing the FSS signal batch window and the catch-up's capacity to be reduced.</summary>
    internal EddnBridge(JournalEventBus bus, AppSettings settings, EddnUploader uploader,
        EddnJournalTransformer transformer, TimeSpan fssBatchWindow, Func<bool>? isSuppressed = null, IReportingLog? log = null,
        EddnCatchUp? catchUp = null, int maxBackfillInFlight = MaxBackfillInFlight)
    {
        _maxBackfillInFlight = maxBackfillInFlight;
        _settings = settings;
        _uploader = uploader;
        _transformer = transformer;
        _fssBatchWindow = fssBatchWindow;
        _consent = new ReportingConsent(() => (settings.Reporting.Eddn.Choice, settings.Reporting.Eddn.Enabled), isSuppressed);
        _verdict = _consent.Look();
        _log = log;
        _catchUp = catchUp;

        _uploader.Completed += OnUploadCompleted;
        _uploader.MaySend = MaySend;
        _watched = settings.Reporting.Eddn.Choice;
        _watched.Changed += OnConsentChanged;
        bus.SubscribeAny(OnEvent);
    }

    /// <summary>
    /// Looks at the setting and the suppression now, and stops what they no longer cover: queued uploads, a
    /// request under way and the catch-up. Call it when one may have changed; without the call each upload
    /// is still checked right before its request.
    /// </summary>
    public void OnConsentChanged()
    {
        lock (_gate) Sync();
    }

    /// <summary>What holds now, after dropping what it no longer covers. Caller holds <see cref="_gate"/>.</summary>
    private ReportingConsent.Verdict Sync()
    {
        var now = _consent.Look();
        if (now == _verdict) return now;

        var choiceChanged = now.Choices != _verdict.Choices;
        _verdict = now;
        _flushTimer?.Dispose();
        _flushTimer = null;
        _pendingSignals.Clear();
        StopBackfill(forgo: choiceChanged);
        _uploader.CancelPending();
        return now;
    }

    /// <summary>The uploader's last question before each request. On its thread, and without <see cref="_gate"/>.</summary>
    private bool MaySend(EddnMessage message)
        => _outbound.TryGetValue(message, out var sent) && sent.Consent.Allowed && sent.Consent == _consent.Look();

    private void OnEvent(JournalEntry e)
    {
        lock (_gate)
        {
            if (_disposed) return;

            // While developer mode is fabricating events onto the bus, stay completely out of the way:
            // don't upload and don't even warm the rolling context, so synthetic data can't leak to EDDN
            // or corrupt the location fix used to augment real events later.
            var consent = Sync();
            if (consent.Suppressed) return;

            // A login may bring another commander or game version: signals still held go out as the previous one's.
            if (EddnState.IsLogin(e.Event)) FlushSignals();

            // Warm the rolling context from all events — even historical — so a live event that arrives
            // before the next FSDJump/LoadGame can still be augmented and identified.
            _state.Observe(e.Raw);

            var isSignal = e.Event == "FSSSignalDiscovered";

            // Any other event ends a run of signals. Flush after Observe so a just-arrived Location /
            // FSDJump / CarrierJump supplies the location (Odyssey writes the signals before it).
            if (!isSignal) FlushSignals();

            // Replayed history is never uploaded here: what the previous run missed is sent by the backfill.
            if (e.IsHistorical)
            {
                if (e.Timestamp != default && (_replayedUpTo is not { } r || e.Timestamp > r)) _replayedUpTo = e.Timestamp;
                return;
            }

            // A live event is handled whether or not EDDN is on, so switching it on later never sends this.
            _catchUp?.AdvanceLive(e.Timestamp);
            if (!consent.Allowed) return;    // opt-in, read live so toggles take effect

            if (isSignal)
            {
                _pendingSignals.Add(e.Raw);
                _flushTimer ??= new Timer(_ => { lock (_gate) FlushSignals(); }, null, _fssBatchWindow, Timeout.InfiniteTimeSpan);
                return;
            }

            var message = _transformer.Transform(e.Raw, _state);
            if (message is not null) Send(message);
        }
    }

    /// <summary>Sends the buffered <c>FSSSignalDiscovered</c> run as one message. Caller holds <see cref="_gate"/>.</summary>
    private void FlushSignals()
    {
        _flushTimer?.Dispose();
        _flushTimer = null;
        Sync();   // drops the run if it may no longer be sent
        if (_pendingSignals.Count == 0) return;

        var run = _pendingSignals.ToArray();
        _pendingSignals.Clear();
        var message = _transformer.TransformFssSignals(run, _state);
        if (message is not null) Send(message);
    }

    private void Send(EddnMessage message)
    {
        Capture(message);
        _uploader.Enqueue(message);
    }

    /// <summary>
    /// Notes what the message is sent under, and its payload (redacted), before it goes to the uploader, so
    /// both are there when it is about to go out and when it completes. Caller holds <see cref="_gate"/>.
    /// </summary>
    private void Capture(EddnMessage message)
        => _outbound[message] = (_verdict, _log is not null && _settings.Reporting.LogPayloads ? RedactPayload(message) : null);

    /// <summary>
    /// Sends, in the background, what the game logged after the catch-up mark and before this start's
    /// replay ended: events written while EDNexus was closed, however long ago. Call once, after the
    /// journal replay and before live watching starts. Does nothing on a first run (no mark yet: the
    /// mark is stamped instead), and with EDDN off it moves the mark past those events unsent.
    /// </summary>
    public void StartBackfill(string journalDir)
    {
        if (_catchUp?.StartMark is not { } mark) return;
        DateTimeOffset upTo;
        lock (_gate)
        {
            if (_disposed) return;
            upTo = _replayedUpTo is { } r && r > mark ? r : mark;

            // Developer mode is off at every launch, so this is a corner case: leave the mark where it is.
            var consent = Sync();
            if (consent.Suppressed) return;

            if (upTo <= mark || !consent.Allowed)
            {
                _catchUp.EndBackfill(upTo);
                return;
            }

            _catchUp.BeginBackfill();
            lock (_backfillGate)
            {
                _backfillUpTo = upTo;
                _backfillCts = new CancellationTokenSource();
                _backfillSlots = new SemaphoreSlim(_maxBackfillInFlight);
            }
            var ct = _backfillCts.Token;
            _backfillTask = Task.Run(() => RunBackfillAsync(journalDir, mark, upTo, ct));
        }
    }

    /// <summary>
    /// Ends a running catch-up because sending was stopped. <paramref name="forgo"/> moves the mark past all
    /// of it, for good; otherwise the mark stays at what was finished. Caller holds <see cref="_gate"/>.
    /// </summary>
    private void StopBackfill(bool forgo)
    {
        lock (_backfillGate)
        {
            if (_backfillCts is null || (_backfillStalled && !forgo)) return;
            _backfillStalled = true;
            try { _backfillCts.Cancel(); } catch (ObjectDisposedException) { }
            if (!forgo) return;   // the results of what was handed over still count

            _backfillSeq.Clear();
            _backfillPending.Clear();
            _backfillReadDone = false;
            _backfillCts = null;
            _catchUp?.EndBackfill(_backfillUpTo);
        }
    }

    /// <summary>Finishes when the backfill has read everything and handed it to the uploader (tests).</summary>
    internal Task BackfillReadTask => _backfillTask;

    private async Task RunBackfillAsync(string journalDir, DateTimeOffset after, DateTimeOffset upTo, CancellationToken ct)
    {
        var completed = false;
        try
        {
            foreach (var item in EddnBackfill.Read(journalDir, after, upTo, _transformer, ct))
            {
                await _backfillSlots!.WaitAsync(ct).ConfigureAwait(false);

                // Under the lock a withdrawal takes too: it either comes first and is seen here, or finds
                // this message in the uploader and drops it.
                lock (_gate)
                {
                    Sync();
                    lock (_backfillGate)
                    {
                        if (_backfillStalled) return;
                        var seq = _backfillNext++;
                        _backfillPending[seq] = (item.Timestamp, false);
                        _backfillSeq[item.Message] = seq;
                    }
                    Capture(item.Message);
                    if (!_uploader.EnqueueBacklog(item.Message)) return;   // shutting down
                }
            }
            completed = true;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Failures.Report("EDDN: catch-up", ex); /* a journal we can't read: stop here, the mark stays put */ }
        finally
        {
            lock (_backfillGate)
            {
                _backfillReadDone = completed;
                AdvanceBackfill();
            }
        }
    }

    /// <summary>Moves the mark over the finished prefix and ends the backfill when all is sent. Caller holds <see cref="_backfillGate"/>.</summary>
    private void AdvanceBackfill()
    {
        while (_backfillPending.Count > 0)
        {
            var first = _backfillPending.First();
            if (!first.Value.Done) break;
            _catchUp?.BackfillProgress(first.Value.At);
            _backfillPending.Remove(first.Key);
        }

        if (_backfillReadDone && _backfillPending.Count == 0 && !_backfillStalled)
        {
            _backfillReadDone = false;
            _catchUp?.EndBackfill(_backfillUpTo);
        }
    }

    private void OnBackfillCompleted(EddnUploadResult result)
    {
        lock (_backfillGate)
        {
            if (result.Message is null || !_backfillSeq.Remove(result.Message, out var seq)) return;
            _backfillSlots?.Release();

            // Delivered, or refused for good (EDDN forbids resending a 400/426): either way it is done.
            // Anything else (relay down, still failing after its retry) stops the catch-up here, so the
            // next start sends it again rather than the mark moving past it. One called off while it was
            // being sent may have arrived, so it is not sent again either.
            var final = result.Success || result.OutcomeUnknown || result.Status is HttpStatusCode.BadRequest or HttpStatusCode.UpgradeRequired;
            if (final)
            {
                _backfillPending[seq] = (_backfillPending[seq].At, true);
            }
            else if (!_backfillStalled)
            {
                _backfillStalled = true;
                try { _backfillCts?.Cancel(); } catch { }
            }
            AdvanceBackfill();
        }
    }

    private void OnUploadCompleted(EddnUploadResult result)
    {
        // The uploader was refused before anyone told this class why: catch up on that first.
        if (result.Cancelled) OnConsentChanged();
        OnBackfillCompleted(result);
        if (result.Status is HttpStatusCode.BadRequest or HttpStatusCode.UpgradeRequired)
        {
            // Which rule of the schema the message broke. It quotes the journal, so it is for the local log only:
            // Environmental is never sent to crash reporting. The library reports the refusal itself, without the text.
            var answer = result.Error ?? "";
            Failures.Report("EDDN: why it was refused", new HttpRequestException(
                $"{result.SchemaRef}: {(answer.Length > MaxLoggedAnswer ? answer[..MaxLoggedAnswer] : answer)}", null, result.Status),
                FailureKind.Environmental);
        }
        string? payload = null;
        if (result.Message is not null && _outbound.TryRemove(result.Message, out var sent)) payload = sent.Payload;
        if (_log is null) return;

        var status = result.Status is { } code ? $"{(int)code} {code}" : result.Cancelled ? "dropped" : "no response";
        _log.Record(new ReportingUpload(
            DateTimeOffset.UtcNow, ReportingTarget.Eddn, result.SchemaRef, result.Success, status,
            Error: result.Success ? null : result.Error,
            Payload: payload));
    }

    /// <summary>
    /// The EDDN envelope's <c>header.uploaderID</c> is the raw commander name (the relay obfuscates it
    /// on receipt, but the bytes we send do not). Strip it before writing the payload to a local log
    /// so a commander's name never lands on disk. Returns null if the envelope can't be reparsed.
    /// </summary>
    private static string? RedactPayload(EddnMessage message)
    {
        try
        {
            var node = JsonNode.Parse(message.ToString());
            if (node?["header"] is JsonObject header && header.ContainsKey("uploaderID"))
                header["uploaderID"] = "[redacted]";
            return node?.ToJsonString();
        }
        catch (Exception ex)
        {
            Failures.Report("EDDN: log an upload", ex);
            return null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_disposed) return;
            FlushSignals();      // don't lose a trailing run of signals at shutdown
            _disposed = true;
        }
        lock (_backfillGate)
        {
            try { _backfillCts?.Cancel(); } catch { }
        }
        try { await _backfillTask.ConfigureAwait(false); } catch (Exception ex) { Failures.Report("EDDN: catch-up", ex); }

        await _uploader.DisposeAsync().ConfigureAwait(false);
        _watched.Changed -= OnConsentChanged;   // the settings outlive this
        _catchUp?.Flush();   // after the uploader, so the last finished uploads count
    }
}
