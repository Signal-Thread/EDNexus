using System.Net;
using System.Text.Json;
using SignalThread.Elite.Journal;
using EDNexus.Core.Reporting;
using EDNexus.Core.Settings;
using SignalThread.Elite.Eddn;
using Xunit;

namespace EDNexus.Tests.Reporting;

/// <summary>
/// The rules from EDDN's Developers.md and schema READMEs that the transformer, uploader and bridge
/// were tightened against: version header fields, test schemas, the outfitting module filter,
/// non-blocking retries, and catching up events logged while EDNexus was closed.
/// </summary>
public class EddnConformanceTests
{
    private static readonly EddnClientOptions Options = new() { SoftwareName = "T", SoftwareVersion = "1" };

    private static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement.Clone();

    private const string Jump = """
    { "timestamp": "2026-12-04T03:31:21Z", "event": "FSDJump",
      "StarSystem": "Traikee YC-N b7-1", "SystemAddress": 7, "StarPos": [1.0, 2.0, 3.0] }
    """;

    private static EddnMessage? JumpMessage(EddnClientOptions options, string? fileheader = null)
    {
        var state = new EddnState();
        if (fileheader is not null) state.Observe(Json(fileheader));
        var raw = Json(Jump);
        state.Observe(raw);
        return new EddnJournalTransformer(options).Transform(raw, state);
    }

    // --- Header and schema ---

    [Fact]
    public void Unknown_game_version_and_build_are_sent_as_empty_strings()
    {
        var header = JumpMessage(Options)!.Envelope["header"]!;

        Assert.Equal("", (string?)header["gameversion"]);
        Assert.Equal("", (string?)header["gamebuild"]);
    }

    [Fact]
    public void Game_build_is_passed_through_untrimmed()
    {
        var header = JumpMessage(Options, """{ "event":"Fileheader", "gameversion":"4.3.0.1", "build":"r320000/r0 " }""")!.Envelope["header"]!;

        Assert.Equal("4.3.0.1", (string?)header["gameversion"]);
        Assert.Equal("r320000/r0 ", (string?)header["gamebuild"]);
    }

    [Fact]
    public void Live_client_uses_the_live_schema()
    {
        var msg = JumpMessage(Options, """{ "event":"Fileheader", "gameversion":"4.3.0.1", "build":"r1 " }""")!;

        Assert.Equal(EddnSchemas.Journal, msg.SchemaRef);
        Assert.Equal(EddnSchemas.Journal, (string?)msg.Envelope["$schemaRef"]);
    }

    [Theory]
    [InlineData("4.3.0.100 Beta")]
    [InlineData("4.4.0.1 alpha")]
    public void Beta_or_alpha_client_data_goes_to_the_test_schema(string gameVersion)
    {
        var msg = JumpMessage(Options, $$"""{ "event":"Fileheader", "gameversion":"{{gameVersion}}", "build":"r1 " }""")!;

        Assert.Equal(EddnSchemas.Journal + "/test", msg.SchemaRef);
        Assert.Equal(EddnSchemas.Journal + "/test", (string?)msg.Envelope["$schemaRef"]);
    }

    [Fact]
    public void A_build_under_test_uses_the_test_schema()
    {
        var msg = JumpMessage(new EddnClientOptions { SoftwareName = "T", SoftwareVersion = "1", UseTestSchemas = true })!;

        Assert.Equal(EddnSchemas.Journal + "/test", msg.SchemaRef);
    }

    // --- Outfitting ---

    [Fact]
    public void Outfitting_keeps_only_weapons_modules_and_armour()
    {
        var state = new EddnState();
        var raw = Json("""
        { "timestamp":"2026-12-05T20:00:00Z", "event":"Outfitting", "MarketID":1, "StationName":"Lincoln", "StarSystem":"Sol",
          "Items":[
            { "Name":"Hpt_PulseLaser_Fixed_Small" },
            { "Name":"Int_Engine_Size3_Class5_Fast" },
            { "Name":"Anaconda_Armour_Grade1" },
            { "Name":"Int_PlanetApproachSuite_Advanced" },
            { "Name":"Int_PlanetApproachSuite" },
            { "Name":"Bobble_Davinci" },
            { "Name":"Cobramkiii_Shipkit1_Bumper3" },
            { "Name":"SomeFutureCosmetic_01" },
            { "Name":"Hpt_Railgun_Fixed_Medium_Burst", "sku":"ELITE_SPECIFIC_V_POWER_100100" },
            { "Name":"Int_Hyperdrive_Size2_Class2", "sku":"ELITE_HORIZONS_V_PLANETARY_LANDINGS" }
          ] }
        """);

        var msg = new EddnJournalTransformer(Options).Transform(raw, state)!;
        var modules = msg.Envelope["message"]!["modules"]!.AsArray().Select(m => (string?)m).ToArray();

        Assert.Equal(new[] { "hpt_pulselaser_fixed_small", "int_engine_size3_class5_fast", "anaconda_armour_grade1", "int_hyperdrive_size2_class2" }, modules);
    }

    // --- Retries ---

    [Fact]
    public async Task A_message_waiting_to_retry_does_not_hold_up_the_next_one()
    {
        var handler = new RecordingHandler(n => n == 1 ? (HttpStatusCode.ServiceUnavailable, "busy") : (HttpStatusCode.OK, "OK"));
        var sent = handler.Bodies;
        await using var uploader = new EddnUploader(
            new EddnClientOptions { SoftwareName = "T", SoftwareVersion = "1", RetryDelay = TimeSpan.FromMilliseconds(400) },
            new HttpClient(handler));
        var results = new List<EddnUploadResult>();
        uploader.Completed += r => { lock (results) results.Add(r); };

        var first = Message("first");
        var second = Message("second");
        uploader.Enqueue(first);
        uploader.Enqueue(second);
        await uploader.FlushAsync().WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(3, handler.CallCount);
        Assert.Contains("first", sent[0]);
        Assert.Contains("second", sent[1]);   // sent while "first" waited out its retry delay
        Assert.Contains("first", sent[2]);    // the single retry
        Assert.All(results, r => Assert.True(r.Success));
        Assert.Equal(new[] { second, first }, results.Select(r => r.Message));
    }

    [Fact]
    public async Task Live_messages_go_ahead_of_a_paced_backlog_which_never_ages_out()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK);
        var sent = handler.Bodies;
        await using var uploader = new EddnUploader(
            new EddnClientOptions
            {
                SoftwareName = "T", SoftwareVersion = "1",
                // The backlog waits (2 s, 4 s) well past the age limit, proving it never ages out, while
                // the limit stays loose enough that a slow CI runner finishing old-1's send can't age
                // the live message out (100 ms flaked on Windows runners).
                BacklogInterval = TimeSpan.FromSeconds(2), MaxMessageAge = TimeSpan.FromSeconds(1),
            },
            new HttpClient(handler));

        uploader.EnqueueBacklog(Message("old-1"));
        uploader.EnqueueBacklog(Message("old-2"));
        uploader.EnqueueBacklog(Message("old-3"));
        await WaitFor(() => handler.CallCount >= 1);
        uploader.Enqueue(Message("live"));
        await uploader.FlushAsync().WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(new[] { "old-1", "live", "old-2", "old-3" },
            sent.Select(b => JsonDocument.Parse(b).RootElement.GetProperty("message").GetProperty("tag").GetString()));
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }

    private static EddnMessage Message(string tag) => new()
    {
        SchemaRef = EddnSchemas.Journal,
        Envelope = new System.Text.Json.Nodes.JsonObject { ["$schemaRef"] = EddnSchemas.Journal, ["message"] = new System.Text.Json.Nodes.JsonObject { ["tag"] = tag } },
    };

    // --- Catch-up of events logged while EDNexus was closed ---

    private static readonly DateTimeOffset Mark = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 4, 2, 52, TimeSpan.Zero);

    private static string JumpAt(DateTimeOffset t, string system, double x = 1.0) => $$"""
    { "timestamp": "{{t:yyyy-MM-ddTHH:mm:ssZ}}", "event": "FSDJump", "StarSystem": "{{system}}", "SystemAddress": 7, "StarPos": [{{x}}, 2.0, 3.0] }
    """;

    private static string DockedAt(DateTimeOffset t, string system) => $$"""
    { "timestamp": "{{t:yyyy-MM-ddTHH:mm:ssZ}}", "event": "Docked", "StationName": "Port", "StationType": "Coriolis", "MarketID": 1, "StarSystem": "{{system}}", "SystemAddress": 7 }
    """;

    /// <summary>A temp journal folder: one file per session, named the way the game names them.</summary>
    private sealed class JournalFolder : IDisposable
    {
        public string Dir { get; } = Directory.CreateTempSubdirectory("ednexus-backfill-").FullName;

        public void Session(DateTimeOffset start, params string[] lines)
        {
            var name = $"Journal.{start.ToLocalTime():yyyy-MM-ddTHHmmss}.01.log";
            File.WriteAllLines(Path.Combine(Dir, name), lines.Select(l => l.Replace("\r", "").Replace("\n", " ").Trim()));
        }

        public void Dispose()
        {
            try { Directory.Delete(Dir, recursive: true); } catch { }
        }
    }

    private sealed record BackfillRun(List<string> Bodies, EddnCatchUp CatchUp);

    /// <summary>
    /// Starts the app the way EngineHost does: replays <paramref name="replayed"/> (the latest file) as
    /// history, starts the backfill, and waits for it and every upload it queued.
    /// </summary>
    private static async Task<BackfillRun> Start(JournalFolder journal, EddnCatchUp catchUp, bool enabled,
        HttpStatusCode status = HttpStatusCode.OK, params string[] replayed)
    {
        var settings = new AppSettings();
        settings.Reporting.Eddn.Enabled = enabled;
        var handler = new RecordingHandler(status);
        var options = new EddnClientOptions
        {
            SoftwareName = "T", SoftwareVersion = "1",
            RetryDelay = TimeSpan.Zero, BacklogInterval = TimeSpan.Zero, DisposeGrace = TimeSpan.FromMinutes(1),
        };
        var bus = new JournalEventBus();
        var uploader = new EddnUploader(options, new HttpClient(handler));
        var bridge = new EddnBridge(bus, settings, uploader, new EddnJournalTransformer(options),
            isSuppressed: () => false, log: null, catchUp: catchUp);

        foreach (var line in replayed)
        {
            Assert.True(JournalEntry.TryParse(line, historical: true, out var e));
            bus.Publish(e);
        }
        bridge.StartBackfill(journal.Dir);
        await bridge.BackfillReadTask;
        await uploader.FlushAsync();
        await bridge.DisposeAsync();

        List<string> bodies;
        lock (handler.Bodies) bodies = handler.Bodies.ToList();
        return new BackfillRun(bodies, catchUp);
    }

    [Fact]
    public async Task Everything_logged_since_the_mark_is_sent_in_order_however_long_ago()
    {
        using var journal = new JournalFolder();
        journal.Session(Mark.AddDays(-40), JumpAt(Mark.AddDays(-40), "Long Before"));
        journal.Session(Mark.AddHours(-1), JumpAt(Mark.AddMinutes(-30), "Sent Last Run"), JumpAt(Mark.AddMinutes(10), "After The Mark"));
        journal.Session(Mark.AddMonths(2), JumpAt(Mark.AddMonths(2).AddMinutes(1), "October"));
        var latest = JumpAt(Now.AddMinutes(-5), "December");
        journal.Session(Now.AddMinutes(-10), latest);

        var run = await Start(journal, new EddnCatchUp(null, startMark: Mark, clock: () => Now), enabled: true, replayed: latest);

        Assert.Equal(3, run.Bodies.Count);
        Assert.Contains("After The Mark", run.Bodies[0]);
        Assert.Contains("October", run.Bodies[1]);
        Assert.Contains("December", run.Bodies[2]);
        Assert.Equal(Now.AddMinutes(-5), run.CatchUp.Current);
    }

    [Fact]
    public async Task A_missed_event_is_augmented_from_its_own_session_not_from_today()
    {
        using var journal = new JournalFolder();
        journal.Session(Mark.AddHours(-1), JumpAt(Mark.AddMinutes(-30), "Then", x: 42.0), DockedAt(Mark.AddMinutes(5), "Then"));
        var latest = JumpAt(Now.AddMinutes(-5), "Now", x: 99.0);
        journal.Session(Now.AddMinutes(-10), latest);

        var run = await Start(journal, new EddnCatchUp(null, startMark: Mark, clock: () => Now), enabled: true, replayed: latest);

        var docked = Assert.Single(run.Bodies, b => b.Contains("\"Docked\""));
        Assert.Contains("42", docked);
        Assert.DoesNotContain("99", docked);
    }

    [Fact]
    public async Task The_first_run_sends_nothing_and_marks_now()
    {
        using var journal = new JournalFolder();
        var latest = JumpAt(Now.AddMinutes(-5), "Before EDNexus");
        journal.Session(Now.AddMinutes(-10), latest);
        var path = Path.Combine(journal.Dir, "mark", "eddn-catchup.txt");

        var run = await Start(journal, new EddnCatchUp(path, clock: () => Now), enabled: true, replayed: latest);

        Assert.Empty(run.Bodies);
        Assert.Null(run.CatchUp.StartMark);
        Assert.Equal(Now, new EddnCatchUp(path).StartMark);
    }

    [Fact]
    public async Task With_EDDN_off_nothing_is_sent_and_the_mark_moves_past_it()
    {
        using var journal = new JournalFolder();
        var latest = JumpAt(Now.AddMinutes(-5), "While Off");
        journal.Session(Now.AddMinutes(-10), latest);

        var run = await Start(journal, new EddnCatchUp(null, startMark: Mark, clock: () => Now), enabled: false, replayed: latest);

        Assert.Empty(run.Bodies);
        Assert.Equal(Now.AddMinutes(-5), run.CatchUp.Current);
    }

    [Fact]
    public async Task When_the_relay_is_down_the_mark_stays_so_the_next_start_sends_it_again()
    {
        using var journal = new JournalFolder();
        var latest = JumpAt(Now.AddMinutes(-5), "Unsent");
        journal.Session(Now.AddMinutes(-10), JumpAt(Now.AddMinutes(-8), "Also Unsent"), latest);
        var path = Path.Combine(journal.Dir, "eddn-catchup.txt");
        File.WriteAllText(path, Mark.ToString("O"));

        var run = await Start(journal, new EddnCatchUp(path, clock: () => Now), enabled: true,
            status: HttpStatusCode.ServiceUnavailable, replayed: latest);

        Assert.NotEmpty(run.Bodies);
        Assert.Equal(Mark, run.CatchUp.Current);
        Assert.Equal(Mark, new EddnCatchUp(path).StartMark);
    }

    [Fact]
    public void Live_events_move_the_mark_only_once_the_backfill_is_done()
    {
        var catchUp = new EddnCatchUp(null, startMark: Mark, clock: () => Now);
        catchUp.BeginBackfill();
        catchUp.AdvanceLive(Now);
        Assert.Equal(Mark, catchUp.Current);

        catchUp.BackfillProgress(Mark.AddDays(1));
        Assert.Equal(Mark.AddDays(1), catchUp.Current);

        catchUp.EndBackfill(Now.AddMinutes(-1));
        Assert.Equal(Now, catchUp.Current);
    }
}
