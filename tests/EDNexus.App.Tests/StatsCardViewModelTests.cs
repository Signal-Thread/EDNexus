using System.Globalization;
using EDNexus.App.ViewModels;
using EDNexus.Core;
using SignalThread.Elite.Journal;

namespace EDNexus.App.Tests;

public sealed class StatsCardViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ednexus-statscard-" + Guid.NewGuid().ToString("N"));
    private readonly EngineHost _host;
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly CultureInfo _uiCulture = CultureInfo.CurrentUICulture;

    public StatsCardViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        _host = new EngineHost(_dir);   // never started: events are published by hand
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

    private StatsCardViewModel Card() => new(new DashboardContext(
        () => _host, () => false, new Random(3), null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!));

    private void Publish(string json)
    {
        Assert.True(JournalEntry.TryParse(json, historical: false, out var e));
        _host.Bus.Publish(e);
    }

    [Fact]
    public void Before_any_snapshot_the_card_shows_its_empty_note()
    {
        var card = Card();
        card.Update(_host.State);

        Assert.False(card.HasData);
        Assert.Empty(card.Earnings);
        Assert.Empty(card.Highlights);
        Assert.Equal("STATS", card.Title);
        Assert.False(string.IsNullOrEmpty(card.NoSnapshotText));
    }

    [Fact]
    public void A_snapshot_fills_wealth_time_earnings_and_only_the_reported_highlights()
    {
        var card = Card();
        Publish("""
            { "timestamp":"2026-12-10T01:27:36Z", "event":"Statistics",
              "Bank_Account":{ "Current_Wealth":7813497466, "Owned_Ship_Count":13 },
              "Combat":{ "Bounties_Claimed":1569, "Bounty_Hunting_Profit":168643457 },
              "Trading":{ "Market_Profits":6160283731, "Markets_Traded_With":160 },
              "Exploration":{ "Time_Played":4020120, "Total_Hyperspace_Distance":80641.4 },
              "FLEETCARRIER":{ "FLEETCARRIER_TOTAL_JUMPS":0 } }
            """);
        card.Update(_host.State);

        Assert.True(card.HasData);
        Assert.Equal("7,813,497,466 cr", card.Wealth);
        Assert.Equal("1,116 h", card.TimePlayed);

        Assert.Equal(new[] { "Trading", "Bounty hunting" }, card.Earnings.Select(e => e.Activity));
        Assert.Equal(1.0, card.Earnings[0].Fraction);
        Assert.True(card.Earnings[1].Fraction is > 0 and < 0.1);

        // Groups with nothing reported (Exobiology) are dropped; a carrier with no jumps shows no carrier rows.
        Assert.Equal(new[] { "Combat", "Exploration", "Trade", "Fleet" }, card.Highlights.Select(g => g.Header));
        Assert.Equal("80,641 ly", card.Highlights[1].Rows.Single().Value);
        Assert.Equal(new[] { "Ships owned" }, card.Highlights[3].Rows.Select(r => r.Label));
    }

    [Fact]
    public void Sections_missing_from_the_snapshot_hide_their_figures()
    {
        var card = Card();
        Publish("""{ "timestamp":"2026-12-10T01:27:36Z", "event":"Statistics" }""");
        card.Update(_host.State);

        Assert.True(card.HasData);
        Assert.False(card.HasWealth);
        Assert.False(card.HasTimePlayed);
        Assert.False(card.HasEarnings);
        Assert.Empty(card.Highlights);
    }
}
