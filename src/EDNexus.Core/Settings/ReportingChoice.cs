namespace EDNexus.Core.Settings;

/// <summary>
/// Counts the changes to one service's reporting choices. A reporter remembers the count its data was
/// captured under, so switching off and on again between two looks at the flag cannot go unnoticed, and
/// <see cref="Changed"/> lets it stop what is under way at once. Never saved.
/// </summary>
internal sealed class ReportingChoice
{
    private readonly object _gate = new();
    private long _revision;

    /// <summary>Goes up by one after each change.</summary>
    public long Revision { get { lock (_gate) return _revision; } }

    /// <summary>Raised after each change, on the thread that made it.</summary>
    public event Action? Changed;

    /// <summary>Stores a new value and says so, or does nothing when it is the same.</summary>
    public void Set<T>(ref T field, T value)
    {
        lock (_gate)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            _revision++;
        }
        // Callbacks may inspect other locks or cancel work. Never call them with the choice lock held.
        Changed?.Invoke();
    }

    /// <summary>
    /// Changes a field only under the precise revision that authorised the operation. The comparison
    /// and assignment are atomic with every setter using this choice; the returned revision identifies
    /// the change itself, even if another setting changes before the notification is handled.
    /// </summary>
    public bool TrySet<T>(ref T field, T value, long expectedRevision, out long changedRevision)
    {
        lock (_gate)
        {
            changedRevision = _revision;
            if (_revision != expectedRevision || EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            changedRevision = ++_revision;
        }
        Changed?.Invoke();
        return true;
    }
}
