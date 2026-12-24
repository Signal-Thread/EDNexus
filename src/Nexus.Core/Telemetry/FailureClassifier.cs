using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Authentication;

namespace Nexus.Core.Telemetry;

/// <summary>What a failure means for whoever has to deal with it.</summary>
public enum FailureKind
{
    /// <summary>
    /// The world outside the app got in the way: no network, a service that is down, a file another program
    /// holds. Logged locally; the app retries or does without. Nothing for a developer to fix.
    /// </summary>
    Environmental,

    /// <summary>
    /// Only the user can put it right: a refused key or sign-in, a full disk. Logged locally and shown to
    /// the user (<see cref="UserPrompts"/>); never sent to crash reporting.
    /// </summary>
    UserAction,

    /// <summary>
    /// A bug, or data in a shape the code does not understand. Logged with its stack trace and sent to crash
    /// reporting (when the user has opted in), because only a code change fixes it.
    /// </summary>
    Fault,
}

/// <summary>
/// Sorts exceptions into <see cref="FailureKind"/>s. Anything not recognised is a <see cref="FailureKind.Fault"/>:
/// an unexpected exception should be seen, not assumed harmless.
/// </summary>
public static class FailureClassifier
{
    /// <summary>The kind of failure <paramref name="ex"/> is.</summary>
    public static FailureKind Classify(Exception ex) => ex switch
    {
        AggregateException { InnerExceptions.Count: > 0 } many => many.InnerExceptions.Max(Classify),
        TargetInvocationException { InnerException: { } inner } => Classify(inner),
        TypeInitializationException { InnerException: { } inner } => Classify(inner),

        HttpRequestException { StatusCode: { } status } => Classify(status),
        HttpRequestException or SocketException or WebSocketException or AuthenticationException
            or TimeoutException or OperationCanceledException => FailureKind.Environmental,

        // EndOfStream, FileNotFound, DirectoryNotFound and the rest of the disk's ways to say no are IOExceptions.
        IOException or UnauthorizedAccessException or SecurityException => FailureKind.Environmental,

        // The operating system refused or lacks something: no browser, no speech engine, no native library.
        ExternalException or DllNotFoundException or PlatformNotSupportedException => FailureKind.Environmental,

        _ => FailureKind.Fault,
    };

    /// <summary>
    /// The kind of failure an HTTP error status is. A refused credential is the user's to fix; an answer saying
    /// our request was malformed is ours; the rest (missing, busy, rate limited, down) is the service's.
    /// </summary>
    public static FailureKind Classify(HttpStatusCode status) => (int)status switch
    {
        401 or 403 or 407 => FailureKind.UserAction,
        404 or 408 or 409 or 423 or 425 or 429 or 451 => FailureKind.Environmental,
        >= 500 => FailureKind.Environmental,
        _ => FailureKind.Fault,
    };
}
