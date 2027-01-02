using System.Net;
using System.Text;
using SignalThread.Elite.Inara;
using Xunit;

namespace EDNexus.Tests.Reporting;

public class InaraReadClientTests
{
    private static readonly InaraClientOptions Options = new() { AppName = "EDNexus.Tests", AppVersion = "1.0.0", IsBeingDeveloped = true };
    private static readonly InaraIdentity Identity = new() { ApiKey = "secret-key", CommanderName = "Jameson" };

    /// <summary>Wall clock and monotonic clock are separate so a test can step the wall clock backwards.</summary>
    private sealed class Clock : TimeProvider
    {
        private TimeSpan _mono = TimeSpan.FromHours(1);
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public void Advance(TimeSpan t) { Now += t; _mono += t; }
        public override DateTimeOffset GetUtcNow() => Now;
        public override long GetTimestamp() => _mono.Ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }

    private sealed class Handler : HttpMessageHandler
    {
        private readonly object _lock = new();
        public Queue<Func<HttpResponseMessage>> Replies { get; } = new();
        public List<string> Bodies { get; } = new();
        public Task? Hold { get; set; }
        public int Calls { get { lock (_lock) return Bodies.Count; } }
        public void Json(string json) => Replies.Enqueue(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        public void Status(HttpStatusCode code, TimeSpan? retryAfter = null) => Replies.Enqueue(() =>
        {
            var m = new HttpResponseMessage(code);
            if (retryAfter is { } ra) m.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(ra);
            return m;
        });

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = await request.Content!.ReadAsStringAsync(ct);
            lock (_lock) Bodies.Add(body);
            if (Hold is not null) await Hold.WaitAsync(ct);
            return Replies.Dequeue()();
        }
    }

    private static (InaraReadClient Client, Handler Handler, Clock Clock) Make(Func<bool>? enabled = null, InaraReadOptions? opts = null)
    {
        var h = new Handler();
        var c = new Clock();
        return (new InaraReadClient(Options, enabled ?? (() => true), new HttpClient(h), opts, c), h, c);
    }

    private static string Reply(string eventData, int status = 200)
        => $$"""{ "header": { "eventStatus": 200 }, "events": [ { "eventStatus": {{status}}, "eventData": {{eventData}} } ] }""";

    private const string ProfileJson = """
        { "commanderName": "Jameson", "userName": "Jameson", "inaraURL": "https://inara.cz/cmdr/1/",
          "commanderSquadron": { "SquadronID": 7, "SquadronName": "Some Squad", "SquadronMembersCount": 42, "SquadronMemberRank": "Leader", "inaraURL": "https://inara.cz/squadron/7/" },
          "commanderMainShip": { "shipType": "Anaconda", "shipName": "Big One", "shipIdent": "AB-1", "shipRole": "Combat" },
          "preferredPowerName": "Zachary Hudson",
          "commanderRanksPilot": [ { "rankName": "combat", "rankValue": 5, "rankProgress": 0.5 }, "junk" ] }
        """;

    private static readonly TimeSpan Expired = TimeSpan.FromMinutes(11); // past the 10 minute profile TTL

    /// <summary>Primes the cache with a profile, then lets it expire (still inside the 40 minute stale window).</summary>
    private static async Task<(InaraReadClient Client, Handler Handler, Clock Clock)> MakeWithExpiredProfile(InaraReadOptions? opts = null)
    {
        var made = Make(opts: opts);
        made.Handler.Json(Reply(ProfileJson));
        Assert.True((await made.Client.GetCommanderProfileAsync(Identity)).HasValue);
        made.Clock.Advance(Expired);
        return made;
    }

    [Fact]
    public async Task Profile_parses_and_sends_query_with_key()
    {
        var (client, h, _) = Make();
        h.Json(Reply(ProfileJson));

        var r = await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);

        Assert.True(r.HasValue);
        Assert.Equal(new InaraSquadron(7, "Some Squad", 42, "Leader", "https://inara.cz/squadron/7/"), r.Value!.Squadron);
        Assert.Equal(new InaraMainShip("Anaconda", "Big One", "AB-1", "Combat"), r.Value.MainShip);
        Assert.Equal("Zachary Hudson", r.Value.Power);
        var rank = Assert.Single(r.Value.Ranks);
        Assert.Equal(5, rank.Value);
        Assert.Equal(TimeSpan.Zero, r.Age);
        Assert.NotNull(r.FetchedAt);
        Assert.Contains("\"eventName\":\"getCommanderProfile\"", h.Bodies[0]);
        Assert.Contains("\"APIkey\":\"secret-key\"", h.Bodies[0]);
        Assert.Contains("\"searchName\":\"Jameson\"", h.Bodies[0]);
        Assert.DoesNotContain("commanderFrontierID", h.Bodies[0]); // null is omitted, not sent
    }

    [Fact]
    public async Task Second_call_is_served_from_cache_until_ttl_expires()
    {
        var (client, h, clock) = Make();
        h.Json(Reply(ProfileJson));
        h.Json(Reply(ProfileJson));

        await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        var cached = await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        Assert.True(cached.FromCache);
        Assert.False(cached.IsStale);
        Assert.Equal(1, h.Calls);

        clock.Advance(Expired);
        var fresh = await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        Assert.False(fresh.FromCache);
        Assert.Equal(2, h.Calls);
    }

    [Fact]
    public async Task Case_and_whitespace_variants_share_one_cache_entry()
    {
        var (client, h, _) = Make();
        h.Json(Reply(ProfileJson));

        await client.GetCommanderProfileAsync(Identity, "Sol", TestContext.Current.CancellationToken);
        var again = await client.GetCommanderProfileAsync(Identity, "  sOL ", TestContext.Current.CancellationToken);
        var umlaut1 = await client.GetCommanderProfileAsync(Identity, "Ünïcode", TestContext.Current.CancellationToken); // new key: limited locally
        Assert.True(again.FromCache);
        Assert.Equal(1, h.Calls);
        Assert.Equal(InaraReadStatus.RateLimited, umlaut1.Status);
        Assert.Contains("\"searchName\":\"Sol\"", h.Bodies[0]); // trimmed, original case sent
    }

    [Fact]
    public async Task Blank_names_are_rejected_locally()
    {
        var (client, h, _) = Make();
        Assert.Equal(InaraReadStatus.Error, (await client.GetCommanderProfileAsync(Identity, "   ", TestContext.Current.CancellationToken)).Status);
        Assert.Equal(InaraReadStatus.Error, (await client.GetCommanderProfileAsync(Identity, new string('x', 200), TestContext.Current.CancellationToken)).Status);
        Assert.Equal(0, h.Calls);
    }

    [Fact]
    public async Task Disabled_gate_or_missing_key_makes_no_request()
    {
        var (off, h1, _) = Make(() => false);
        Assert.Equal(InaraReadStatus.Disabled, (await off.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken)).Status);
        Assert.Equal(0, h1.Calls);

        var (on, h2, _) = Make();
        var blank = new InaraIdentity { ApiKey = " ", CommanderName = "J" };
        Assert.Equal(InaraReadStatus.Disabled, (await on.GetCommunityGoalsAsync(blank, TestContext.Current.CancellationToken)).Status);
        Assert.Equal(0, h2.Calls);
    }

    [Fact]
    public async Task Gate_turning_off_serves_no_cached_data_even_after_it_turns_back_on()
    {
        var enabled = true;
        var (client, h, clock) = Make(() => enabled);
        h.Json(Reply(ProfileJson));
        Assert.True((await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken)).HasValue);

        enabled = false;
        var off = await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        Assert.Equal(InaraReadStatus.Disabled, off.Status);
        Assert.Null(off.Value);

        enabled = true; // cache was cleared when consent was withdrawn: this is a live request again
        clock.Advance(TimeSpan.FromSeconds(31));
        h.Json(Reply(ProfileJson));
        var back = await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        Assert.False(back.FromCache);
        Assert.Equal(2, h.Calls);
    }

    [Fact]
    public void Endpoint_must_be_https_or_loopback()
    {
        var bad = new InaraClientOptions { AppName = "x", AppVersion = "1", Endpoint = "http://inara.cz/inapi/v1/" };
        Assert.Throws<ArgumentException>(() => new InaraReadClient(bad, () => true));
        var local = new InaraClientOptions { AppName = "x", AppVersion = "1", Endpoint = "http://localhost:5000/" };
        new InaraReadClient(local, () => true).Dispose();
    }

    [Fact]
    public async Task Local_limiter_is_per_api_key()
    {
        var (client, h, clock) = Make();
        h.Json(Reply(ProfileJson));
        h.Json(Reply("[]"));
        h.Json(Reply("[]"));

        await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        var limited = await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken);
        Assert.Equal(InaraReadStatus.RateLimited, limited.Status);
        Assert.Equal(1, h.Calls);

        var other = new InaraIdentity { ApiKey = "other-key", CommanderName = "Other" };
        Assert.Equal(InaraReadStatus.Ok, (await client.GetCommunityGoalsAsync(other, TestContext.Current.CancellationToken)).Status); // different key, own slot
        Assert.Equal(2, h.Calls);

        clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal(InaraReadStatus.Ok, (await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task Concurrent_identical_queries_share_one_live_request()
    {
        var (client, h, _) = Make();
        var release = new TaskCompletionSource();
        h.Hold = release.Task;
        h.Json(Reply(ProfileJson));

        var a = client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        var b = client.GetCommanderProfileAsync(Identity, " JAMESON ", TestContext.Current.CancellationToken);
        var other = await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken); // different query, same key: still within the 30s slot
        Assert.Equal(InaraReadStatus.RateLimited, other.Status);
        release.SetResult();

        Assert.True((await a).HasValue);
        Assert.True((await b).HasValue);
        Assert.Equal(1, h.Calls);
    }

    [Fact]
    public async Task Http_429_honours_retry_after_and_serves_stale_cache()
    {
        var (client, h, clock) = await MakeWithExpiredProfile();
        h.Status(HttpStatusCode.TooManyRequests, TimeSpan.FromMinutes(5));

        var r = await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        Assert.True(r.HasValue);
        Assert.True(r.IsStale);
        Assert.Equal(TimeSpan.FromMinutes(5), r.RetryAfter);
        Assert.True(r.Age >= Expired);

        // Still cooling down: no further request.
        clock.Advance(TimeSpan.FromMinutes(1));
        await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        Assert.Equal(2, h.Calls);
    }

    [Fact]
    public async Task Huge_retry_after_is_clamped_and_a_shorter_one_never_shortens_a_longer_cooldown()
    {
        var (client, h, clock) = Make();
        h.Status(HttpStatusCode.TooManyRequests, TimeSpan.FromSeconds(99_999_999));
        var r = await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken);
        Assert.Equal(InaraReadStatus.RateLimited, r.Status);
        Assert.Equal(TimeSpan.FromHours(1), r.RetryAfter);

        clock.Advance(TimeSpan.FromMinutes(59));
        Assert.Equal(InaraReadStatus.RateLimited, (await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken)).Status);
        Assert.Equal(1, h.Calls);

        clock.Advance(TimeSpan.FromMinutes(2));
        h.Json(Reply("[ { \"communitygoalName\": \"E\" } ]"));
        Assert.Equal(InaraReadStatus.Ok, (await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task Retry_after_http_date_is_honoured()
    {
        var (client, h, clock) = Make();
        h.Replies.Enqueue(() =>
        {
            var m = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            m.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(clock.Now + TimeSpan.FromMinutes(7));
            return m;
        });
        var r = await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken);
        Assert.Equal(TimeSpan.FromMinutes(7), r.RetryAfter);
    }

    [Fact]
    public async Task Backwards_wall_clock_does_not_extend_freshness_or_cooldown()
    {
        var (client, h, clock) = Make();
        h.Json(Reply(ProfileJson));
        h.Json(Reply(ProfileJson));
        await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);

        clock.Now -= TimeSpan.FromHours(5); // NTP step / user change; monotonic time is unaffected
        clock.Advance(Expired);
        var r = await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        Assert.False(r.FromCache); // expired by monotonic time, not still "fresh" for 5 more hours
        Assert.Equal(2, h.Calls);

        h.Status(HttpStatusCode.TooManyRequests, TimeSpan.FromMinutes(2));
        clock.Advance(TimeSpan.FromMinutes(11));
        await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken); // 429, cooldown 2 min
        clock.Now -= TimeSpan.FromHours(5);
        clock.Advance(TimeSpan.FromMinutes(3));
        h.Json(Reply(ProfileJson));
        Assert.Equal(InaraReadStatus.Ok, (await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken)).Status); // not locked out for 5 hours
    }

    [Fact]
    public async Task Rate_limit_wording_in_header_or_event_is_RateLimited_with_cooldown()
    {
        var (client, h, clock) = Make();
        h.Json("""{ "header": { "eventStatus": 400, "eventStatusText": "Too many requests" } }""");
        var r = await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken);
        Assert.Equal(InaraReadStatus.RateLimited, r.Status);
        Assert.Equal(TimeSpan.FromMinutes(2), r.RetryAfter);

        clock.Advance(TimeSpan.FromMinutes(3));
        h.Json("""{ "header": { "eventStatus": 200 }, "events": [ { "eventStatus": 400, "eventStatusText": "Rate limit exceeded" } ] }""");
        var ev = await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken);
        Assert.Equal(InaraReadStatus.RateLimited, ev.Status);
        Assert.Equal(TimeSpan.FromMinutes(2), ev.RetryAfter);
    }

    [Fact]
    public async Task Bad_key_is_Rejected_and_key_never_appears_in_message()
    {
        var (client, h, _) = Make();
        h.Json("""{ "header": { "eventStatus": 400, "eventStatusText": "Invalid API key" } }""");
        var r = await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken);
        Assert.Equal(InaraReadStatus.Rejected, r.Status);
        Assert.Null(r.RetryAfter);
        Assert.DoesNotContain("secret-key", r.Message);
    }

    [Fact]
    public async Task Http_4xx_is_Rejected_and_5xx_is_Error()
    {
        var (client, h, clock) = Make();
        h.Status(HttpStatusCode.BadRequest);
        Assert.Equal(InaraReadStatus.Rejected, (await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken)).Status);
        clock.Advance(TimeSpan.FromSeconds(31));
        h.Status(HttpStatusCode.ServiceUnavailable, TimeSpan.FromMinutes(4));
        var r = await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken);
        Assert.Equal(InaraReadStatus.Error, r.Status);
        Assert.Equal(TimeSpan.FromMinutes(4), r.RetryAfter);
        clock.Advance(TimeSpan.FromMinutes(1)); // the 5xx Retry-After keeps the limiter closed
        Assert.Equal(InaraReadStatus.RateLimited, (await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task Stale_profile_is_served_on_5xx()
    {
        var (client, h, _) = await MakeWithExpiredProfile();
        h.Status(HttpStatusCode.BadGateway);
        var r = await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        Assert.True(r.HasValue);
        Assert.True(r.IsStale);
        Assert.Equal("HTTP 502", r.Message);
    }

    [Theory]
    [InlineData("<html>maintenance</html>")]
    [InlineData("[]")]
    [InlineData("""{ "header": { "eventStatus": 200 }, "events": [ { "eventStatus": 200, "eventData": { "wrapper": { "commanderName": "x" } } } ] }""")]
    public async Task Stale_profile_is_served_when_the_refresh_does_not_parse(string badBody)
    {
        var (client, h, _) = await MakeWithExpiredProfile();
        h.Json(badBody);
        var r = await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        Assert.True(r.HasValue);
        Assert.True(r.IsStale);
        Assert.Equal("Some Squad", r.Value!.Squadron?.Name);
    }

    [Fact]
    public async Task Stale_data_past_MaxStale_is_not_served()
    {
        var (client, h, clock) = await MakeWithExpiredProfile(new InaraReadOptions { MaxStale = TimeSpan.FromMinutes(30) });
        clock.Advance(TimeSpan.FromMinutes(25)); // age 36 min > 30
        h.Status(HttpStatusCode.BadGateway);
        var r = await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        Assert.Equal(InaraReadStatus.Error, r.Status);
        Assert.Null(r.Value);
    }

    [Fact]
    public async Task NotFound_204_evicts_the_cache_so_stale_data_cannot_resurrect_it()
    {
        var (client, h, clock) = await MakeWithExpiredProfile();
        h.Json("""{ "header": { "eventStatus": 200 }, "events": [ { "eventStatus": 204, "eventStatusText": "not found" } ] }""");
        Assert.Equal(InaraReadStatus.NotFound, (await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken)).Status);

        clock.Advance(TimeSpan.FromSeconds(5)); // inside the limiter window: would have fallen back to the old profile
        var again = await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        Assert.Equal(InaraReadStatus.RateLimited, again.Status);
        Assert.Null(again.Value);
    }

    [Fact]
    public async Task Cancellation_returns_Cancelled_and_does_not_fail_other_callers()
    {
        var (client, h, _) = Make();
        var release = new TaskCompletionSource();
        h.Hold = release.Task;
        h.Json(Reply(ProfileJson));
        using var cts = new CancellationTokenSource();

        var cancelled = client.GetCommanderProfileAsync(Identity, null, cts.Token);
        var other = client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        cts.Cancel();
        Assert.Equal(InaraReadStatus.Cancelled, (await cancelled).Status);

        release.SetResult();
        Assert.True((await other).HasValue);
    }

    [Fact]
    public async Task Disposing_during_a_request_cancels_it()
    {
        var (client, h, _) = Make();
        h.Hold = new TaskCompletionSource().Task; // never completes
        var pending = client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        client.Dispose();
        Assert.Equal(InaraReadStatus.Cancelled, (await pending).Status);
    }

    [Fact]
    public async Task Oversized_response_is_rejected()
    {
        var (client, h, _) = Make(opts: new InaraReadOptions { MaxResponseBytes = 2048 });
        h.Json(Reply("[ " + string.Join(",", Enumerable.Repeat("{ \"communitygoalName\": \"AAAAAAAAAAAAAAAA\" }", 200)) + " ]"));
        var r = await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken);
        Assert.Equal(InaraReadStatus.Error, r.Status);
        Assert.Equal("response too large", r.Message);
    }

    [Fact]
    public async Task Server_status_text_is_capped_and_control_characters_stripped()
    {
        var (client, h, _) = Make();
        h.Json("{ \"header\": { \"eventStatus\": 500, \"eventStatusText\": \"bad\\nline " + new string('x', 5000) + "\" } }");
        var r = await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken);
        Assert.Equal(InaraReadStatus.Error, r.Status);
        Assert.True(r.Message!.Length <= 200);
        Assert.DoesNotContain('\n', r.Message);
    }

    [Theory]
    [InlineData("""{ "goals": [ { "communitygoalName": "E" } ] }""")]            // wrapper object
    [InlineData("""[ { "foo": 1 }, { "bar": 2 } ]""")]                           // unknown keys
    public async Task Guessed_shape_that_does_not_match_is_an_error_and_is_not_cached(string eventData)
    {
        var (client, h, clock) = Make();
        h.Json(Reply(eventData));
        var r = await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken);
        Assert.Equal(InaraReadStatus.Error, r.Status);
        Assert.Null(r.Value);

        clock.Advance(TimeSpan.FromSeconds(31)); // not cached: a retry goes live instead of replaying junk for 15 minutes
        h.Json(Reply("""[ { "communitygoalName": "E" } ]"""));
        Assert.Equal(InaraReadStatus.Ok, (await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken)).Status);
        Assert.Equal(2, h.Calls);
    }

    [Fact]
    public async Task Profile_with_no_recognised_fields_is_an_error()
    {
        var (client, h, _) = Make();
        h.Json(Reply("""{ "something": "else" }"""));
        Assert.Equal(InaraReadStatus.Error, (await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken)).Status);
    }

    [Theory]
    [InlineData(""" "isCompleted": true, """, true)]
    [InlineData(""" "isCompleted": false, """, false)]
    [InlineData("", null)]
    [InlineData(""" "isCompleted": null, """, null)]
    [InlineData(""" "isCompleted": "yes", """, null)]
    [InlineData(""" "isCompleted": 1, """, null)]
    public async Task Goal_completion_is_unknown_unless_Inara_says(string field, bool? expected)
    {
        var (client, h, _) = Make();
        h.Json(Reply("[ { " + field + " \"communitygoalName\": \"G\" } ]"));
        var r = await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken);
        Assert.Equal(expected, Assert.Single(r.Value!).IsCompleted);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(202)] // "there may be multiple results"
    public async Task Someone_elses_profile_has_a_value_but_no_commander_name(int status)
    {
        var (client, h, _) = Make();
        h.Json(Reply("""{ "userID": 5, "userName": "JamesonFan", "inaraURL": "https://inara.cz/cmdr/5/", "otherNamesFound": [ "Jameson 2" ] }""", status));
        var r = await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        Assert.True(r.HasValue);
        Assert.Null(r.Value!.CommanderName);
        Assert.Equal("JamesonFan", r.Value.InaraName);
        Assert.Equal(["Jameson 2"], r.Value.OtherNamesFound);
    }

    public static TheoryData<string> RepliesThatQuoteTheKey => new(
        """{ "header": { "eventStatus": 400, "eventStatusText": "Bad key secret-key" } }""",
        """{ "header": { "eventStatus": 500, "eventStatusText": "Bad key SECRET-KEY, secret-key" } }""",
        """{ "header": { "eventStatus": 200 }, "events": [ { "eventStatus": 400, "eventStatusText": "Bad key secret-key" } ] }""",
        """{ "header": { "eventStatus": 200 }, "events": [ { "eventStatus": 204, "eventStatusText": "Nothing for secret-key" } ] }""",
        // the 200 character cut falls inside the key
        "{ \"header\": { \"eventStatus\": 500, \"eventStatusText\": \"" + new string('x', 195) + "secret-key\" } }");

    [Theory]
    [MemberData(nameof(RepliesThatQuoteTheKey))]
    public async Task A_quoted_key_never_reaches_the_message(string reply)
    {
        var (client, h, _) = Make();
        h.Json(reply);
        var r = await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        Assert.Contains("***", r.Message);
        Assert.DoesNotContain("secre", r.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_quoted_key_never_reaches_the_message_of_a_stale_result_or_an_exception()
    {
        var (client, h, clock) = await MakeWithExpiredProfile();
        h.Json("""{ "header": { "eventStatus": 400, "eventStatusText": "Bad key secret-key" } }""");
        var stale = await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        Assert.True(stale.IsStale);
        Assert.Equal("Bad key ***", stale.Message);

        clock.Advance(TimeSpan.FromMinutes(1));
        h.Replies.Enqueue(() => throw new HttpRequestException("failed for secret-key"));
        var thrown = await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        Assert.Equal("failed for ***", thrown.Message);
    }

    [Fact]
    public async Task Names_that_come_close_are_an_answer_too()
    {
        var (client, h, _) = Make();
        h.Json(Reply("""{ "otherNamesFound": [ "Jameson 2", "Jamesone", 7 ] }"""));
        var r = await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        Assert.Equal(["Jameson 2", "Jamesone"], r.Value!.OtherNamesFound);
        Assert.Null(r.Value.CommanderName);
        Assert.Null(r.Value.Squadron);
    }

    [Fact]
    public async Task Empty_list_is_a_valid_answer_and_null_data_is_NotFound()
    {
        var (client, h, clock) = Make();
        h.Json(Reply("[]"));
        var empty = await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken);
        Assert.True(empty.HasValue);
        Assert.Empty(empty.Value!);

        clock.Advance(TimeSpan.FromMinutes(20));
        h.Json(Reply("null"));
        Assert.Equal(InaraReadStatus.NotFound, (await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task Community_goals_parse_the_documented_fields()
    {
        var (client, h, _) = Make();
        h.Json(Reply("""
            [ { "communitygoalName": "Defend Foo", "starsystemName": "Foo", "stationName": "Foo Hub",
                "goalExpiry": "2026-02-01T16:00:00+01:00", "tierReached": 3, "tierMax": 8, "contributorsNum": 1200,
                "contributionsTotal": 9876543210, "isCompleted": false, "lastUpdate": "2026-01-30T10:00:00+01:00",
                "goalObjectiveText": "Deliver", "goalRewardText": "Credits", "goalDescriptionText": "Story",
                "inaraURL": "https://inara.cz/goal/1/" },
              7, {}, { "communitygoalName": "Bare" } ]
            """));

        var goals = (await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken)).Value!;

        Assert.Equal(2, goals.Count); // rows that aren't goals are skipped
        Assert.Equal(new InaraCommunityGoal("Defend Foo", "Foo", "Foo Hub", new(2026, 2, 1, 16, 0, 0, TimeSpan.FromHours(1)), 3, 8,
            1200, 9876543210, false, new(2026, 1, 30, 10, 0, 0, TimeSpan.FromHours(1)), "Deliver", "Credits", "Story", "https://inara.cz/goal/1/"), goals[0]);
        Assert.Null(goals[1].TierReached);
        Assert.Null(goals[1].Expires);
        Assert.Null(goals[1].IsCompleted); // not "still running"
        Assert.Contains("\"eventData\":[]", h.Bodies[0]);
    }

    [Fact]
    public async Task Cache_evicts_the_oldest_entry_beyond_MaxCacheEntries()
    {
        var (client, h, clock) = Make(opts: new InaraReadOptions { MaxCacheEntries = 1 });
        h.Json(Reply(ProfileJson));
        h.Json(Reply("[]"));
        h.Json(Reply(ProfileJson));

        await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        clock.Advance(TimeSpan.FromSeconds(31));
        await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken); // evicts the profile
        clock.Advance(TimeSpan.FromSeconds(31));
        var again = await client.GetCommanderProfileAsync(Identity, ct: TestContext.Current.CancellationToken);
        Assert.False(again.FromCache);
        Assert.Equal(3, h.Calls);
    }

    [Fact]
    public async Task Event_204_is_NotFound_and_garbage_or_network_failure_never_throws()
    {
        var (client, h, clock) = Make();
        h.Json("""{ "header": { "eventStatus": 200 }, "events": [ { "eventStatus": 204, "eventStatusText": "not found" } ] }""");
        Assert.Equal(InaraReadStatus.NotFound, (await client.GetCommanderProfileAsync(Identity, "nobody", TestContext.Current.CancellationToken)).Status);

        clock.Advance(TimeSpan.FromMinutes(1));
        h.Json("<html>nope</html>");
        Assert.Equal(InaraReadStatus.Error, (await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken)).Status);

        clock.Advance(TimeSpan.FromMinutes(1));
        h.Replies.Enqueue(() => throw new HttpRequestException("boom"));
        Assert.Equal(InaraReadStatus.Error, (await client.GetCommunityGoalsAsync(Identity, TestContext.Current.CancellationToken)).Status);
    }
}
