using System.Diagnostics;

namespace Nexus.Core.Telemetry;

/// <summary>
/// Watches for exceptions nothing caught, for as long as it is not disposed: one that ends the process is logged
/// (and handed to the app), and one from a task nobody awaited is reported like any other failure.
/// </summary>
public sealed class UnhandledExceptions : IDisposable
{
    private readonly Action<Exception, bool>? _onCrash;

    /// <param name="onCrash">
    /// Called, after it is logged, with an exception that reached the top of a thread, and whether the process is
    /// ending because of it.
    /// </param>
    public UnhandledExceptions(Action<Exception, bool>? onCrash = null)
    {
        _onCrash = onCrash;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandled;
        TaskScheduler.UnobservedTaskException += OnUnobserved;
    }

    /// <summary>Stops watching.</summary>
    public void Dispose()
    {
        AppDomain.CurrentDomain.UnhandledException -= OnUnhandled;
        TaskScheduler.UnobservedTaskException -= OnUnobserved;
    }

    private void OnUnhandled(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is not Exception ex) return;
        Trace.TraceError("Unhandled exception: " + Failures.Describe(ex));
        _onCrash?.Invoke(ex, e.IsTerminating);
    }

    private static void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        Failures.Report("Background task", e.Exception);
        e.SetObserved();
    }
}
