using System.Net;
using System.Text.Json;
using EDNexus.Core.Journal;
using EDNexus.Core.Reporting;
using EDNexus.Core.Settings;
using EliteDangerous.Eddn;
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
        await uploader.FlushAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(3, handler.CallCount);
        Assert.Contains("first", sent[0]);
        Assert.Contains("second", sent[1]);   // sent while "first" waited out its retry delay
        Assert.Contains("first", sent[2]);    // the single retry
        Assert.All(results, r => Assert.True(r.Success));
        Assert.Equal(new[] { second, first }, results.Select(r => r.Message));
    }

    private static EddnMessage Message(string tag) => new()
    {
        SchemaRef = EddnSchemas.Journal,
        Envelope = new System.Text.Json.Nodes.JsonObject { ["$schemaRef"] = EddnSchemas.Journal, ["message"] = new System.Text.Json.Nodes.JsonObject { ["tag"] = tag } },
    };

    // --- Catch-up of events logged while EDNexus was closed ---

    private static readonly DateTimeOffset Now = new(2026, 12, 4, 4, 2, 52, TimeSpan.Zero);
    private static readonly DateTimeOffset LastSeen = new(2026, 12, 4, 3, 24, 30, TimeSpan.Zero);

    private static JournalEntry Entry(string json, bool historical)
    {
        Assert.True(JournalEntry.TryParse(json, historical, out var e));
        return e;
    }

    private static string JumpAt(DateTimeOffset t, string system) => $$"""
    { "timestamp": "{{t:yyyy-MM-ddTHH:mm:ssZ}}", "event": "FSDJump", "StarSystem": "{{system}}", "SystemAddress": 7, "StarPos": [1.0, 2.0, 3.0] }
    """;

    private static async Task<List<string>> Replay(EddnCatchUp? catchUp, bool enabled, params (string Json, bool Historical)[] events)
    {
        var settings = new AppSettings();
        settings.Reporting.Eddn.Enabled = enabled;
        var handler = new RecordingHandler(HttpStatusCode.OK);
        var bodies = handler.Bodies;
        var options = new EddnClientOptions { SoftwareName = "T", SoftwareVersion = "1", RetryDelay = TimeSpan.Zero, DisposeGrace = TimeSpan.FromMinutes(1) };
        var bus = new JournalEventBus();
        var bridge = new EddnBridge(bus, settings, new EddnUploader(options, new HttpClient(handler)),
            new EddnJournalTransformer(options), isSuppressed: () => false, log: null, catchUp: catchUp);
        foreach (var (json, historical) in events) bus.Publish(Entry(json, historical));
        await bridge.DisposeAsync();
        return bodies;
    }

    [Fact]
    public async Task Replayed_jumps_made_while_EDNexus_was_closed_are_uploaded()
    {
        var catchUp = new EddnCatchUp(null, startMark: LastSeen, clock: () => Now);

        var bodies = await Replay(catchUp, enabled: true,
            (JumpAt(LastSeen.AddMinutes(-5), "Already Sent"), true),
            (JumpAt(LastSeen, "Also Already Sent"), true),
            (JumpAt(new DateTimeOffset(2026, 12, 4, 3, 31, 21, TimeSpan.Zero), "Traikee YC-N b7-1"), true),
            (JumpAt(new DateTimeOffset(2026, 12, 4, 3, 56, 15, TimeSpan.Zero), "Traikee UR-W d1-73"), true));

        Assert.Equal(2, bodies.Count);
        Assert.Contains("Traikee YC-N b7-1", bodies[0]);
        Assert.Contains("Traikee UR-W d1-73", bodies[1]);
    }

    [Fact]
    public async Task Missed_events_older_than_the_window_are_not_uploaded()
    {
        var catchUp = new EddnCatchUp(null, startMark: Now.AddHours(-5), clock: () => Now);

        var bodies = await Replay(catchUp, enabled: true,
            (JumpAt(Now.AddHours(-2), "Too Old"), true),
            (JumpAt(Now.AddMinutes(-10), "Recent"), true));

        Assert.Single(bodies);
        Assert.Contains("Recent", bodies[0]);
    }

    [Fact]
    public async Task Without_a_mark_from_a_previous_run_nothing_is_caught_up()
    {
        var catchUp = new EddnCatchUp(null, startMark: null, clock: () => Now);

        Assert.Empty(await Replay(catchUp, enabled: true, (JumpAt(Now.AddMinutes(-10), "Recent"), true)));
    }

    [Fact]
    public async Task Events_handled_while_EDDN_was_off_are_not_sent_once_it_is_on()
    {
        var path = Path.Combine(Path.GetTempPath(), "ednexus-catchup-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            File.WriteAllText(path, LastSeen.ToString("O"));

            // EDDN off: the live jump is handled, not sent, and the mark moves past it.
            var off = new EddnCatchUp(path, clock: () => Now);
            Assert.Empty(await Replay(off, enabled: false, (JumpAt(Now.AddMinutes(-1), "While Off"), false)));

            // Next start with EDDN on: the same jump, now replayed, is not uploaded after all.
            var on = new EddnCatchUp(path, clock: () => Now);
            Assert.Equal(Now.AddMinutes(-1), on.StartMark);
            Assert.Empty(await Replay(on, enabled: true, (JumpAt(Now.AddMinutes(-1), "While Off"), true)));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
