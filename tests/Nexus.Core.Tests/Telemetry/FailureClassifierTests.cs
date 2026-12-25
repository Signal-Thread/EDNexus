using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Nexus.Core.Telemetry;
using Xunit;

namespace Nexus.Core.Tests.Telemetry;

public sealed class FailureClassifierTests
{
    public static TheoryData<Exception, FailureKind> Exceptions => new()
    {
        { new HttpRequestException("no route"), FailureKind.Environmental },
        { new SocketException(), FailureKind.Environmental },
        { new TaskCanceledException(), FailureKind.Environmental },
        { new FileNotFoundException(), FailureKind.Environmental },
        { new UnauthorizedAccessException(), FailureKind.Environmental },
        { new COMException(), FailureKind.Environmental },
        { new JsonException(), FailureKind.Fault },
        { new NullReferenceException(), FailureKind.Fault },
        { new TargetInvocationException(new IOException()), FailureKind.Environmental },
        { new HttpRequestException("refused", null, HttpStatusCode.Unauthorized), FailureKind.UserAction },
        // One bug among harmless failures is still a bug.
        { new AggregateException(new IOException(), new InvalidOperationException()), FailureKind.Fault },
    };

    [Theory]
    [MemberData(nameof(Exceptions), DisableDiscoveryEnumeration = true)]
    public void Sorts_exceptions(Exception ex, FailureKind expected) => Assert.Equal(expected, FailureClassifier.Classify(ex));

    [Theory]
    [InlineData(401, FailureKind.UserAction)]
    [InlineData(403, FailureKind.UserAction)]
    [InlineData(404, FailureKind.Environmental)]
    [InlineData(429, FailureKind.Environmental)]
    [InlineData(503, FailureKind.Environmental)]
    [InlineData(400, FailureKind.Fault)]
    [InlineData(422, FailureKind.Fault)]
    public void Sorts_http_statuses(int status, FailureKind expected)
        => Assert.Equal(expected, FailureClassifier.Classify((HttpStatusCode)status));
}
