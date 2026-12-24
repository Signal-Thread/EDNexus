using System.Collections.Concurrent;
using System.Net;
using EDNexus.Tests.Reporting;
using Nexus.Core.Telemetry;
using SignalThread.Elite.Edsm;
using SignalThread.Internal;
using Xunit;

namespace EDNexus.Tests.Integrations;

/// <summary>What the published libraries write reaches <see cref="Failures"/>: the two sides share only a name and a shape.</summary>
public sealed class LibraryFaultReportingTests : IDisposable
{
    private readonly ConcurrentQueue<Failure> _reported = new();
    private readonly LibraryFaultListener _listener = LibraryFaultListener.Start();

    public LibraryFaultReportingTests() => Failures.Reported += _reported.Enqueue;

    public void Dispose()
    {
        Failures.Reported -= _reported.Enqueue;
        _listener.Dispose();
    }

    [Fact]
    public async Task An_answer_a_client_cannot_read_is_reported_as_a_fault()
    {
        // The error text holds the position, so an answer no other test uses is not dropped as a repeat.
        var answer = new string('\n', 4321) + "<html>";
        var http = new HttpClient(new RecordingHandler(HttpStatusCode.OK, answer));
        var result = await new EdsmClient(new EdsmClientOptions { SoftwareName = "Test", SoftwareVersion = "1" }, http).GetSystemAsync("Sol", TestContext.Current.CancellationToken);

        Assert.False(result.IsOk);
        Assert.Contains(_reported, f => f.Area == "EDSM: query" && f.Kind == FailureKind.Fault);
    }

    [Fact]
    public void A_secret_is_taken_out_of_what_is_reported()
    {
        LibraryFaults.Report("Secret test", new InvalidOperationException("sent s3cr3t-key"), secret: "s3cr3t-key");

        var failure = Assert.Single(_reported, f => f.Area == "Secret test");
        Assert.DoesNotContain("s3cr3t-key", failure.Exception.ToString());
    }
}
