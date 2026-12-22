using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using EDNexus.Core.Colonisation;
using EDNexus.Core.Dev;
using SignalThread.Elite.Journal;
using EDNexus.Core.State;
using EDNexus.Tests.Reporting;
using SignalThread.Elite.RavenColonial;
using Xunit;

namespace EDNexus.Tests.Colonisation;

public class AdoptedProjectTests : IDisposable
{
    private const string Id = "098d851d-883a-4e01-9979-810bcc1f51d2";
    private const string Id2 = "3684c1a4-46b2-467f-9a1e-0eee8c876056";
    private static readonly DateTimeOffset June1 = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ednx-adopt-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    // ---- id / link parsing ----

    [Theory]
    [InlineData(Id)]
    [InlineData("  098D851D-883A-4E01-9979-810BCC1F51D2  ")]
    [InlineData("{098d851d-883a-4e01-9979-810bcc1f51d2}")]
    [InlineData("098d851d883a4e019979810bcc1f51d2")]
    [InlineData("https://ravencolonial.com/#build=098d851d-883a-4e01-9979-810bcc1f51d2")]
    [InlineData("http://ravencolonial.com/#build=098d851d-883a-4e01-9979-810bcc1f51d2")]
    [InlineData("https://www.ravencolonial.com/#build=098d851d-883a-4e01-9979-810bcc1f51d2")]
    [InlineData("ravencolonial.com/#build=098d851d-883a-4e01-9979-810bcc1f51d2")]
    [InlineData("<https://ravencolonial.com/#build=098d851d-883a-4e01-9979-810bcc1f51d2>")]
    [InlineData("\"https://ravencolonial.com/#build=098d851d-883a-4e01-9979-810bcc1f51d2\"")]
    [InlineData("https://ravencolonial.com/#build=098d851d-883a-4e01-9979-810bcc1f51d2&tab=cargo")]
    [InlineData("https://ravencolonial.com/?build=098d851d-883a-4e01-9979-810bcc1f51d2")]
    [InlineData("https://RavenColonial.com/#BUILD=098D851D-883A-4E01-9979-810BCC1F51D2")]
    public void A_build_id_or_share_link_parses_to_the_lower_case_id(string input)
    {
        Assert.True(RavenBuildId.TryParse(input, out var id));
        Assert.Equal(Id, id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("hello")]
    [InlineData("098d851d-883a-4e01-9979")]                                          // truncated
    [InlineData("00000000-0000-0000-0000-000000000000")]                             // empty GUID
    [InlineData("https://ravencolonial.com/")]                                       // no build
    [InlineData("https://ravencolonial.com/#build")]                                 // the "new build" page
    [InlineData("https://ravencolonial.com/#build=")]
    [InlineData("https://ravencolonial.com/#build=not-a-guid")]
    [InlineData("https://ravencolonial.com/#sys=Sol")]
    [InlineData("https://example.com/#build=098d851d-883a-4e01-9979-810bcc1f51d2")]  // someone else's site
    [InlineData("https://ravencolonial.com.evil.example/#build=098d851d-883a-4e01-9979-810bcc1f51d2")]
    [InlineData("ftp://ravencolonial.com/#build=098d851d-883a-4e01-9979-810bcc1f51d2")]
    [InlineData("../../api/fc/1")]
    public void Anything_else_is_rejected(string? input)
    {
        Assert.False(RavenBuildId.TryParse(input, out var id));
        Assert.Equal("", id);
    }

    [Fact]
    public void ToLink_writes_the_link_the_site_itself_shares_and_it_parses_back()
    {
        var link = RavenBuildId.ToLink(Id);
        Assert.Equal("https://ravencolonial.com/#build=" + Id, link);
        Assert.True(RavenBuildId.TryParse(link, out var back));
        Assert.Equal(Id, back);
    }

    // ---- lookup by id (adapter over the client) ----

    private const string ProjectJson = """
    { "buildId":"098d851d-883a-4e01-9979-810bcc1f51d2", "buildName":"Trumpler Gateway", "systemName":"Floanth XA-O a59-0",
      "marketId":3964954626, "sumNeed":"700", "maxNeed":21835, "complete":false, "architectName":"Someone",
      "commodities":{ "steel":500, "$Aluminium_name;":200 }, "commanders":{ "Someone":[] } }
    """;

    private static RavenColonialProjectLookup Lookup(RecordingHandler handler)
        => new(new RavenColonialClient(new RavenColonialClientOptions { SoftwareName = "t", SoftwareVersion = "1" }, new HttpClient(handler)));

    [Fact]
    public async Task GetByIdAsync_maps_the_project_with_its_id_and_market()
    {
        var handler = new RecordingHandler(body: ProjectJson);
        var result = await Lookup(handler).GetByIdAsync(Id, TestContext.Current.CancellationToken);

        Assert.Null(result.Error);
        var p = result.Project!;
        Assert.Equal(Id, p.BuildId);
        Assert.Equal(3964954626L, p.MarketId);
        Assert.Equal("Trumpler Gateway", p.BuildName);
        Assert.Equal(700, p.SumRemaining);
        Assert.Equal(200, p.Remaining["aluminium"]);   // canonicalised like a depot line
        Assert.EndsWith("/api/project/" + Id, handler.Uris.Single()!.AbsolutePath);
    }

    [Fact]
    public async Task GetByIdAsync_tells_an_unknown_project_from_a_failed_lookup()
    {
        var unknown = await Lookup(new RecordingHandler(HttpStatusCode.NotFound, "")).GetByIdAsync(Id, TestContext.Current.CancellationToken);
        Assert.Null(unknown.Project);
        Assert.Null(unknown.Error);

        var failed = await Lookup(new RecordingHandler(HttpStatusCode.InternalServerError, "boom")).GetByIdAsync(Id, TestContext.Current.CancellationToken);
        Assert.Null(failed.Project);
        Assert.Contains("500", failed.Error);
    }

    [Fact]
    public async Task GetByIdAsync_never_sends_something_that_is_not_a_build_id()
    {
        var handler = new RecordingHandler(body: ProjectJson);
        var result = await Lookup(handler).GetByIdAsync("../fc/1", TestContext.Current.CancellationToken);
        Assert.Null(result.Project);
        Assert.Null(result.Error);
        Assert.Equal(0, handler.CallCount);
    }

    // ---- tracker ----

    private static (JournalEventBus bus, ColonisationTracker tracker) NewTracker()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        return (bus, new ColonisationTracker(bus, state));
    }

    private static void Publish(JournalEventBus bus, string json)
    {
        Assert.True(JournalEntry.TryParse(json, historical: false, out var entry));
        bus.Publish(entry);
    }

    private static string Depot(long id) =>
        "{ \"timestamp\":\"2026-06-03T00:00:00Z\", \"event\":\"ColonisationConstructionDepot\", \"MarketID\":" + id
        + ", \"ConstructionProgress\":0.1, \"ConstructionComplete\":false, \"ConstructionFailed\":false, \"ResourcesRequired\":[ "
        + """{ "Name":"$steel_name;", "Name_Localised":"Steel", "RequiredAmount":100, "ProvidedAmount":40, "Payment":1 }""" + " ] }";

    private static AdoptedProject Adopted(string id = Id, long? market = null, DateTimeOffset? at = null)
        => new(id, "Trumpler Gateway", "Floanth", market, at ?? June1);

    [Fact]
    public void Adopting_a_project_with_no_local_depot_shows_it_on_its_own()
    {
        var (bus, tracker) = NewTracker();
        Publish(bus, Depot(11));
        var changes = 0;
        tracker.Changed += () => changes++;

        tracker.Adopt(Adopted());

        Assert.Equal(1, changes);
        Assert.Equal(Id, tracker.SelectedAdopted!.BuildId);
        Assert.Null(tracker.SelectedSite);
        Assert.Empty(tracker.FocusedSites);   // nothing local to link to the shopping list
        Assert.Single(tracker.AdoptedProjects);
    }

    [Fact]
    public void Adopting_a_project_whose_depot_is_tracked_selects_that_depot()
    {
        var (bus, tracker) = NewTracker();
        Publish(bus, Depot(11));
        Publish(bus, Depot(22));

        tracker.Adopt(Adopted(market: 11));

        Assert.Null(tracker.SelectedAdopted);
        Assert.Equal(11, tracker.SelectedSite!.MarketId);
        Assert.Equal(Id, tracker.AdoptedForMarket(11)!.BuildId);
        Assert.Null(tracker.AdoptedForMarket(22));
    }

    [Fact]
    public void Docking_at_a_depot_takes_the_selection_back_and_picking_returns_to_the_adopted_project()
    {
        var (bus, tracker) = NewTracker();
        tracker.Adopt(Adopted());
        Publish(bus, Depot(11));

        Assert.Null(tracker.SelectedAdopted);
        Assert.Equal(11, tracker.SelectedSite!.MarketId);

        tracker.SelectAdopted(Id);
        Assert.Equal(Id, tracker.SelectedAdopted!.BuildId);
        tracker.Select(11);
        Assert.Null(tracker.SelectedAdopted);

        tracker.SelectAdopted("not-adopted");   // ignored
        Assert.Equal(11, tracker.SelectedSite!.MarketId);
    }

    [Fact]
    public void With_no_local_projects_the_newest_adopted_one_shows()
    {
        var (_, tracker) = NewTracker();
        tracker.Adopt(Adopted(Id, at: June1));
        tracker.Adopt(Adopted(Id2, at: June1.AddDays(1)));
        tracker.Unadopt(Id2);

        Assert.Equal(Id, tracker.SelectedAdopted!.BuildId);
    }

    [Fact]
    public void Adopting_again_keeps_the_original_adoption_time_and_unadopt_keeps_the_depot()
    {
        var (bus, tracker) = NewTracker();
        Publish(bus, Depot(11));
        tracker.Adopt(Adopted(market: 11, at: June1));
        tracker.Adopt(Adopted(market: 11, at: June1.AddDays(3)) with { BuildName = "Renamed" });

        var only = Assert.Single(tracker.AdoptedProjects);
        Assert.Equal("Renamed", only.BuildName);
        Assert.Equal(June1, only.Adopted);

        Assert.True(tracker.Unadopt(Id));
        Assert.False(tracker.Unadopt(Id));
        Assert.Empty(tracker.AdoptedProjects);
        Assert.Equal(11, tracker.SelectedSite!.MarketId);   // the depot is the commander's own record
    }

    [Fact]
    public void Show_all_hides_the_adopted_project_and_clear_drops_it()
    {
        var (bus, tracker) = NewTracker();
        Publish(bus, Depot(11));
        tracker.Adopt(Adopted());
        tracker.SetShowAll(true);

        Assert.Null(tracker.SelectedAdopted);
        Assert.Equal(11, tracker.SelectedSite!.MarketId);

        tracker.Clear();
        Assert.Empty(tracker.AdoptedProjects);
        Assert.Null(tracker.SelectedAdopted);
    }

    // ---- persistence ----

    [Fact]
    public void Adopted_projects_and_the_adopted_selection_survive_a_save_and_load()
    {
        var (bus, tracker) = NewTracker();
        Publish(bus, Depot(11));
        tracker.Adopt(Adopted(Id2, market: 11, at: June1));
        tracker.Adopt(Adopted(Id, at: June1.AddDays(1)));   // no depot: selected on its own

        var store = new ColonisationProjectStore(_dir);
        Assert.True(store.TrySave("CMDR Test", tracker.Snapshot()));

        var (_, fresh) = NewTracker();
        fresh.Restore(store.Load("CMDR Test"));

        Assert.Equal(new[] { Id, Id2 }, fresh.AdoptedProjects.Select(a => a.BuildId));   // newest first
        Assert.Equal(Id, fresh.SelectedAdopted!.BuildId);
        Assert.Equal(11L, fresh.AdoptedForMarket(11)!.MarketId);
        var saved = fresh.AdoptedProjects.Single(a => a.BuildId == Id);
        Assert.Equal("Trumpler Gateway", saved.BuildName);
        Assert.Equal("Floanth", saved.SystemName);
        Assert.Null(saved.MarketId);
        Assert.Equal(June1.AddDays(1), saved.Adopted);
    }

    [Fact]
    public void A_file_from_before_adoption_existed_loads_with_no_adopted_projects()
    {
        Directory.CreateDirectory(_dir);
        var store = new ColonisationProjectStore(_dir);
        File.WriteAllText(store.PathFor("CMDR Test"), """{ "Version":1, "SelectedMarketId":11, "ShowAll":false, "Projects":[] }""");

        var data = store.Load("CMDR Test");
        Assert.Empty(data.ToAdopted());
        Assert.Null(data.SelectedBuildId);
    }

    [Fact]
    public void Damaged_adopted_records_are_repaired_or_dropped_never_thrown_on()
    {
        Directory.CreateDirectory(_dir);
        var store = new ColonisationProjectStore(_dir);
        File.WriteAllText(store.PathFor("CMDR Test"), """
            { "Projects":[], "SelectedBuildId":"garbage",
              "Adopted":[ null, { }, { "BuildId":"nope" },
                          { "BuildId":"https://ravencolonial.com/#build=098D851D-883A-4E01-9979-810BCC1F51D2", "MarketId":-4 },
                          { "BuildId":"3684c1a4-46b2-467f-9a1e-0eee8c876056", "BuildName":"  Annex  ", "MarketId":77 } ] }
            """);

        var (_, tracker) = NewTracker();
        tracker.Restore(store.Load("CMDR Test"));

        var adopted = tracker.AdoptedProjects.OrderBy(a => a.BuildId).ToList();
        Assert.Equal(new[] { Id, Id2 }, adopted.Select(a => a.BuildId));
        Assert.Null(adopted[0].MarketId);            // a negative market id is no market id
        Assert.Equal("", adopted[0].BuildName);
        Assert.Equal(Id, adopted[0].DisplayName);    // falls back to the id
        Assert.Equal("Annex", adopted[1].BuildName);
        Assert.Equal(77L, adopted[1].MarketId);
    }

    [Fact]
    public void Restore_does_not_override_a_project_adopted_this_session()
    {
        var (_, tracker) = NewTracker();
        tracker.Adopt(Adopted() with { BuildName = "Live" });
        var saved = new ColonisationProjectData
        {
            SelectedBuildId = Id2,
            Adopted = new List<AdoptedProjectRecord?>
            {
                new() { BuildId = Id, BuildName = "Old" },
                new() { BuildId = Id2, BuildName = "Other" },
            },
        };

        tracker.Restore(saved);

        Assert.Equal("Live", tracker.AdoptedProjects.Single(a => a.BuildId == Id).BuildName);
        Assert.Equal(Id, tracker.SelectedAdopted!.BuildId);   // live selection kept
    }

    [Fact]
    public void Persistence_writes_an_adoption_to_disk()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        var tracker = new ColonisationTracker(bus, state);
        var store = new ColonisationProjectStore(_dir);
        using (var persistence = new ColonisationProjectPersistence(bus, state, tracker, store))
        {
            Publish(bus, """{ "timestamp":"2026-06-03T00:00:00Z", "event":"LoadGame", "Commander":"CMDR Test" }""");
            tracker.Adopt(Adopted());
            persistence.Flush();
        }

        var loaded = store.Load("CMDR Test");
        Assert.Equal(Id, Assert.Single(loaded.ToAdopted()).BuildId);
        Assert.Equal(Id, loaded.SelectedBuildId);
    }

    // ---- developer-mode sample tracker ----

    [Fact]
    public async Task The_sample_tracker_answers_offline_and_the_same_id_gives_the_same_project()
    {
        var sample = new SampleSharedProjectLookup();
        foreach (var id in SampleSharedProjectLookup.ExampleBuildIds)
        {
            var a = await sample.GetByIdAsync(RavenBuildId.ToLink(id), TestContext.Current.CancellationToken);
            var b = await sample.GetByIdAsync(id, TestContext.Current.CancellationToken);
            Assert.Null(a.Error);
            Assert.NotNull(a.Project);
            Assert.Equal(id, a.Project!.BuildId);
            Assert.Equal(a.Project.BuildName, b.Project!.BuildName);
            Assert.Equal(a.Project.SumRemaining, b.Project.SumRemaining);
            Assert.Equal(a.Project.Remaining.Values.Sum(), a.Project.SumRemaining);
            Assert.True(a.Project.MaxNeed >= a.Project.SumRemaining);
        }

        var unknown = await sample.GetByIdAsync(SampleSharedProjectLookup.ExampleUnknownBuildId, TestContext.Current.CancellationToken);
        Assert.Null(unknown.Project);
        Assert.Null(unknown.Error);

        var failing = await sample.GetByIdAsync("fa110000-0000-4000-8000-000000000000", TestContext.Current.CancellationToken);
        Assert.Null(failing.Project);
        Assert.NotNull(failing.Error);
    }

    [Fact]
    public async Task The_dev_switch_uses_the_sample_only_while_developer_mode_is_on()
    {
        var dev = false;
        var live = new RecordingHandler(HttpStatusCode.NotFound, "");
        var lookup = new DevSwitchingSharedProjectLookup(Lookup(live), new SampleSharedProjectLookup(), () => dev);

        Assert.Null((await lookup.GetByIdAsync(SampleSharedProjectLookup.ExampleBuildIds[0], TestContext.Current.CancellationToken)).Project);
        Assert.Equal(1, live.CallCount);

        dev = true;
        Assert.NotNull((await lookup.GetByIdAsync(SampleSharedProjectLookup.ExampleBuildIds[0], TestContext.Current.CancellationToken)).Project);
        Assert.Equal(1, live.CallCount);   // nothing left the machine
    }
}
