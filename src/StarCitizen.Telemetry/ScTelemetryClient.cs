using Grpc.Core;
using Sc.Game.Telemetry.V1;

namespace StarCitizen.Telemetry;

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
/// Read-only: only TelemetryStream is called. Callbacks run on a thread-pool thread.
/// </summary>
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

    private readonly string _host;
    private readonly int _port;
    private readonly Func<ScTelemetryPassphrase?> _passphrase;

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

    /// <summary>Raised for every frame with the merged snapshot.</summary>
    public event Action<ScTelemetrySnapshot>? SnapshotChanged;

    /// <summary>Raised when <see cref="Status"/> changes.</summary>
    public event Action<ScTelemetryStatus>? StatusChanged;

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
                            LastError = "Too many wrong passphrases; the game is refusing every client for a moment.";
                            SetStatus(ScTelemetryStatus.Unauthenticated);
                            wait = AuthRetry;
                            break;
                        case Refusal.NoPassphraseInGame:
                            LastError = "The game has no telemetry passphrase yet. Turn on Game Telemetry in Options > Comms, FOIP, VR & Head Tracking.";
                            SetStatus(ScTelemetryStatus.NoPassphraseInGame);
                            wait = AuthRetry;
                            break;
                        default:
                            LastError = null;
                            SetStatus(ScTelemetryStatus.Connecting);
                            break;
                    }
                }
                catch (HttpRequestException) when (!ct.IsCancellationRequested) { SetStatus(ScTelemetryStatus.Connecting); }
                catch (IOException) when (!ct.IsCancellationRequested) { SetStatus(ScTelemetryStatus.Connecting); }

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
        var reader = call.ResponseStream;
        var first = true;
        // Headers can lag until the first frame; treat the open call as connected once headers or a frame arrive.
        _ = call.ResponseHeadersAsync.ContinueWith(t => { if (t.IsCompletedSuccessfully) SetStatus(ScTelemetryStatus.Connected); },
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        while (await reader.MoveNext(ct).ConfigureAwait(false))
        {
            if (first) { LastError = null; SetStatus(ScTelemetryStatus.Connected); first = false; }
            Snapshot = state.Apply(reader.Current, DateTimeOffset.Now);
            SnapshotChanged?.Invoke(Snapshot);
        }
    }

    /// <summary>The call metadata for <paramref name="passphrase"/>: <c>authorization: Bearer ...</c>, or none.</summary>
    internal static Metadata? AuthHeaders(ScTelemetryPassphrase? passphrase)
        => passphrase is null ? null : new Metadata { { "authorization", passphrase.AuthorizationHeader } };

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

    private static TimeSpan Jitter(TimeSpan t) => t * (0.8 + Random.Shared.NextDouble() * 0.4);

    private void SetStatus(ScTelemetryStatus s)
    {
        if (Status == s) return;
        Status = s;
        StatusChanged?.Invoke(s);
    }
}
