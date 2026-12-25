using System.Collections.Concurrent;
using System.Net;
using EDNexus.Core.Reporting;
using EDNexus.Core.Settings;
using EDNexus.Tests.Reporting;
using Nexus.Core.Telemetry;
using SignalThread.Elite.Eddn;
using SignalThread.Elite.Edsm;
using SignalThread.Elite.Journal;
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
    public async Task What_EDDN_says_about_a_refused_upload_stays_in_the_local_log()
    {
        const string quoted = "'Shinrarta Dezhra' is not of type 'number'";
        var options = new EddnClientOptions { SoftwareName = "T", SoftwareVersion = "1", RetryDelay = TimeSpan.Zero, DisposeGrace = TimeSpan.FromMinutes(1) };
        var settings = new AppSettings();
        settings.Reporting.Eddn.Enabled = true;
        var bus = new JournalEventBus();
        // 426, which no other test uses here: a repeat of the same status would be dropped.
        var uploader = new EddnUploader(options, new HttpClient(new RecordingHandler(HttpStatusCode.UpgradeRequired, quoted)));
        await using (new EddnBridge(bus, settings, uploader, new EddnJournalTransformer(options), isSuppressed: () => false))
        {
            Assert.True(JournalEntry.TryParse("""{ "timestamp": "2020-01-01T00:00:00Z", "event": "FSDJump", "StarSystem": "Sol", "SystemAddress": 1, "StarPos": [0.0, 0.0, 0.0] }""", historical: false, out var jump));
            bus.Publish(jump);
        }

        // Only a fault is ever sent to crash reporting.
        Assert.Contains(_reported, f => f.Kind == FailureKind.Fault && f.Area.StartsWith("EDDN: upload", StringComparison.Ordinal) && f.Exception.Message.Contains("426"));
        Assert.All(_reported.Where(f => f.Kind == FailureKind.Fault), f => Assert.DoesNotContain("Shinrarta", f.Exception.ToString()));
        Assert.Contains(_reported, f => f.Kind == FailureKind.Environmental && f.Exception.Message.Contains(quoted));
    }

    [Fact]
    public void A_secret_is_taken_out_of_what_is_reported()
    {
        LibraryFaults.Report("Secret test", new InvalidOperationException("sent s3cr3t-key"), secret: "s3cr3t-key");

        var failure = Assert.Single(_reported, f => f.Area == "Secret test");
        Assert.DoesNotContain("s3cr3t-key", failure.Exception.ToString());
    }
}
