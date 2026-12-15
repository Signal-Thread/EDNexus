using Grpc.Core;
using StarCitizen.Telemetry.Wire;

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
}

/// <summary>
/// Follows Star Citizen's telemetry stream and reconnects when it drops (game restart, server hop).
/// Read-only: only TelemetryStream is called. Callbacks run on a thread-pool thread.
/// </summary>
public sealed class ScTelemetryClient
{
    private readonly string _host;
    private readonly int _port;

    /// <summary>Creates a client for <paramref name="host"/>:<paramref name="port"/>; nothing connects until <see cref="RunAsync"/>.</summary>
    public ScTelemetryClient(string host = ScTelemetryProbe.DefaultHost, int port = ScTelemetryProbe.DefaultPort)
    {
        _host = host;
        _port = port;
    }

    /// <summary>Current connection state.</summary>
    public ScTelemetryStatus Status { get; private set; } = ScTelemetryStatus.Stopped;

    /// <summary>The last merged snapshot (Empty until the first frame).</summary>
    public ScTelemetrySnapshot Snapshot { get; private set; } = ScTelemetrySnapshot.Empty;

    /// <summary>Raised for every frame with the merged snapshot.</summary>
    public event Action<ScTelemetrySnapshot>? SnapshotChanged;

    /// <summary>Raised when <see cref="Status"/> changes.</summary>
    public event Action<ScTelemetryStatus>? StatusChanged;

    /// <summary>Streams until cancelled, reconnecting with back-off (1 s doubling to 15 s).</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        var delay = TimeSpan.FromSeconds(1);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                SetStatus(ScTelemetryStatus.Connecting);
                try
                {
                    await StreamOnceAsync(ct).ConfigureAwait(false);
                    delay = TimeSpan.FromSeconds(1); // a clean end: the game closed the stream
                }
                catch (RpcException) when (!ct.IsCancellationRequested) { }
                catch (RpcException ex) when (ex.StatusCode == StatusCode.Cancelled) { break; }
                catch (HttpRequestException) when (!ct.IsCancellationRequested) { }
                catch (IOException) when (!ct.IsCancellationRequested) { }

                SetStatus(ScTelemetryStatus.Connecting);
                await Task.Delay(delay, ct).ConfigureAwait(false);
                delay = TimeSpan.FromSeconds(Math.Min(15, delay.TotalSeconds * 2));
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
        using var call = client.TelemetryStream(new TelemetryStreamRequest(), cancellationToken: ct);
        var state = new ScTelemetryState();
        var reader = call.ResponseStream;
        var first = true;
        // Headers can lag until the first frame; treat the open call as connected once headers or a frame arrive.
        _ = call.ResponseHeadersAsync.ContinueWith(t => { if (t.IsCompletedSuccessfully) SetStatus(ScTelemetryStatus.Connected); },
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        while (await reader.MoveNext(ct).ConfigureAwait(false))
        {
            if (first) { SetStatus(ScTelemetryStatus.Connected); first = false; }
            Snapshot = state.Apply(reader.Current, DateTimeOffset.Now);
            SnapshotChanged?.Invoke(Snapshot);
        }
    }

    private void SetStatus(ScTelemetryStatus s)
    {
        if (Status == s) return;
        Status = s;
        StatusChanged?.Invoke(s);
    }
}
