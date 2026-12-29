using EDNexus.Ebs.Security;

namespace EDNexus.Ebs.Services;

/// <summary>
/// Process-local, in-memory implementation of <see cref="IBroadcasterTokenStore"/>. Sufficient for a
/// throwaway local run or tests (<c>Ebs:StorageProvider = InMemory</c>): every broadcaster token is
/// lost on restart. Production uses <see cref="SqliteBroadcasterTokenStore"/>.
/// </summary>
public sealed class InMemoryBroadcasterTokenStore : IBroadcasterTokenStore
{
    /// <summary>Guards <see cref="_byChannel"/>. Records in it are replaced, never changed, so a reader keeps what it read.</summary>
    private readonly Lock _gate = new();
    private readonly Dictionary<string, BroadcasterToken> _byChannel = new(StringComparer.Ordinal);
    private readonly OAuthPendingState _pending;
    private readonly TimeProvider _timeProvider;

    public InMemoryBroadcasterTokenStore(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _pending = new OAuthPendingState(_timeProvider);
    }

    /// <inheritdoc />
    public string CreateSession(string desktopRedirectUri, string desktopState, string codeChallenge, TimeSpan ttl) =>
        _pending.CreateSession(desktopRedirectUri, desktopState, codeChallenge, ttl);

    /// <inheritdoc />
    public bool TryConsumeSession(string sessionId, out OAuthPendingSession session) => _pending.TryConsumeSession(sessionId, out session);

    /// <inheritdoc />
    public string CreateAuthorizationCode(PendingBroadcasterAuth auth, TimeSpan ttl) => _pending.CreateAuthorizationCode(auth, ttl);

    /// <inheritdoc />
    public bool TryConsumeAuthorizationCode(string code, out PendingBroadcasterAuth auth) => _pending.TryConsumeAuthorizationCode(code, out auth);

    /// <inheritdoc />
    public BroadcasterToken IssueToken(string channelId, string username, string twitchAccessToken, string twitchRefreshToken, DateTimeOffset twitchExpiresAtUtc)
    {
        var record = new BroadcasterToken
        {
            Token = OpaqueToken.Generate(),
            ChannelId = channelId,
            Username = username,
            TwitchAccessToken = twitchAccessToken,
            TwitchRefreshToken = twitchRefreshToken,
            TwitchExpiresAtUtc = twitchExpiresAtUtc,
            CreatedAtUtc = _timeProvider.GetUtcNow(),
            GrantVersion = NewGrantVersion(),
        };

        // Replaces any prior record, and with it the prior token: one live credential per broadcaster.
        lock (_gate) _byChannel[channelId] = record;
        return record;
    }

    /// <inheritdoc />
    public bool TryGetByToken(string token, out BroadcasterToken record)
    {
        lock (_gate) record = _byChannel.Values.FirstOrDefault(r => r.Token == token)!;
        return record is not null;
    }

    /// <inheritdoc />
    public bool UpdateTwitchTokens(string channelId, string grantVersion, string twitchAccessToken, string twitchRefreshToken, DateTimeOffset twitchExpiresAtUtc) =>
        Replace(channelId, grantVersion, current => new BroadcasterToken
        {
            Token = current.Token,
            ChannelId = current.ChannelId,
            Username = current.Username,
            TwitchAccessToken = twitchAccessToken,
            TwitchRefreshToken = twitchRefreshToken,
            TwitchExpiresAtUtc = twitchExpiresAtUtc,
            CreatedAtUtc = current.CreatedAtUtc,
            LastRefreshedAtUtc = _timeProvider.GetUtcNow(),
            GrantVersion = NewGrantVersion(),
        });

    /// <inheritdoc />
    public bool MarkTwitchGrantInvalid(string channelId, string grantVersion) =>
        Replace(channelId, grantVersion, current => new BroadcasterToken
        {
            Token = current.Token,
            ChannelId = current.ChannelId,
            Username = current.Username,
            TwitchAccessToken = current.TwitchAccessToken,
            TwitchRefreshToken = current.TwitchRefreshToken,
            TwitchExpiresAtUtc = current.TwitchExpiresAtUtc,
            IsTwitchGrantValid = false,
            CreatedAtUtc = current.CreatedAtUtc,
            LastRefreshedAtUtc = current.LastRefreshedAtUtc,
            GrantVersion = current.GrantVersion,
        });

    /// <inheritdoc />
    public IReadOnlyCollection<BroadcasterToken> GetAllTokens()
    {
        lock (_gate) return _byChannel.Values.ToList();
    }

    /// <inheritdoc />
    public bool Revoke(string token)
    {
        lock (_gate)
            return TryGetByToken(token, out var record) && _byChannel.Remove(record.ChannelId);
    }

    private bool Replace(string channelId, string grantVersion, Func<BroadcasterToken, BroadcasterToken> change)
    {
        lock (_gate)
        {
            if (!_byChannel.TryGetValue(channelId, out var current) || current.GrantVersion != grantVersion) return false;
            _byChannel[channelId] = change(current);
            return true;
        }
    }

    private static string NewGrantVersion() => Guid.NewGuid().ToString("N");
}
