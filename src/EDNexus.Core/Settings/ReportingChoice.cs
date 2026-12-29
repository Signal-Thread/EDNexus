namespace EDNexus.Core.Settings;

/// <summary>
/// Counts the changes to one service's reporting choices. A reporter remembers the count its data was
/// captured under, so switching off and on again between two looks at the flag cannot go unnoticed, and
/// <see cref="Changed"/> lets it stop what is under way at once. Never saved.
/// </summary>
internal sealed class ReportingChoice
{
    private long _revision;

    /// <summary>Goes up by one after each change.</summary>
    public long Revision => Interlocked.Read(ref _revision);

    /// <summary>Raised after each change, on the thread that made it.</summary>
    public event Action? Changed;

    /// <summary>Stores a new value and says so, or does nothing when it is the same.</summary>
    public void Set<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Interlocked.Increment(ref _revision);
        Changed?.Invoke();
    }
}
