using EDNexus.Ebs.Services;

namespace EDNexus.Ebs.Tests;

internal static class TokenStoreTestExtensions
{
    /// <summary>The <see cref="BroadcasterToken.GrantVersion"/> a channel's grant has now.</summary>
    public static string CurrentGrant(this IBroadcasterTokenStore store, string channelId) =>
        store.GetAllTokens().Single(t => t.ChannelId == channelId).GrantVersion;

    /// <summary>Marks a channel's current grant invalid, as a refresh Twitch rejected would.</summary>
    public static void InvalidateGrant(this IBroadcasterTokenStore store, string channelId) =>
        Assert.True(store.MarkTwitchGrantInvalid(channelId, store.CurrentGrant(channelId)));
}
