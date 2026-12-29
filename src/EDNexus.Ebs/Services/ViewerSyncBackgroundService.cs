namespace EDNexus.Ebs.Services;

/// <summary>
/// Every minute, tells viewers again wherever an operation could not confirm that they saw what is stored
/// (<see cref="IViewerSyncStore"/>). It needs no broadcaster token, so it also finishes for a sign-in that has ended.
/// </summary>
public sealed class ViewerSyncBackgroundService(
    IViewerSyncStore sync,
    ChannelViewers viewers,
    ChannelLocks channelLocks,
    TimeProvider timeProvider,
    ILogger<ViewerSyncBackgroundService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    /// <summary>Bounds a pass while Twitch is timing out (10 seconds each).</summary>
    private const int MaxChannelsPerPass = 30;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Interval, timeProvider, stoppingToken).ConfigureAwait(false);
                await RunOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to look for viewers who are still to be told; will retry next pass.");
            }
        }
    }

    /// <summary>One pass. A channel that fails does not stop the others.</summary>
    internal async Task RunOnceAsync(CancellationToken ct)
    {
        foreach (var channelId in sync.GetDue(MaxChannelsPerPass))
        {
            // In turn with publishes and clears of the same channel, so this cannot overwrite a newer message.
            using var turn = await channelLocks.AcquireAsync(channelId, ct).ConfigureAwait(false);
            try { await viewers.ReconcileAsync(channelId).ConfigureAwait(false); }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to tell viewers of channel {ChannelId} again; will retry.", channelId);
            }
        }
    }
}
