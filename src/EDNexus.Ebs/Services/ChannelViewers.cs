using System.Text.Json;

namespace EDNexus.Ebs.Services;

/// <summary>
/// Changes a channel's card and tells the viewers already watching. Every change is recorded in <see cref="IViewerSyncStore"/>
/// first, and stays there until Twitch has confirmed a message that says what is stored, so one that fails, is never
/// answered or dies with the process is sent again by <see cref="ViewerSyncBackgroundService"/>.
/// </summary>
/// <remarks>
/// Callers hold the channel's lock (<see cref="ChannelLocks"/>). No method takes a cancellation token: a client that
/// hangs up must not stop a change half way, and the PubSub client's own timeout bounds the wait.
/// </remarks>
public sealed class ChannelViewers(
    IChannelStateStore states,
    IViewerSyncStore sync,
    ITwitchPubSubClient pubSub,
    TimeProvider timeProvider,
    ILogger<ChannelViewers> logger)
{
    /// <summary>As long as the desktop app keeps retrying an offline message (<c>EbsCleanupQueue.MaxOfflineNotifyRetry</c>).</summary>
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromHours(24);

    /// <summary>Stores a card and shows it to viewers.</summary>
    public async Task<PubSubBroadcastResult> PublishAsync(string channelId, JsonElement state)
    {
        var telling = sync.Begin(channelId);
        states.Set(channelId, state);
        return await TellAsync(telling).ConfigureAwait(false);
    }

    /// <summary>
    /// Forgets the stored card, then tells viewers. The card is removed whatever PubSub does, since it is what leaks to
    /// future viewers; the result says whether those already watching were told, so the caller can decide whether that
    /// failure is worth a retry of its own.
    /// </summary>
    /// <returns>True when the offline message was delivered.</returns>
    public async Task<bool> ClearAsync(string channelId)
    {
        var telling = sync.Begin(channelId);
        states.Remove(channelId);
        return await TellAsync(telling).ConfigureAwait(false) == PubSubBroadcastResult.Published;
    }

    /// <summary>Another attempt at telling a channel's viewers what is stored, if that is still owed.</summary>
    public async Task ReconcileAsync(string channelId)
    {
        if (sync.BeginRetry(channelId) is not { } telling) return;
        var result = await TellAsync(telling).ConfigureAwait(false);
        if (result == PubSubBroadcastResult.Published || timeProvider.GetUtcNow() - telling.Since < GiveUpAfter) return;

        sync.End(telling);
        logger.LogError(
            "Gave up telling viewers of channel {ChannelId} what is stored after a day; the last attempt ended {Result}. An open card may be out of date until it is reloaded.",
            channelId, result);
    }

    private async Task<PubSubBroadcastResult> TellAsync(ViewerTelling telling)
    {
        var message = states.TryGet(telling.ChannelId, out var state) ? state : ChannelStateClearing.OfflineMessage;
        PubSubBroadcastResult result;
        try
        {
            result = await pubSub.BroadcastAsync(telling.ChannelId, message, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            var level = ex is HttpRequestException or OperationCanceledException ? LogLevel.Warning : LogLevel.Error;
            logger.Log(level, ex, "Twitch PubSub gave no answer for channel {ChannelId}.", telling.ChannelId);
            result = PubSubBroadcastResult.Unanswered;
        }

        try
        {
            if (result == PubSubBroadcastResult.Published)
            {
                sync.End(telling);
            }
            else
            {
                var now = timeProvider.GetUtcNow();
                // Twitch may yet deliver a message it did not answer for, so nothing may count as following it for a while.
                var over = result == PubSubBroadcastResult.Unanswered ? now + IViewerSyncStore.InFlight : now;
                // At the next pass after the operation itself; then after 1, 2, 4... minutes, up to an hour.
                var due = telling.Attempts == 0 ? now : now + TimeSpan.FromMinutes(Math.Min(60, Math.Pow(2, telling.Attempts - 1)));
                sync.Leave(telling, over, due > over ? due : over);
            }
        }
        catch (Exception ex)
        {
            // Twitch has answered, so the caller still gets that answer. The record stays, at worst costing a repeated message.
            logger.LogError(ex, "Could not save what viewers of channel {ChannelId} have been told.", telling.ChannelId);
        }

        return result;
    }
}
