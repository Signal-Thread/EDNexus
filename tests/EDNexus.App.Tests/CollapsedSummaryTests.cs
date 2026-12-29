using EDNexus.App.ViewModels;
using EDNexus.Core;
using EDNexus.Core.Mining;
using EDNexus.Core.Dev;
using EDNexus.Core.Goals;
using SignalThread.Elite.Journal;
using EDNexus.Core.Settings;
using Nexus.Core.Radio;
using Nexus.UI.Resources;

namespace EDNexus.App.Tests;

/// <summary>
/// Every card on the dashboard says something useful in one line while collapsed: with no data at all, and with
/// the developer-mode samples played over it. Cards come from the dashboard's own registration list.
/// </summary>
public sealed class CollapsedSummaryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ednexus-summary-").FullName;
    private readonly EngineHost _host;
    private readonly List<CardViewModel> _cards;
    private readonly GoalsSettings _goals = new();

    public CollapsedSummaryTests()
    {
        _host = new EngineHost(_dir);   // never started; no settings, so nothing is looked up online or saved
        var radio = new RadioPlayerSelector(new SilentRadio(), () => true, devToolsAvailable: true);
        radio.AttachSimulation(_host.Bus);
        // Developer mode on: Galnet and the searches use their offline samples.
        _cards = MainWindowViewModel.CreateCards(new DashboardContext(
            () => _host, () => true, new Random(198), () => new EngineeringSettings(), _ => { }, _ => { }, (_, _, _) => { },
            () => new RouteSettings(), _ => { }, new MiningAccounting(new MiningSettings(), () => { }, _ => { }),
            radio, sharedProjectLookupEnabled: () => false, getGoals: () => _goals));
        foreach (var card in _cards) card.IsCollapsed = true;   // a card only keeps its line up to date while it shows
    }

    public void Dispose()
    {
        _host.Dispose();
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    private void Tick()
    {
        foreach (var card in _cards)
            Assert.True(card.TryUpdate(_host.State, (c, ex, _, _) => Assert.Fail($"{c.Id}: {ex}")));
    }

    private void AssertEveryCardHasALine(string state)
    {
        foreach (var card in _cards)
        {
            var line = card.CollapsedSummary;
            Assert.False(string.IsNullOrWhiteSpace(line), $"{card.Id} is empty: {state}");
            Assert.True(line != SharedStrings.NoCardData, $"{card.Id} fell back to the generic line: {state}");
            Assert.True(line.Any(char.IsLetterOrDigit), $"{card.Id} reads '{line}': {state}");
            Assert.True(line.IndexOfAny(['\r', '\n']) < 0, $"{card.Id} is more than one line: {state}");
        }
    }

    [Fact]
    public void Every_card_class_is_registered_so_none_escapes_these_tests()
    {
        var classes = typeof(CardViewModel).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(CardViewModel)) && !t.IsAbstract);
        Assert.Equal(classes.Select(t => t.Name).Order(), _cards.Select(c => c.GetType().Name).Order());
    }

    [Fact]
    public void Every_card_has_a_summary_before_and_after_its_first_update_with_no_data()
    {
        AssertEveryCardHasALine("never updated");
        Tick();
        AssertEveryCardHasALine("no data");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Every_card_has_a_summary_with_the_developer_samples(int seed)
    {
        new DeveloperMode().Randomize(_host.Bus, new Random(seed));
        Tick();
        AssertEveryCardHasALine($"samples {seed}");
    }

    [Fact]
    public void No_single_sample_leaves_any_card_without_a_line()
    {
        Tick();
        foreach (var card in _cards)
        {
            new DeveloperMode().Randomize(_host.Bus, new Random(7), card.Id);
            Tick();
            AssertEveryCardHasALine($"after {card.Id}'s sample");
        }
    }

    [Fact]
    public void Summaries_follow_the_data_and_only_raise_a_change_when_the_text_differs()
    {
        Tick();
        var ship = _cards.Single(c => c.Id == "ship");
        Assert.Equal("No ship seen yet", ship.CollapsedSummary);
        var raised = 0;
        ship.PropertyChanged += (_, e) => raised += e.PropertyName == nameof(ship.CollapsedSummary) ? 1 : 0;

        Assert.True(JournalEntry.TryParse(
            """{ "timestamp":"3310-01-01T00:00:00Z", "event":"Loadout", "Ship":"anaconda", "ShipID":1, "FuelCapacity":{ "Main":32.0, "Reserve":1.07 } }""",
            historical: false, out var entry));
        _host.Bus.Publish(entry);
        Tick();
        Assert.StartsWith("Anaconda", ship.CollapsedSummary, StringComparison.Ordinal);
        Assert.Equal(1, raised);

        Tick();
        Assert.Equal(1, raised);
    }

    [Fact]
    public void An_open_card_leaves_its_line_alone_and_reads_it_as_it_collapses()
    {
        var ship = _cards.Single(c => c.Id == "ship");
        ship.IsCollapsed = false;
        var raised = 0;
        ship.PropertyChanged += (_, e) => raised += e.PropertyName == nameof(ship.CollapsedSummary) ? 1 : 0;

        new DeveloperMode().Randomize(_host.Bus, new Random(1));
        Tick();
        Assert.Equal(0, raised);

        ship.IsCollapsed = true;
        Assert.Equal(1, raised);
        Assert.NotEqual("No ship seen yet", ship.CollapsedSummary);
    }

    private void Publish(string json)
    {
        Assert.True(JournalEntry.TryParse(json, historical: false, out var entry));
        _host.Bus.Publish(entry);
        Tick();
    }

    private void PublishGoals(params string[] goals)
        => Publish($$"""{ "timestamp":"3310-01-01T00:00:00Z", "event":"CommunityGoal", "CurrentGoals":[ {{string.Join(",", goals)}} ] }""");

    private static string CommunityGoal(int id, string title, DateTimeOffset expiry, bool complete = false)
        => $$"""{ "CGID":{{id}}, "Title":"{{title}}", "Expiry":"{{expiry.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}}", "IsComplete":{{(complete ? "true" : "false")}} }""";

    [Fact]
    public void Community_goals_follow_a_deadline_that_moves()
    {
        var card = _cards.Single(c => c.Id == "community-goals");
        PublishGoals(CommunityGoal(1, "Haul", DateTimeOffset.UtcNow.AddDays(2).AddHours(1)));
        Assert.Contains("2d ", card.CollapsedSummary, StringComparison.Ordinal);

        PublishGoals(CommunityGoal(1, "Haul", DateTimeOffset.UtcNow.AddDays(5).AddHours(1)));
        Assert.Contains("5d ", card.CollapsedSummary, StringComparison.Ordinal);
    }

    [Fact]
    public void Finished_community_goals_are_not_counted_as_active()
    {
        var card = _cards.Single(c => c.Id == "community-goals");
        var now = DateTimeOffset.UtcNow;
        PublishGoals(CommunityGoal(1, "Expired", now.AddDays(-1)), CommunityGoal(2, "Done", now.AddDays(1), complete: true),
            CommunityGoal(3, "Bounties", now.AddDays(3)), CommunityGoal(4, "Mining", now.AddDays(4)));
        Assert.StartsWith("2 active · Bounties", card.CollapsedSummary, StringComparison.Ordinal);

        PublishGoals(CommunityGoal(1, "Expired", now.AddDays(-1)), CommunityGoal(3, "Bounties", now.AddDays(3), complete: true),
            CommunityGoal(4, "Mining", now.AddDays(4), complete: true));
        Assert.DoesNotContain("active", card.CollapsedSummary, StringComparison.Ordinal);
        Assert.DoesNotContain("remaining", card.CollapsedSummary, StringComparison.Ordinal);
    }

    [Fact]
    public void Secondary_cards_are_real_cards_and_leave_most_of_the_dashboard_open()
    {
        var ids = _cards.Select(c => c.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.All(EliteDashboard.SecondaryCards, id => Assert.Contains(id, ids));
        Assert.True(EliteDashboard.SecondaryCards.Count < ids.Count / 2);
    }

    /// <summary>A player that makes no sound; the simulation stands in front of it.</summary>
    private sealed class SilentRadio : IRadioPlayer
    {
        public event Action? Changed { add { } remove { } }
        public RadioPlayerSnapshot Snapshot { get; } = new(true, null, RadioPlaybackStatus.Stopped, 50, false, null);
        public Task TogglePlayPauseAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task PlayAsync(string stationId, CancellationToken ct = default) => Task.CompletedTask;
        public Task NextStationAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task PreviousStationAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task SetVolumeAsync(int volume, CancellationToken ct = default) => Task.CompletedTask;
        public Task SetMuteAsync(bool muted, CancellationToken ct = default) => Task.CompletedTask;
    }
}
