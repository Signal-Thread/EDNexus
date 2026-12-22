using System.Globalization;
using EDNexus.App.ViewModels;
using EDNexus.Core;
using SignalThread.Elite.Journal;

namespace EDNexus.App.Tests;

public sealed class PowerplayCardViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ednexus-ppcard-" + Guid.NewGuid().ToString("N"));
    private readonly EngineHost _host;
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public PowerplayCardViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        _host = new EngineHost(_dir);   // never started: events are published by hand
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        _host.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private PowerplayCardViewModel Card() => new(new DashboardContext(
        () => _host, () => false, new Random(3), null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!));

    private void Publish(string json)
    {
        Assert.True(JournalEntry.TryParse(json, historical: false, out var e));
        _host.Bus.Publish(e);
    }

    private static string Now(int offsetSeconds = 0) =>
        DateTimeOffset.UtcNow.AddSeconds(offsetSeconds).ToString("yyyy-MM-ddTHH:mm:ssZ");

    [Fact]
    public void The_card_is_not_shown_until_the_commander_is_pledged_and_hides_again_on_leaving()
    {
        var card = Card();
        card.Update(_host.State);
        Assert.False(card.IsApplicable);
        Assert.False(card.IsShown);
        Assert.True(card.IsVisible);   // the commander's own choice is untouched

        Publish($$"""{ "timestamp":"{{Now()}}", "event":"Powerplay", "Power":"Li Yong-Rui", "Rank":11, "Merits":65106, "TimePledged":62293141 }""");
        card.Update(_host.State);
        Assert.True(card.IsShown);
        Assert.Equal("Li Yong-Rui", card.Power);
        Assert.Equal("Rank 11", card.Rank);
        Assert.Equal("65,106 merits", card.Merits);
        Assert.Equal("5,894 merits to rank 12", card.NextRank);
        Assert.True(card.ShowRankBar);
        Assert.StartsWith("Pledged for 72", card.Pledged);

        Publish($$"""{ "timestamp":"{{Now()}}", "event":"PowerplayLeave", "Power":"Li Yong-Rui" }""");
        card.Update(_host.State);
        Assert.False(card.IsShown);
    }

    [Fact]
    public void Merits_show_by_activity_and_missing_system_fields_hide_their_rows()
    {
        var card = Card();
        Publish($$"""{ "timestamp":"{{Now()}}", "event":"Powerplay", "Power":"Yuri Grom", "Rank":3, "Merits":6000, "TimePledged":3600 }""");
        Publish($$"""{ "timestamp":"{{Now()}}", "event":"FSDJump", "StarSystem":"Contested", "Powers":[ "Yuri Grom", "Zemina Torval" ], "PowerplayState":"Unoccupied", "PowerplayConflictProgress":[ { "Power":"Yuri Grom", "ConflictProgress":0.25 } ] }""");
        Publish($$"""{ "timestamp":"{{Now()}}", "event":"Bounty", "TotalReward":1000 }""");
        Publish($$"""{ "timestamp":"{{Now()}}", "event":"PowerplayMerits", "Power":"Yuri Grom", "MeritsGained":40, "TotalMerits":6040 }""");
        Publish($$"""{ "timestamp":"{{Now(-120)}}", "event":"PowerplayMerits", "Power":"Yuri Grom", "MeritsGained":5, "TotalMerits":6045 }""");

        card.Update(_host.State);

        Assert.Equal("45 merits", card.SessionTotal);
        Assert.StartsWith("Cycle ticks in ", card.TickCountdown);
        Assert.Collection(card.Activities,
            row => { Assert.Equal("Combat", row.Label); Assert.Equal("40", row.Session); },
            row => Assert.Equal("Other", row.Label));

        Assert.True(card.HasSystem);
        Assert.False(card.HasControllingPower);
        Assert.False(card.HasControlProgress);
        Assert.False(card.HasReinforcement);
        Assert.False(card.HasUndermining);
        Assert.True(card.HasSystemState);
        Assert.Equal("Unoccupied", card.SystemState);
        Assert.Equal("Yuri Grom, Zemina Torval", card.Powers);
        var conflict = Assert.Single(card.Conflicts);
        Assert.Equal("25.0 %", conflict.Progress);
    }
}
