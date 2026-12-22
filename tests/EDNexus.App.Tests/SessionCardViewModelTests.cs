using EDNexus.App.ViewModels;
using EDNexus.Core;
using SignalThread.Elite.Journal;
using EDNexus.Core.State;

namespace EDNexus.App.Tests;

public sealed class SessionCardViewModelTests : IDisposable
{
    private readonly string _journalDir = Directory.CreateTempSubdirectory("ednexus-session-card-").FullName;
    private readonly EngineHost _host;

    public SessionCardViewModelTests() => _host = new EngineHost(_journalDir);

    public void Dispose()
    {
        _host.Dispose();
        try { Directory.Delete(_journalDir, recursive: true); } catch { /* best effort */ }
    }

    // Only the host is read; every other service is absent.
    private DashboardContext Context() => new(
        () => _host, () => false, new Random(3), null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!);

    private void Publish(string json, bool historical = false)
    {
        Assert.True(JournalEntry.TryParse(json, historical, out var entry));
        _host.Bus.Publish(entry);
    }

    private static string At(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ");

    [Fact]
    public void Shows_no_session_until_a_LoadGame()
    {
        var card = new SessionCardViewModel(Context());
        card.Update(new CommanderState());

        Assert.False(card.HasSession);
        Assert.False(card.HasSummary);
        Assert.Empty(card.Rows);
    }

    [Fact]
    public void A_live_shutdown_pins_the_summary_and_dismiss_unpins_it()
    {
        var start = DateTimeOffset.UtcNow.AddMinutes(-40);
        Publish($$"""{ "timestamp":"{{At(start)}}", "event":"LoadGame", "Commander":"Jameson", "Credits":100 }""");
        for (var m = 1; m <= 30; m++) Publish($$"""{ "timestamp":"{{At(start.AddMinutes(m))}}", "event":"Music" }""");
        Publish($$"""{ "timestamp":"{{At(start.AddMinutes(30))}}", "event":"MissionCompleted", "Reward":6000000, "LocalisedName":"Deliver" }""");
        Publish($$"""{ "timestamp":"{{At(start.AddMinutes(31))}}", "event":"RefuelAll", "Cost":1000 }""");

        var card = new SessionCardViewModel(Context());
        card.Update(new CommanderState());
        Assert.True(card.HasSession);
        Assert.Equal(2, card.Rows.Count);
        Assert.Contains(card.Rows, r => r.IsSpending);

        Publish($$"""{ "timestamp":"{{At(start.AddMinutes(32))}}", "event":"Shutdown" }""");
        card.Update(new CommanderState());
        Assert.True(card.HasSummary);
        Assert.Contains("Deliver", card.SummaryText);

        card.DismissSummaryCommand.Execute(null);
        Assert.False(card.HasSummary);
    }

    [Fact]
    public void A_replayed_shutdown_does_not_pin_a_summary()
    {
        var start = DateTimeOffset.UtcNow.AddDays(-1);
        Publish($$"""{ "timestamp":"{{At(start)}}", "event":"LoadGame", "Commander":"Jameson" }""", historical: true);
        Publish($$"""{ "timestamp":"{{At(start.AddMinutes(5))}}", "event":"MissionCompleted", "Reward":1000 }""", historical: true);
        Publish($$"""{ "timestamp":"{{At(start.AddMinutes(6))}}", "event":"Shutdown" }""", historical: true);

        var card = new SessionCardViewModel(Context());
        card.Update(new CommanderState());

        Assert.False(card.HasSummary);
        Assert.True(card.HasSession);   // shown as the last session, not pinned as a fresh summary
    }
}
