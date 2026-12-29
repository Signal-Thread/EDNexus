using EDNexus.Ebs.Options;
using Microsoft.Extensions.Options;

namespace EDNexus.Ebs.Services;

/// <summary>
/// Deletes channel snapshots older than <see cref="EbsOptions.ChannelStateMaxAgeHours"/> on a timer.
/// Reads already hide an expired snapshot, so this reclaims space, and has viewers who still have the card open told
/// (the extension only marks an old card as out of date); keeping it off the request
/// path is what lets <c>GET /api/initial-state</c> and publishes stay free of a table-wide DELETE
/// under the SQLite writer lock.
/// </summary>
public sealed class ChannelStatePruneBackgroundService : BackgroundService
{
    private readonly IChannelStateStore _store;
    private readonly IViewerSyncStore _viewerSync;
    private readonly EbsOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ChannelStatePruneBackgroundService> _logger;

    public ChannelStatePruneBackgroundService(
        IChannelStateStore store,
        IViewerSyncStore viewerSync,
        IOptions<EbsOptions> options,
        TimeProvider timeProvider,
        ILogger<ChannelStatePruneBackgroundService> logger)
    {
        _store = store;
        _viewerSync = viewerSync;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromMinutes(Math.Max(1, _options.ChannelStatePruneIntervalMinutes));

        while (!stoppingToken.IsCancellationRequested)
        {
            RunOnce();

            try { await Task.Delay(interval, _timeProvider, stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>One prune pass. Never throws: a failed prune is logged and retried next interval.</summary>
    internal void RunOnce()
    {
        try
        {
            // Recorded first, so stopping in between costs a repeated message rather than a missing one.
            foreach (var channelId in _store.GetExpired())
                _viewerSync.Begin(channelId);
            var removed = _store.PruneExpired();
            if (removed > 0)
                _logger.LogInformation("Pruned {Count} expired channel snapshot(s).", removed);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to prune expired channel snapshots; will retry next interval.");
        }
    }
}
