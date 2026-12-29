using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using EDNexus.Ebs.Options;
using EDNexus.Ebs.Security;
using EDNexus.Ebs.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

namespace EDNexus.Ebs.Tests;

/// <summary>
/// Interleavings of operations that belong to different sign-ins, held open at their Twitch call.
/// <c>ebs-worker/test/ordering.test.ts</c> asserts the same outcomes for the Worker.
/// </summary>
public sealed class GrantOrderingTests : IDisposable
{
    private const string Channel = "chan-order";
    private const string Verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";
    private const string Challenge = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM";
    private const string Redirect = "http://localhost:59123/callback";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly TempEbsDataDirectory _data = new();
    private readonly GatedPubSub _pubSub = new();

    public void Dispose() => _data.Dispose();

    // ───── a refresh of an old grant that finishes after a new sign-in ─────

    private IBroadcasterTokenStore CreateStore(EbsStorageProvider provider) =>
        provider == EbsStorageProvider.Sqlite ? _data.CreateTokenStore() : new InMemoryBroadcasterTokenStore();

    private static TwitchTokenRefreshBackgroundService RefreshService(IBroadcasterTokenStore store, ITwitchOAuthClient twitch) =>
        new(store, twitch, Microsoft.Extensions.Options.Options.Create(new EbsOptions { TwitchTokenRefreshBufferMinutes = 60 }),
            TimeProvider.System, NullLogger<TwitchTokenRefreshBackgroundService>.Instance);

    [Theory]
    [InlineData(EbsStorageProvider.InMemory, true)]
    [InlineData(EbsStorageProvider.InMemory, false)]
    [InlineData(EbsStorageProvider.Sqlite, true)]
    [InlineData(EbsStorageProvider.Sqlite, false)]
    public async Task A_stale_refresh_changes_nothing_on_the_grant_that_replaced_its_own(EbsStorageProvider provider, bool succeeds)
    {
        var store = CreateStore(provider);
        store.IssueToken(Channel, "CMDR", "old-access", "old-refresh", DateTimeOffset.UtcNow.AddMinutes(1));
        var twitch = new GatedRefresh();

        var pass = RefreshService(store, twitch).RefreshDueTokensAsync(TestContext.Current.CancellationToken);
        await twitch.Entered.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);
        var expires = DateTimeOffset.UtcNow.AddHours(4);
        var current = store.IssueToken(Channel, "CMDR", "new-access", "new-refresh", expires);
        if (succeeds) twitch.Answer.SetResult(new TwitchTokenResponse { AccessToken = "stale-access", RefreshToken = "stale-refresh", ExpiresIn = 14400 });
        else twitch.Answer.SetException(new TwitchOAuthException("Invalid refresh token", 400));
        await pass;

        Assert.True(store.TryGetByToken(current.Token, out var found));
        Assert.True(found.IsTwitchGrantValid);
        Assert.Equal("new-access", found.TwitchAccessToken);
        Assert.Equal("new-refresh", found.TwitchRefreshToken);
        Assert.Equal(expires, found.TwitchExpiresAtUtc);
        Assert.Null(found.LastRefreshedAtUtc);
    }

    [Theory]
    [InlineData(EbsStorageProvider.InMemory)]
    [InlineData(EbsStorageProvider.Sqlite)]
    public async Task A_stale_rejection_does_not_invalidate_a_grant_an_overlapping_pass_already_refreshed(EbsStorageProvider provider)
    {
        var store = CreateStore(provider);
        var token = store.IssueToken(Channel, "CMDR", "access", "refresh", DateTimeOffset.UtcNow.AddMinutes(1)).Token;
        var twitch = new GatedRefresh();
        var service = RefreshService(store, twitch);

        var slow = service.RefreshDueTokensAsync(TestContext.Current.CancellationToken);
        await twitch.Entered.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);
        await service.RefreshDueTokensAsync(TestContext.Current.CancellationToken); // only the first call is held
        twitch.Answer.SetException(new TwitchOAuthException("Invalid refresh token", 400)); // already rotated
        await slow;

        Assert.True(store.TryGetByToken(token, out var found));
        Assert.True(found.IsTwitchGrantValid);
        Assert.Equal("fresh-access", found.TwitchAccessToken);
    }

    // ───── publishes, clears and sign-outs across sign-ins ─────

    private EbsHostFactory CreateHost(Action<IServiceCollection>? services = null) => new(services: s =>
    {
        s.RemoveAll<ITwitchPubSubClient>();
        s.AddSingleton<ITwitchPubSubClient>(_pubSub);
        services?.Invoke(s);
    });

    /// <summary>Completes a sign-in at <c>POST /oauth/token</c>, as the desktop app does.</summary>
    private static async Task<HttpClient> SignInAsync(EbsHostFactory host)
    {
        var code = host.Tokens.CreateAuthorizationCode(
            new PendingBroadcasterAuth(Channel, "CMDR", "access", "refresh", DateTimeOffset.UtcNow.AddHours(4), Challenge, Redirect, default),
            TimeSpan.FromMinutes(1));
        var client = host.CreateClient();
        var response = await client.PostAsJsonAsync("/oauth/token", new { code, code_verifier = Verifier, redirect_uri = Redirect });
        response.EnsureSuccessStatusCode();
        var issued = await response.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new("Bearer", issued.GetProperty("token").GetString());
        return client;
    }

    private static Task<HttpResponseMessage> PublishAsync(HttpClient client, string headline) =>
        client.PostAsJsonAsync("/api/update-state", new { state = new { headline } });

    private static async Task<string?> StoredHeadlineAsync(EbsHostFactory host)
    {
        var response = await host.CreateClient().GetAsync("/api/initial-state/" + Channel);
        return response.StatusCode == HttpStatusCode.NotFound
            ? null
            : (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("headline").GetString();
    }

    [Fact]
    public async Task An_old_publish_still_in_flight_at_a_new_sign_in_cannot_outlast_the_new_card()
    {
        using var host = CreateHost();
        var old = await SignInAsync(host);
        _pubSub.HoldNext();
        var stale = PublishAsync(old, "old");
        await _pubSub.Entered.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);

        var signIn = SignInAsync(host);
        _pubSub.Release.SetResult();
        await stale;
        var current = await signIn;
        (await PublishAsync(current, "new")).EnsureSuccessStatusCode();

        Assert.Equal("new", await StoredHeadlineAsync(host));
        Assert.Contains("new", _pubSub.Delivered[^1]);
    }

    [Fact]
    public async Task Signing_in_again_takes_down_the_card_of_the_sign_in_it_replaces()
    {
        using var host = CreateHost();
        var old = await SignInAsync(host);
        (await PublishAsync(old, "old")).EnsureSuccessStatusCode();

        await SignInAsync(host);

        Assert.Null(await StoredHeadlineAsync(host));
        Assert.Contains("offline", _pubSub.Delivered[^1]);
        // This 401 is what lets the desktop app drop a clear it still had queued for the old sign-in.
        Assert.Equal(HttpStatusCode.Unauthorized, (await old.DeleteAsync("/api/update-state", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Signing_in_sends_viewers_nothing_when_no_card_was_up()
    {
        using var host = CreateHost();
        await SignInAsync(host);
        await SignInAsync(host);

        Assert.Empty(_pubSub.Delivered);
    }

    [Theory]
    [InlineData("/oauth/revoke", "POST")]
    [InlineData("/api/update-state", "DELETE")]
    public async Task A_sign_out_or_clear_that_waited_while_a_new_sign_in_published_leaves_the_new_card(string path, string method)
    {
        // Counts the credential checks, so the test knows the old request has passed its first one.
        var spy = TokenStoreSpy.Around(new InMemoryBroadcasterTokenStore());
        using var host = CreateHost(s =>
        {
            s.RemoveAll<IBroadcasterTokenStore>();
            s.AddSingleton(spy);
        });
        var old = await SignInAsync(host);
        var checkedOnce = ((TokenStoreSpy)(object)spy).Checked;

        Task<HttpResponseMessage> stale;
        using (await host.Services.GetRequiredService<ChannelLocks>().AcquireAsync(Channel, TestContext.Current.CancellationToken))
        {
            stale = old.SendAsync(new HttpRequestMessage(new HttpMethod(method), path), TestContext.Current.CancellationToken);
            await checkedOnce.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);

            // The channel moves on to a new sign-in and its card before the old request gets its turn.
            host.Tokens.IssueToken(Channel, "CMDR", "access-2", "refresh-2", DateTimeOffset.UtcNow.AddHours(4));
            host.Services.GetRequiredService<IChannelStateStore>().Set(Channel, JsonSerializer.SerializeToElement(new { headline = "new" }));
        }
        await stale;

        Assert.Equal("new", await StoredHeadlineAsync(host));
        Assert.Empty(_pubSub.Delivered);
    }

    // ───── test doubles ─────

    /// <summary>Holds the first refresh until <see cref="Answer"/> is settled; later ones succeed at once.</summary>
    private sealed class GatedRefresh : ITwitchOAuthClient
    {
        private int _calls;
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<TwitchTokenResponse> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<TwitchTokenResponse> RefreshTokenAsync(string refreshToken, CancellationToken ct = default)
        {
            if (Interlocked.Increment(ref _calls) > 1)
                return Task.FromResult(new TwitchTokenResponse { AccessToken = "fresh-access", RefreshToken = "fresh-refresh", ExpiresIn = 14400 });
            Entered.SetResult();
            return Answer.Task;
        }

        public Task<TwitchTokenResponse> ExchangeAuthorizationCodeAsync(string code, string redirectUri, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<TwitchUser?> GetUserAsync(string accessToken, CancellationToken ct = default) => throw new NotSupportedException();
        public Task RevokeTokenAsync(string token, CancellationToken ct = default) => throw new NotSupportedException();
    }

    /// <summary>Records messages in the order they were delivered, and can hold one open.</summary>
    private sealed class GatedPubSub : ITwitchPubSubClient
    {
        private int _hold;
        private readonly List<string> _delivered = [];
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IReadOnlyList<string> Delivered { get { lock (_delivered) return _delivered.ToArray(); } }

        public void HoldNext() => Volatile.Write(ref _hold, 1);

        public async Task<PubSubBroadcastResult> BroadcastAsync(string broadcasterId, JsonElement state, CancellationToken cancellationToken)
        {
            var message = state.GetRawText();
            if (Interlocked.Exchange(ref _hold, 0) == 1)
            {
                Entered.SetResult();
                await Release.Task.WaitAsync(Timeout, cancellationToken);
            }

            lock (_delivered) _delivered.Add(message);
            return PubSubBroadcastResult.Published;
        }
    }

    /// <summary>Passes every call through, signalling once a token has been looked up.</summary>
    public class TokenStoreSpy : DispatchProxy
    {
        private IBroadcasterTokenStore _inner = null!;
        public TaskCompletionSource Checked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public static IBroadcasterTokenStore Around(IBroadcasterTokenStore inner)
        {
            var proxy = Create<IBroadcasterTokenStore, TokenStoreSpy>();
            ((TokenStoreSpy)(object)proxy)._inner = inner;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var result = targetMethod!.Invoke(_inner, args);
            if (targetMethod.Name == nameof(IBroadcasterTokenStore.TryGetByToken)) Checked.TrySetResult();
            return result;
        }
    }
}
