using Sc.Game.Telemetry.V1;

namespace SignalThread.Orbit.Telemetry.Tests;

/// <summary>Connection health: stale detection and reconnects, against the scripted fake game.</summary>
public class StaleDetectorTests
{
    private static readonly DateTimeOffset T = new(2026, 12, 19, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Stale_when_the_sequence_stops_rising()
    {
        var d = new ScStaleDetector(TimeSpan.FromSeconds(5));
        Assert.False(d.IsStale(T.AddHours(1))); // nothing seen yet
        d.Observe(10, T);
        d.Observe(11, T.AddSeconds(1));
        Assert.False(d.IsStale(T.AddSeconds(5)));
        d.Observe(11, T.AddSeconds(4)); // the same frame again is not progress
        Assert.True(d.IsStale(T.AddSeconds(6)));
        d.Observe(12, T.AddSeconds(7));
        Assert.False(d.IsStale(T.AddSeconds(8)));
        d.Observe(1, T.AddSeconds(30)); // the game restarted
        Assert.False(d.IsStale(T.AddSeconds(31)));
        d.Reset();
        Assert.False(d.IsStale(T.AddHours(2)));
    }

    [Fact]
    public void Frames_without_a_header_count_as_progress()
    {
        var d = new ScStaleDetector(TimeSpan.FromSeconds(5));
        d.Observe(null, T);
        d.Observe(null, T.AddSeconds(4));
        Assert.False(d.IsStale(T.AddSeconds(8)));
        Assert.True(d.IsStale(T.AddSeconds(9)));
    }
}

public class ClientHealthTests
{
    private static IReadOnlyList<FakeStep> Frames(ulong from, int count, TimeSpan gap)
        => Enumerable.Range(0, count).SelectMany(i => new[] { FakeStep.Send(TelemetryFixtures.Frame(from + (ulong)i)), FakeStep.Pause(gap) }).ToArray();

    [Fact]
    public async Task Goes_stale_when_the_game_repeats_a_frame_and_recovers()
    {
        var gap = TimeSpan.FromMilliseconds(20);
        var script = Frames(1, 3, gap)
            .Concat(Enumerable.Range(0, 30).SelectMany(_ => new[] { FakeStep.Send(TelemetryFixtures.Frame(3)), FakeStep.Pause(gap) })) // ~600 ms of repeats
            .Concat(Frames(4, 3, gap))
            .Append(FakeStep.Hold)
            .ToArray();
        await using var server = await FakeTelemetryServer.StartAsync(_ => script);
        var client = new ScTelemetryClient("127.0.0.1", server.Port) { StaleAfter = TimeSpan.FromMilliseconds(250) };
        var changes = new List<bool>();
        var staleSnapshot = new TaskCompletionSource<ScTelemetrySnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var recovered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.StaleChanged += s => { lock (changes) changes.Add(s); if (!s) recovered.TrySetResult(); };
        client.SnapshotChanged += s => { if (s.IsStale) staleSnapshot.TrySetResult(s); };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var run = client.RunAsync(cts.Token);
        var stale = await staleSnapshot.Task.WaitAsync(cts.Token);
        Assert.Equal(3ul, stale.Header!.Sequence);
        await recovered.Task.WaitAsync(cts.Token);
        Assert.False(client.IsStale);
        cts.Cancel();
        await run;
        lock (changes) Assert.Equal([true, false], changes.Take(2));
    }

    [Fact]
    public async Task Events_are_raised_one_at_a_time_in_order()
    {
        var gap = TimeSpan.FromMilliseconds(5);
        var script = Frames(1, 20, gap)
            .Concat(Enumerable.Range(0, 60).SelectMany(_ => new[] { FakeStep.Send(TelemetryFixtures.Frame(20)), FakeStep.Pause(gap) }))
            .Concat(Frames(21, 40, gap))
            .Append(FakeStep.Hold)
            .ToArray();
        await using var server = await FakeTelemetryServer.StartAsync(_ => script);
        var client = new ScTelemetryClient("127.0.0.1", server.Port) { StaleAfter = TimeSpan.FromMilliseconds(100) };
        var inside = 0;
        var overlapped = false;
        var lastStale = false;
        var mismatches = 0;
        var lastSequence = 0ul;
        var outOfOrder = 0;
        var repeats = 0;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Enter() { if (Interlocked.Increment(ref inside) > 1) overlapped = true; Thread.Sleep(1); }
        void Leave() => Interlocked.Decrement(ref inside);
        client.StaleChanged += s => { Enter(); lastStale = s; Leave(); };
        client.SnapshotChanged += s =>
        {
            Enter();
            if (s.IsStale != lastStale) mismatches++;
            var seq = s.Header?.Sequence ?? 0;
            if (seq < lastSequence) outOfOrder++;
            if (seq == lastSequence && !s.IsStale && seq == 20) repeats++;
            lastSequence = seq;
            if (seq == 60) done.TrySetResult();
            Leave();
        };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var run = client.RunAsync(cts.Token);
        await done.Task.WaitAsync(cts.Token);
        cts.Cancel();
        await run;
        Assert.False(overlapped);
        Assert.Equal(0, mismatches);
        Assert.Equal(0, outOfOrder);
        Assert.True(repeats <= 1, $"{repeats} repeated frames were published as new snapshots");
    }

    [Fact]
    public async Task Goes_stale_when_frames_stop_and_clears_on_disconnect()
    {
        await using var server = await FakeTelemetryServer.StartAsync(_ => [.. Frames(1, 2, TimeSpan.FromMilliseconds(20)), FakeStep.Pause(TimeSpan.FromMilliseconds(600)), FakeStep.End()]);
        var client = new ScTelemetryClient("127.0.0.1", server.Port) { StaleAfter = TimeSpan.FromMilliseconds(200) };
        var stale = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.StaleChanged += s => { if (s) stale.TrySetResult(); else if (stale.Task.IsCompleted) cleared.TrySetResult(); };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var run = client.RunAsync(cts.Token);
        await stale.Task.WaitAsync(cts.Token);
        Assert.True(client.Snapshot.IsStale);
        await cleared.Task.WaitAsync(cts.Token); // the stream ended
        Assert.False(client.Snapshot.IsStale);
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task Reconnects_after_the_game_closes_the_stream()
    {
        await using var server = await FakeTelemetryServer.StartAsync(n => n == 0
            ? [FakeStep.Send(TelemetryFixtures.Frame(1)), FakeStep.Send(TelemetryFixtures.Frame(2)), FakeStep.End()]
            : [FakeStep.Send(TelemetryFixtures.Frame(500)), FakeStep.Hold]);
        var client = new ScTelemetryClient("127.0.0.1", server.Port);
        var second = new TaskCompletionSource<ScTelemetrySnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.SnapshotChanged += s => { if (s.Header?.Sequence == 500) second.TrySetResult(s); };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var run = client.RunAsync(cts.Token);
        var snap = await second.Task.WaitAsync(cts.Token);
        Assert.Equal(1, snap.Frames); // a fresh merge per connection
        Assert.Equal(2, server.Connections);
        Assert.Equal(ScTelemetryStatus.Connected, client.Status);
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task Regenerated_passphrase_closes_the_stream_and_the_new_one_reconnects()
    {
        await using var server = await FakeTelemetryServer.StartAsync(n => [FakeStep.Send(TelemetryFixtures.Frame((ulong)(n * 100 + 1))), FakeStep.Hold], passphrase: "old words");
        var current = "old words";
        var client = new ScTelemetryClient("127.0.0.1", server.Port, () => ScTelemetryPassphrase.Parse(current));
        var firstFrame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var back = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.SnapshotChanged += s => { if (s.Header?.Sequence == 1) firstFrame.TrySetResult(); if (s.Header?.Sequence == 101) back.TrySetResult(); };
        client.StatusChanged += s => { if (s == ScTelemetryStatus.Unauthenticated) refused.TrySetResult(); };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var run = client.RunAsync(cts.Token);
        await firstFrame.Task.WaitAsync(cts.Token);
        server.Regenerate("new words");
        await refused.Task.WaitAsync(cts.Token);
        Assert.Equal(ScTelemetryPassphrase.Hint, client.LastError);
        current = "new words";
        await back.Task.WaitAsync(cts.Token);
        Assert.Equal("Bearer new words", server.LastAuthorization);
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task Lockout_is_reported_and_retried()
    {
        await using var server = await FakeTelemetryServer.StartAsync(_ => [FakeStep.Send(TelemetryFixtures.Frame(1)), FakeStep.Hold], passphrase: "words");
        server.LockedOut = true;
        var client = new ScTelemetryClient("127.0.0.1", server.Port, () => ScTelemetryPassphrase.Parse("words"));
        var locked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.StatusChanged += s =>
        {
            if (s == ScTelemetryStatus.Unauthenticated) locked.TrySetResult();
            if (s == ScTelemetryStatus.Connected) connected.TrySetResult();
        };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var run = client.RunAsync(cts.Token);
        await locked.Task.WaitAsync(cts.Token);
        Assert.Contains("Too many", client.LastError);
        server.LockedOut = false;
        await connected.Task.WaitAsync(cts.Token);
        cts.Cancel();
        await run;
    }
}
