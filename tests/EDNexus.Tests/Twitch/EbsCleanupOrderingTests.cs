using EDNexus.Core.Settings;
using EDNexus.Core.State;
using EDNexus.Core.Twitch;
using Xunit;

namespace EDNexus.Tests.Twitch;

/// <summary>
/// The background retry of a queued clear against publishes for the same card, over a fake EBS that applies a
/// request when it is answered, so a held clear lands late as it would on a slow network.
/// </summary>
public sealed class EbsCleanupOrderingTests : IDisposable
{
    private const string Endpoint = "https://ebs.example.com/api/update-state";
    private const string Token = "ebs-token";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly string _root = Directory.CreateTempSubdirectory("ednexus-cleanup-order-").FullName;
    private readonly FakeEbs _ebs = new();
    private readonly SettingsStore _store;
    private readonly EbsCleanupQueue _queue;
    private string? _token = Token;

    public EbsCleanupOrderingTests()
    {
        _store = new SettingsStore(Path.Combine(_root, "settings.json"));
        _queue = NewQueue();
    }

    public void Dispose()
    {
        _queue.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    /// <summary>A queue over what is on disk: the first one, or the one a restarted app would have.</summary>
    private EbsCleanupQueue NewQueue() => new(_store.Load(), _store, _ebs, new FakeEbsAuthApiClient());

    private TwitchStreamCardService NewService() => new(
        new CommanderState { StarSystem = "Nervi" }, StreamCardSources.Empty, _ebs, static () => Endpoint, () => _token,
        null, null, TimeSpan.FromMilliseconds(20), clock: null, refreshInterval: null, cleanup: _queue);

    /// <summary>
    /// Gives a publish that wrongly does not wait its turn the time to go out. Only the failing case depends on
    /// it: a publish that is waiting stays put however long this takes.
    /// </summary>
    private Task GiveAPublishTheChanceToOvertakeAsync() => Task.WhenAny(_ebs.Published.Task, Task.Delay(500));

    [Fact]
    public async Task A_stale_clear_already_in_flight_cannot_take_down_a_card_published_after_it()
    {
        using var service = NewService();
        _queue.Enqueue(EbsCleanupKind.ClearCard, Endpoint, Token);
        var clear = _ebs.HoldNextClear();
        var retry = _queue.RetryPendingAsync(TestContext.Current.CancellationToken);
        await clear.Entered.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);

        service.RequestPublish();
        await GiveAPublishTheChanceToOvertakeAsync();
        clear.Release.SetResult();
        await retry;
        await _ebs.Published.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.True(_ebs.CardIsUp);
        Assert.Empty(_store.Load().Twitch.PendingCleanups);
    }

    [Fact]
    public async Task A_retry_that_waited_for_a_successful_publish_is_not_sent()
    {
        using var service = NewService();
        _queue.Enqueue(EbsCleanupKind.ClearCard, Endpoint, Token);
        var publish = _ebs.HoldNextPublish();
        service.RequestPublish();
        await publish.Entered.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);

        var retry = _queue.RetryPendingAsync(TestContext.Current.CancellationToken);
        publish.Release.SetResult();

        Assert.Equal(0, await retry);
        Assert.Equal(0, _ebs.Clears);
        Assert.True(_ebs.CardIsUp);
    }

    [Fact]
    public async Task Switching_off_while_a_publish_waits_for_a_clear_sends_no_publish()
    {
        using var service = NewService();
        _queue.Enqueue(EbsCleanupKind.ClearCard, Endpoint, Token);
        var clear = _ebs.HoldNextClear();
        var retry = _queue.RetryPendingAsync(TestContext.Current.CancellationToken);
        await clear.Entered.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);
        service.RequestPublish();
        await GiveAPublishTheChanceToOvertakeAsync();

        _token = null;
        var entry = _queue.Enqueue(EbsCleanupKind.ClearCard, Endpoint, Token);
        var off = service.TakeOffAirAsync(Endpoint, Token, TestContext.Current.CancellationToken);
        clear.Release.SetResult();
        await retry;
        _queue.Complete(entry, await off);

        Assert.False(_ebs.Published.Task.IsCompleted);
        Assert.False(_ebs.CardIsUp);
        Assert.Empty(_store.Load().Twitch.PendingCleanups);
    }

    [Fact]
    public async Task Switching_off_during_a_publish_ends_cleared_even_when_only_a_restart_gets_the_clear_through()
    {
        var service = NewService();
        var publish = _ebs.HoldNextPublish();
        service.RequestPublish();
        await publish.Entered.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);

        _token = null;
        var entry = _queue.Enqueue(EbsCleanupKind.ClearCard, Endpoint, Token);
        _ebs.ClearsFail = true;
        var off = service.TakeOffAirAsync(Endpoint, Token, TestContext.Current.CancellationToken);
        publish.Release.SetResult();
        _queue.Complete(entry, await off);
        service.Dispose();
        Assert.True(_ebs.CardIsUp); // the publish landed and the clear after it did not

        _ebs.ClearsFail = false;
        using var restarted = NewQueue();
        Assert.Equal(0, await restarted.RetryPendingAsync(TestContext.Current.CancellationToken));
        Assert.False(_ebs.CardIsUp);
    }

    [Fact]
    public void Completing_an_earlier_clear_keeps_one_asked_for_since()
    {
        var first = _queue.Enqueue(EbsCleanupKind.ClearCard, Endpoint, Token);
        var second = _queue.Enqueue(EbsCleanupKind.ClearCard, Endpoint, Token);

        _queue.Complete(first, StreamStatePublishResult.ClearedOk);
        Assert.Single(_store.Load().Twitch.PendingCleanups);

        _queue.Complete(second, StreamStatePublishResult.ClearedOk);
        Assert.Empty(_store.Load().Twitch.PendingCleanups);
    }

    [Fact]
    public void Asking_again_forgets_that_the_previous_card_was_already_removed()
    {
        var first = _queue.Enqueue(EbsCleanupKind.ClearCard, Endpoint, Token);
        _queue.Complete(first, new StreamStatePublishResult(StreamStatePublishStatus.ClearedNotDelivered, "HTTP 502"));

        // Kept, it would let the retries of this clear give up after a day with a newer card still public.
        _queue.Enqueue(EbsCleanupKind.ClearCard, Endpoint, Token);

        Assert.Null(Assert.Single(_store.Load().Twitch.PendingCleanups).SnapshotRemovedAt);
    }

    [Fact]
    public async Task Nothing_is_published_once_the_card_was_taken_down_for_exit()
    {
        var time = new ManualTimeProvider();
        using var service = new TwitchStreamCardService(
            new CommanderState { StarSystem = "Nervi" }, StreamCardSources.Empty, _ebs, static () => Endpoint, () => _token,
            null, null, TimeSpan.FromMilliseconds(20), clock: null, refreshInterval: null, cleanup: _queue, time: time);
        Assert.True(service.TakeOffAirForExit(Timeout));

        // A last journal line, between the clear and the service being disposed.
        service.RequestPublish();
        var idle = service.WhenIdleAsync();
        while (!idle.IsCompleted)
        {
            var timer = time.NextTimerCreated;
            time.Advance(TimeSpan.FromMilliseconds(50));
            await Task.WhenAny(idle, timer).WaitAsync(Timeout, TestContext.Current.CancellationToken);
        }

        Assert.False(_ebs.CardIsUp);
    }

    private sealed class Held
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class FakeEbs : IStreamStateApiClient
    {
        private Held? _publish, _clear;
        private volatile bool _cardIsUp;
        private int _clears;

        public bool CardIsUp => _cardIsUp;
        public int Clears => Volatile.Read(ref _clears);
        public bool ClearsFail { get; set; }
        public TaskCompletionSource Published { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Held HoldNextPublish() => _publish = new Held();
        public Held HoldNextClear() => _clear = new Held();

        private static async Task PassAsync(Held? held, CancellationToken ct)
        {
            if (held is null) return;
            held.Entered.SetResult();
            await held.Release.Task.WaitAsync(Timeout, ct);
        }

        public async Task<StreamStatePublishResult> PublishAsync(
            string updateStateEndpoint, string token, StreamCardSnapshot snapshot, CancellationToken ct = default)
        {
            await PassAsync(Interlocked.Exchange(ref _publish, null), ct);
            _cardIsUp = true;
            Published.TrySetResult();
            return StreamStatePublishResult.Ok;
        }

        public async Task<StreamStatePublishResult> ClearAsync(string updateStateEndpoint, string token, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _clears);
            await PassAsync(Interlocked.Exchange(ref _clear, null), ct);
            if (ClearsFail) return new StreamStatePublishResult(StreamStatePublishStatus.Failed, "EBS unreachable");
            _cardIsUp = false;
            return StreamStatePublishResult.ClearedOk;
        }
    }
}
