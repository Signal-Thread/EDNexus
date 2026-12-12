using System.Globalization;
using EDNexus.App.ViewModels;
using EDNexus.Core;
using EDNexus.Core.Factions;

namespace EDNexus.App.Tests;

public sealed class FactionsCardViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ednexus-factionscard-" + Guid.NewGuid().ToString("N"));
    private readonly EngineHost _host;

    public FactionsCardViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        _host = new EngineHost(_dir);   // never started
    }

    public void Dispose()
    {
        _host.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private FactionsCardViewModel Card() => new(new DashboardContext(
        () => _host, () => false, new Random(3), null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!));

    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private static SystemFactionsSnapshot Snapshot(EliteBgsLookupStatus status, string? error = null) => new(
        "Sol", 10, "A", Now.AddHours(-3), null, Now.AddDays(-1),
        new[]
        {
            new FactionStanding("A", 0.6, 0.012, "Democracy", "Federation", null,
                new[] { new FactionStateEntry("boom") }, new[] { new FactionStateEntry("civilwar") }, Array.Empty<FactionStateEntry>(),
                true, null, FactionDataSource.Journal),
            new FactionStanding("B", 0.4, -0.012, null, null, null,
                Array.Empty<FactionStateEntry>(), Array.Empty<FactionStateEntry>(), Array.Empty<FactionStateEntry>(),
                false, null, FactionDataSource.Journal),
        },
        new[] { new FactionConflictInfo("election", "active", "A", 1, "B", 0) },
        status, error);

    [Fact]
    public void Shows_rows_states_trend_and_conflicts()
    {
        var card = Card();
        card.Apply(Snapshot(EliteBgsLookupStatus.Found), Now, CultureInfo.InvariantCulture);

        Assert.Equal("Sol", card.SystemName);
        Assert.Equal("A", card.ControllingFaction);
        Assert.Equal(2, card.Factions.Count);
        var a = card.Factions[0];
        Assert.Equal("60.0 %", a.Influence);
        Assert.Equal("+1.2", a.Change);
        Assert.True(a.IsUp);
        Assert.Equal("Boom  ·  Pending: Civil war", a.States);
        Assert.Equal("Democracy  ·  Federation", a.Details);
        Assert.True(card.Factions[1].IsDown);
        Assert.Equal("Election: A (1) vs B (0)", Assert.Single(card.Conflicts));
        Assert.True(card.HasTrend);
        Assert.False(card.EliteBgsUnavailable);
    }

    [Fact]
    public void EliteBgs_unavailable_is_shown_clearly_with_the_journal_rows_kept()
    {
        var card = Card();
        card.Apply(Snapshot(EliteBgsLookupStatus.Unavailable, "HTTP 500"), Now, CultureInfo.InvariantCulture);

        Assert.True(card.EliteBgsUnavailable);
        Assert.Contains("EliteBGS unavailable", card.EliteBgsNote);
        Assert.Equal("HTTP 500", card.EliteBgsDetail);
        Assert.Equal(2, card.Factions.Count);
    }

    [Fact]
    public void Before_any_system_the_card_says_so()
    {
        var card = Card();
        card.Update(_host.State);
        Assert.False(card.HasSystem);
        Assert.False(string.IsNullOrEmpty(card.EmptyNote));
    }
}
