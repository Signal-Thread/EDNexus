using System.Net;
using System.Net.Http.Headers;
using SignalThread.Elite.Journal;
using EDNexus.Core.Reporting;
using EDNexus.Core.Settings;
using Nexus.Core.Telemetry;
using SignalThread.Elite.Inara;
using Xunit;

namespace EDNexus.Tests.Reporting;

/// <summary>Inara batches survive transient failures, and replayed history is never reported.</summary>
public class InaraBridgeResilienceTests
{
    private static readonly InaraClientOptions ClientOptions = new() { AppName = "T", AppVersion = "1", IsBeingDeveloped = true };
    private const string Ok = """{ "header": { "eventStatus": 200 } }""";

    private static AppSettings EnabledSettings()
    {
        var s = new AppSettings();
        s.Reporting.Inara.Enabled = true;
        s.Reporting.Inara.ApiKey = "key";
        return s;
    }

    private static JournalEntry Entry(string json, bool historical = false)
    {
        Assert.True(JournalEntry.TryParse(json, historical, out var e));
        return e;
    }

    private static InaraBridge NewBridge(JournalEventBus bus, HttpMessageHandler handler, TimeSpan minInterval, TimeSpan retryBackoff, TimeProvider? time = null)
        => new(bus, EnabledSettings(), new InaraClient(ClientOptions, new HttpClient(handler)), TimeSpan.Zero, minInterval,
            isSuppressed: null, log: null, retryBackoff: retryBackoff, time: time);

    /// <summary>
    /// Lets every scheduled retry play out on the manual clock, and returns once the bridge has nothing
    /// left to send: no flush waiting, the send chain finished. A test can then assert on the final
    /// call count without waiting on the wall clock.
    /// </summary>
    private static async Task SettleAsync(InaraBridge bridge, ManualTimeProvider time)
    {
        for (var i = 0; i < 100; i++)
        {
            var settled = bridge.WhenSettledAsync();
            var timer = time.NextTimerCreated;
            time.Advance(TimeSpan.FromMinutes(10));   // the longest backoff the bridge will use
            if (await Task.WhenAny(settled, timer).WaitAsync(TimeSpan.FromSeconds(10)) == settled) return;
        }
        Assert.Fail("The bridge never settled.");
    }

    private static async Task WaitForAsync(Func<bool> condition, int timeoutMs = 3000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline && !condition()) await Task.Delay(10);
    }

    private const string Commander = """{ "timestamp": "2020-01-01T00:00:00Z", "event": "Commander", "Name": "Jameson" }""";
    private const string Dock = """
        { "timestamp": "2020-01-01T00:10:00Z", "event": "Docked", "StarSystem": "Sol", "StationName": "Abraham Lincoln", "MarketID": 1 }
        """;

    [Fact]
    public async Task A_batch_that_hit_a_transport_error_is_requeued_and_resent()
    {
        var bus = new JournalEventBus();
        var handler = new RecordingHandler(n => n == 1 ? (HttpStatusCode.ServiceUnavailable, "") : (HttpStatusCode.OK, Ok));
        await using var bridge = NewBridge(bus, handler, TimeSpan.Zero, TimeSpan.FromMilliseconds(20));

        bus.Publish(Entry(Commander));
        bus.Publish(Entry(Dock));
        await WaitForAsync(() => handler.CallCount >= 2);

        Assert.Equal(2, handler.CallCount);
        Assert.Contains("addCommanderTravelDock", handler.Bodies[1]);   // the same dock event, not lost
    }

    [Fact]
    public async Task Retries_are_bounded_and_the_batch_is_eventually_dropped()
    {
        var bus = new JournalEventBus();
        var handler = new RecordingHandler(HttpStatusCode.InternalServerError, "");
        var time = new ManualTimeProvider();
        await using var bridge = NewBridge(bus, handler, TimeSpan.Zero, TimeSpan.FromMilliseconds(5), time);

        bus.Publish(Entry(Commander));
        bus.Publish(Entry(Dock));
        await SettleAsync(bridge, time);

        Assert.Equal(4, handler.CallCount);   // the original attempt plus three retries, then given up
    }

    [Fact]
    public async Task A_hard_error_is_not_retried()
    {
        var bus = new JournalEventBus();
        var handler = new RecordingHandler(HttpStatusCode.OK, """{ "header": { "eventStatus": 400, "eventStatusText": "Invalid API key" } }""");
        var time = new ManualTimeProvider();
        await using var bridge = NewBridge(bus, handler, TimeSpan.Zero, TimeSpan.FromMilliseconds(5), time);

        bus.Publish(Entry(Commander));
        bus.Publish(Entry(Dock));
        await SettleAsync(bridge, time);

        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task A_refused_key_asks_the_user_and_a_new_key_sends_again_and_takes_the_prompt_down()
    {
        static bool Asked() => UserPrompts.Current.Any(p => p.Key == InaraBridge.RefusedPrompt);
        var bus = new JournalEventBus();
        var handler = new RecordingHandler(n => (HttpStatusCode.OK,
            n == 1 ? """{ "header": { "eventStatus": 400, "eventStatusText": "Invalid API key" } }""" : Ok));
        var time = new ManualTimeProvider();
        var settings = EnabledSettings();
        await using var bridge = new InaraBridge(bus, settings, new InaraClient(ClientOptions, new HttpClient(handler)),
            TimeSpan.Zero, TimeSpan.Zero, isSuppressed: null, log: null, retryBackoff: TimeSpan.FromMilliseconds(5), time: time);

        bus.Publish(Entry(Commander));
        bus.Publish(Entry(Dock));
        await SettleAsync(bridge, time);
        Assert.True(Asked());

        settings.Reporting.Inara.ApiKey = "new key";
        bus.Publish(Entry(Dock));
        await SettleAsync(bridge, time);

        Assert.Equal(2, handler.CallCount);
        Assert.False(Asked());
    }

    [Fact]
    public async Task Replayed_history_including_shutdown_uploads_nothing()
    {
        var bus = new JournalEventBus();
        var handler = new RecordingHandler(HttpStatusCode.OK, Ok);
        await using var bridge = NewBridge(bus, handler, TimeSpan.Zero, TimeSpan.FromMilliseconds(5));

        // EDNexus opened after the game closed: the whole last session is replayed as history.
        bus.Publish(Entry(Commander, historical: true));
        bus.Publish(Entry("""{ "timestamp": "2020-01-01T00:00:01Z", "event": "LoadGame", "Commander": "Jameson", "FID": "F1", "Credits": 5000 }""", historical: true));
        bus.Publish(Entry("""{ "timestamp": "2020-01-01T00:00:02Z", "event": "Rank", "Combat": 3 }""", historical: true));
        bus.Publish(Entry("""{ "timestamp": "2020-01-01T00:00:03Z", "event": "Loadout", "Ship": "python", "ShipID": 7 }""", historical: true));
        bus.Publish(Entry("""{ "timestamp": "2020-01-01T00:00:04Z", "event": "Reputation", "Empire": 10.0 }""", historical: true));
        bus.Publish(Entry("""{ "timestamp": "2020-01-01T00:20:00Z", "event": "Shutdown" }""", historical: true));
        // Disposing flushes whatever is pending and waits for the send chain, so anything the history
        // had queued would be sent here.
        await bridge.DisposeAsync();

        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task History_still_supplies_identity_for_later_live_sends()
    {
        var bus = new JournalEventBus();
        var handler = new RecordingHandler(HttpStatusCode.OK, Ok);
        await using var bridge = NewBridge(bus, handler, TimeSpan.Zero, TimeSpan.FromMilliseconds(5));

        bus.Publish(Entry(Commander, historical: true));
        bus.Publish(Entry(Dock));
        await WaitForAsync(() => handler.CallCount >= 1);

        Assert.Equal(1, handler.CallCount);
        Assert.Contains("\"commanderName\":\"Jameson\"", handler.Bodies[0]);
    }

    [Fact]
    public async Task Never_more_than_two_requests_in_any_rolling_window_even_for_shutdown()
    {
        var bus = new JournalEventBus();
        var handler = new RecordingHandler(HttpStatusCode.OK, Ok);
        // minInterval 300 ms => window 600 ms, two sends allowed per window.
        await using var bridge = NewBridge(bus, handler, TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(5));
        var stamps = new List<long>();
        var started = Environment.TickCount64;

        bus.Publish(Entry(Commander));
        for (var i = 0; i < 3; i++)
        {
            bus.Publish(Entry(Dock));
            await WaitForAsync(() => handler.CallCount >= i + 1, timeoutMs: 5000);
            stamps.Add(Environment.TickCount64 - started);
        }
        bus.Publish(Entry("""{ "timestamp": "2020-01-01T00:12:00Z", "event": "Loadout", "Ship": "python", "ShipID": 7 }"""));
        bus.Publish(Entry("""{ "timestamp": "2020-01-01T00:13:00Z", "event": "Shutdown" }"""));
        await WaitForAsync(() => handler.CallCount >= 4, timeoutMs: 5000);

        Assert.Equal(4, handler.CallCount);
        Assert.True(stamps[2] >= 550, $"3rd request went out {stamps[2]} ms after the first, inside the 600 ms window");
    }

    [Fact]
    public async Task A_live_shutdown_flushes_when_the_window_has_room()
    {
        var bus = new JournalEventBus();
        var handler = new RecordingHandler(HttpStatusCode.OK, Ok);
        await using var bridge = NewBridge(bus, handler, TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(5));

        bus.Publish(Entry(Commander));
        bus.Publish(Entry(Dock));                                             // first send: no throttle yet
        await WaitForAsync(() => handler.CallCount >= 1);
        bus.Publish(Entry("""{ "timestamp": "2020-01-01T00:11:00Z", "event": "Loadout", "Ship": "python", "ShipID": 7 }"""));
        bus.Publish(Entry("""{ "timestamp": "2020-01-01T00:12:00Z", "event": "Shutdown" }"""));
        await WaitForAsync(() => handler.CallCount >= 2, timeoutMs: 5000);   // would take ~30 s if throttled

        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task Dispose_sends_when_the_window_has_room()
    {
        var bus = new JournalEventBus();
        var handler = new RecordingHandler(HttpStatusCode.OK, Ok);
        var bridge = NewBridge(bus, handler, TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(5));

        bus.Publish(Entry(Commander));
        bus.Publish(Entry(Dock));
        await WaitForAsync(() => handler.CallCount >= 1);
        bus.Publish(Entry("""{ "timestamp": "2020-01-01T00:11:00Z", "event": "Loadout", "Ship": "python", "ShipID": 7 }"""));

        await bridge.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task Dispose_drops_the_final_batch_rather_than_exceed_the_limit_or_hang()
    {
        var bus = new JournalEventBus();
        var handler = new RecordingHandler(HttpStatusCode.OK, Ok);
        var bridge = NewBridge(bus, handler, TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(5));

        bus.Publish(Entry(Commander));
        bus.Publish(Entry(Dock));
        bus.Publish(Entry(Dock));
        await WaitForAsync(() => handler.CallCount >= 2);
        bus.Publish(Entry("""{ "timestamp": "2020-01-01T00:11:00Z", "event": "Loadout", "Ship": "python", "ShipID": 7 }"""));

        await bridge.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(2, handler.CallCount);   // the third would have been the 3rd request inside a minute
    }

    // --- InaraClient response handling ---

    [Fact]
    public async Task Wrong_typed_elements_in_the_reply_are_skipped_not_treated_as_a_transport_error()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, """{ "header": { "eventStatus": 200 }, "events": [ 1, "x", { "eventStatus": "bad" }, { "eventStatus": 204 } ] }""");
        using var client = new InaraClient(ClientOptions, new HttpClient(handler));

        var response = await client.SendAsync(new InaraIdentity { ApiKey = "k", CommanderName = "J" },
            new[] { InaraEvent.SetCommanderCredits(DateTimeOffset.UtcNow, 1) }, TestContext.Current.CancellationToken);

        Assert.True(response.IsOk);
        Assert.False(response.IsTransient);
        Assert.Equal(new[] { 0, 204 }, response.Events.Select(e => e.Status));
    }

    [Fact]
    public async Task Http_503_with_retry_after_is_transient_and_carries_the_hint()
    {
        var handler = new RetryAfterHandler();
        using var client = new InaraClient(ClientOptions, new HttpClient(handler));

        var response = await client.SendAsync(new InaraIdentity { ApiKey = "k", CommanderName = "J" },
            new[] { InaraEvent.SetCommanderCredits(DateTimeOffset.UtcNow, 1) }, TestContext.Current.CancellationToken);

        Assert.True(response.IsTransient);
        Assert.Equal(TimeSpan.FromSeconds(7), response.RetryAfter);
    }

    [Fact]
    public async Task Http_429_is_flagged_as_rate_limited_and_stays_transient()
    {
        var handler = new RecordingHandler(HttpStatusCode.TooManyRequests, "");
        using var client = new InaraClient(ClientOptions, new HttpClient(handler));

        var response = await client.SendAsync(new InaraIdentity { ApiKey = "k", CommanderName = "J" },
            new[] { InaraEvent.SetCommanderCredits(DateTimeOffset.UtcNow, 1) }, TestContext.Current.CancellationToken);

        Assert.True(response.IsRateLimited);
        Assert.True(response.IsTransient);
        Assert.False(response.IsHardError);
    }

    [Fact]
    public async Task A_rate_limit_reply_in_the_json_body_is_not_a_hard_error()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, """{ "header": { "eventStatus": 400, "eventStatusText": "Too many requests" } }""");
        using var client = new InaraClient(ClientOptions, new HttpClient(handler));

        var response = await client.SendAsync(new InaraIdentity { ApiKey = "k", CommanderName = "J" },
            new[] { InaraEvent.SetCommanderCredits(DateTimeOffset.UtcNow, 1) }, TestContext.Current.CancellationToken);

        Assert.True(response.IsRateLimited);
        Assert.False(response.IsHardError);   // reporting must keep retrying, not stop like it does for a bad key
    }

    [Fact]
    public async Task A_rate_limit_refusal_is_logged_with_advice_and_flags_the_bridge_until_a_send_succeeds()
    {
        var bus = new JournalEventBus();
        var handler = new RecordingHandler(n => n == 1 ? (HttpStatusCode.TooManyRequests, "") : (HttpStatusCode.OK, Ok));
        var log = new ListLog();
        var settings = EnabledSettings();
        await using var bridge = new InaraBridge(bus, settings, new InaraClient(ClientOptions, new HttpClient(handler)),
            TimeSpan.Zero, TimeSpan.Zero, isSuppressed: null, log: log, retryBackoff: TimeSpan.FromMilliseconds(300));

        bus.Publish(Entry(Commander));
        bus.Publish(Entry(Dock));
        await WaitForAsync(() => handler.CallCount >= 1);
        await WaitForAsync(() => bridge.RateLimitedAt is not null);

        Assert.NotNull(bridge.RateLimitedAt);
        var refusal = Assert.Single(log.Records);
        Assert.False(refusal.Success);
        Assert.Contains("another application", refusal.Error);

        await WaitForAsync(() => bridge.RateLimitedAt is null);   // the retry is accepted
        Assert.Null(bridge.RateLimitedAt);
    }

    private sealed class ListLog : IReportingLog
    {
        public List<ReportingUpload> Records { get; } = new();
        public void Record(ReportingUpload upload) { lock (Records) Records.Add(upload); }
    }

    private sealed class RetryAfterHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var r = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(7));
            return Task.FromResult(r);
        }
    }
}
