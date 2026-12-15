using System.Buffers.Binary;
using System.Net;
using Google.Protobuf;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Logging;
using StarCitizen.Telemetry.Wire;

namespace StarCitizen.Telemetry.Tests;

/// <summary>
/// A stand-in for the game: plaintext HTTP/2 on a random loopback port that answers
/// /sc.game.telemetry.v1.GameTelemetryService/TelemetryStream with hand-framed gRPC messages.
/// With <c>serveTelemetry: false</c> it is just some other HTTP/2 server (404 → Unimplemented).
/// </summary>
internal sealed class FakeTelemetryServer : IAsyncDisposable
{
    private readonly WebApplication _app;

    private FakeTelemetryServer(WebApplication app, int port) { _app = app; Port = port; }

    public int Port { get; }

    public static async Task<FakeTelemetryServer> StartAsync(IReadOnlyList<TelemetryStreamResponse> frames, bool serveTelemetry = true, bool holdOpen = false)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, o => o.Protocols = HttpProtocols.Http2));
        var app = builder.Build();
        if (serveTelemetry)
        {
            app.MapPost("/sc.game.telemetry.v1.GameTelemetryService/TelemetryStream", async (HttpContext ctx) =>
            {
                ctx.Response.ContentType = "application/grpc";
                ctx.Response.AppendTrailer("grpc-status", "0");
                if (frames.Count == 0 && holdOpen)
                {
                    // Like the game before the player spawns: accept, send nothing, wait.
                    try { await Task.Delay(Timeout.Infinite, ctx.RequestAborted); } catch (OperationCanceledException) { }
                    return;
                }
                await ctx.Response.StartAsync();
                foreach (var f in frames)
                {
                    var payload = f.ToByteArray();
                    var header = new byte[5];
                    BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(1), (uint)payload.Length);
                    await ctx.Response.Body.WriteAsync(header);
                    await ctx.Response.Body.WriteAsync(payload);
                    await ctx.Response.Body.FlushAsync();
                }
                if (holdOpen)
                    try { await Task.Delay(Timeout.Infinite, ctx.RequestAborted); } catch (OperationCanceledException) { }
            });
        }
        await app.StartAsync();
        var address = app.Urls.First();
        return new FakeTelemetryServer(app, new Uri(address).Port);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
