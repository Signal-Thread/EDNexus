using System.Buffers.Binary;
using System.Net;
using Google.Protobuf;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Logging;
using Sc.Game.Telemetry.V1;

namespace SignalThread.Orbit.Telemetry.Tests;

/// <summary>One thing a <see cref="FakeTelemetryServer"/> does on an open stream, in script order.</summary>
internal abstract record FakeStep
{
    /// <summary>Sends a frame.</summary>
    public static FakeStep Send(TelemetryStreamResponse frame) => new SendStep(frame);
    /// <summary>Waits before the next step.</summary>
    public static FakeStep Pause(TimeSpan duration) => new PauseStep(duration);
    /// <summary>Ends the stream with a gRPC status (0 = OK: the game closed the stream cleanly).</summary>
    public static FakeStep End(int grpcStatus = 0, string? message = null) => new EndStep(grpcStatus, message);
    /// <summary>Keeps the stream open, sending nothing, until the client goes away or the passphrase is regenerated.</summary>
    public static FakeStep Hold { get; } = new HoldStep();
}

internal sealed record SendStep(TelemetryStreamResponse Frame) : FakeStep;
internal sealed record PauseStep(TimeSpan Duration) : FakeStep;
internal sealed record EndStep(int GrpcStatus, string? Message) : FakeStep;
internal sealed record HoldStep : FakeStep;

/// <summary>
/// A stand-in for the game: plaintext HTTP/2 on a random loopback port that answers
/// /sc.game.telemetry.v1.GameTelemetryService/TelemetryStream with hand-framed gRPC messages, played from a
/// script per connection. It enforces the passphrase like the 5.0 game: none in game → UNAVAILABLE, missing or
/// wrong → UNAUTHENTICATED, <see cref="LockedOut"/> → RESOURCE_EXHAUSTED, and <see cref="Regenerate"/> closes the
/// open streams with UNAUTHENTICATED. With <c>serveTelemetry: false</c> it is just some other HTTP/2 server
/// (404 → Unimplemented).
/// </summary>
internal sealed class FakeTelemetryServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly object _lock = new();
    private readonly Func<int, IReadOnlyList<FakeStep>> _script;
    private CancellationTokenSource _regenerated = new();
    private string? _passphrase;
    private int _connections;

    private FakeTelemetryServer(WebApplication app, Func<int, IReadOnlyList<FakeStep>> script, string? passphrase)
    {
        _app = app;
        _script = script;
        _passphrase = passphrase;
    }

    public int Port { get; private set; }

    /// <summary>The authorization header of the last TelemetryStream call ("" when none).</summary>
    public string? LastAuthorization { get; private set; }

    /// <summary>TelemetryStream calls that got past the passphrase check (each runs one script).</summary>
    public int Connections => Volatile.Read(ref _connections);

    /// <summary>TelemetryStream calls of any outcome.</summary>
    public int Calls { get; private set; }

    /// <summary>While true every call fails with RESOURCE_EXHAUSTED (the game's lockout after wrong passphrases).</summary>
    public bool LockedOut { get; set; }

    /// <summary>While true every call fails with UNAVAILABLE (Game Telemetry never turned on: no passphrase yet).</summary>
    public bool NoPassphraseInGame { get; set; }

    /// <summary>
    /// The player clicked Regenerate: the passphrase becomes <paramref name="newPassphrase"/> and every open stream
    /// closes with UNAUTHENTICATED.
    /// </summary>
    public void Regenerate(string newPassphrase)
    {
        CancellationTokenSource old;
        lock (_lock)
        {
            _passphrase = newPassphrase;
            old = _regenerated;
            _regenerated = new CancellationTokenSource();
        }
        old.Cancel();
    }

    /// <summary>Plays <paramref name="frames"/> on every connection, then ends the stream (or holds it open).</summary>
    public static Task<FakeTelemetryServer> StartAsync(IReadOnlyList<TelemetryStreamResponse> frames, bool serveTelemetry = true, bool holdOpen = false,
        string? passphrase = null, bool noPassphraseInGame = false)
    {
        var steps = frames.Select(FakeStep.Send).ToList();
        if (holdOpen) steps.Add(FakeStep.Hold);
        return StartAsync(_ => steps, serveTelemetry, passphrase, noPassphraseInGame);
    }

    /// <summary>
    /// Plays <paramref name="script"/>(n) on the n-th accepted connection (0-based). A script that runs out
    /// ends the stream with OK.
    /// </summary>
    public static async Task<FakeTelemetryServer> StartAsync(Func<int, IReadOnlyList<FakeStep>> script, bool serveTelemetry = true,
        string? passphrase = null, bool noPassphraseInGame = false)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, o => o.Protocols = HttpProtocols.Http2));
        var app = builder.Build();
        var server = new FakeTelemetryServer(app, script, passphrase) { NoPassphraseInGame = noPassphraseInGame };
        if (serveTelemetry)
        {
            app.MapPost("/sc.game.telemetry.v1.GameTelemetryService/TelemetryStream", server.HandleAsync);
            app.MapPost("/sc.game.telemetry.v1.GameTelemetryService/ListTriggerableActions", server.HandleListAsync);
            app.MapPost("/sc.game.telemetry.v1.GameTelemetryService/TriggerGameAction", server.HandleTriggerAsync);
        }
        await app.StartAsync();
        server.Port = new Uri(app.Urls.First()).Port;
        return server;
    }

    private async Task HandleAsync(HttpContext ctx)
    {
        ctx.Response.ContentType = "application/grpc";
        var auth = ctx.Request.Headers.Authorization.ToString();
        string? passphrase;
        CancellationToken regenerated;
        lock (_lock)
        {
            LastAuthorization = auth;
            Calls++;
            passphrase = _passphrase;
            regenerated = _regenerated.Token;
        }
        // Refusals are trailers-only responses, as the game sends them.
        if (NoPassphraseInGame) { TrailersOnly(ctx, 14, "no passphrase"); return; }
        if (LockedOut) { TrailersOnly(ctx, 8, "too many attempts"); return; }
        if (passphrase is not null && auth != "Bearer " + passphrase) { TrailersOnly(ctx, 16, "unauthenticated"); return; }

        var connection = Interlocked.Increment(ref _connections) - 1;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, regenerated);
        var ct = linked.Token;
        var status = 0;
        string? message = null;
        try
        {
            await ctx.Response.StartAsync(ct);
            foreach (var step in _script(connection))
            {
                if (step is EndStep end) { status = end.GrpcStatus; message = end.Message; break; }
                if (step is PauseStep pause) await Task.Delay(pause.Duration, ct);
                else if (step is HoldStep) await Task.Delay(Timeout.Infinite, ct);
                else if (step is SendStep send) await WriteAsync(ctx, send.Frame, ct);
            }
        }
        catch (OperationCanceledException) when (regenerated.IsCancellationRequested && !ctx.RequestAborted.IsCancellationRequested)
        {
            status = 16;
            message = "passphrase regenerated";
        }
        catch (OperationCanceledException) { return; } // the client went away
        ctx.Response.AppendTrailer("grpc-status", status.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (message is not null) ctx.Response.AppendTrailer("grpc-message", message);
    }

    /// <summary>What ListTriggerableActions returns.</summary>
    public List<TriggerableAction> Actions { get; } = new();

    /// <summary>TriggerGameAction's status per action name; actions not listed get <see cref="DefaultTriggerStatus"/>.</summary>
    public Dictionary<string, TriggerGameActionStatus> TriggerStatuses { get; } = new();

    /// <summary>TriggerGameAction's status for actions not in <see cref="TriggerStatuses"/>.</summary>
    public TriggerGameActionStatus DefaultTriggerStatus { get; set; } = TriggerGameActionStatus.Ok;

    /// <summary>The message TriggerGameAction returns with its status.</summary>
    public string TriggerMessage { get; set; } = "";

    /// <summary>
    /// When set, TriggerGameAction fails with this gRPC status after the passphrase check, as the game does with
    /// PERMISSION_DENIED (7) while Game Telemetry Actions is off.
    /// </summary>
    public int? TriggerFailure { get; set; }

    /// <summary>Every TriggerGameAction request that passed the passphrase check, in arrival order.</summary>
    public List<TriggerGameActionRequest> Triggers { get; } = new();

    /// <summary>ListTriggerableActions and TriggerGameAction calls of any outcome.</summary>
    public int UnaryCalls { get; private set; }

    private async Task HandleListAsync(HttpContext ctx)
    {
        if (await ReadUnaryAsync(ctx, ListTriggerableActionsRequest.Parser) is null) return;
        var response = new ListTriggerableActionsResponse();
        lock (_lock) response.Actions.AddRange(Actions);
        await WriteUnaryAsync(ctx, response);
    }

    private async Task HandleTriggerAsync(HttpContext ctx)
    {
        if (await ReadUnaryAsync(ctx, TriggerGameActionRequest.Parser) is not { } request) return;
        TriggerGameActionStatus status;
        lock (_lock)
        {
            if (TriggerFailure is { } failure) { TrailersOnly(ctx, failure, "trigger actions disabled"); return; }
            Triggers.Add(request);
            status = TriggerStatuses.TryGetValue(request.ActionName, out var s) ? s : DefaultTriggerStatus;
        }
        await WriteUnaryAsync(ctx, new TriggerGameActionResponse { Status = status, Message = TriggerMessage });
    }

    /// <summary>Reads one framed request and applies the passphrase rules; null when refused (already answered).</summary>
    private async Task<T?> ReadUnaryAsync<T>(HttpContext ctx, MessageParser<T> parser) where T : class, IMessage<T>
    {
        ctx.Response.ContentType = "application/grpc";
        var auth = ctx.Request.Headers.Authorization.ToString();
        string? passphrase;
        lock (_lock)
        {
            LastAuthorization = auth;
            UnaryCalls++;
            passphrase = _passphrase;
        }
        using var body = new MemoryStream();
        await ctx.Request.Body.CopyToAsync(body, ctx.RequestAborted);
        if (NoPassphraseInGame) { TrailersOnly(ctx, 14, "no passphrase"); return null; }
        if (LockedOut) { TrailersOnly(ctx, 8, "too many attempts"); return null; }
        if (passphrase is not null && auth != "Bearer " + passphrase) { TrailersOnly(ctx, 16, "unauthenticated"); return null; }
        var bytes = body.ToArray();
        return parser.ParseFrom(bytes.AsSpan(5).ToArray());
    }

    private static async Task WriteUnaryAsync(HttpContext ctx, IMessage response)
    {
        var payload = response.ToByteArray();
        var header = new byte[5];
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(1), (uint)payload.Length);
        await ctx.Response.Body.WriteAsync(header);
        await ctx.Response.Body.WriteAsync(payload);
        ctx.Response.AppendTrailer("grpc-status", "0");
    }

    private static void TrailersOnly(HttpContext ctx, int status, string message)
    {
        ctx.Response.Headers["grpc-status"] = status.ToString(System.Globalization.CultureInfo.InvariantCulture);
        ctx.Response.Headers["grpc-message"] = message;
    }

    private static async Task WriteAsync(HttpContext ctx, TelemetryStreamResponse frame, CancellationToken ct)
    {
        var payload = frame.ToByteArray();
        var header = new byte[5];
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(1), (uint)payload.Length);
        await ctx.Response.Body.WriteAsync(header, ct);
        await ctx.Response.Body.WriteAsync(payload, ct);
        await ctx.Response.Body.FlushAsync(ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
