using EDNexus.Core.Settings;
using EDNexus.Core.Twitch;
using Xunit;

namespace EDNexus.Tests.Twitch;

public class EbsCleanupQueueTests : IDisposable
{
    private const string ClearEndpoint = "https://ebs.example.com/api/update-state";
    private const string RevokeEndpoint = "https://ebs.example.com/oauth/revoke";

    private readonly string _root = Directory.CreateTempSubdirectory("ednexus-cleanup-").FullName;
    private readonly FakeStreamStateApiClient _state = new();
    private readonly ScriptedRevokeClient _auth = new();

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private SettingsStore Store => new(Path.Combine(_root, "settings.json"));

    private (AppSettings Settings, EbsCleanupQueue Queue) NewQueue()
    {
        var store = Store;
        var settings = store.Load();
        return (settings, new EbsCleanupQueue(settings, store, _state, _auth));
    }

    [Fact]
    public void An_enqueued_clear_is_on_disk_before_anything_is_sent()
    {
        var (_, queue) = NewQueue();

        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token");

        // What a restarted app would find.
        var reloaded = Store.Load().Twitch.PendingCleanups;
        var entry = Assert.Single(reloaded);
        Assert.Equal(EbsCleanupKind.ClearCard, entry.Kind);
        Assert.Equal(ClearEndpoint, entry.Endpoint);
        Assert.Equal("ebs-token", entry.Token);
        Assert.Empty(_state.Clears);
    }

    [Fact]
    public void Enqueueing_the_same_request_twice_keeps_one()
    {
        var (_, queue) = NewQueue();

        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token");
        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token");

        Assert.Single(queue.Pending);
    }

    [Fact]
    public async Task A_failed_clear_stays_queued_until_the_EBS_acknowledges_it()
    {
        var (_, queue) = NewQueue();
        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token");

        _state.RespondToClear = () => new StreamStatePublishResult(StreamStatePublishStatus.Failed, "EBS unreachable");
        Assert.Equal(1, await queue.RetryPendingAsync(TestContext.Current.CancellationToken));
        Assert.Single(Store.Load().Twitch.PendingCleanups);

        _state.RespondToClear = () => StreamStatePublishResult.ClearedOk;
        Assert.Equal(0, await queue.RetryPendingAsync(TestContext.Current.CancellationToken));
        Assert.Empty(Store.Load().Twitch.PendingCleanups);
        Assert.Equal(new[] { "ebs-token", "ebs-token" }, _state.Clears.ToArray());
    }

    [Fact]
    public async Task A_rejected_token_ends_the_retries()
    {
        var (_, queue) = NewQueue();
        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "revoked-token");

        // The EBS no longer knows the token: it was revoked (which cleared the card) or never
        // issued there. Retrying cannot change that.
        _state.RespondToClear = () => new StreamStatePublishResult(StreamStatePublishStatus.Unauthorized, "HTTP 401");

        Assert.Equal(0, await queue.RetryPendingAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_rate_limited_clear_is_retried()
    {
        var (_, queue) = NewQueue();
        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token");
        _state.RespondToClear = () => new StreamStatePublishResult(StreamStatePublishStatus.RateLimited, "HTTP 429");

        Assert.Equal(1, await queue.RetryPendingAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_revoke_is_retried_while_the_EBS_is_unreachable()
    {
        var (_, queue) = NewQueue();
        queue.Enqueue(EbsCleanupKind.Revoke, RevokeEndpoint, "ebs-token");

        _auth.Fail = true;
        Assert.Equal(1, await queue.RetryPendingAsync(TestContext.Current.CancellationToken));

        _auth.Fail = false;
        Assert.Equal(0, await queue.RetryPendingAsync(TestContext.Current.CancellationToken));
        Assert.Equal(RevokeEndpoint, _auth.LastEndpoint);
        Assert.Equal("ebs-token", _auth.LastToken);
    }

    [Fact]
    public async Task A_cleartext_endpoint_is_dropped_without_sending_the_token()
    {
        var (_, queue) = NewQueue();
        queue.Enqueue(EbsCleanupKind.Revoke, "http://ebs.example.com/oauth/revoke", "ebs-token");

        Assert.Equal(0, await queue.RetryPendingAsync(TestContext.Current.CancellationToken));
        Assert.Null(_auth.LastToken);
    }

    [Fact]
    public void Complete_drops_only_an_acknowledged_clear()
    {
        var (_, queue) = NewQueue();
        var entry = queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token");

        queue.Complete(entry, new StreamStatePublishResult(StreamStatePublishStatus.Failed, "timeout"));
        Assert.Single(queue.Pending);

        queue.Complete(entry, StreamStatePublishResult.ClearedOk);
        Assert.Empty(queue.Pending);
        Assert.Empty(Store.Load().Twitch.PendingCleanups);
    }

    [Fact]
    public async Task A_clear_left_over_from_a_previous_run_is_sent_on_start()
    {
        var (_, first) = NewQueue();
        first.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token");
        first.Dispose();

        // The next launch.
        var (settings, queue) = NewQueue();
        using (queue)
        {
            queue.Start();
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (settings.Twitch.PendingCleanups.Count > 0 && DateTime.UtcNow < deadline)
                await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        Assert.Empty(Store.Load().Twitch.PendingCleanups);
        Assert.Single(_state.Clears);
    }

    [Fact]
    public async Task A_clear_the_EBS_never_confirmed_is_retried_indefinitely()
    {
        var time = new FakeTime(DateTimeOffset.UtcNow);
        var store = Store;
        var queue = new EbsCleanupQueue(store.Load(), store, _state, _auth, time);
        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token");
        _state.RespondToClear = () => new StreamStatePublishResult(StreamStatePublishStatus.Failed, "HTTP 502");

        // The EBS may not expire snapshots on its own (a limit of 0), so the card could still be
        // public: never give up while nothing says it is gone.
        time.Now += TimeSpan.FromDays(30);
        Assert.Equal(1, await queue.RetryPendingAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_clear_whose_snapshot_is_gone_stops_retrying_the_broadcast_after_a_day()
    {
        var time = new FakeTime(DateTimeOffset.UtcNow);
        var store = Store;
        var queue = new EbsCleanupQueue(store.Load(), store, _state, _auth, time);
        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token");
        _state.RespondToClear = () => new StreamStatePublishResult(StreamStatePublishStatus.ClearedNotDelivered, "HTTP 502");

        Assert.Equal(1, await queue.RetryPendingAsync(TestContext.Current.CancellationToken));
        Assert.NotNull(Store.Load().Twitch.PendingCleanups.Single().SnapshotRemovedAt);

        time.Now += TimeSpan.FromHours(23);
        Assert.Equal(1, await queue.RetryPendingAsync(TestContext.Current.CancellationToken));

        time.Now += TimeSpan.FromHours(2);
        Assert.Equal(0, await queue.RetryPendingAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_revoke_is_never_given_up()
    {
        var time = new FakeTime(DateTimeOffset.UtcNow);
        var store = Store;
        var queue = new EbsCleanupQueue(store.Load(), store, _state, _auth, time);
        queue.Enqueue(EbsCleanupKind.Revoke, RevokeEndpoint, "ebs-token");
        _auth.Fail = true;

        time.Now += TimeSpan.FromDays(30);
        Assert.Equal(1, await queue.RetryPendingAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Discard_drops_a_pending_clear_for_that_card_but_not_a_revoke_or_another_token()
    {
        var (_, queue) = NewQueue();
        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token");
        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "other-token");
        queue.Enqueue(EbsCleanupKind.Revoke, RevokeEndpoint, "ebs-token");

        queue.Discard(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token");
        queue.Discard(EbsCleanupKind.Revoke, RevokeEndpoint, "ebs-token");

        Assert.Equal(2, queue.Pending.Count);
        Assert.Equal(2, Store.Load().Twitch.PendingCleanups.Count);
        Assert.Contains(queue.Pending, p => p.Kind == EbsCleanupKind.Revoke);
        Assert.Contains(queue.Pending, p => p.Token == "other-token");
    }

    [Fact]
    public void Discard_up_to_a_mark_keeps_a_clear_queued_after_the_mark()
    {
        var (_, queue) = NewQueue();
        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "old-token");
        var mark = queue.Mark();                                   // a publish begins here
        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token"); // asked for while it is in flight

        queue.Discard(EbsCleanupKind.ClearCard, ClearEndpoint, "old-token", mark);   // the publish succeeded
        queue.Discard(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token", mark);

        Assert.Single(queue.Pending);
        Assert.Equal("ebs-token", queue.Pending[0].Token);
        Assert.Single(Store.Load().Twitch.PendingCleanups);
    }

    [Fact]
    public void A_clear_asked_for_again_after_the_mark_is_not_discarded_by_it()
    {
        var (_, queue) = NewQueue();
        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token");   // left over from earlier
        var mark = queue.Mark();
        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token");   // the same card, asked again mid-publish

        queue.Discard(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token", mark);

        Assert.Single(queue.Pending);
    }

    [Fact]
    public async Task A_save_that_failed_is_retried_on_the_next_round()
    {
        // The settings directory cannot be created while a file sits where it should be, so every
        // save fails, as when the serializer trips over a collection the UI thread is editing.
        var blocker = Path.Combine(_root, "blocked");
        File.WriteAllText(blocker, "not a directory");
        var path = Path.Combine(blocker, "settings.json");
        var store = new SettingsStore(path);
        var settings = new AppSettings();
        using var queue = new EbsCleanupQueue(settings, store, _state, _auth);

        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token");
        Assert.False(File.Exists(path));

        // The disk recovers; the entry must reach it without being re-enqueued.
        File.Delete(blocker);
        _state.RespondToClear = () => new StreamStatePublishResult(StreamStatePublishStatus.Failed, "EBS unreachable");
        Assert.Equal(1, await queue.RetryPendingAsync(TestContext.Current.CancellationToken));

        Assert.Single(new SettingsStore(path).Load().Twitch.PendingCleanups);
    }

    // ---- written on the thread that edits the settings (#496) --------------------------------------

    [Fact]
    public async Task A_retry_that_finishes_during_a_settings_Save_does_not_write_half_of_it()
    {
        var store = Store;
        var settings = store.Load();
        var posted = new List<Action>();
        var onSettingsThread = true;
        using var queue = new EbsCleanupQueue(settings, store, _state, _auth,
            onSettingsThread: save => { if (onSettingsThread) save(); else posted.Add(save); });
        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token");

        settings.Reporting.Eddn.Enabled = true;          // the first half of a Save
        onSettingsThread = false;
        _state.RespondToClear = () => StreamStatePublishResult.ClearedOk;
        Assert.Equal(0, await queue.RetryPendingAsync(TestContext.Current.CancellationToken));

        var midway = Store.Load();
        Assert.False(midway.Reporting.Eddn.Enabled);
        Assert.Single(midway.Twitch.PendingCleanups);

        settings.Reporting.Inara.Enabled = true;         // the second half
        Assert.Single(posted)();
        var after = Store.Load();
        Assert.True(after.Reporting.Eddn.Enabled && after.Reporting.Inara.Enabled);
        Assert.Empty(after.Twitch.PendingCleanups);
    }

    [Fact]
    public async Task A_clear_queued_on_another_thread_reports_when_it_is_on_disk()
    {
        var store = Store;
        var posted = new List<Action>();
        using var queue = new EbsCleanupQueue(store.Load(), store, _state, _auth, onSettingsThread: posted.Add);

        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token");
        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "another-token");
        var written = queue.WhenWrittenAsync(TestContext.Current.CancellationToken);
        Assert.False(written.IsCompleted);

        posted[0]();   // one write for both
        await written;
        Assert.Equal(2, Store.Load().Twitch.PendingCleanups.Count);
        File.Delete(Path.Combine(_root, "settings.json"));
        posted[1]();
        Assert.False(File.Exists(Path.Combine(_root, "settings.json")));   // nothing left to write
        Assert.True(queue.WhenWrittenAsync(TestContext.Current.CancellationToken).IsCompleted);
    }

    [Fact]
    public void A_clear_queued_on_the_settings_thread_is_on_disk_at_once_even_with_a_write_waiting()
    {
        var store = Store;
        var onSettingsThread = false;
        using var queue = new EbsCleanupQueue(store.Load(), store, _state, _auth,
            onSettingsThread: save => { if (onSettingsThread) save(); });
        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "from-a-worker");
        onSettingsThread = true;

        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "from-the-settings-thread");

        Assert.Equal(2, Store.Load().Twitch.PendingCleanups.Count);
    }

    [Fact]
    public void A_write_the_closing_app_will_not_run_any_more_is_made_by_SavePending()
    {
        var store = Store;
        using var queue = new EbsCleanupQueue(store.Load(), store, _state, _auth, onSettingsThread: _ => { });
        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token");
        Assert.Empty(Store.Load().Twitch.PendingCleanups);

        queue.SavePending();

        Assert.Single(Store.Load().Twitch.PendingCleanups);
    }

    [Fact]
    public async Task A_retry_waits_for_the_posted_save_before_sending_its_snapshot()
    {
        var store = Store;
        var posted = new List<Action>();
        using var queue = new EbsCleanupQueue(store.Load(), store, _state, _auth, onSettingsThread: posted.Add);
        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token");
        _state.RespondToClear = () => new StreamStatePublishResult(StreamStatePublishStatus.Failed, "still unreachable");

        var round = queue.RetryPendingAsync(TestContext.Current.CancellationToken);
        Assert.False(round.IsCompleted);
        Assert.Empty(_state.Clears);
        Assert.Empty(Store.Load().Twitch.PendingCleanups);

        Assert.Single(posted)();
        Assert.Equal(1, await round);
        Assert.Single(_state.Clears);
        Assert.Equal("ebs-token", Assert.Single(Store.Load().Twitch.PendingCleanups).Token);
    }

    [Fact]
    public async Task A_failed_save_after_the_last_acknowledgement_is_still_retry_work()
    {
        var folder = Path.Combine(_root, "blocked-after-send");
        var path = Path.Combine(folder, "settings.json");
        var store = new SettingsStore(path);
        using var queue = new EbsCleanupQueue(new AppSettings(), store, _state, _auth);
        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token");
        Directory.Delete(folder, recursive: true);
        File.WriteAllText(folder, "not a directory");
        _state.RespondToClear = () => StreamStatePublishResult.ClearedOk;

        Assert.Equal(0, await queue.RetryPendingAsync(TestContext.Current.CancellationToken));
        Assert.Empty(queue.Pending);
        Assert.True(queue.HasPendingWork);
        Assert.Single(_state.Clears);

        File.Delete(folder);
        Assert.Equal(0, await queue.RetryPendingAsync(TestContext.Current.CancellationToken));
        Assert.False(queue.HasPendingWork);
        Assert.Empty(new SettingsStore(path).Load().Twitch.PendingCleanups);
        Assert.Single(_state.Clears);
    }

    [Fact]
    public void An_offline_notification_timestamp_does_not_mutate_the_serialized_entry()
    {
        var (_, queue) = NewQueue();
        using (queue)
        {
            var entry = queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token");
            queue.Complete(entry, new StreamStatePublishResult(StreamStatePublishStatus.ClearedNotDelivered, "HTTP 502"));
            Assert.Null(entry.SnapshotRemovedAt);
            Assert.NotNull(Assert.Single(queue.Pending).SnapshotRemovedAt);
            // Another successful acknowledgement of that same logical request still removes it.
            queue.Complete(entry, StreamStatePublishResult.ClearedOk);
            Assert.Empty(queue.Pending);
        }
    }

    [Fact]
    public async Task A_dispatcher_that_rejects_the_save_does_not_strand_a_retry()
    {
        var store = Store;
        var refuse = true;
        using var queue = new EbsCleanupQueue(store.Load(), store, _state, _auth,
            onSettingsThread: save => { if (refuse) throw new InvalidOperationException("dispatcher stopped"); else save(); });
        queue.Enqueue(EbsCleanupKind.ClearCard, ClearEndpoint, "ebs-token");
        _state.RespondToClear = () => StreamStatePublishResult.ClearedOk;

        Assert.Equal(0, await queue.RetryPendingAsync(TestContext.Current.CancellationToken));
        Assert.True(queue.HasPendingWork);

        refuse = false;
        Assert.Equal(0, await queue.RetryPendingAsync(TestContext.Current.CancellationToken));
        Assert.False(queue.HasPendingWork);
        Assert.Empty(Store.Load().Twitch.PendingCleanups);
        Assert.Single(_state.Clears);
    }

    private sealed class FakeTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class ScriptedRevokeClient : IEbsAuthApiClient
    {
        public bool Fail { get; set; }
        public string? LastEndpoint { get; private set; }
        public string? LastToken { get; private set; }

        public Task<EbsTokenResponse> ExchangeCodeAsync(string tokenEndpoint, string code, string codeVerifier, string redirectUri, CancellationToken ct = default) =>
            throw new InvalidOperationException("not used");

        public Task RevokeAsync(string revokeEndpoint, string token, CancellationToken ct = default)
        {
            LastEndpoint = revokeEndpoint;
            LastToken = token;
            return Fail ? throw new HttpRequestException("EBS unreachable") : Task.CompletedTask;
        }
    }
}
