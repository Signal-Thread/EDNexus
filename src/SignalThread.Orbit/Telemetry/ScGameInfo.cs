namespace SignalThread.Orbit.Telemetry;

/// <summary>
/// Identifies one frame the game built (<c>FrameHeader</c>, 5.0 and later). <see cref="Sequence"/> rises by 1 per
/// built frame and never resets while the game runs; a repeated value is the same frame sent again.
/// </summary>
/// <param name="Sequence">The frame's sequence number.</param>
/// <param name="GameTime">The server-synced game clock when the frame was built (UTC), or null when not sent.</param>
public sealed record ScFrameHeader(ulong Sequence, DateTimeOffset? GameTime);

/// <summary>The game session (<c>GameFrame</c>), present in every 5.0 frame.</summary>
/// <param name="State">Front end, loading or in game.</param>
/// <param name="MenuOpen">True while the pause menu is open.</param>
/// <param name="GameMode">The active game mode id, e.g. "SC_Default" or "EA_Duel"; null when unknown.</param>
public sealed record ScGameInfo(ScGameState State, bool MenuOpen, string? GameMode)
{
    /// <summary>Debug statistics; null unless the player turned on Game Telemetry Debug Info.</summary>
    public ScDebugInfo? Debug { get; init; }

    /// <summary>True on a loading screen or in the front end: values from the world are not meaningful.</summary>
    public bool IsLoadingOrMenu => State is ScGameState.Loading or ScGameState.FrontEnd;
}

/// <summary>Debug statistics from <c>GameDebugInfo</c>, refreshed about once a second.</summary>
/// <param name="Fps">Frames per second, from the averaged frame time.</param>
/// <param name="FrameTimeMs">Real frame time, ms, averaged over recent frames.</param>
/// <param name="MainThreadMs">Main thread time without the wait for the GPU, ms.</param>
/// <param name="RenderThreadMs">Render thread time, ms.</param>
/// <param name="GpuMs">GPU frame time, ms; null when the renderer reports none.</param>
/// <param name="Vram">Video memory use; null when the renderer reports none.</param>
/// <param name="Network">Client-to-server connection; null while not connected to a game server.</param>
/// <param name="Server">Game server frame statistics; null until the server has reported them.</param>
/// <param name="UniverseTime">In-game universe clock; null when not sent.</param>
/// <param name="ShardId">Id of the shard the client is on; null while it has none.</param>
/// <param name="ShardName">Display name of that shard; null while it has none.</param>
public sealed record ScDebugInfo(
    float Fps,
    float FrameTimeMs,
    float MainThreadMs,
    float RenderThreadMs,
    float? GpuMs,
    ScVideoMemory? Vram,
    ScNetworkStats? Network,
    ScServerPerformance? Server,
    DateTimeOffset? UniverseTime,
    string? ShardId,
    string? ShardName);

/// <summary>Video memory use of the game client, in MiB.</summary>
/// <param name="UsedMb">Dedicated video memory in use, including memory demoted to system memory.</param>
/// <param name="BudgetMb">The driver's video memory budget.</param>
public sealed record ScVideoMemory(uint UsedMb, uint BudgetMb)
{
    /// <summary>Used / budget, 0..1 (may exceed 1 when over budget); null when the budget is 0.</summary>
    public double? Fraction => BudgetMb > 0 ? (double)UsedMb / BudgetMb : null;
}

/// <summary>The connection from the game client to the game server.</summary>
/// <param name="PingMs">Round-trip time of the last ping, ms.</param>
/// <param name="PacketLossPercent">Lost sent packets over the recent window, percent.</param>
/// <param name="BitsPerSecondIn">Received data rate, bit/s.</param>
/// <param name="BitsPerSecondOut">Sent data rate, bit/s.</param>
public sealed record ScNetworkStats(float PingMs, float PacketLossPercent, uint BitsPerSecondIn, uint BitsPerSecondOut);

/// <summary>Game server frame statistics, as last reported by the server.</summary>
/// <param name="Fps">Mean server frames per second.</param>
/// <param name="MinFrameTimeMs">Shortest server frame time, ms.</param>
/// <param name="MaxFrameTimeMs">Longest server frame time, ms.</param>
/// <param name="HitchCount">Server frames that took longer than the maximum time step.</param>
public sealed record ScServerPerformance(float Fps, float MinFrameTimeMs, float MaxFrameTimeMs, uint HitchCount);
