using EDNexus.Core.Journal;
using SignalThread.Elite.Journal;
using EDNexus.Core.Settings;
using Xunit;

namespace EDNexus.Tests.Journal;

public sealed class GameExitMonitorTests
{
    private const string Shutdown = """{ "timestamp":"2026-12-02T10:00:00Z", "event":"Shutdown" }""";
    private const string Fileheader = """{ "timestamp":"2026-12-02T10:00:05Z", "event":"Fileheader", "part":1 }""";
    private const string LoadGame = """{ "timestamp":"2026-12-02T10:00:05Z", "event":"LoadGame", "Commander":"Jameson" }""";

    private static readonly TimeSpan Grace = GameExitMonitor.Grace;

    private readonly JournalEventBus _bus = new();
    private readonly ManualTimeProvider _time = new();
    private bool _enabled = true;
    private bool _suppressed;

    private GameExitMonitor Monitor() => new(_bus, () => _enabled, () => _suppressed, _time);

    private void Publish(string json, bool historical = false)
    {
        Assert.True(JournalEntry.TryParse(json, historical, out var entry), "sample JSON failed to parse");
        _bus.Publish(entry);
    }

    [Fact]
    public void Quitting_the_game_asks_to_exit_once_the_grace_period_is_up()
    {
        var monitor = Monitor();
        Publish(Shutdown);

        Assert.False(monitor.ExitDue);
        _time.Advance(Grace - TimeSpan.FromSeconds(1));
        Assert.False(monitor.ExitDue);
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(monitor.ExitDue);
    }

    [Fact]
    public void Nothing_happens_while_the_game_is_running()
    {
        var monitor = Monitor();
        _time.Advance(TimeSpan.FromHours(1));

        Assert.False(monitor.ExitDue);
    }

    [Fact]
    public void A_quit_replayed_from_an_earlier_session_is_ignored()
    {
        var monitor = Monitor();
        Publish(Shutdown, historical: true);
        _time.Advance(Grace);

        Assert.False(monitor.ExitDue);
    }

    [Theory]
    [InlineData(Fileheader)]
    [InlineData(LoadGame)]
    public void Starting_the_game_again_in_time_keeps_the_app_open(string restart)
    {
        var monitor = Monitor();
        Publish(Shutdown);
        _time.Advance(TimeSpan.FromSeconds(3));
        Publish(restart);
        _time.Advance(Grace);

        Assert.False(monitor.ExitDue);
    }

    [Fact]
    public void With_the_setting_off_the_app_stays_open()
    {
        _enabled = false;
        var monitor = Monitor();
        Publish(Shutdown);
        _time.Advance(Grace);

        Assert.False(monitor.ExitDue);
    }

    [Fact]
    public void Switching_the_setting_on_after_quitting_does_not_close_the_app_from_under_you()
    {
        _enabled = false;
        var monitor = Monitor();
        Publish(Shutdown);
        _time.Advance(Grace);
        _enabled = true;

        Assert.False(monitor.ExitDue);
    }

    [Fact]
    public void Switching_the_setting_off_during_the_grace_period_cancels_the_exit()
    {
        var monitor = Monitor();
        Publish(Shutdown);
        _enabled = false;
        _time.Advance(Grace);

        Assert.False(monitor.ExitDue);
    }

    [Fact]
    public void Fabricated_developer_events_never_close_the_app()
    {
        _suppressed = true;
        var monitor = Monitor();
        Publish(Shutdown);
        _time.Advance(Grace);

        Assert.False(monitor.ExitDue);
    }

    [Fact]
    public void Only_a_quit_written_while_watching_the_journal_counts()
    {
        var dir = Directory.CreateTempSubdirectory("ednexus-exit-").FullName;
        try
        {
            var journal = Path.Combine(dir, "Journal.2026-12-02T100000.01.log");
            File.WriteAllText(journal, Shutdown + "\n");
            var monitor = Monitor();
            var watcher = new JournalWatcher(dir, _bus);

            watcher.Replay();
            _time.Advance(Grace);
            Assert.False(monitor.ExitDue);

            File.AppendAllText(journal, Shutdown + "\n");
            watcher.PollOnce();
            _time.Advance(Grace);
            Assert.True(monitor.ExitDue);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Closing_with_the_game_is_off_until_chosen_and_is_remembered()
    {
        Assert.False(new AppSettings().CloseWhenGameExits);

        var dir = Directory.CreateTempSubdirectory("ednexus-exit-").FullName;
        try
        {
            var store = new SettingsStore(Path.Combine(dir, "settings.json"));
            store.Save(new AppSettings { CloseWhenGameExits = true });

            Assert.True(store.Load().CloseWhenGameExits);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
