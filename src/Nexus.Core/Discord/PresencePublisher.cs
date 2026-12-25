using Nexus.Core.Telemetry;

namespace Nexus.Core.Discord;

/// <summary>
/// Publishes a Discord Rich Presence computed by the app from its own game's picture. The app supplies a
/// payload source and calls <see cref="Refresh"/> whenever that picture may have changed (a periodic tick is
/// fine: an unchanged payload is never re-sent). Owns the connection: <see cref="SetEnabled"/> connects with a
/// fresh client or takes the presence down and closes the connection.
/// </summary>
/// <remarks>
/// Discord asks integrations not to push more than one presence update in a short window. Rather than drop
/// updates inside that window, changes are coalesced: the latest payload is remembered and, while the throttle
/// is closed, one delayed send is scheduled for when it reopens, so the presence always catches up to the newest
/// state without exceeding the rate limit. A user-initiated change (privacy toggled) is sent at once with
/// <c>Refresh(immediate: true)</c>, so hidden details stop being shown straight away. Never throws.
/// </remarks>
public sealed class PresencePublisher : IDisposable
{
    /// <summary>Discord's own guidance: don't push presence updates more than once every 15 seconds.</summary>
    public static readonly TimeSpan DefaultMinInterval = TimeSpan.FromSeconds(15);

    private readonly Func<DiscordPresencePayload?> _source;
    private readonly Func<IDiscordRpcClient> _clientFactory;
    private readonly TimeSpan _minInterval;
    private readonly TimeProvider _time;
    private readonly object _gate = new();

    private IDiscordRpcClient? _client;
    private PresenceThrottle? _throttle;
    private DiscordPresencePayload? _lastSent;
    private CancellationTokenSource? _pending;
    private Task _pendingSend = Task.CompletedTask;
    private bool _disposed;

    /// <param name="source">
    /// Builds the presence to show, or null for none (the presence is then cleared). Called on the thread that
    /// calls <see cref="Refresh"/> or <see cref="SetEnabled"/>, under this publisher's lock, never from the
    /// delayed send. An exception keeps the last presence.
    /// </param>
    /// <param name="clientFactory">
    /// Creates a fresh Discord transport each time the presence is enabled. May throw; a failure falls back to
    /// <see cref="NoOpDiscordRpcClient.Instance"/>.
    /// </param>
    /// <param name="minInterval">The throttle window; <see cref="DefaultMinInterval"/> when null.</param>
    /// <param name="time">Drives the throttle clock and the delayed send; the system clock when null.</param>
    public PresencePublisher(Func<DiscordPresencePayload?> source, Func<IDiscordRpcClient> clientFactory,
        TimeSpan? minInterval = null, TimeProvider? time = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _clientFactory = clientFactory ?? throw new ArgumentNullException(nameof(clientFactory));
        _minInterval = minInterval ?? DefaultMinInterval;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>True while enabled: a client is connected (or trying to connect).</summary>
    public bool IsEnabled
    {
        get { lock (_gate) return _client is not null; }
    }

    /// <summary>
    /// Connect (and push the current presence at once) or disconnect (clearing the presence first).
    /// Idempotent.
    /// </summary>
    public void SetEnabled(bool enabled)
    {
        IDiscordRpcClient? retired = null;
        lock (_gate)
        {
            if (_disposed) return;
            if (enabled && _client is null)
            {
                IDiscordRpcClient client;
                try { client = _clientFactory(); }
                catch (Exception ex) { Failures.Report("Discord: create client", ex); client = NoOpDiscordRpcClient.Instance; }
                try { client.TryInitialize(); } catch { /* the client must not throw; be safe anyway */ }
                _client = client;
                _throttle = new PresenceThrottle(_minInterval, _time.GetUtcNow);
                _lastSent = null;
                PublishLocked(immediate: false);
            }
            else if (!enabled && _client is not null)
            {
                retired = _client;
                _client = null;
                _throttle = null;
                _lastSent = null;
                _pending?.Cancel();
            }
        }
        Retire(retired);
    }

    /// <summary>
    /// Recompute the presence and send it if it changed: throttled, or at once when <paramref name="immediate"/>
    /// (a user-initiated change, such as hiding the location). A no-op while disabled.
    /// </summary>
    public void Refresh(bool immediate = false)
    {
        lock (_gate)
        {
            if (_disposed || _client is null) return;
            PublishLocked(immediate);
        }
    }

    /// <summary>Caller holds <see cref="_gate"/> and has checked that a client exists.</summary>
    private void PublishLocked(bool immediate)
    {
        var client = _client!;
        DiscordPresencePayload? payload;
        try { payload = _source(); }
        catch (Exception ex) { Failures.Report("Discord: build presence", ex); return; }   // a failing source keeps the last presence rather than breaking the publisher

        if (payload is null)
        {
            if (_lastSent is null) return;
            _pending?.Cancel();
            _lastSent = null;
            try { client.Clear(); } catch { /* never throw */ }
            return;
        }

        if (_lastSent is not null && payload.Equals(_lastSent)) return;
        _lastSent = payload;

        if (immediate)
        {
            // Supersede a trailing send that would otherwise re-push an older payload later.
            _pending?.Cancel();
            _throttle!.MarkSent();
            Send(client, payload);
        }
        else if (_throttle!.TryAcquire())
        {
            Send(client, payload);
        }
        else
        {
            ScheduleLocked(_throttle.TimeUntilNextSend());
        }
    }

    /// <summary>Caller holds <see cref="_gate"/>.</summary>
    private void ScheduleLocked(TimeSpan delay)
    {
        _pending?.Cancel();
        var cts = new CancellationTokenSource();
        _pending = cts;
        _pendingSend = Task.Run(async () =>
        {
            try { await Task.Delay(delay, _time, cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }

            lock (_gate)
            {
                if (_disposed || cts.IsCancellationRequested || _client is not { } client) return;
                if (_lastSent is { } latest && _throttle!.TryAcquire()) Send(client, latest);
            }
        });
    }

    /// <summary>Test hook: the delayed send scheduled last, which finishes once it has sent or stood down.</summary>
    internal Task PendingSend
    {
        get { lock (_gate) return _pendingSend; }
    }

    private static void Send(IDiscordRpcClient client, DiscordPresencePayload payload)
    {
        try { client.SetPresence(payload); } catch { /* never throw */ }
    }

    private static void Retire(IDiscordRpcClient? client)
    {
        if (client is null) return;
        try { client.Clear(); } catch (Exception ex) { Failures.Report("Discord: clear", ex); }
        try { client.Dispose(); } catch (Exception ex) { Failures.Report("Discord: disconnect", ex); }
    }

    /// <summary>Clears the presence and closes the connection. Idempotent.</summary>
    public void Dispose()
    {
        IDiscordRpcClient? retired;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _pending?.Cancel();
            retired = _client;
            _client = null;
        }
        Retire(retired);
    }
}
