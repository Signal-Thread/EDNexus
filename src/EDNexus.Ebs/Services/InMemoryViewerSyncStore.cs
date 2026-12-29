namespace EDNexus.Ebs.Services;

/// <summary>Process-local <see cref="IViewerSyncStore"/>, for <c>Ebs:StorageProvider = InMemory</c>.</summary>
public sealed class InMemoryViewerSyncStore(TimeProvider timeProvider) : IViewerSyncStore
{
    private sealed record Entry(ViewerTelling Telling, DateTimeOffset InFlightUntil, DateTimeOffset DueAt);

    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public ViewerTelling Begin(string channelId)
    {
        lock (_gate)
        {
            TakeOver(channelId);
            return Add(channelId, timeProvider.GetUtcNow(), attempts: 0);
        }
    }

    /// <inheritdoc />
    public ViewerTelling? BeginRetry(string channelId)
    {
        lock (_gate)
        {
            var leftover = TakeOver(channelId);
            return leftover.Count == 0 ? null : Add(channelId, leftover.Max(t => t.Since), leftover.Min(t => t.Attempts) + 1);
        }
    }

    /// <inheritdoc />
    public void End(ViewerTelling telling)
    {
        lock (_gate) _entries.Remove(telling.OperationId);
    }

    /// <inheritdoc />
    public void Leave(ViewerTelling telling, DateTimeOffset inFlightUntil, DateTimeOffset dueAt)
    {
        lock (_gate)
        {
            if (_entries.ContainsKey(telling.OperationId))
                _entries[telling.OperationId] = new Entry(telling, inFlightUntil, dueAt);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetDue(int limit)
    {
        var now = timeProvider.GetUtcNow();
        lock (_gate)
            return _entries.Values.Where(e => e.DueAt <= now).OrderBy(e => e.DueAt).Select(e => e.Telling.ChannelId).Distinct().Take(limit).ToArray();
    }

    private List<ViewerTelling> TakeOver(string channelId)
    {
        var now = timeProvider.GetUtcNow();
        var over = _entries.Values.Where(e => e.Telling.ChannelId == channelId && e.InFlightUntil <= now).Select(e => e.Telling).ToList();
        foreach (var telling in over) _entries.Remove(telling.OperationId);
        return over;
    }

    private ViewerTelling Add(string channelId, DateTimeOffset since, int attempts)
    {
        var telling = new ViewerTelling(channelId, Guid.NewGuid().ToString("N"), since, attempts);
        var until = timeProvider.GetUtcNow() + IViewerSyncStore.InFlight;
        _entries[telling.OperationId] = new Entry(telling, until, until);
        return telling;
    }
}
