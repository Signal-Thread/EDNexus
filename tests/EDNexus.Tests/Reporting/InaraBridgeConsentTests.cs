using System.Net;
using EDNexus.Core.Reporting;
using EDNexus.Core.Settings;
using SignalThread.Elite.Inara;
using SignalThread.Elite.Journal;
using Xunit;

namespace EDNexus.Tests.Reporting;

/// <summary>
/// An event goes to Inara only for the commander, key and permission it was captured under. Each test holds
/// a send at one of the places it can wait, changes one of the three, and counts the requests after.
/// </summary>
public sealed class InaraBridgeConsentTests : IAsyncDisposable
{
    private const string Ok = """{ "header": { "eventStatus": 200 } }""";
    private static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(30);   // two a minute, as for real

    private readonly JournalEventBus _bus = new();
    private readonly GatedHandler _inara = new();
    private readonly ManualTimeProvider _time = new();
    private readonly CapturingReportingLog _log = new();
    private readonly AppSettings _settings = new();
    private readonly InaraBridge _bridge;
    private volatile bool _suppressed;

    public InaraBridgeConsentTests()
    {
        _settings.Reporting.Inara.Enabled = true;
        _settings.Reporting.Inara.ApiKey = "key-a";
        _bridge = new InaraBridge(_bus, _settings,
            new InaraClient(new InaraClientOptions { AppName = "T", AppVersion = "1", IsBeingDeveloped = true }, new HttpClient(_inara)),
            debounceDelay: TimeSpan.FromSeconds(8), MinInterval, () => _suppressed, _log, retryBackoff: TimeSpan.FromMinutes(1), time: _time);
    }

    public async ValueTask DisposeAsync()
    {
        _inara.AnswerAll(HttpStatusCode.OK, Ok);
        await _bridge.DisposeAsync();
    }

    private void Publish(string name, string fields = "")
    {
        var json = $$"""{ "timestamp":"2026-12-01T10:00:00Z", "event":"{{name}}"{{(fields.Length > 0 ? ", " + fields : "")}} }""";
        Assert.True(JournalEntry.TryParse(json, historical: false, out var e), json);
        _bus.Publish(e);
    }

    private void Login(string fid, string name) => Publish("Commander", $"\"FID\":\"{fid}\", \"Name\":\"{name}\"");
    private void Dock(string station) => Publish("Docked", $"\"StarSystem\":\"Sol\", \"StationName\":\"{station}\", \"MarketID\":1");

    /// <summary>Withdraws or replaces what the events were captured under. All but the last leave the next event sendable.</summary>
    private void Change(string what)
    {
        switch (what)
        {
            case "commander": Login("F2", "Bravo"); break;
            case "rival": Login("F2", "Alpha"); break;   // the same name, another account
            case "key": _settings.Reporting.Inara.ApiKey = "key-b"; break;
            case "off and on":
                _settings.Reporting.Inara.Enabled = false;
                _settings.Reporting.Inara.Enabled = true;
                break;
            case "suppressed and back":
                _suppressed = true;
                _bridge.OnConsentChanged();
                _suppressed = false;
                break;
            case "off": _settings.Reporting.Inara.Enabled = false; break;
            case "suppressed": _suppressed = true; break;   // not even told
            default: throw new ArgumentException(what);
        }
    }

    /// <summary>Lets everything that waits on the clock happen, and answers every request.</summary>
    private async Task SettleAsync()
    {
        _inara.AnswerAll(HttpStatusCode.OK, Ok);
        for (var i = 0; i < 100; i++)
        {
            var settled = _bridge.WhenSettledAsync();
            var timer = _time.NextTimerCreated;
            _time.Advance(TimeSpan.FromMinutes(10));
            if (await Task.WhenAny(settled, timer).WaitAsync(TimeSpan.FromSeconds(10)) == settled) return;
        }
        Assert.Fail("The bridge never settled.");
    }

    /// <summary>Nothing of the old events went out after the change, and it was logged; a new event still goes, alone.</summary>
    private async Task AssertDroppedAsync(string change, int requestsBefore, string old)
    {
        await SettleAsync();
        Assert.Equal(requestsBefore, _inara.Requests.Count);
        Assert.Contains(_log.Records, r => r.Status.StartsWith("dropped: ", StringComparison.Ordinal) && !r.Success);

        Dock("After");
        await SettleAsync();
        if (change is "off" or "suppressed")
        {
            Assert.Equal(requestsBefore, _inara.Requests.Count);
            return;
        }
        Assert.Equal(requestsBefore + 1, _inara.Requests.Count);
        var body = _inara.Requests[^1].Body;
        Assert.Contains("After", body);
        Assert.DoesNotContain(old, body);
        Assert.Contains(change == "key" ? "key-b" : "key-a", body);
        Assert.Contains(change is "commander" or "rival" ? "F2" : "F1", body);
    }

    [Theory]
    [InlineData("commander"), InlineData("rival"), InlineData("key"), InlineData("off and on")]
    [InlineData("suppressed and back"), InlineData("off"), InlineData("suppressed")]
    public async Task Events_collected_but_not_yet_sent(string change)
    {
        Login("F1", "Alpha");
        Publish("LoadGame", "\"FID\":\"F1\", \"Commander\":\"Alpha\", \"Credits\":111222");   // sent after the debounce
        Change(change);
        await AssertDroppedAsync(change, 0, "111222");
    }

    [Theory]
    [InlineData("commander"), InlineData("rival"), InlineData("key"), InlineData("off and on")]
    [InlineData("suppressed and back"), InlineData("off"), InlineData("suppressed")]
    public async Task A_batch_waiting_for_the_previous_request(string change)
    {
        Login("F1", "Alpha");
        Dock("First");
        var first = await _inara.NextAsync();
        Dock("Second");
        Change(change);
        first.Answer(HttpStatusCode.OK, Ok);
        await AssertDroppedAsync(change, 1, "Second");
    }

    [Theory]
    [InlineData("commander"), InlineData("rival"), InlineData("key"), InlineData("off and on")]
    [InlineData("suppressed and back"), InlineData("off"), InlineData("suppressed")]
    public async Task A_batch_waiting_for_the_rate_limit(string change)
    {
        Login("F1", "Alpha");
        for (var i = 1; i <= 2; i++)
        {
            Dock("Early " + i);
            (await _inara.NextAsync()).Answer(HttpStatusCode.OK, Ok);
        }
        var waiting = _time.NextTimerCreated;
        Dock("Third");
        await waiting.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Change(change);
        await AssertDroppedAsync(change, 2, "Third");
    }

    [Theory]
    [InlineData("commander"), InlineData("rival"), InlineData("key"), InlineData("off and on")]
    [InlineData("suppressed and back"), InlineData("off"), InlineData("suppressed")]
    public async Task A_batch_waiting_to_be_retried(string change)
    {
        Login("F1", "Alpha");
        Dock("Failed");
        var retry = _time.NextTimerCreated;
        (await _inara.NextAsync()).Answer(HttpStatusCode.ServiceUnavailable);
        await retry.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Change(change);
        await AssertDroppedAsync(change, 1, "Failed");
    }

    [Theory]
    [InlineData("commander"), InlineData("rival"), InlineData("key"), InlineData("off and on")]
    [InlineData("suppressed and back"), InlineData("off"), InlineData("suppressed")]
    public async Task A_request_under_way_whose_outcome_is_unknown(string change)
    {
        Login("F1", "Alpha");
        Dock("Unknown");
        var request = await _inara.NextAsync();
        Change(change);
        request.Fail();
        await AssertDroppedAsync(change, 1, "Unknown");
    }

    [Theory]
    [InlineData("off", true), InlineData("key", true), InlineData("suppressed and back", true)]
    [InlineData("commander", false)]   // the previous commander's own data, still permitted
    public async Task Only_withdrawn_permission_cancels_a_request_under_way(string change, bool cancelled)
    {
        Login("F1", "Alpha");
        Dock("Now");
        var request = await _inara.NextAsync();
        Change(change);
        request.Answer(HttpStatusCode.OK, Ok);
        await SettleAsync();
        Assert.Equal(cancelled, request.WasCancelled);
    }

    [Fact]
    public async Task The_final_flush_sends_nothing_that_is_no_longer_permitted()
    {
        Login("F1", "Alpha");
        Publish("LoadGame", "\"FID\":\"F1\", \"Commander\":\"Alpha\", \"Credits\":5");
        _suppressed = true;
        await _bridge.DisposeAsync();
        Assert.Empty(_inara.Requests);
    }

    [Fact]
    public async Task The_next_commanders_events_carry_nothing_of_the_previous_ones()
    {
        Login("F1", "Alpha");
        Publish("Loadout", "\"Ship\":\"python\", \"ShipID\":7, \"ShipName\":\"Old Faithful\", \"ShipIdent\":\"AL-01\"");
        Publish("Rank", "\"Combat\":8, \"Trade\":8");
        Publish("Commander", "\"Name\":\"Bravo\"");   // no FID given
        Publish("Progress", "\"Combat\":50");
        Dock("Home");
        await SettleAsync();

        var body = Assert.Single(_inara.Requests).Body;
        Assert.Contains("Bravo", body);
        foreach (var old in new[] { "python", "Old Faithful", "F1", "Alpha", "setCommanderRankPilot" }) Assert.DoesNotContain(old, body);
    }

    [Fact]
    public async Task A_rename_or_a_late_id_keeps_what_was_collected()
    {
        Publish("Commander", "\"Name\":\"Alpha\"");
        Publish("Loadout", "\"Ship\":\"python\", \"ShipID\":7");
        Login("F1", "Alpha");
        Login("F1", "Renamed");
        Dock("Home");
        await SettleAsync();
        var body = Assert.Single(_inara.Requests).Body;
        Assert.Contains("python", body);
        Assert.Contains("Renamed", body);
    }

    [Fact]
    public async Task Events_seen_while_switched_off_are_never_sent()
    {
        _settings.Reporting.Inara.Enabled = false;
        Login("F1", "Alpha");
        Dock("Private");
        _settings.Reporting.Inara.Enabled = true;
        Dock("Public");
        await SettleAsync();
        Assert.DoesNotContain("Private", Assert.Single(_inara.Requests).Body);
    }

    [Fact]
    public async Task Nothing_is_sent_for_a_fabricated_commander_once_developer_mode_ends()
    {
        Login("F1", "Alpha");
        _suppressed = true;
        Login("F0", "Fabricated");
        _suppressed = false;
        Dock("Whose");
        await SettleAsync();
        Assert.Empty(_inara.Requests);

        Login("F1", "Alpha");
        Dock("Mine");
        await SettleAsync();
        Assert.DoesNotContain("Fabricated", Assert.Single(_inara.Requests).Body);
    }
}
