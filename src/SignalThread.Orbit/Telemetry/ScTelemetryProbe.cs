using System.Net.Sockets;
using Grpc.Core;
using Grpc.Net.Client;
using Sc.Game.Telemetry.V1;

namespace SignalThread.Orbit.Telemetry;

/// <summary>What answered on the telemetry port.</summary>
public enum ScProbeResult
{
    /// <summary>Nothing is listening (the game is not running, or telemetry is off).</summary>
    NotListening,
    /// <summary>Something answered, but it is not Star Citizen's telemetry service.</summary>
    NotStarCitizen,
    /// <summary>Star Citizen's GameTelemetryService accepted the stream.</summary>
    StarCitizen,
    /// <summary>
    /// Star Citizen's GameTelemetryService answered but refused the call: the passphrase is missing or
    /// wrong, or the game has none yet. The game is there; the client needs the passphrase.
    /// </summary>
    StarCitizenNeedsPassphrase,
}

/// <summary>
/// Checks whether Star Citizen's telemetry service is reachable, in three cheap steps:
/// <list type="number">
/// <item>TCP connect (most probes end here: nothing listening).</item>
/// <item>HTTP/2 handshake: send the h2c client preface and expect the server's SETTINGS frame, so a
/// listener that is not an HTTP/2 server can't be mistaken for the game.</item>
/// <item>One TelemetryStream call. The service has no reflection, so the call is the handshake: a server
/// that doesn't know the service answers Unimplemented at once; Star Citizen's sends a frame or, before
/// the player has spawned, holds the stream open until our deadline.</item>
/// </list>
/// </summary>
public static class ScTelemetryProbe
{
    /// <summary>Default host: the game binds to loopback only unless told otherwise.</summary>
    public const string DefaultHost = "127.0.0.1";
    /// <summary>Default port (<c>grpc.client.server.port</c>).</summary>
    public const int DefaultPort = 2942;

    private static readonly byte[] ClientPreface =
        [.. "PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n"u8, 0, 0, 0, /*SETTINGS*/ 4, 0, 0, 0, 0, 0];

    /// <summary>Probes <paramref name="host"/>:<paramref name="port"/>. Never throws (cancellation aside).</summary>
    public static async Task<ScProbeResult> ProbeAsync(string host = DefaultHost, int port = DefaultPort,
        TimeSpan? timeout = null, CancellationToken ct = default, ScTelemetryPassphrase? passphrase = null)
    {
        var budget = timeout ?? TimeSpan.FromSeconds(2);
        var h2 = await IsHttp2ServerAsync(host, port, budget, ct).ConfigureAwait(false);
        if (h2 is null) return ScProbeResult.NotListening;
        if (h2 == false) return ScProbeResult.NotStarCitizen;

        using var channel = CreateChannel(host, port);
        var client = new GameTelemetryService.GameTelemetryServiceClient(channel);
        try
        {
            using var call = client.TelemetryStream(new TelemetryStreamRequest(),
                headers: ScTelemetryClient.AuthHeaders(passphrase), deadline: DateTime.UtcNow + budget, cancellationToken: ct);
            // A frame, or an open stream until the deadline, both mean the game. A clean empty end is not it.
            return await call.ResponseStream.MoveNext(ct).ConfigureAwait(false)
                ? ScProbeResult.StarCitizen
                : ScProbeResult.NotStarCitizen;
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.DeadlineExceeded)
        {
            return ScProbeResult.StarCitizen; // took the call for this exact service and kept it open
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.Cancelled && ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(ct);
        }
        catch (RpcException ex) when (ScTelemetryClient.Classify(ex) is not ScTelemetryClient.Refusal.Other)
        {
            // 5.0+: the service exists and checks the passphrase. Another HTTP/2 server would answer 404 (Unimplemented).
            return ScProbeResult.StarCitizenNeedsPassphrase;
        }
        catch (RpcException)
        {
            return ScProbeResult.NotStarCitizen; // Unimplemented (404), Internal, Unavailable...
        }
        catch (HttpRequestException)
        {
            return ScProbeResult.NotStarCitizen;
        }
    }

    /// <summary>null: nothing listening; false: listening but not h2c; true: answered with a SETTINGS frame.</summary>
    private static async Task<bool?> IsHttp2ServerAsync(string host, int port, TimeSpan budget, CancellationToken ct)
    {
        using var tcp = new TcpClient();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(budget);
        try
        {
            await tcp.ConnectAsync(host, port, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
        catch (SocketException) { return null; }

        try
        {
            var stream = tcp.GetStream();
            await stream.WriteAsync(ClientPreface, cts.Token).ConfigureAwait(false);
            var header = new byte[9];
            var read = 0;
            while (read < header.Length)
            {
                var n = await stream.ReadAsync(header.AsMemory(read), cts.Token).ConfigureAwait(false);
                if (n == 0) return false;
                read += n;
            }
            // Frame header: 24-bit length, type, flags, stream id. The server's first frame must be SETTINGS (type 4) on stream 0.
            return header[3] == 4 && (header[5] & 0x7F) == 0 && header[6] == 0 && header[7] == 0 && header[8] == 0;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return false; }
        catch (IOException) { return false; }
        catch (SocketException) { return false; }
    }
    internal static GrpcChannel CreateChannel(string host, int port)
        => GrpcChannel.ForAddress(new UriBuilder("http", host, port).Uri, new GrpcChannelOptions
        {
            // Frames are small; keep a modest cap so a misbehaving peer can't make us buffer much.
            MaxReceiveMessageSize = 1 * 1024 * 1024,
            HttpHandler = new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(3), EnableMultipleHttp2Connections = false },
            DisposeHttpClient = true,
        });
}
