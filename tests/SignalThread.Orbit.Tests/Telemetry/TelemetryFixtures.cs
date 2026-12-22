using Google.Protobuf;
using Sc.Game.Telemetry.V1;

namespace SignalThread.Orbit.Telemetry.Tests;

/// <summary>
/// Frame fixtures in <c>Fixtures/*.jsonl</c>: one <see cref="TelemetryStreamResponse"/> per line in proto3 JSON,
/// the format <c>--sc --sc-telemetry --dump</c> writes, so a real capture can be dropped in next to them.
/// The committed ones are synthetic (built to the official schema, not recorded from the game):
/// on_foot, flight, quantum, mining, combat. Frames are 50 ms apart, as the game sends them by default.
/// </summary>
internal static class TelemetryFixtures
{
    /// <summary>The fixture names.</summary>
    public static readonly string[] Names = ["on_foot", "flight", "quantum", "mining", "combat"];

    private static readonly JsonParser Parser = new(JsonParser.Settings.Default);

    /// <summary>Every frame of a fixture, in order.</summary>
    public static IReadOnlyList<TelemetryStreamResponse> Load(string name)
        => File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".jsonl"))
            .Where(l => l.Length > 0)
            .Select(Parser.Parse<TelemetryStreamResponse>)
            .ToArray();

    /// <summary>Replays a fixture through a fresh <see cref="ScTelemetryState"/> and returns the snapshot after each frame.</summary>
    public static IReadOnlyList<ScTelemetrySnapshot> Replay(string name)
    {
        var state = new ScTelemetryState();
        var t = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        return Load(name).Select((f, i) => state.Apply(f, t.AddMilliseconds(50 * i))).ToArray();
    }

    /// <summary>A minimal 5.0 frame: header with <paramref name="sequence"/>, in game.</summary>
    public static TelemetryStreamResponse Frame(ulong sequence) => new()
    {
        Header = new FrameHeader { Sequence = sequence, GameTimeUnixMs = 1_797_600_000_000 + (long)sequence * 50 },
        Game = new GameFrame { State = GameState.InGame },
        Actor = new ActorFrame { State = new ActorState { Locomotion = ActorLocomotionState.OnFoot, UecBalance = 1000 + (long)sequence } },
    };
}
