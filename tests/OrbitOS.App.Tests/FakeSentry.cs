using System.IO.Compression;
using System.Net;
using System.Net.Sockets;

namespace OrbitOS.App.Tests;

/// <summary>Accepts what the Sentry SDK sends, on this machine only, so a test can read exactly what would leave it.</summary>
internal sealed class FakeSentry : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly List<string> _bodies = new();
    private readonly Task _loop;

    public FakeSentry()
    {
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            Port = ((IPEndPoint)probe.LocalEndpoint).Port;
        }
        _listener.Prefixes.Add($"http://localhost:{Port}/");
        _listener.Start();
        _loop = Task.Run(AcceptAsync);
    }

    private int Port { get; }

    /// <summary>What every request is answered with.</summary>
    public HttpStatusCode Answer { get; init; } = HttpStatusCode.OK;

    public string Dsn => $"http://key@localhost:{Port}/1";

    /// <summary>Stops listening and returns every envelope received, as text.</summary>
    public async Task<IReadOnlyList<string>> StopAsync()
    {
        _listener.Stop();
        await _loop;
        return _bodies;
    }

    private async Task AcceptAsync()
    {
        while (true)
        {
            HttpListenerContext context;
            try { context = await _listener.GetContextAsync(); }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException) { return; }

            var body = context.Request.InputStream;
            if (context.Request.Headers["Content-Encoding"] == "gzip") body = new GZipStream(body, CompressionMode.Decompress);
            using (var reader = new StreamReader(body)) _bodies.Add(await reader.ReadToEndAsync());
            context.Response.StatusCode = (int)Answer;
            context.Response.Close();
        }
    }

    public void Dispose() => _listener.Close();
}
