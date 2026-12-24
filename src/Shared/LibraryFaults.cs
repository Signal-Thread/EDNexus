using System.Diagnostics;
using System.Net;

namespace SignalThread.Internal;

/// <summary>
/// Announces a failure a library recovered from, so an app can log it. The public API reports the same failure
/// as an error result; this carries the exception behind it. Compiled into each library (not a shared
/// assembly), so none of them gains a dependency. Costs nothing when nobody listens.
/// </summary>
/// <remarks>
/// The names are a contract with whoever listens (in the apps, <c>Nexus.Core.Telemetry.LibraryFaultListener</c>)
/// and are documented in <c>docs/libraries.md</c>.
/// </remarks>
internal static class LibraryFaults
{
    private const string FaultEvent = "SignalThread.Fault";
    private static readonly DiagnosticListener Source = new("SignalThread");

    /// <summary>Announce <paramref name="ex"/>.</summary>
    /// <param name="area">Where it happened, in a few words that are the same every time: "Spansh: route".</param>
    /// <param name="ex">What was thrown.</param>
    /// <param name="secret">A credential that was in use. An exception that quotes it is replaced by one that does not.</param>
    public static void Report(string area, Exception ex, string? secret = null)
    {
        if (!Source.IsEnabled(FaultEvent)) return;
        if (!string.IsNullOrWhiteSpace(secret) && ex.ToString().Contains(secret, StringComparison.Ordinal))
            ex = new InvalidOperationException($"{ex.GetType().Name}: {ex.Message.Replace(secret, "***", StringComparison.Ordinal)}");
        Source.Write(FaultEvent, new KeyValuePair<string, Exception>(area, ex));
    }

    /// <summary>Announce an HTTP error status.</summary>
    /// <param name="area">Where it happened.</param>
    /// <param name="status">What the service answered.</param>
    /// <param name="detail">What it said about it, if that is safe to log.</param>
    public static void ReportStatus(string area, HttpStatusCode status, string? detail = null)
        => Report(area, new HttpRequestException(
            $"HTTP {(int)status} {status}" + (string.IsNullOrWhiteSpace(detail) ? "" : $": {detail}"), null, status));

    /// <summary>Announce data in a shape the library does not understand.</summary>
    public static void ReportBadData(string area, string problem) => Report(area, new FormatException(problem));
}
