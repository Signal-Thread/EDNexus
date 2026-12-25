using System.Net;
using System.Text.Json;
using Nexus.Core;
using Nexus.UI.Telemetry;
using OrbitOS.App.Tests;

namespace Nexus.UI.Tests;

/// <summary>The feedback form sends what it says it sends, and tells the truth about whether it arrived.</summary>
public class FeedbackSenderTests
{
    private static readonly AppIdentity App = new("TestApp");

    private static FeedbackSender Sender(string? dsn, double seconds = 20) => new(App, dsn, "1.2.3.0", TimeSpan.FromSeconds(seconds));

    [Fact]
    public async Task Sends_the_message_and_only_what_the_form_mentions()
    {
        using var sentry = new FakeSentry();

        Assert.Equal(FeedbackResult.Sent, await Sender(sentry.Dsn).SendAsync("The map is blank", "cmdr@example.com"));

        var envelope = Assert.Single(await sentry.StopAsync());
        var lines = envelope.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);   // envelope header, item header, the feedback: no attachment, no session
        using var item = JsonDocument.Parse(lines[2]);
        var root = item.RootElement;
        var feedback = root.GetProperty("contexts").GetProperty("feedback");
        Assert.Equal("The map is blank", feedback.GetProperty("message").GetString());
        Assert.Equal("cmdr@example.com", feedback.GetProperty("contact_email").GetString());
        Assert.Equal("1.2.3.0", root.GetProperty("release").GetString());
        Assert.Equal("TestApp", root.GetProperty("tags").GetProperty("app").GetString());
        Assert.Subset(new HashSet<string> { "feedback", "os", "trace" },
            root.GetProperty("contexts").EnumerateObject().Select(p => p.Name).ToHashSet());
        Assert.Subset(
            new HashSet<string> { "event_id", "timestamp", "platform", "release", "level", "contexts", "request", "user", "environment", "sdk", "tags" },
            root.EnumerateObject().Select(p => p.Name).ToHashSet());
        foreach (var name in new[] { "user", "request" })
            if (root.TryGetProperty(name, out var part)) Assert.Empty(part.EnumerateObject());
        Assert.DoesNotContain(Environment.MachineName, envelope);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task A_refusal_is_not_reported_as_sent(HttpStatusCode answer)
    {
        using var sentry = new FakeSentry { Answer = answer };
        Assert.Equal(FeedbackResult.Failed, await Sender(sentry.Dsn).SendAsync("Hello", null));
    }

    [Fact]
    public async Task No_connection_is_not_reported_as_sent()
    {
        string dsn;
        using (var gone = new FakeSentry()) dsn = gone.Dsn;
        Assert.Equal(FeedbackResult.Failed, await Sender(dsn).SendAsync("Hello", null));
    }

    [Fact]
    public async Task A_build_without_a_dsn_says_so()
    {
        Assert.False(Sender(null).IsConfigured);
        Assert.Equal(FeedbackResult.NotConfigured, await Sender(null).SendAsync("Hello", null));
    }

    [Theory]
    [InlineData("cmdr@example.com", true)]
    [InlineData("cmdr", false)]
    [InlineData("cmdr@example", false)]
    [InlineData("Cmdr <cmdr@example.com>", false)]
    public void Email_addresses_are_checked_before_sending(string email, bool valid)
        => Assert.Equal(valid, FeedbackSender.IsValidEmail(email));

    [Theory]
    [InlineData("README.md")]
    [InlineData("docs/privacy.html")]
    [InlineData("docs/ORBITOS.md")]
    [InlineData("docs/STAR_CITIZEN.md")]
    [InlineData("installer/windows/ednexus-privacy.txt")]
    [InlineData("installer/windows/orbitos-privacy.txt")]
    public void The_privacy_texts_mention_it(string path)
        => Assert.Contains("feedback form", File.ReadAllText(Path.Combine(ArchitectureTests.RepoRoot(), path)), StringComparison.OrdinalIgnoreCase);

    [Theory]
    [InlineData("src/EDNexus.App/Views/SettingsWindow.axaml")]
    [InlineData("src/OrbitOS.App/Views/SettingsWindow.axaml")]
    [InlineData("src/OrbitOS.App/Views/AboutWindow.axaml")]
    public void Both_apps_offer_it(string view)
        => Assert.Contains("Click=\"OnSendFeedback\"", File.ReadAllText(Path.Combine(ArchitectureTests.RepoRoot(), view)));
}
