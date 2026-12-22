using CommunityToolkit.Mvvm.ComponentModel;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.ViewModels;

// Session and performance (#382): the Performance card, fed by GameFrame.debug, which the game only sends while
// Game Telemetry Debug Info is on (refreshed about once a second). Without it the card shows how to turn it on
// and keeps the shard from Game.log.
public sealed partial class StarCitizenViewModel
{
    /// <summary>Server FPS below which the card says the server is struggling.</summary>
    internal const float ServerStrugglingFps = 10;
    /// <summary>Server FPS below which the server reads as slow.</summary>
    internal const float ServerSlowFps = 20;
    /// <summary>How many frame-time samples (one a second) the sparkline keeps.</summary>
    internal const int FrameTimeSamples = 60;

    /// <summary>Shown instead of empty values while the game sends no debug statistics.</summary>
    internal const string DebugInfoHint =
        "Turn on Game Telemetry Debug Info in the game (Options > Comms, FOIP, VR & Head Tracking) to see FPS, ping, server FPS and the shard.";

    private readonly Queue<float> _frameTimes = new();
    private DateTimeOffset _lastFrameTimeAt = DateTimeOffset.MinValue;

    [ObservableProperty] private bool _hasDebugInfo;
    [ObservableProperty] private string _debugHint = "";
    [ObservableProperty] private string _sessionShard = None;
    [ObservableProperty] private string _ping = None;
    [ObservableProperty] private string _packetLoss = None;
    [ObservableProperty] private string _serverFps = None;
    /// <summary>"Server struggling" style hint, or "" while the server is fine.</summary>
    [ObservableProperty] private string _serverHint = "";
    [ObservableProperty] private string _clientFps = None;
    [ObservableProperty] private string _frameTime = None;
    /// <summary>Block-character sparkline of the last minute of frame times (taller = slower).</summary>
    [ObservableProperty] private string _frameTimeSparkline = "";
    [ObservableProperty] private string _gpuTime = None;
    [ObservableProperty] private bool _hasVram;
    [ObservableProperty] private string _vram = None;
    /// <summary>VRAM used / budget for the bar, clamped to 0..1.</summary>
    [ObservableProperty] private double _vramFraction;

    /// <summary>Overlay HUD: add a ping and server FPS row. Saved in the Star Citizen settings.</summary>
    public bool OverlayShowsNetwork
    {
        get => _settings().OverlayShowsNetwork;
        set
        {
            if (_settings().OverlayShowsNetwork == value) return;
            _settings().OverlayShowsNetwork = value;
            OnPropertyChanged();
            _saveSettings?.Invoke();
        }
    }

    /// <summary>Forgets the frame-time history (a new session or sample scenario).</summary>
    private void ResetPerformance()
    {
        _frameTimes.Clear();
        _lastFrameTimeAt = DateTimeOffset.MinValue;
    }

    private void ShowPerformance(ScTelemetrySnapshot? snap)
    {
        var d = snap?.Game?.Debug;
        HasDebugInfo = d is not null;
        // Only hint once the game is talking: before that the status line says what is missing.
        DebugHint = d is null && snap is { Frames: > 0 } ? DebugInfoHint : "";
        SessionShard = d?.ShardName is { Length: > 0 } name ? name : d?.ShardId is { Length: > 0 } id ? id : Shard;

        if (d is null)
        {
            Ping = PacketLoss = ServerFps = ClientFps = FrameTime = GpuTime = Vram = None;
            ServerHint = FrameTimeSparkline = "";
            HasVram = false;
            VramFraction = 0;
            ResetPerformance();
            return;
        }

        Ping = d.Network is { } n ? $"{n.PingMs.ToString("0", Inv)} ms" : "Not connected";
        PacketLoss = d.Network is { } l ? $"{l.PacketLossPercent.ToString("0.0", Inv)}%" : None;
        ServerFps = d.Server is { } s ? $"{s.Fps.ToString("0", Inv)} fps" + (s.HitchCount > 0 ? $" · {s.HitchCount.ToString("N0", Inv)} hitches" : "") : None;
        ServerHint = ServerHintFor(d.Server);
        ClientFps = $"{d.Fps.ToString("0", Inv)} fps";
        FrameTime = $"{d.FrameTimeMs.ToString("0.0", Inv)} ms (main {d.MainThreadMs.ToString("0.0", Inv)}, render {d.RenderThreadMs.ToString("0.0", Inv)})";
        GpuTime = d.GpuMs is { } gpu ? $"{gpu.ToString("0.0", Inv)} ms" : None;
        HasVram = d.Vram is { BudgetMb: > 0 };
        Vram = d.Vram is { } v ? $"{v.UsedMb.ToString("N0", Inv)} / {v.BudgetMb.ToString("N0", Inv)} MB" : None;
        VramFraction = Math.Clamp(d.Vram?.Fraction ?? 0, 0, 1);

        // The game refreshes the statistics once a second; Refresh runs four times as often.
        var at = snap!.ReceivedAt;
        if (at - _lastFrameTimeAt >= TimeSpan.FromSeconds(1) || at < _lastFrameTimeAt)
        {
            _lastFrameTimeAt = at;
            _frameTimes.Enqueue(d.FrameTimeMs);
            while (_frameTimes.Count > FrameTimeSamples) _frameTimes.Dequeue();
        }
        FrameTimeSparkline = Sparkline(_frameTimes);
    }

    /// <summary>"Server struggling" below <see cref="ServerStrugglingFps"/>, "Server slow" below <see cref="ServerSlowFps"/>, else "".</summary>
    internal static string ServerHintFor(ScServerPerformance? s) => s switch
    {
        null => "",
        { Fps: > 0 and < ServerStrugglingFps } => "Server struggling: expect rubber-banding and slow interactions",
        { Fps: > 0 and < ServerSlowFps } => "Server slow",
        _ => "",
    };

    /// <summary>Eight-level block sparkline scaled between the samples' min and max; "" without samples.</summary>
    internal static string Sparkline(IEnumerable<float> samples)
    {
        const string Blocks = "▁▂▃▄▅▆▇█";
        var values = samples.Where(float.IsFinite).ToList();
        if (values.Count == 0) return "";
        var min = values.Min();
        var span = values.Max() - min;
        return string.Concat(values.Select(v => Blocks[span <= 0 ? 0 : (int)Math.Round((v - min) / span * (Blocks.Length - 1))]));
    }
}
