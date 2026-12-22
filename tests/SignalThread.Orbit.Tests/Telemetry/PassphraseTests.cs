namespace SignalThread.Orbit.Telemetry.Tests;
using Sc.Game.Telemetry.V1;

public class PassphraseTests
{
    [Fact]
    public void Parse_trims_and_blank_is_none()
    {
        Assert.Equal("Bearer pilot-vanguard-missile", ScTelemetryPassphrase.Parse("  pilot-vanguard-missile\n")!.AuthorizationHeader);
        Assert.Null(ScTelemetryPassphrase.Parse(" \t ", out var error));
        Assert.Null(error);
        Assert.Null(ScTelemetryPassphrase.Parse(null));
    }

    [Fact]
    public void Parse_refuses_non_ascii_and_too_long()
    {
        Assert.Null(ScTelemetryPassphrase.Parse("pilot-vänguard", out var e1));
        Assert.NotNull(e1);
        Assert.Null(ScTelemetryPassphrase.Parse("pilot\u0007x", out var e2));
        Assert.NotNull(e2);
        Assert.NotNull(ScTelemetryPassphrase.Parse(new string('a', ScTelemetryPassphrase.MaxLength)));
        Assert.Null(ScTelemetryPassphrase.Parse(new string('a', ScTelemetryPassphrase.MaxLength + 1), out var e3));
        Assert.NotNull(e3);
    }

    [Fact]
    public void ToString_never_shows_the_passphrase()
        => Assert.DoesNotContain("secret", ScTelemetryPassphrase.Parse("secret-words")!.ToString());

    private static string Attributes(string rows) => $"<Attributes Version=\"35\">\n {rows}\n</Attributes>\n";

    [Fact]
    public void Reads_the_profile_row()
    {
        Assert.Equal("abc def", ScPassphraseLocator.FromAttributesXml(
            Attributes("<Attr name=\"Other\" value=\"1\"/><Attr name=\"GameTelemetryPassphrase\" value=\"abc def\"/>"))!.Value);
        Assert.Null(ScPassphraseLocator.FromAttributesXml(Attributes("<Attr name=\"Other\" value=\"x\"/>")));
        Assert.Null(ScPassphraseLocator.FromAttributesXml(Attributes("<Attr name=\"GameTelemetryPassphrase\" value=\"  \"/>")));
        Assert.Null(ScPassphraseLocator.FromAttributesXml(Attributes("<Attr name=\"GameTelemetryPassphrase\" value=\"pilot-é\"/>")));
        Assert.Null(ScPassphraseLocator.FromAttributesXml("<Attributes><Attr name=\"Game"));
    }

    [Fact]
    public void Finds_the_newest_profile_with_a_passphrase()
    {
        var root = Directory.CreateTempSubdirectory("sc-live-").FullName;
        try
        {
            string Profile(string client, string? pass, DateTime modified)
            {
                var dir = Path.Combine(root, "USER", "Client", client, "Profiles", "default");
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, "attributes.xml");
                File.WriteAllText(file, Attributes(pass is null ? "<Attr name=\"Other\" value=\"x\"/>" : $"<Attr name=\"GameTelemetryPassphrase\" value=\"{pass}\"/>"));
                File.SetLastWriteTimeUtc(file, modified);
                return file;
            }
            Profile("0", "old-one", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            Profile("1", null, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
            Profile("2", "new-one", new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc));

            Assert.Equal(3, ScPassphraseLocator.ProfileFiles([root]).Count);
            Assert.Equal("new-one", ScPassphraseLocator.Find([root, Path.Combine(root, "missing")])!.Value);
            Assert.Null(ScPassphraseLocator.Find([Path.Combine(root, "missing")]));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}

public class AuthTests
{
    private static TelemetryStreamResponse Frame() => new()
    {
        Actor = new ActorFrame { State = new ActorState { UecBalance = 42 } },
    };

    [Fact]
    public async Task Client_sends_the_passphrase_and_connects()
    {
        await using var server = await FakeTelemetryServer.StartAsync([Frame()], holdOpen: true, passphrase: "right words");
        var client = new ScTelemetryClient("127.0.0.1", server.Port, () => ScTelemetryPassphrase.Parse("right words"));
        var got = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.SnapshotChanged += _ => got.TrySetResult();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var run = client.RunAsync(cts.Token);
        await got.Task.WaitAsync(cts.Token);
        Assert.Equal(ScTelemetryStatus.Connected, client.Status);
        Assert.Equal("Bearer right words", server.LastAuthorization);
        Assert.Null(client.LastError);
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task Wrong_passphrase_is_reported_and_retried_with_the_new_one()
    {
        await using var server = await FakeTelemetryServer.StartAsync([Frame()], holdOpen: true, passphrase: "new words");
        var current = "old words";
        var client = new ScTelemetryClient("127.0.0.1", server.Port, () => ScTelemetryPassphrase.Parse(current));
        var refused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.StatusChanged += s =>
        {
            if (s == ScTelemetryStatus.Unauthenticated) refused.TrySetResult();
            if (s == ScTelemetryStatus.Connected) connected.TrySetResult();
        };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var run = client.RunAsync(cts.Token);
        await refused.Task.WaitAsync(cts.Token);
        Assert.Equal(ScTelemetryPassphrase.Hint, client.LastError);
        current = "new words"; // e.g. the player regenerated it and the profile now holds the new one
        await connected.Task.WaitAsync(cts.Token);
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task Game_without_a_passphrase_is_reported()
    {
        await using var server = await FakeTelemetryServer.StartAsync([], noPassphraseInGame: true);
        var client = new ScTelemetryClient("127.0.0.1", server.Port);
        var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.StatusChanged += s => { if (s == ScTelemetryStatus.NoPassphraseInGame) seen.TrySetResult(); };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var run = client.RunAsync(cts.Token);
        await seen.Task.WaitAsync(cts.Token);
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task Probe_finds_a_game_that_wants_a_passphrase()
    {
        await using var server = await FakeTelemetryServer.StartAsync([Frame()], passphrase: "words");
        Assert.Equal(ScProbeResult.StarCitizenNeedsPassphrase,
            await ScTelemetryProbe.ProbeAsync("127.0.0.1", server.Port, TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        Assert.Equal(ScProbeResult.StarCitizen,
            await ScTelemetryProbe.ProbeAsync("127.0.0.1", server.Port, TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken,
                ScTelemetryPassphrase.Parse("words")));
    }
}
