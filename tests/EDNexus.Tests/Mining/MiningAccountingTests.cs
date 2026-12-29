using EDNexus.Core.Market;
using EDNexus.Core.Mining;
using EDNexus.Core.Settings;
using EDNexus.Core.State;
using SignalThread.Elite.Journal;
using Xunit;

namespace EDNexus.Tests.Mining;

public class MiningAccountingTests
{
    // Noon, so the local date is the same in any time zone the tests run in.
    private static readonly DateTimeOffset Noon = new(new DateTime(2026, 9, 9, 12, 0, 0, DateTimeKind.Local));

    private readonly MiningSettings _settings = new();
    private readonly Queue<Action> _ui = new();
    private readonly ManualTimeProvider _time = new();
    private readonly MiningAccounting _accounting;
    private bool _dev;
    private int _saves;

    public MiningAccountingTests()
        => _accounting = new MiningAccounting(_settings, () => _saves++, _ui.Enqueue, () => _dev, _time);

    private sealed class Engine
    {
        public JournalEventBus Bus { get; } = new();
        public MiningTracker Mining { get; }

        public Engine(MiningAccounting accounting)
        {
            var state = new CommanderState();
            _ = new StateTracker(Bus, state);
            Mining = new MiningTracker(Bus);
            accounting.Attach(Mining, new MarketTracker(Bus), state);
        }

        public Engine Send(string json, bool historical = false)
        {
            Assert.True(JournalEntry.TryParse(json, historical, out var entry));
            Bus.Publish(entry);
            return this;
        }

        public Engine Login(string fid, string name) => Send($$"""{ "timestamp":"{{Noon:O}}", "event":"Commander", "FID":"{{fid}}", "Name":"{{name}}" }""");
        public Engine Refine(DateTimeOffset? at = null, bool historical = false)
            => Send($$"""{ "timestamp":"{{at ?? Noon:O}}", "event":"MiningRefined", "Type":"$gold_name;", "Type_Localised":"Gold" }""", historical);
        public Engine Market(int gold) => Send($$"""{ "timestamp":"{{Noon:O}}", "event":"Market", "MarketID":1, "Items":[ { "Name":"$gold_name;", "MeanPrice":{{gold}} } ] }""");
        public Engine DriveSrv() => Send($$"""{ "timestamp":"{{Noon:O}}", "event":"Status", "Flags":69206280, "Latitude":1.0, "Longitude":2.0, "Heading":12, "Altitude":0, "BodyName":"Moon", "PlanetRadius":600000 }""");
    }

    private void RunUi()
    {
        while (_ui.TryDequeue(out var work)) work();
    }

    [Fact]
    public void A_unit_refined_just_before_the_history_is_cleared_still_counts_once()
    {
        var engine = new Engine(_accounting).Market(9400).Refine();
        engine.Mining.Clear();
        RunUi();
        engine.Mining.Clear();
        RunUi();

        Assert.Equal((1, 9400L), (_settings.SessionUnits, _settings.SessionValue));
    }

    [Fact]
    public void A_unit_refined_just_before_the_engine_is_replaced_counts_once_and_the_new_engine_goes_on()
    {
        new Engine(_accounting).Refine();
        new Engine(_accounting).Refine();
        RunUi();

        Assert.Equal(2, _settings.SessionUnits);
    }

    [Fact]
    public void A_unit_refined_just_before_the_app_closes_is_written_by_the_flush()
    {
        new Engine(_accounting).Refine();

        _accounting.Flush();
        Assert.Equal((1, 1), (_settings.SessionUnits, _saves));

        RunUi();   // the posts that were still waiting find nothing left to do
        _time.Advance(TimeSpan.FromMinutes(1));
        RunUi();
        Assert.Equal((1, 1), (_settings.SessionUnits, _saves));
    }

    [Fact]
    public void A_long_run_of_units_is_a_handful_of_writes_and_leaves_nothing_queued()
    {
        var engine = new Engine(_accounting);
        for (var second = 0; second < 2000; second++)
        {
            engine.Refine();
            RunUi();
            _time.Advance(TimeSpan.FromSeconds(0.1));
        }
        _time.Advance(MiningAccounting.SaveDelay);
        RunUi();

        Assert.Equal(2000, _settings.SessionUnits);
        Assert.InRange(_saves, 50, 101);
        Assert.Empty(_ui);
    }

    [Fact]
    public void Events_that_arrive_while_the_ui_is_busy_wait_behind_one_post()
    {
        var engine = new Engine(_accounting);
        for (var i = 0; i < 500; i++) engine.Refine();

        Assert.Single(_ui);
        RunUi();
        Assert.Equal(500, _settings.SessionUnits);
    }

    [Fact]
    public void Replayed_units_never_count()
    {
        new Engine(_accounting).Refine(historical: true);
        _accounting.Flush();

        Assert.Equal((0, 0), (_settings.SessionUnits, _saves));
    }

    [Fact]
    public void Developer_mode_is_judged_when_the_event_arrives()
    {
        var engine = new Engine(_accounting).Refine();
        _dev = true;
        engine.Market(1).Refine();
        _dev = false;
        RunUi();

        Assert.Equal(1, _settings.SessionUnits);   // the real one, and only that
        Assert.Empty(_settings.KnownPrices);
    }

    [Fact]
    public void Each_commander_keeps_their_own_totals()
    {
        var engine = new Engine(_accounting).Market(100).Login("F1", "Alpha").Refine().Refine();
        engine.Login("F2", "Beta").Refine();   // all before the UI gets a turn
        RunUi();
        Assert.Equal(1, _accounting.DayAt(Noon).TodayUnits);

        engine.Login("F1", "Alpha renamed");
        Assert.Equal((2, 200L), (_accounting.DayAt(Noon).TodayUnits, _accounting.DayAt(Noon).TodayValue));
        engine.Refine();
        RunUi();
        Assert.Equal(3, _accounting.DayAt(Noon).TodayUnits);

        engine.Login("F3", "Gamma");
        Assert.Equal(MiningDay.Empty, _accounting.DayAt(Noon));
        Assert.Equal("F2", Assert.Single(_settings.OtherCommanders).TotalsFrontierId);
    }

    [Fact]
    public void Totals_saved_before_they_had_an_owner_go_to_the_commander_who_mines_next()
    {
        (_settings.SessionDate, _settings.SessionUnits, _settings.SessionValue) = ("2026-09-09", 14, 128_500);

        new Engine(_accounting).Login("F1", "Alpha").Refine();
        RunUi();

        Assert.Equal((15, "F1", 0), (_settings.SessionUnits, _settings.TotalsFrontierId, _settings.OtherCommanders.Count));
    }

    [Fact]
    public void The_first_unit_of_another_day_starts_it_and_keeps_the_last_day_with_mining()
    {
        var engine = new Engine(_accounting).Refine();
        RunUi();

        var tomorrow = Noon.AddDays(1);
        var expected = new MiningDay(0, 0, "2026-09-09", 0, 1);
        Assert.Equal(expected, _accounting.DayAt(tomorrow));
        Assert.Equal("2026-09-09", _settings.SessionDate);   // looking changes nothing
        Assert.Equal(expected, _accounting.DayAt(Noon.AddDays(9)));

        engine.Refine(tomorrow);
        RunUi();
        Assert.Equal(("2026-09-10", 1, "2026-09-09", 1),
            (_settings.SessionDate, _settings.SessionUnits, _settings.LastSessionDate, _settings.LastSessionUnits));
    }

    [Fact]
    public void A_price_seen_in_a_market_applies_to_the_units_after_it()
    {
        new Engine(_accounting).Refine().Market(9400).Refine().Market(9500).Refine();
        RunUi();

        Assert.Equal((3, 18_900L, 9500), (_settings.SessionUnits, _settings.SessionValue, _settings.KnownPrices["gold"]));
    }

    [Theory]
    [InlineData(9000, 1)]
    [InlineData(9401, 0)]
    [InlineData(0, 0)]
    public void Only_a_unit_worth_mining_that_was_refined_in_an_srv_marks_a_spot(int threshold, int spots)
    {
        _settings.MinValueThreshold = threshold;

        new Engine(_accounting).Market(9400).Refine().DriveSrv().Refine();
        RunUi();

        Assert.Equal(spots, _settings.KnownSpots.Count);
        Assert.Equal(2, _settings.SessionUnits);
    }
}
