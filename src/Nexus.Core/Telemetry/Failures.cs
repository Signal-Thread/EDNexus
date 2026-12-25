using System.Diagnostics;

namespace Nexus.Core.Telemetry;

/// <summary>A failure the app caught and carried on from.</summary>
/// <param name="Area">Where it happened, in a few words that are the same every time: "Settings: save".</param>
/// <param name="Exception">What was thrown.</param>
/// <param name="Kind">What it means for whoever has to deal with it.</param>
public sealed record Failure(string Area, Exception Exception, FailureKind Kind);

/// <summary>
/// The one place a caught exception goes. Every <c>catch</c> that carries on calls <see cref="Report"/>, which
/// logs it and tells crash reporting about the ones that are bugs, so no failure is silent and no call site
/// has to decide where it should go. When the user can fix it, call <see cref="Prompt"/> instead.
/// </summary>
/// <remarks>
/// Static for the same reason <see cref="Trace"/> is: failures happen everywhere, including in code built before
/// the app's services exist. It never throws. Repeats of a failure are dropped for a few minutes (see
/// <see cref="ErrorThrottle"/>), so it is safe to call from a loop. Cancellation that the app asked for is not a
/// failure: catch it separately and don't report it.
/// </remarks>
public static class Failures
{
    private static readonly ErrorThrottle Throttle = new(TimeSpan.FromMinutes(5), maxKeys: 256);

    /// <summary>
    /// Raised for each failure that is logged, on whichever thread it happened. Crash reporting listens here.
    /// </summary>
    public static event Action<Failure>? Reported;

    /// <summary>Log a failure and, when it is a <see cref="FailureKind.Fault"/>, have it sent to crash reporting.</summary>
    /// <param name="area">Where it happened, in a few words that are the same every time.</param>
    /// <param name="ex">What was thrown.</param>
    /// <param name="kind">Overrides what <see cref="FailureClassifier"/> makes of <paramref name="ex"/>.</param>
    public static void Report(string area, Exception ex, FailureKind? kind = null)
    {
        try
        {
            var scope = ex is HttpRequestException { StatusCode: { } status } ? $"{area}|{(int)status}" : area;
            if (!Throttle.ShouldReport(ErrorThrottle.KeyFor(ex, scope), out var suppressed)) return;

            var failure = new Failure(area, ex, kind ?? FailureClassifier.Classify(ex));
            Log(failure, suppressed);
            Reported?.Invoke(failure);
        }
        catch (Exception fault)
        {
            // Reporting a failure must not become one. The type only: describing it is what may have failed.
            Trace.TraceError($"{area}: a failure could not be reported ({fault.GetType().Name})");
        }
    }

    /// <summary>
    /// Log a failure the user can fix and show them how. It is never sent to crash reporting. The prompt stays up
    /// until <see cref="UserPrompts.Clear"/> is called with the same <paramref name="area"/> or the user dismisses it.
    /// </summary>
    /// <param name="area">Where it happened; also the prompt's key.</param>
    /// <param name="prompt">What went wrong and what to do about it, in the user's terms.</param>
    /// <param name="ex">What was thrown, if anything was.</param>
    public static void Prompt(string area, string prompt, Exception? ex = null)
    {
        if (ex is not null) Report(area, ex, FailureKind.UserAction);
        if (UserPrompts.Raise(area, prompt)) Trace.TraceWarning($"{area}: asked the user to act: {prompt}");
    }

    /// <summary><see cref="object.ToString"/> that survives an exception which overrides it to throw.</summary>
    public static string Describe(Exception exception)
    {
        try { return exception.ToString(); }
        catch { return exception.GetType().FullName + " (the exception could not be described)"; }
    }

    private static void Log(Failure failure, int suppressed)
    {
        var repeats = suppressed > 0 ? $" (+{suppressed} similar suppressed)" : "";
        if (failure.Kind == FailureKind.Fault)
            Trace.TraceError($"{failure.Area} failed{repeats}: {Describe(failure.Exception)}");
        else
            Trace.TraceWarning($"{failure.Area} failed{repeats}: {Summarise(failure.Exception)}");
    }

    // One line: the messages, outermost first. "An error occurred while sending the request" says nothing
    // without the cause under it.
    private static string Summarise(Exception ex)
        => ex.InnerException is { } cause && cause.Message != ex.Message
            ? $"{ex.GetType().Name}: {ex.Message} ({Summarise(cause)})"
            : $"{ex.GetType().Name}: {ex.Message}";
}
