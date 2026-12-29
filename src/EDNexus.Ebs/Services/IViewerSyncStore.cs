namespace EDNexus.Ebs.Services;

/// <summary>One operation that is telling a channel's viewers something. See <see cref="IViewerSyncStore"/>.</summary>
/// <param name="Since">When the change was made that viewers should know of.</param>
/// <param name="Attempts">Background attempts so far.</param>
public sealed record ViewerTelling(string ChannelId, string OperationId, DateTimeOffset Since, int Attempts);

/// <summary>
/// Remembers operations after which viewers already watching may be shown something other than what
/// <see cref="IChannelStateStore"/> holds. Recorded before the change is made and Twitch is told, and forgotten once a
/// send of what is stored has been confirmed; <see cref="ViewerSyncBackgroundService"/> re-sends for whatever is left.
/// No token is involved, as the usual reason for a leftover is that the sign-in behind it has ended.
/// </summary>
/// <remarks>
/// Kept per operation, not per channel, because an operation can only vouch for its own messages: a clear whose offline
/// message arrived says nothing about an older publish Twitch never answered for, which may be delivered after it. So
/// an operation forgets only itself, and takes over only operations that are over, whose messages its own is certain to
/// follow. <c>ebs-worker/src/db/viewers.ts</c> keeps the same records.
/// </remarks>
public interface IViewerSyncStore
{
    /// <summary>How long an operation's messages may still be on their way: past the 10-second PubSub timeout, plus time for Twitch to deliver a message it never answered for.</summary>
    static readonly TimeSpan InFlight = TimeSpan.FromMinutes(1);

    /// <summary>Records an operation, taking over the channel's operations that are over.</summary>
    ViewerTelling Begin(string channelId);

    /// <summary>Takes over the channel's leftover operations for another attempt. Null when there are none that are over.</summary>
    ViewerTelling? BeginRetry(string channelId);

    /// <summary>Forgets this operation, and only this one: viewers have been told, or there is no more point in trying.</summary>
    void End(ViewerTelling telling);

    /// <summary>Leaves the operation for a background attempt at <paramref name="dueAt"/>. Until <paramref name="inFlightUntil"/> Twitch may yet deliver one of its messages.</summary>
    void Leave(ViewerTelling telling, DateTimeOffset inFlightUntil, DateTimeOffset dueAt);

    /// <summary>Channels due for an attempt, longest waiting first.</summary>
    IReadOnlyList<string> GetDue(int limit);
}
