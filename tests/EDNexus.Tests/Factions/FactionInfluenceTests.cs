using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using EDNexus.Core.Dev;
using EDNexus.Core.Factions;
using SignalThread.Elite.Journal;
using SignalThread.Elite.EliteBgs;
using Xunit;

namespace EDNexus.Tests.Factions;

public class InfluenceScaleTests
{
    [Fact]
    public void A_fraction_set_is_kept_as_is()
    {
        var r = InfluenceScale.NormaliseSet(new double?[] { 0.518962, 0.177645, 0.8, null });
        Assert.Equal(new double?[] { 0.518962, 0.177645, 0.8, null }, r);
    }

    [Fact]
    public void A_percent_set_is_divided_by_100_including_its_small_values()
    {
        var r = InfluenceScale.NormaliseSet(new double?[] { 51.9, 47.3, 0.8 });
        Assert.Equal(0.519, r[0]!.Value, 6);
        Assert.Equal(0.473, r[1]!.Value, 6);
        Assert.Equal(0.008, r[2]!.Value, 6);   // not 80%: the set is percent
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(250.0)]
    public void Garbage_values_are_dropped_not_clamped(double raw)
        => Assert.Null(InfluenceScale.NormaliseSingle(raw));

    [Fact]
    public void A_lone_value_above_one_is_percent()
    {
        Assert.Equal(0.125, InfluenceScale.NormaliseSingle(12.5));
        Assert.Equal(1.0, InfluenceScale.NormaliseSingle(1.0));
        Assert.Equal(0.42, InfluenceScale.NormaliseSingle(0.42));
    }
}

public class JournalFactionParserTests
{
    // Trimmed from a real FSDJump (2026-12), plus states and a conflict in the game's shapes.
    internal const string Jump = """
        {"timestamp":"2026-12-10T02:05:16Z","event":"FSDJump","StarSystem":"HIP 12837","SystemAddress":560249932131,
         "Factions":[
           {"Name":"Monarchy of HIP 12837","FactionState":"None","Government":"Feudal","Influence":0.070858,"Allegiance":"Independent",
            "Happiness":"$Faction_HappinessBand2;","Happiness_Localised":"Happy","MyReputation":0.0},
           {"Name":"Bulungu Empire Assembly","FactionState":"Boom","Government":"Patronage","Influence":0.518962,"Allegiance":"Empire",
            "Happiness":"$Faction_HappinessBand2;","MyReputation":0.0,
            "ActiveStates":[{"State":"Boom"}],"PendingStates":[{"State":"CivilWar","Trend":0}],"RecoveringStates":[{"State":"PublicHoliday","Trend":0}]},
           {"Name":"Galactic Rangers","FactionState":"Election","Government":"Corporate","Influence":0.137725,"Allegiance":"Independent"},
           {"FactionState":"None"}, "junk"
         ],
         "SystemFaction":{"Name":"Bulungu Empire Assembly","FactionState":"Boom"},
         "Conflicts":[{"WarType":"election","Status":"active","Faction1":{"Name":"Galactic Rangers","Stake":"","WonDays":1},
                       "Faction2":{"Name":"Monarchy of HIP 12837","Stake":"X","WonDays":0}},
                      {"WarType":"war"}]}
        """;

    internal static JournalEntry Entry(string json, bool historical = false)
    {
        Assert.True(JournalEntry.TryParse(json.ReplaceLineEndings(" "), historical, out var e));
        return e;
    }

    [Fact]
    public void Parses_factions_states_controlling_faction_and_conflicts()
    {
        var r = JournalFactionParser.Parse(Entry(Jump))!;

        Assert.Equal("HIP 12837", r.SystemName);
        Assert.Equal(560249932131, r.SystemAddress);
        Assert.Equal("Bulungu Empire Assembly", r.ControllingFaction);
        Assert.Equal(3, r.Factions.Count);   // the nameless and non-object entries are skipped

        var bulungu = r.Factions.Single(f => f.Name == "Bulungu Empire Assembly");
        Assert.True(bulungu.IsControlling);
        Assert.Equal(0.518962, bulungu.Influence);
        Assert.Equal("boom", Assert.Single(bulungu.Active).Key);
        Assert.Equal("civilwar", Assert.Single(bulungu.Pending).Key);
        Assert.Equal("publicholiday", Assert.Single(bulungu.Recovering).Key);
        Assert.Null(bulungu.Happiness);   // only the "$...;" symbol: not shown

        Assert.Equal("Happy", r.Factions.Single(f => f.Name.StartsWith("Monarchy")).Happiness);
        // No ActiveStates list: the legacy single FactionState stands in.
        Assert.Equal("election", Assert.Single(r.Factions.Single(f => f.Name == "Galactic Rangers").Active).Key);

        var conflict = Assert.Single(r.Conflicts);   // the war without factions is skipped
        Assert.Equal("election", conflict.WarType);
        Assert.Equal(1, conflict.Faction1Days);
    }

    [Fact]
    public void Legacy_string_SystemFaction_and_missing_fields_do_not_throw()
    {
        var r = JournalFactionParser.Parse(Entry("""
            {"timestamp":"2017-01-01T00:00:00Z","event":"FSDJump","StarSystem":"Lave","SystemFaction":"Lave Radio",
             "Factions":[{"Name":"Lave Radio","Influence":"high"}],"Conflicts":"nope"}
            """))!;
        Assert.Equal("Lave Radio", r.ControllingFaction);
        Assert.Null(Assert.Single(r.Factions).Influence);
        Assert.Empty(r.Conflicts);

        Assert.Null(JournalFactionParser.Parse(Entry("""{"timestamp":"2026-01-01T00:00:00Z","event":"FSDJump"}""")));
        Assert.Empty(JournalFactionParser.Parse(Entry("""{"timestamp":"2026-01-01T00:00:00Z","event":"Location","StarSystem":"Empty"}"""))!.Factions);
    }
}

public class FactionMergerTests
{
    private static FactionStanding F(string name, double? infl, FactionDataSource src, string? gov = null, params string[] pending)
        => new(name, infl, null, gov, null, null, Array.Empty<FactionStateEntry>(),
            pending.Select(p => new FactionStateEntry(p)).ToList(), Array.Empty<FactionStateEntry>(), false, null, src);

    private static FactionReport Report(DateTimeOffset? at, string? controlling, params FactionStanding[] f)
        => new("Sol", null, at, controlling, f, Array.Empty<FactionConflictInfo>());

    private static readonly DateTimeOffset T0 = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Journal_wins_and_EliteBgs_only_fills_gaps_and_stale_factions_are_left_out()
    {
        var journal = Report(T0, "A", F("A", 0.6, FactionDataSource.Journal), F("B", 0.4, FactionDataSource.Journal));
        var remote = Report(T0.AddMinutes(-10), "Z",
            F("a", 0.5, FactionDataSource.EliteBgs, "Democracy", "war"),
            F("Gone", 0.1, FactionDataSource.EliteBgs));

        var m = FactionMerger.Merge(journal, remote, previous: null);

        Assert.Equal("A", m.ControllingFaction);   // the journal's controlling faction beats EliteBGS's
        Assert.Equal(new[] { "A", "B" }, m.Factions.Select(f => f.Name));
        var a = m.Factions[0];
        Assert.Equal(0.6, a.Influence);            // journal influence, not EliteBGS's 0.5
        Assert.Equal("Democracy", a.Government);   // gap filled
        Assert.Equal(FactionDataSource.Both, a.Source);
        Assert.True(a.IsControlling);
        Assert.Equal(FactionDataSource.Journal, m.Factions[1].Source);
        Assert.Null(m.TrendSince);                 // EliteBGS reply is too recent to be a baseline
    }

    [Fact]
    public void Without_journal_data_EliteBgs_rows_are_shown_on_their_own()
    {
        var remote = Report(T0, "Y", F("X", 0.3, FactionDataSource.EliteBgs), F("Y", 0.7, FactionDataSource.EliteBgs));

        var m = FactionMerger.Merge(null, remote, null);

        Assert.Equal(new[] { "Y", "X" }, m.Factions.Select(f => f.Name));
        Assert.All(m.Factions, f => Assert.Equal(FactionDataSource.EliteBgs, f.Source));
        Assert.Equal("Y", m.ControllingFaction);
        Assert.True(m.Factions[0].IsControlling);
    }

    [Fact]
    public void Trend_compares_against_the_previous_journal_snapshot()
    {
        var before = Report(T0.AddDays(-1), "A", F("A", 0.55, FactionDataSource.Journal), F("B", 0.45, FactionDataSource.Journal));
        var now = Report(T0, "A", F("A", 0.6, FactionDataSource.Journal), F("B", 0.35, FactionDataSource.Journal), F("New", 0.05, FactionDataSource.Journal));

        var m = FactionMerger.Merge(now, null, before);

        Assert.Equal(0.05, m.Factions.Single(f => f.Name == "A").InfluenceChange!.Value, 6);
        Assert.Equal(-0.10, m.Factions.Single(f => f.Name == "B").InfluenceChange!.Value, 6);
        Assert.Null(m.Factions.Single(f => f.Name == "New").InfluenceChange);
        Assert.Equal(T0.AddDays(-1), m.TrendSince);
    }

    [Fact]
    public void An_older_EliteBgs_reply_serves_as_the_baseline_when_there_is_no_earlier_visit()
    {
        var journal = Report(T0, "A", F("A", 0.6, FactionDataSource.Journal));
        var remote = Report(T0.AddHours(-20), "A", F("A", 0.58, FactionDataSource.EliteBgs));

        var m = FactionMerger.Merge(journal, remote, null);

        Assert.Equal(0.02, m.Factions[0].InfluenceChange!.Value, 6);
        Assert.Equal(T0.AddHours(-20), m.TrendSince);
    }

    [Fact]
    public void SameInfluences_ignores_order_and_case()
    {
        var a = Report(T0, null, F("A", 0.6, FactionDataSource.Journal), F("B", 0.4, FactionDataSource.Journal));
        var b = Report(T0, null, F("b", 0.4, FactionDataSource.Journal), F("a", 0.6, FactionDataSource.Journal));
        Assert.True(FactionMerger.SameInfluences(a, b));
        Assert.False(FactionMerger.SameInfluences(a, Report(T0, null, F("A", 0.61, FactionDataSource.Journal), F("B", 0.39, FactionDataSource.Journal))));
    }
}

public class FactionInfluenceTrackerTests
{
    private sealed class StubSource(Func<string, FactionLookupResult> answer) : IFactionInfluenceSource
    {
        public List<string> Calls { get; } = new();
        public string SourceName => "stub";

        public Task<FactionLookupResult> GetSystemAsync(string systemName, CancellationToken ct = default)
        {
            lock (Calls) Calls.Add(systemName);
            return Task.FromResult(answer(systemName));
        }
    }

    private sealed class ThrowingSource : IFactionInfluenceSource
    {
        public string SourceName => "throws";
        public Task<FactionLookupResult> GetSystemAsync(string systemName, CancellationToken ct = default)
            => throw new InvalidOperationException("boom");
    }

    private static FactionLookupResult Found(string system) => new(FactionLookupStatus.Found, new FactionReport(
        system, null, DateTimeOffset.UtcNow.AddDays(-2), "Bulungu Empire Assembly",
        new[]
        {
            new FactionStanding("Bulungu Empire Assembly", 0.5, null, null, null, null, Array.Empty<FactionStateEntry>(),
                new[] { new FactionStateEntry("war", 1) }, Array.Empty<FactionStateEntry>(), true, null, FactionDataSource.EliteBgs),
        }, Array.Empty<FactionConflictInfo>()));

    private static string Arrival(string system, long address, bool factions = true) => factions
        ? $$"""{"timestamp":"2026-12-10T02:05:16Z","event":"FSDJump","StarSystem":"{{system}}","SystemAddress":{{address}},"Factions":[{"Name":"F {{system}}","Influence":1.0}]}"""
        : $$"""{"timestamp":"2026-12-10T02:05:16Z","event":"FSDJump","StarSystem":"{{system}}","SystemAddress":{{address}}}""";

    [Fact]
    public async Task The_replay_never_looks_anything_up_until_the_engine_asks()
    {
        var bus = new JournalEventBus();
        var source = new StubSource(Found);
        using var tracker = new FactionInfluenceTracker(bus, source, debounce: TimeSpan.Zero);

        bus.Publish(JournalFactionParserTests.Entry(JournalFactionParserTests.Jump, historical: true));
        bus.Publish(JournalFactionParserTests.Entry(Arrival("Elsewhere", 2), historical: true));
        bus.Publish(JournalFactionParserTests.Entry(JournalFactionParserTests.Jump, historical: true));
        tracker.RefreshLookup();   // before the replay is over: a no-op
        Assert.Empty(source.Calls);

        tracker.RequestLookup();
        await tracker.WhenLookupSettledAsync();

        Assert.Equal(new[] { "HIP 12837" }, source.Calls);
        var snap = tracker.Current!;
        Assert.Equal(EliteBgsLookupStatus.Found, snap.EliteBgs);
        // Journal rows kept; the one EliteBGS also lists is enriched.
        Assert.Equal(3, snap.Factions.Count);
        Assert.Equal(FactionDataSource.Both, snap.Factions.Single(f => f.Name == "Bulungu Empire Assembly").Source);
        Assert.Equal(0.518962, snap.Factions[0].Influence);
    }

    [Fact]
    public async Task An_EliteBgs_failure_shows_unavailable_keeps_journal_data_and_can_be_retried()
    {
        var bus = new JournalEventBus();
        var fail = true;
        var source = new StubSource(s => fail ? new FactionLookupResult(FactionLookupStatus.Unavailable, Error: "HTTP 500") : Found(s));
        using var tracker = new FactionInfluenceTracker(bus, source, debounce: TimeSpan.Zero);

        bus.Publish(JournalFactionParserTests.Entry(JournalFactionParserTests.Jump));
        await tracker.WhenLookupSettledAsync();

        var snap = tracker.Current!;
        Assert.Equal(EliteBgsLookupStatus.Unavailable, snap.EliteBgs);
        Assert.Equal("HTTP 500", snap.EliteBgsError);
        Assert.Equal(3, snap.Factions.Count);
        Assert.All(snap.Factions, f => Assert.Equal(FactionDataSource.Journal, f.Source));

        fail = false;
        tracker.RefreshLookup();
        await tracker.WhenLookupSettledAsync();
        Assert.Equal(EliteBgsLookupStatus.Found, tracker.Current!.EliteBgs);

        // Settled for this visit: docking again does not ask a second time.
        bus.Publish(JournalFactionParserTests.Entry("""{"timestamp":"2026-12-10T02:10:00Z","event":"Docked","StarSystem":"HIP 12837","SystemAddress":560249932131}"""));
        await tracker.WhenLookupSettledAsync();
        Assert.Equal(2, source.Calls.Count);
    }

    [Fact]
    public async Task A_throwing_source_is_contained()
    {
        var bus = new JournalEventBus();
        using var tracker = new FactionInfluenceTracker(bus, new ThrowingSource(), debounce: TimeSpan.Zero);

        bus.Publish(JournalFactionParserTests.Entry(JournalFactionParserTests.Jump));
        await tracker.WhenLookupSettledAsync();

        Assert.Equal(EliteBgsLookupStatus.Unavailable, tracker.Current!.EliteBgs);
        Assert.Equal("boom", tracker.Current!.EliteBgsError);
    }

    [Fact]
    public async Task The_real_client_answering_HTTP_500_is_reported_as_unavailable_without_throwing()
    {
        var handler = new StatusHandler(HttpStatusCode.InternalServerError);
        using var http = new HttpClient(handler);
        using var client = new EliteBgsClient(new EliteBgsClientOptions { SoftwareName = "t", SoftwareVersion = "1" }, http);
        var bus = new JournalEventBus();
        using var tracker = new FactionInfluenceTracker(bus, new EliteBgsFactionSource(client), debounce: TimeSpan.Zero);

        bus.Publish(JournalFactionParserTests.Entry(JournalFactionParserTests.Jump));
        await tracker.WhenLookupSettledAsync();

        Assert.Equal(1, handler.Calls);
        Assert.Contains("/api/ebgs/v5/systems?name=HIP%2012837", handler.LastUri!.AbsoluteUri);
        var snap = tracker.Current!;
        Assert.Equal(EliteBgsLookupStatus.Unavailable, snap.EliteBgs);
        Assert.Equal("HTTP 500", snap.EliteBgsError);
        Assert.Equal(3, snap.Factions.Count);
    }

    [Fact]
    public async Task The_real_client_reply_in_percent_is_normalised_and_merged()
    {
        var handler = new StatusHandler(HttpStatusCode.OK, """
            { "docs": [ { "name": "Nowhere", "controlling_minor_faction": "Big", "updated_at": "2026-12-01T00:00:00Z",
              "factions": [ { "name": "Big", "faction_details": { "faction_presence": { "influence": 62.5,
                                "pending_states": [ { "state": "expansion", "trend": 0 } ] } } },
                            { "name": "Small", "faction_details": { "faction_presence": { "influence": 37.5 } } } ] } ] }
            """);
        using var http = new HttpClient(handler);
        using var client = new EliteBgsClient(new EliteBgsClientOptions { SoftwareName = "t", SoftwareVersion = "1" }, http);
        var bus = new JournalEventBus();
        using var tracker = new FactionInfluenceTracker(bus, new EliteBgsFactionSource(client), debounce: TimeSpan.Zero);

        // Docked with no arrival in the journal: EliteBGS is all there is.
        bus.Publish(JournalFactionParserTests.Entry("""{"timestamp":"2026-12-10T02:10:00Z","event":"Docked","StarSystem":"Nowhere","SystemAddress":9}"""));
        await tracker.WhenLookupSettledAsync();

        var snap = tracker.Current!;
        Assert.Equal(EliteBgsLookupStatus.Found, snap.EliteBgs);
        Assert.Equal("Big", snap.ControllingFaction);
        Assert.Equal(0.625, snap.Factions[0].Influence);
        Assert.Equal(0.375, snap.Factions[1].Influence);
        Assert.Equal("expansion", Assert.Single(snap.Factions[0].Pending).Key);
        Assert.Null(snap.JournalAt);
    }

    [Fact]
    public async Task Moving_on_before_the_debounce_elapses_cancels_the_lookup()
    {
        var clock = new ManualTimeProvider();
        var bus = new JournalEventBus();
        var source = new StubSource(Found);
        using var tracker = new FactionInfluenceTracker(bus, source, time: clock, debounce: TimeSpan.FromSeconds(2));

        bus.Publish(JournalFactionParserTests.Entry(Arrival("One", 1)));
        bus.Publish(JournalFactionParserTests.Entry("""{"timestamp":"2026-12-10T02:05:20Z","event":"Docked","StarSystem":"One","SystemAddress":1}"""));
        Assert.Equal(EliteBgsLookupStatus.Pending, tracker.Current!.EliteBgs);
        clock.Advance(TimeSpan.FromSeconds(1));
        bus.Publish(JournalFactionParserTests.Entry(Arrival("Two", 2)));
        clock.Advance(TimeSpan.FromSeconds(3));
        await tracker.WhenLookupSettledAsync();

        Assert.Equal(new[] { "Two" }, source.Calls);   // One's burst was coalesced, then dropped
        Assert.Equal("Two", tracker.Current!.SystemName);
        Assert.Equal(EliteBgsLookupStatus.Found, tracker.Current!.EliteBgs);
    }

    [Fact]
    public void With_the_opt_in_off_nothing_is_requested_and_the_status_is_off()
    {
        var bus = new JournalEventBus();
        var source = new StubSource(Found);
        using var tracker = new FactionInfluenceTracker(bus, source, lookupEnabled: () => false, debounce: TimeSpan.Zero);

        bus.Publish(JournalFactionParserTests.Entry(JournalFactionParserTests.Jump));
        tracker.RequestLookup();

        Assert.Empty(source.Calls);
        Assert.Equal(EliteBgsLookupStatus.Off, tracker.Current!.EliteBgs);
        Assert.Equal(3, tracker.Current!.Factions.Count);
    }

    [Fact]
    public void A_revisit_with_new_influences_gives_a_trend_and_a_same_tick_repeat_does_not_reset_it()
    {
        var bus = new JournalEventBus();
        using var tracker = new FactionInfluenceTracker(bus);
        string Visit(string ts, double a) =>
            $$"""{"timestamp":"{{ts}}","event":"Location","StarSystem":"Sol","SystemAddress":10,"Factions":[{"Name":"A","Influence":{{a}}},{"Name":"B","Influence":{{1 - a}}}]}""";

        bus.Publish(JournalFactionParserTests.Entry(Visit("2026-12-08T00:00:00Z", 0.5), historical: true));
        bus.Publish(JournalFactionParserTests.Entry(Arrival("Elsewhere", 2, factions: false), historical: true));
        bus.Publish(JournalFactionParserTests.Entry(Visit("2026-12-10T00:00:00Z", 0.55), historical: true));
        bus.Publish(JournalFactionParserTests.Entry(Visit("2026-12-10T01:00:00Z", 0.55), historical: true));

        var snap = tracker.Current!;
        Assert.Equal(0.05, snap.Factions.Single(f => f.Name == "A").InfluenceChange!.Value, 6);
        Assert.Equal(new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero), snap.TrendSince);
    }

    private sealed class StatusHandler(HttpStatusCode status, string body = "") : HttpMessageHandler
    {
        public int Calls;
        public Uri? LastUri;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            LastUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }
}

public class FactionsSampleSourceTests
{
    [Fact]
    public void Is_registered_and_drives_the_tracker_through_the_real_bus()
    {
        Assert.Single(new DeveloperMode().Sources, s => s is FactionsSampleSource && s.CardKey == "factions");

        var bus = new JournalEventBus();
        using var tracker = new FactionInfluenceTracker(bus);
        new DeveloperMode().Randomize(bus, new Random(20261211), cardKey: "factions");

        var snap = tracker.Current!;
        Assert.InRange(snap.Factions.Count, 4, 7);
        Assert.NotNull(snap.ControllingFaction);
        Assert.Equal(1.0, snap.Factions.Sum(f => f.Influence ?? 0), 3);
        Assert.Contains(snap.Factions, f => f.IsControlling);
    }

    [Fact]
    public async Task The_offline_EliteBgs_stand_in_knows_the_sample_factions_and_fails_for_its_down_systems()
    {
        var source = new SampleFactionInfluenceSource();
        var found = await source.GetSystemAsync("Sol", TestContext.Current.CancellationToken);
        Assert.Equal(FactionLookupStatus.Found, found.Status);
        Assert.Equal(SampleFactionPool.For("Sol"), found.Report!.Factions.Select(f => f.Name));

        var down = await source.GetSystemAsync("Maia", TestContext.Current.CancellationToken);
        Assert.Equal(FactionLookupStatus.Unavailable, down.Status);
    }
}
