using System.Diagnostics;

namespace Nexus.Core.Telemetry;

/// <summary>
/// Passes failures inside the standalone libraries (SignalThread.*, StarCitizen.Community) to
/// <see cref="Failures"/>. Those return error results rather than throw and must not reference the apps, so they
/// write each failure to a <see cref="DiagnosticListener"/>, the framework's hook for exactly this. The names
/// here must match <c>src/Shared/LibraryFaults.cs</c>.
/// </summary>
public sealed class LibraryFaultListener : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
{
    /// <summary>The name of the <see cref="DiagnosticListener"/> each library writes to.</summary>
    public const string ListenerName = "SignalThread";

    /// <summary>The event written for a failure; its payload is a (area, exception) pair.</summary>
    public const string FaultEvent = "SignalThread.Fault";

    private readonly object _gate = new();
    private readonly List<IDisposable> _subscriptions = [];

    private LibraryFaultListener() { }

    /// <summary>Starts listening. Call once, at startup; dispose the result to stop.</summary>
    public static LibraryFaultListener Start()
    {
        var listener = new LibraryFaultListener();
        listener.Add(DiagnosticListener.AllListeners.Subscribe(listener));
        return listener;
    }

    void IObserver<DiagnosticListener>.OnNext(DiagnosticListener source)
    {
        if (source.Name == ListenerName) Add(source.Subscribe(this));
    }

    void IObserver<KeyValuePair<string, object?>>.OnNext(KeyValuePair<string, object?> e)
    {
        if (e.Key == FaultEvent && e.Value is KeyValuePair<string, Exception>(var area, var ex)) Failures.Report(area, ex);
    }

    private void Add(IDisposable subscription)
    {
        lock (_gate) _subscriptions.Add(subscription);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var subscription in _subscriptions) subscription.Dispose();
            _subscriptions.Clear();
        }
    }

    void IObserver<DiagnosticListener>.OnCompleted() { }
    void IObserver<DiagnosticListener>.OnError(Exception error) { }
    void IObserver<KeyValuePair<string, object?>>.OnCompleted() { }
    void IObserver<KeyValuePair<string, object?>>.OnError(Exception error) { }
}
