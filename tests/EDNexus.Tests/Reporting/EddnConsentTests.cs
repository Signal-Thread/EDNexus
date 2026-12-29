using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using EDNexus.Core.Reporting;
using EDNexus.Core.Settings;
using SignalThread.Elite.Eddn;
using SignalThread.Elite.Journal;
using Xunit;

namespace EDNexus.Tests.Reporting;

/// <summary>
/// No EDDN request starts for anything captured before EDDN was switched off or developer mode switched
/// on, wherever it was waiting, not even when that has been undone since. Synthetic events, fake relay.
/// </summary>
public sealed class EddnConsentTests : IAsyncDisposable
{
    private static readonly EddnClientOptions Options = new()
    {
        SoftwareName = "T", SoftwareVersion = "1", BacklogInterval = TimeSpan.Zero, DisposeGrace = TimeSpan.FromSeconds(10),
    };

    private readonly JournalEventBus _bus = new();
    private readonly GatedHandler _relay = new();
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly CapturingReportingLog _log = new();
    private readonly AppSettings _settings = new();
    private readonly string _dir = Directory.CreateTempSubdirectory("ednexus-eddn-").FullName;
    private readonly EddnUploader _uploader;
    private EddnBridge? _bridge;
    private volatile bool _suppressed;

    public EddnConsentTests()
    {
        _settings.Reporting.Eddn.Enabled = true;
        _uploader = new EddnUploader(Options, new HttpClient(_relay)) { Time = _time };
    }

    private EddnBridge NewBridge(EddnCatchUp? catchUp = null, int capacity = 200)
        => _bridge = new EddnBridge(_bus, _settings, _uploader, new EddnJournalTransformer(Options),
            fssBatchWindow: TimeSpan.FromHours(1), () => _suppressed, _log, catchUp, capacity);

    public async ValueTask DisposeAsync()
    {
        _relay.AnswerAll(HttpStatusCode.OK);
        if (_bridge is not null) await _bridge.DisposeAsync();
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    private static string At(int minute) => $"2026-12-01T10:{minute:00}:00Z";

    private static string Jump(int minute, string system, long address)
        => $$"""{ "timestamp":"{{At(minute)}}", "event":"FSDJump", "StarSystem":"{{system}}", "SystemAddress":{{address}}, "StarPos":[1.0,2.0,3.0] }""";

    private static string Signal(int minute, string name, long address)
        => $$"""{ "timestamp":"{{At(minute)}}", "event":"FSSSignalDiscovered", "SystemAddress":{{address}}, "SignalName":"{{name}}", "IsStation":true }""";

    private static string Commander(int minute, string fid, string name)
        => $$"""{ "timestamp":"{{At(minute)}}", "event":"Commander", "FID":"{{fid}}", "Name":"{{name}}" }""";

    private void Publish(string json, bool historical = false)
    {
        Assert.True(JournalEntry.TryParse(json, historical, out var e), json);
        _bus.Publish(e);
    }

    private void Change(string what)
    {
        switch (what)
        {
            case "off": _settings.Reporting.Eddn.Enabled = false; break;
            case "off and on":
                _settings.Reporting.Eddn.Enabled = false;
                _settings.Reporting.Eddn.Enabled = true;
                break;
            case "suppressed": _suppressed = true; break;   // not even told
            case "suppressed and back":
                _suppressed = true;
                _bridge!.OnConsentChanged();
                _suppressed = false;
                break;
            default: throw new ArgumentException(what);
        }
    }

    /// <summary>Lets everything that waits on the clock happen, and answers every request.</summary>
    private async Task SettleAsync()
    {
        _relay.AnswerAll(HttpStatusCode.OK);
        for (var i = 0; i < 100; i++)
        {
            var timer = _time.NextTimerCreated;
            var idle = _uploader.FlushAsync();
            _time.Advance(TimeSpan.FromMinutes(1));   // the retry delay; well within the age limit
            if (await Task.WhenAny(idle, timer).WaitAsync(TimeSpan.FromSeconds(10)) == idle) return;
        }
        Assert.Fail("The uploader never went idle.");
    }

    private async Task AssertOnlyNewEventsGoOutAsync(string change, int requestsBefore, int minute = 40)
    {
        await SettleAsync();
        Assert.Equal(requestsBefore, _relay.Requests.Count);

        Publish(Jump(minute, "After", 99));
        await SettleAsync();
        if (change is "off" or "suppressed") Assert.Equal(requestsBefore, _relay.Requests.Count);
        else
        {
            Assert.Equal(requestsBefore + 1, _relay.Requests.Count);
            Assert.Contains("After", _relay.Requests[^1].Body);
        }
    }

    [Theory]
    [InlineData("off"), InlineData("off and on"), InlineData("suppressed"), InlineData("suppressed and back")]
    public async Task Queued_behind_a_slow_request(string change)
    {
        NewBridge();
        Publish(Jump(1, "First", 1));
        var first = await _relay.NextAsync();
        Publish(Jump(2, "Second", 2));
        Publish(Jump(3, "Third", 3));

        Change(change);
        first.Answer(HttpStatusCode.OK);
        await AssertOnlyNewEventsGoOutAsync(change, 1);
        Assert.Equal(2, _log.Records.Count(r => r.Error?.Contains("called off", StringComparison.Ordinal) == true));
    }

    [Theory]
    [InlineData("off"), InlineData("off and on"), InlineData("suppressed"), InlineData("suppressed and back")]
    public async Task Waiting_for_a_retry(string change)
    {
        NewBridge();
        var retry = _time.NextTimerCreated;
        Publish(Jump(1, "First", 1));
        (await _relay.NextAsync()).Answer(HttpStatusCode.ServiceUnavailable);
        await retry.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Change(change);
        await AssertOnlyNewEventsGoOutAsync(change, 1);
    }

    [Theory]
    [InlineData("off"), InlineData("off and on"), InlineData("suppressed"), InlineData("suppressed and back")]
    public async Task Under_way_and_then_failed(string change)
    {
        NewBridge();
        Publish(Jump(1, "First", 1));
        var first = await _relay.NextAsync();
        Change(change);
        first.Fail();
        await AssertOnlyNewEventsGoOutAsync(change, 1);
    }

    [Fact]
    public async Task Switching_off_cancels_the_request_under_way()
    {
        NewBridge();
        Publish(Jump(1, "First", 1));
        var first = await _relay.NextAsync();
        Change("off");
        await _uploader.FlushAsync().WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.True(first.WasCancelled);
    }

    [Theory]
    [InlineData("off"), InlineData("off and on"), InlineData("suppressed"), InlineData("suppressed and back")]
    public async Task Signals_still_being_collected(string change)
    {
        NewBridge();
        Publish(Jump(1, "First", 1));
        (await _relay.NextAsync()).Answer(HttpStatusCode.OK);
        Publish(Signal(2, "Old station", 1));
        Change(change);
        Publish("""{ "timestamp":"2026-12-01T10:03:00Z", "event":"Music", "MusicTrack":"Exploration" }""");   // would end the run, still in the same system
        await AssertOnlyNewEventsGoOutAsync(change, 1);
        await _bridge!.DisposeAsync();   // which sends a trailing run
        Assert.DoesNotContain(_relay.Requests, r => r.Body.Contains("Old station", StringComparison.Ordinal));
    }

    // --- The catch-up. ---

    /// <summary>Starts catching up on five jumps, with the first upload under way and the reader out of slots.</summary>
    private async Task<(EddnCatchUp CatchUp, GatedHandler.Request First)> StartCatchUpAsync(int capacity)
    {
        File.WriteAllLines(Path.Combine(_dir, "Journal.2026-12-01T100000.01.log"),
            Enumerable.Range(1, 5).Select(i => Jump(i, "Missed " + i, i)));
        File.WriteAllText(Path.Combine(_dir, "mark.txt"), "2026-12-01T10:00:00.0000000+00:00");
        var catchUp = new EddnCatchUp(Path.Combine(_dir, "mark.txt"), clock: _time.GetUtcNow);

        var bridge = NewBridge(catchUp, capacity);
        Publish(Jump(5, "Missed 5", 5), historical: true);
        bridge.StartBackfill(_dir);
        return (catchUp, await _relay.NextAsync());
    }

    private DateTimeOffset NextStartMark() => new EddnCatchUp(Path.Combine(_dir, "mark.txt")).StartMark!.Value;

    [Theory]
    [InlineData("off", 1), InlineData("off and on", 1), InlineData("suppressed", 1), InlineData("suppressed and back", 1)]   // waiting for a slot
    [InlineData("off", 200), InlineData("off and on", 200), InlineData("suppressed", 200), InlineData("suppressed and back", 200)]   // all queued
    public async Task A_catch_up_part_way(string change, int capacity)
    {
        var (_, first) = await StartCatchUpAsync(capacity);
        Change(change);
        first.Answer(HttpStatusCode.OK);
        await _bridge!.BackfillReadTask.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await AssertOnlyNewEventsGoOutAsync(change, 1);
    }

    [Theory]
    [InlineData("off", 5)]                   // everything it had left was not to be shared, then or later
    [InlineData("off and on", 40)]           // and the mark goes on with the live events
    [InlineData("suppressed and back", 1)]   // developer mode only pauses it: goes on after the one that may have arrived
    public async Task What_the_next_start_catches_up_on(string change, int markMinute)
    {
        var (catchUp, first) = await StartCatchUpAsync(capacity: 1);
        Change(change);
        first.Fail();
        await _bridge!.BackfillReadTask.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await SettleAsync();
        if (change != "off") Publish(Jump(40, "After", 99));
        await _bridge.DisposeAsync();

        Assert.Equal(new DateTimeOffset(2026, 12, 1, 10, markMinute, 0, TimeSpan.Zero), NextStartMark());
        Assert.Equal(NextStartMark(), catchUp.Current);
    }

    [Fact]
    public async Task An_outage_while_still_permitted_resumes_at_the_next_start()
    {
        var (_, first) = await StartCatchUpAsync(capacity: 1);
        first.Answer(HttpStatusCode.OK);
        var retry = _time.NextTimerCreated;
        (await _relay.NextAsync()).Answer(HttpStatusCode.ServiceUnavailable);
        await retry.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromMinutes(1));
        (await _relay.NextAsync()).Answer(HttpStatusCode.ServiceUnavailable);
        await _bridge!.BackfillReadTask.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await _bridge.DisposeAsync();

        Assert.Equal(3, _relay.Requests.Count);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 10, 1, 0, TimeSpan.Zero), NextStartMark());
    }

    // --- Another commander. ---

    private static (string? Uploader, string? System, string Body) Sent(GatedHandler.Request r)
    {
        var node = JsonNode.Parse(r.Body)!;
        return ((string?)node["header"]!["uploaderID"], (string?)node["message"]!["StarSystem"], r.Body);
    }

    [Fact]
    public async Task Each_commanders_messages_keep_their_own_name_and_place()
    {
        NewBridge();
        Publish(Commander(0, "F1", "Alpha"));
        Publish(Jump(1, "Alpha's", 1));
        var first = await _relay.NextAsync();
        Publish(Jump(2, "Alpha's", 1));                     // queued
        Publish(Signal(3, "Alpha Station", 1));           // still collecting
        Publish(Commander(4, "F2", "Bravo"));
        Publish("""{ "timestamp":"2026-12-01T10:05:00Z", "event":"Scan", "BodyName":"Alpha's 1", "BodyID":1, "SystemAddress":1, "ScanType":"Detailed" }""");
        Publish(Jump(6, "Bravo's", 2));
        first.Answer(HttpStatusCode.OK);
        await SettleAsync();

        var sent = _relay.Requests.Select(Sent).ToList();
        Assert.Equal(["Alpha", "Alpha", "Alpha", "Bravo"], sent.Select(s => s.Uploader));   // the scan had no place of Bravo's to go with
        Assert.Contains("Alpha Station", sent[2].Body);
        Assert.Equal("Bravo's", sent[3].System);
    }

    [Fact]
    public void The_catch_up_keeps_signals_with_the_commander_who_found_them()
    {
        File.WriteAllLines(Path.Combine(_dir, "Journal.2026-12-01T100000.01.log"),
        [
            Commander(1, "F1", "Alpha"), Jump(2, "Alpha's", 1), Signal(3, "Alpha Station", 1),
            Commander(4, "F2", "Bravo"), Jump(5, "Bravo's", 2),
        ]);
        var items = EddnBackfill.Read(_dir, default, new DateTimeOffset(2026, 12, 1, 11, 0, 0, TimeSpan.Zero),
            new EddnJournalTransformer(Options), TestContext.Current.CancellationToken).ToList();
        Assert.Equal(["Alpha", "Alpha", "Bravo"], items.Select(i => (string?)i.Message.Envelope["header"]!["uploaderID"]));
    }

    [Fact]
    public void The_upload_context_forgets_a_different_commander_but_not_a_renamed_one()
    {
        var state = new EddnState();
        void See(string json) { using var doc = JsonDocument.Parse(json); state.Observe(doc.RootElement); }

        See(Commander(1, "F1", "Alpha"));
        See(Jump(2, "Sol", 1));
        See(Commander(3, "F1", "Renamed"));
        Assert.Equal(("Renamed", "Sol"), (state.CommanderName, state.StarSystem));

        See(Commander(4, "F2", "Renamed"));
        Assert.Null(state.StarSystem);
        Assert.Null(state.SystemAddress);
        Assert.Null(state.StarPos);
    }

    // --- The uploader on its own, as other applications use it. ---

    private static EddnMessage Message(string name) => new()
    {
        SchemaRef = EddnSchemas.Journal,
        Envelope = new JsonObject { ["message"] = new JsonObject { ["StarSystem"] = name } },
    };

    [Fact]
    public async Task Cancelling_reports_every_message_once_and_leaves_the_uploader_usable()
    {
        var results = new ConcurrentQueue<EddnUploadResult>();
        _uploader.Completed += results.Enqueue;
        var retry = _time.NextTimerCreated;
        var failed = Message("retry");
        _uploader.Enqueue(failed);
        (await _relay.NextAsync()).Answer(HttpStatusCode.ServiceUnavailable);
        await retry.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        var underWay = Message("under way");
        _uploader.Enqueue(underWay);
        var request = await _relay.NextAsync();
        _uploader.Enqueue(Message("queued"));
        _uploader.EnqueueBacklog(Message("backlog"));

        _uploader.CancelPending();
        _uploader.Enqueue(Message("later"));
        Assert.Contains("later", (await _relay.NextAsync()).Body);
        await SettleAsync();

        Assert.True(request.WasCancelled);
        Assert.Equal(3, _relay.Requests.Count);
        var called = results.Where(r => r.Cancelled).ToList();
        Assert.Equal(4, called.Count);
        Assert.Same(underWay, Assert.Single(called, r => r.OutcomeUnknown).Message);
        Assert.True(Assert.Single(results, r => !r.Cancelled).Success);
        await _uploader.DisposeAsync();
    }

    [Theory]
    [InlineData(false), InlineData(true)]
    public async Task The_gate_is_asked_before_each_attempt_and_a_failing_one_means_no(bool throws)
    {
        var results = new ConcurrentQueue<EddnUploadResult>();
        _uploader.Completed += results.Enqueue;
        var asked = 0;
        _uploader.MaySend = _ => Interlocked.Increment(ref asked) == 1 || (throws ? throw new InvalidOperationException("test") : false);

        _uploader.Enqueue(Message("one"));
        (await _relay.NextAsync()).Answer(HttpStatusCode.ServiceUnavailable);
        await SettleAsync();

        Assert.Equal(2, asked);
        Assert.Single(_relay.Requests);
        Assert.True(Assert.Single(results).Cancelled);
        await _uploader.DisposeAsync();
    }
}
