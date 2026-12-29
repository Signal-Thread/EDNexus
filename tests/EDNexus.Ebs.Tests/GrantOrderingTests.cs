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
}
