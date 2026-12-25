using System.Threading.Tasks;
using Nexus.Core.Telemetry;

namespace Nexus.UI.Shell;

/// <summary>
/// Observes a task nobody awaits. Discarding one (<c>_ = DoAsync()</c>) is fine until it throws: the
/// exception then goes unobserved and surfaces on a finalizer thread long after anyone can say which
/// call it came from. This reports it where it happened instead.
/// </summary>
public static class FireAndForget
{
    /// <summary>Run <paramref name="task"/> to completion in the background, reporting any failure under <paramref name="what"/>.</summary>
    public static void Forget(this Task task, string what)
    {
        if (task.IsCompletedSuccessfully) return;
        _ = Observe(task, what);
    }

    private static async Task Observe(Task task, string what)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Cancelled on purpose (shutdown, superseded request) — not a failure.
        }
        catch (Exception ex)
        {
            Failures.Report(what, ex);
        }
    }
}
