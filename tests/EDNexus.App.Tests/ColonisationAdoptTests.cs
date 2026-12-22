using System.Globalization;
using EDNexus.App.Resources;
using EDNexus.App.ViewModels;
using EDNexus.Core;
using EDNexus.Core.Colonisation;
using SignalThread.Elite.Journal;

namespace EDNexus.App.Tests;

/// <summary>The Colonisation card's adopt-by-id path, against an offline shared-project lookup.</summary>
public sealed class ColonisationAdoptTests : IDisposable
{
    private const string Id = "098d851d-883a-4e01-9979-810bcc1f51d2";
    private const string Link = "https://ravencolonial.com/#build=" + Id;
    private const string UnknownId = "3684c1a4-46b2-467f-9a1e-0eee8c876056";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ednexus-coloadopt-" + Guid.NewGuid().ToString("N"));
    private readonly FakeLookup _lookup = new();
    private readonly EngineHost _host;
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly CultureInfo _uiCulture = CultureInfo.CurrentUICulture;
    private bool _lookupEnabled = true;

    public ColonisationAdoptTests()
    {
        Directory.CreateDirectory(_dir);
        _host = new EngineHost(_dir, sharedProjects: _lookup);   // never started: events are published by hand
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        CultureInfo.CurrentUICulture = _uiCulture;
        _host.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private ColonisationCardViewModel Card() => new(new DashboardContext(
        () => _host, () => false, new Random(3), null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!,
        sharedProjectLookupEnabled: () => _lookupEnabled));

    private void Publish(string json)
    {
        Assert.True(JournalEntry.TryParse(json, historical: false, out var e));
        _host.Bus.Publish(e);
    }

    private void Depot(long marketId)
    {
        Publish("{ \"timestamp\":\"2026-06-03T00:00:00Z\", \"event\":\"Location\", \"Docked\":true, \"StationName\":\"Orbital Construction Site: Alpha\", "
            + "\"StationType\":\"SurfaceStation\", \"StarSystem\":\"Floanth\", \"MarketID\":" + marketId + " }");
        PublishDepot(marketId);
    }

    private void PublishDepot(long marketId) => Publish(
        "{ \"timestamp\":\"2026-06-03T00:00:00Z\", \"event\":\"ColonisationConstructionDepot\", \"MarketID\":" + marketId
        + ", \"ConstructionProgress\":0.1, \"ConstructionComplete\":false, \"ConstructionFailed\":false, \"ResourcesRequired\":[ "
        + """{ "Name":"$steel_name;", "Name_Localised":"Steel", "RequiredAmount":1000, "ProvidedAmount":400, "Payment":1 }""" + " ] }");

    private static SharedProject Project(long? marketId = null, string name = "Trumpler Gateway") => new(
        BuildName: name,
        SystemName: "Floanth",
        Remaining: new Dictionary<string, int> { ["steel"] = 500, ["liquidoxygen"] = 200 },
        SumRemaining: 700,
        MaxNeed: 2800,
        Complete: false,
        Architect: "Someone",
        Contributors: new[] { "Someone", "Jameson" },
        SourceName: "Raven Colonial",
        BuildId: Id,
        MarketId: marketId);

    [Fact]
    public async Task Pasting_a_link_adopts_the_project_and_shows_its_shared_totals()
    {
        _lookup.Projects[Id] = Project();
        var card = Card();
        card.Update(_host.State);
        Assert.False(card.HasColonisation);

        card.AdoptInput = Link;
        await card.AdoptCommand.ExecuteAsync(null);

        Assert.Equal("", card.AdoptError);
        Assert.Equal(ColonisationCardStrings.AdoptedOk("Trumpler Gateway"), card.AdoptInfo);
        Assert.Equal("", card.AdoptInput);
        Assert.Equal(new[] { Id }, _lookup.Asked);

        card.Update(_host.State);
        Assert.True(card.HasColonisation);
        Assert.True(card.IsAdoptedOnly);
        Assert.True(card.CanUnadopt);
        Assert.False(card.CanForget);
        Assert.Equal("Trumpler Gateway · Floanth", card.ColonisationTitle);
        Assert.Equal(0.75, card.ColonisationProgress, 3);
        Assert.Equal("75%", card.ColonisationStatus);

        // The shared block reads exactly as it does for a matched depot.
        Assert.True(card.HasShared);
        Assert.Equal("Trumpler Gateway · started by Someone", card.SharedTitle);
        Assert.Equal("Squadron-wide: 700 t still needed · 2,100 of 2,800 t delivered", card.SharedSummary);
        Assert.Equal("2 commanders contributing · Raven Colonial", card.SharedContributors);

        // The shopping list is what the squadron still owes, worst first.
        Assert.Equal(new[] { "Steel", "Liquidoxygen" }, card.ShoppingList.Select(l => l.Name));
        Assert.Equal("500", card.ShoppingList[0].Remaining);

        // The picker offers it alongside "All projects", and it is selected.
        Assert.Equal(Id, card.SelectedChoice!.BuildId);
        Assert.Equal(new[] { Id }, _lookup.Asked);   // the answer in hand was reused, not fetched again
        Assert.Equal(Id, Assert.Single(_host.Colonisation.AdoptedProjects).BuildId);
    }

    [Fact]
    public async Task Text_that_is_not_a_project_is_refused_without_asking_the_tracker()
    {
        var card = Card();
        card.AdoptInput = "https://example.com/#build=" + Id;
        await card.AdoptCommand.ExecuteAsync(null);

        Assert.Equal(ColonisationCardStrings.AdoptInvalid, card.AdoptError);
        Assert.Empty(_lookup.Asked);
        Assert.Empty(_host.Colonisation.AdoptedProjects);

        card.AdoptInput = "x";   // typing again clears the verdict
        Assert.Equal("", card.AdoptError);
    }

    [Fact]
    public async Task An_unknown_id_and_a_failed_lookup_get_different_messages()
    {
        var card = Card();
        card.AdoptInput = UnknownId;
        await card.AdoptCommand.ExecuteAsync(null);
        Assert.Equal(ColonisationCardStrings.AdoptUnknown(UnknownId), card.AdoptError);

        _lookup.Error = "HTTP 503";
        card.AdoptInput = Id;
        await card.AdoptCommand.ExecuteAsync(null);
        Assert.Equal(ColonisationCardStrings.AdoptFailed("HTTP 503"), card.AdoptError);

        Assert.Empty(_host.Colonisation.AdoptedProjects);
    }

    [Fact]
    public async Task With_the_lookup_turned_off_nothing_is_sent()
    {
        _lookupEnabled = false;
        _lookup.Projects[Id] = Project();
        var card = Card();
        card.AdoptInput = Id;
        await card.AdoptCommand.ExecuteAsync(null);

        Assert.Equal(ColonisationCardStrings.AdoptLookupOff, card.AdoptError);
        Assert.Empty(_lookup.Asked);
    }

    [Fact]
    public async Task Adopting_the_project_of_a_tracked_depot_reads_its_totals_by_id()
    {
        Depot(11);
        _lookup.Projects[Id] = Project(marketId: 11);
        var card = Card();
        card.Update(_host.State);
        Assert.Equal(new[] { "depot:11" }, _lookup.Asked);   // before adopting: matched by depot, nothing found
        Assert.False(card.HasShared);

        card.AdoptInput = Id;
        await card.AdoptCommand.ExecuteAsync(null);
        card.Update(_host.State);

        Assert.False(card.IsAdoptedOnly);
        Assert.True(card.CanForget);
        Assert.True(card.CanUnadopt);
        Assert.True(card.HasShared);
        Assert.Equal(11, card.SelectedChoice!.MarketId);
        Assert.DoesNotContain(card.Choices, c => c.BuildId is not null);   // the depot is that project
        Assert.Equal("Steel", Assert.Single(card.ShoppingList).Name);       // the local depot's own list

        // Un-adopting keeps the depot, and goes back to matching it by market.
        card.UnadoptCommand.Execute(null);
        card.Update(_host.State);
        Assert.Empty(_host.Colonisation.AdoptedProjects);
        Assert.False(card.CanUnadopt);
        Assert.Equal(11, _host.Colonisation.SelectedSite!.MarketId);
        Assert.Equal("depot:11", _lookup.Asked[^1]);
    }

    [Fact]
    public async Task Unadopting_the_only_project_empties_the_card()
    {
        _lookup.Projects[Id] = Project();
        var card = Card();
        card.AdoptInput = Id;
        await card.AdoptCommand.ExecuteAsync(null);
        card.Update(_host.State);
        Assert.True(card.HasColonisation);

        card.UnadoptCommand.Execute(null);
        card.Update(_host.State);

        Assert.False(card.HasColonisation);
        Assert.Empty(_host.Colonisation.AdoptedProjects);
    }

    [Fact]
    public void A_restored_adopted_project_is_fetched_by_id_and_a_vanished_one_says_so()
    {
        _host.Colonisation.Adopt(new AdoptedProject(Id, "Trumpler Gateway", "Floanth", null, DateTimeOffset.UtcNow));
        var card = Card();

        card.Update(_host.State);   // nothing known yet: the lookup answers "no such project"
        Assert.Equal(new[] { Id }, _lookup.Asked);
        card.Update(_host.State);
        Assert.True(card.IsAdoptedOnly);
        Assert.Equal(ColonisationCardStrings.AdoptedGone, card.ColonisationSummary);
        Assert.Empty(card.ShoppingList);

        _lookup.Projects[Id] = Project(name: "Trumpler Gateway II");
        card.RefreshSharedCommand.Execute(null);
        card.Update(_host.State);
        Assert.Equal("Trumpler Gateway II · Floanth", card.ColonisationTitle);
        Assert.Equal(2, card.ShoppingList.Count);
        // The tracker is the source of truth for the name, so the remembered entry follows it.
        Assert.Equal("Trumpler Gateway II", Assert.Single(_host.Colonisation.AdoptedProjects).BuildName);
    }

    [Fact]
    public void Shared_need_names_come_from_a_local_depot_when_one_lists_the_commodity()
    {
        var local = new ColonisationSite
        {
            MarketId = 5,
            Resources = new[] { new ColonisationResource("Liquid oxygen", "liquidoxygen", 10, 0, 0) },
        };
        var site = Project().ToOwedSite(new[] { local });

        Assert.Equal(new[] { "Liquid oxygen", "Steel" }, site.Resources.Select(r => r.Name).OrderBy(n => n));
        Assert.Equal(700, site.TotalRemaining);
    }

    /// <summary>Answers from a dictionary and records every question, so tests can tell what was sent.</summary>
    private sealed class FakeLookup : ISharedProjectLookup
    {
        public Dictionary<string, SharedProject> Projects { get; } = new();
        public List<string> Asked { get; } = new();
        public string? Error { get; set; }

        public string SourceName => "Raven Colonial";

        public Task<SharedProject?> GetForDepotAsync(string systemName, long marketId, CancellationToken ct = default)
        {
            Asked.Add("depot:" + marketId);
            return Task.FromResult<SharedProject?>(null);
        }

        public Task<SharedProjectResult> GetByIdAsync(string buildId, CancellationToken ct = default)
        {
            Asked.Add(buildId);
            if (Error is not null) return Task.FromResult(new SharedProjectResult(null, Error));
            return Task.FromResult(new SharedProjectResult(Projects.TryGetValue(buildId, out var p) ? p : null));
        }
    }
}
