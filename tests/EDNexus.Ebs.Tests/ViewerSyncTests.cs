using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EDNexus.Ebs.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace EDNexus.Ebs.Tests;

/// <summary>
/// What viewers already watching end up with when a PubSub send fails or is never answered.
/// <c>ebs-worker/test/viewers.test.ts</c> asserts the same outcomes for the Worker.
/// </summary>
public sealed class ViewerSyncTests : IDisposable
{
    private const string Channel = "chan-viewers";
    private const string Verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";
    private const string Challenge = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM";
    private const string Redirect = "http://localhost:59123/callback";

    private readonly TempEbsDataDirectory _data = new();
    private readonly ScriptedPubSub _twitch = new();
    private readonly FakeTime _time = new();

    public void Dispose() => _data.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private EbsHostFactory CreateHost(string provider) => new(
        new() { ["Ebs:StorageProvider"] = provider, ["Ebs:DataDirectory"] = _data.Path },
        services: s =>
        {
            s.RemoveAll<ITwitchPubSubClient>();
            s.AddSingleton<ITwitchPubSubClient>(_twitch);
            s.RemoveAll<TimeProvider>();
            s.AddSingleton<TimeProvider>(_time);
        });

    private static T Hosted<T>(EbsHostFactory host) => host.Services.GetServices<IHostedService>().OfType<T>().Single();

    /// <summary>One pass of the background service, which otherwise waits a minute between passes.</summary>
    private static Task PassAsync(EbsHostFactory host) => Hosted<ViewerSyncBackgroundService>(host).RunOnceAsync(Ct);

    private static Task<HttpResponseMessage> PublishAsync(HttpClient client, string headline) =>
        client.PostAsJsonAsync("/api/update-state", new { state = new { headline } }, Ct);

    /// <summary>Completes a sign-in at <c>POST /oauth/token</c>, as the desktop app does.</summary>
    private async Task<HttpResponseMessage> SignInAsync(EbsHostFactory host)
    {
        var code = host.Tokens.CreateAuthorizationCode(
            new PendingBroadcasterAuth(Channel, "CMDR", "access", "refresh", _time.Now.AddHours(4), Challenge, Redirect, default), TimeSpan.FromMinutes(1));
        return await host.CreateClient().PostAsJsonAsync("/oauth/token", new { code, code_verifier = Verifier, redirect_uri = Redirect }, Ct);
    }

    private async Task AssertSettledAsync(EbsHostFactory host)
    {
        var before = _twitch.Sends;
        _time.Now += TimeSpan.FromHours(2);
        await PassAsync(host);
        Assert.Equal(before, _twitch.Sends);
    }

    public static TheoryData<string, string, bool> Endings()
    {
        var data = new TheoryData<string, string, bool>();
        foreach (var provider in new[] { "InMemory", "Sqlite" })
            foreach (var ending in new[] { "sign-out", "sign-in", "clear" })
                foreach (var answered in new[] { true, false })
                    data.Add(provider, ending, answered);
        return data;
    }

    [Theory]
    [MemberData(nameof(Endings))]
    public async Task An_offline_message_that_fails_is_sent_later_without_any_token(string provider, string ending, bool answered)
    {
        using var host = CreateHost(provider);
        var (client, token) = host.CreateBroadcasterClient(Channel);
        (await PublishAsync(client, "old")).EnsureSuccessStatusCode();
        _twitch.Next.Enqueue(answered ? ScriptedPubSub.Refuse : ScriptedPubSub.TimeOut);

        var response = ending switch
        {
            "sign-out" => await client.PostAsync("/oauth/revoke", null, Ct),
            "sign-in" => await SignInAsync(host),
            _ => await client.DeleteAsync("/api/update-state", Ct),
        };

        // A clear still says so, and that the snapshot is gone, so the desktop app retries it too; the others go through.
        Assert.Equal(ending == "clear" ? HttpStatusCode.BadGateway : HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(ending == "clear", response.Headers.Contains(ChannelStateClearing.SnapshotRemovedHeader));
        Assert.Equal(ending == "clear", host.Tokens.TryGetByToken(token, out _));
        Assert.Contains("old", _twitch.Showing);

        _time.Now += TimeSpan.FromMinutes(2);
        await PassAsync(host);

        Assert.Contains("offline", _twitch.Showing);
        await AssertSettledAsync(host);
    }

    [Fact]
    public async Task An_offline_message_still_owed_survives_a_restart()
    {
        using (var host = CreateHost("Sqlite"))
        {
            var (client, _) = host.CreateBroadcasterClient(Channel);
            (await PublishAsync(client, "old")).EnsureSuccessStatusCode();
            _twitch.Next.Enqueue(ScriptedPubSub.Refuse);
            (await client.PostAsync("/oauth/revoke", null, Ct)).EnsureSuccessStatusCode();
        }

        using var restarted = CreateHost("Sqlite");
        _ = restarted.Services;
        await PassAsync(restarted);

        Assert.Contains("offline", _twitch.Showing);
    }

    [Theory]
    [InlineData("InMemory")]
    [InlineData("Sqlite")]
    public async Task A_confirmed_clear_does_not_settle_a_publish_that_timed_out_which_Twitch_may_still_deliver(string provider)
    {
        using var host = CreateHost(provider);
        var (client, _) = host.CreateBroadcasterClient(Channel);
        _twitch.Next.Enqueue(ScriptedPubSub.TimeOut);
        Assert.Equal(HttpStatusCode.BadGateway, (await PublishAsync(client, "old")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/update-state", Ct)).StatusCode);
        _twitch.Deliver("""{"headline":"old"}""");

        await PassAsync(host);
        Assert.Contains("old", _twitch.Showing); // too early: it could be delivered again after this
        _time.Now += TimeSpan.FromMinutes(2);
        await PassAsync(host);

        Assert.Contains("offline", _twitch.Showing);
        await AssertSettledAsync(host);
    }

    [Theory]
    [InlineData("InMemory")]
    [InlineData("Sqlite")]
    public async Task A_later_publish_settles_an_earlier_failure(string provider)
    {
        using var host = CreateHost(provider);
        var (client, _) = host.CreateBroadcasterClient(Channel);
        _twitch.Next.Enqueue(ScriptedPubSub.Refuse);
        Assert.Equal(HttpStatusCode.BadGateway, (await client.DeleteAsync("/api/update-state", Ct)).StatusCode);
        (await PublishAsync(client, "new")).EnsureSuccessStatusCode();

        await AssertSettledAsync(host);
        Assert.Contains("new", _twitch.Showing);
    }

    [Theory]
    [InlineData("InMemory")]
    [InlineData("Sqlite")]
    public async Task Viewers_are_told_when_a_card_expires(string provider)
    {
        using var host = CreateHost(provider);
        var (client, _) = host.CreateBroadcasterClient(Channel);
        (await PublishAsync(client, "old")).EnsureSuccessStatusCode();
        _time.Now += TimeSpan.FromHours(25);
        // A viewer asking first must not make the store forget that there was a card.
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/initial-state/" + Channel, Ct)).StatusCode);

        Hosted<ChannelStatePruneBackgroundService>(host).RunOnce();
        _time.Now += TimeSpan.FromMinutes(2);
        await PassAsync(host);

        Assert.Contains("offline", _twitch.Showing);
        await AssertSettledAsync(host);
    }

    [Theory]
    [InlineData("InMemory")]
    [InlineData("Sqlite")]
    public async Task Retries_back_off_and_are_given_up_after_a_day(string provider)
    {
        using var host = CreateHost(provider);
        var (client, _) = host.CreateBroadcasterClient(Channel);
        _twitch.Fallback = ScriptedPubSub.Refuse;
        (await client.PostAsync("/oauth/revoke", null, Ct)).EnsureSuccessStatusCode();
        var start = _twitch.Sends;

        for (var minute = 0; minute < 25 * 60; minute++)
        {
            await PassAsync(host);
            _time.Now += TimeSpan.FromMinutes(1);
            if (minute == 9) Assert.InRange(_twitch.Sends - start, 1, 5);
        }

        Assert.InRange(_twitch.Sends - start, 20, 40);
        await AssertSettledAsync(host);
        Assert.Empty(host.Services.GetRequiredService<IViewerSyncStore>().GetDue(10));
    }

    [Theory]
    [InlineData("InMemory")]
    [InlineData("Sqlite")]
    public async Task One_channel_failing_does_not_hold_up_the_others(string provider)
    {
        using var host = CreateHost(provider);
        foreach (var channel in new[] { "chan-1", "chan-2" })
        {
            _twitch.Next.Enqueue(ScriptedPubSub.Refuse);
            (await host.CreateBroadcasterClient(channel).Client.PostAsync("/oauth/revoke", null, Ct)).EnsureSuccessStatusCode();
        }

        var before = _twitch.Sends;
        _twitch.Next.Enqueue(ScriptedPubSub.TimeOut);
        await PassAsync(host);

        Assert.Equal(before + 2, _twitch.Sends);
        Assert.Contains("offline", _twitch.Showing);
    }

    [Theory]
    [InlineData("InMemory")]
    [InlineData("Sqlite")]
    public void An_operation_settles_only_itself_and_those_that_are_over(string provider)
    {
        using var host = CreateHost(provider);
        var store = host.Services.GetRequiredService<IViewerSyncStore>();
        var older = store.Begin(Channel);
        var newer = store.Begin(Channel);

        store.End(newer);
        Assert.Null(store.BeginRetry(Channel)); // the older one may still be sending
        _time.Now += TimeSpan.FromMinutes(2);
        Assert.Equal(Channel, Assert.Single(store.GetDue(10)));

        var retry = store.BeginRetry(Channel);
        Assert.NotNull(retry);
        Assert.Equal(1, retry.Attempts);
        Assert.Equal(older.Since, retry.Since);
        Assert.Null(store.BeginRetry(Channel)); // taken over already
        store.End(older); // a late confirmation of what was taken over changes nothing
        _time.Now += TimeSpan.FromMinutes(2);
        Assert.Single(store.GetDue(10));
    }

    private sealed class FakeTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>Answers sends from <see cref="Next"/> in turn, then with <see cref="Fallback"/>, and knows what reached viewers.</summary>
    private sealed class ScriptedPubSub : ITwitchPubSubClient
    {
        public static readonly Func<PubSubBroadcastResult> Accept = () => PubSubBroadcastResult.Published;
        public static readonly Func<PubSubBroadcastResult> Refuse = () => PubSubBroadcastResult.Failed;
        /// <summary>What HttpClient throws when its own timeout passes.</summary>
        public static readonly Func<PubSubBroadcastResult> TimeOut = () => throw new TaskCanceledException("timed out", new TimeoutException());

        public Queue<Func<PubSubBroadcastResult>> Next { get; } = new();
        public Func<PubSubBroadcastResult> Fallback { get; set; } = Accept;
        public int Sends { get; private set; }
        public string? Showing { get; private set; }

        public void Deliver(string message) => Showing = message;

        public Task<PubSubBroadcastResult> BroadcastAsync(string broadcasterId, JsonElement state, CancellationToken cancellationToken)
        {
            Sends++;
            var result = (Next.TryDequeue(out var next) ? next : Fallback)();
            if (result == PubSubBroadcastResult.Published) Deliver(state.GetRawText());
            return Task.FromResult(result);
        }
    }
}
