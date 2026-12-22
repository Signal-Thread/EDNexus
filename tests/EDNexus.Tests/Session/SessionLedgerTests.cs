using System.Globalization;
using EDNexus.Core.Exobio;
using SignalThread.Elite.Journal;
using EDNexus.Core.Session;
using EDNexus.Core.State;
using Xunit;
using static EDNexus.Tests.Session.PlaySessionTests;

namespace EDNexus.Tests.Session;

public class SessionLedgerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 19, 0, 0, TimeSpan.Zero);
    private const long OwnCarrier = 3711552256;

    private sealed record Rig(JournalEventBus Bus, CommanderState State, ExobiologyTracker Exobio, PlaySession Session, SessionLedger Ledger, ManualTimeProvider Time);

    private static Rig New(bool open = true)
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        var exobio = new ExobiologyTracker(bus, state);
        var time = new ManualTimeProvider(T0);
        var session = new PlaySession(bus, PlaySessionOptions.Default, time);
        var ledger = new SessionLedger(bus, session, exobio, state);
        if (open) Publish(bus, LoadGame(T0));
        return new Rig(bus, state, exobio, session, ledger, time);
    }

    private static string J(DateTimeOffset t, string name, string fields)
        => $$"""{ "timestamp":"{{At(t)}}", "event":"{{name}}", {{fields}} }""";

    private static long Total(Rig r, LedgerCategory c) => r.Ledger.Snapshot.For(c)?.Total ?? 0;

    [Fact]
    public void Trade_counts_profit_not_revenue()
    {
        var r = New();
        Publish(r.Bus, J(T0.AddMinutes(1), "MarketBuy", """ "MarketID":1, "Type":"gold", "Count":10, "BuyPrice":9000, "TotalCost":90000 """));
        Publish(r.Bus, J(T0.AddMinutes(9), "MarketSell", """ "MarketID":2, "Type":"gold", "Count":10, "SellPrice":11000, "TotalSale":110000, "AvgPricePaid":9000 """));

        Assert.Equal(20_000, Total(r, LedgerCategory.Trade));
        Assert.Equal(0, r.Ledger.Snapshot.CargoOutlay);   // all of it sold
    }

    [Fact]
    public void Goods_refined_this_session_are_mining_and_the_rest_of_the_lot_is_trade()
    {
        var r = New();
        for (var i = 0; i < 3; i++)
            Publish(r.Bus, J(T0.AddMinutes(1 + i), "MiningRefined", """ "Type":"$painite_name;", "Type_Localised":"Painite" """));
        // 5 sold: 3 refined, 2 picked up elsewhere for nothing.
        Publish(r.Bus, J(T0.AddMinutes(30), "MarketSell", """ "MarketID":2, "Type":"painite", "Count":5, "SellPrice":100, "TotalSale":500, "AvgPricePaid":0 """));

        Assert.Equal(300, Total(r, LedgerCategory.Mining));
        Assert.Equal(200, Total(r, LedgerCategory.Trade));
    }

    [Fact]
    public void Own_carrier_market_and_bank_moves_are_transfers_not_income()
    {
        var r = New();
        Publish(r.Bus, J(T0, "CarrierStats", $$""" "CarrierID":{{OwnCarrier}}, "Callsign":"X8J-LVZ", "Name":"TEST" """));
        Publish(r.Bus, J(T0.AddMinutes(1), "MarketSell", $$""" "MarketID":{{OwnCarrier}}, "Type":"steel", "Count":10, "SellPrice":100, "TotalSale":1000, "AvgPricePaid":0 """));
        Publish(r.Bus, J(T0.AddMinutes(2), "MarketBuy", $$""" "MarketID":{{OwnCarrier}}, "Type":"tritium", "Count":10, "BuyPrice":50, "TotalCost":500 """));
        Publish(r.Bus, J(T0.AddMinutes(3), "CarrierBankTransfer", $$""" "CarrierID":{{OwnCarrier}}, "Deposit":700000, "PlayerBalance":1, "CarrierBalance":2 """));

        var l = r.Ledger.Snapshot;
        Assert.False(l.HasLines);
        Assert.Equal(0, l.Net);
        Assert.Equal(1000 - 500 - 700_000, l.OwnCarrierTransfers);
    }

    [Fact]
    public void Missions_count_rewards_less_donations()
    {
        var r = New();
        Publish(r.Bus, J(T0.AddMinutes(1), "MissionCompleted", """ "Name":"Mission_Massacre", "LocalisedName":"Kill pirates", "MissionID":1, "Reward":4559634 """));
        Publish(r.Bus, J(T0.AddMinutes(2), "MissionCompleted", """ "Name":"Mission_AltruismCredits", "MissionID":2, "Donation":"750000", "Donated":750000 """));

        Assert.Equal(4559634 - 750000, Total(r, LedgerCategory.Missions));
    }

    [Theory]
    [InlineData("bounty", LedgerCategory.Combat)]
    [InlineData("CombatBond", LedgerCategory.Combat)]
    [InlineData("settlement", LedgerCategory.Combat)]
    [InlineData("scannable", LedgerCategory.Combat)]
    [InlineData("trade", LedgerCategory.Trade)]
    [InlineData("codex", LedgerCategory.Exploration)]
    [InlineData("somethingnew", LedgerCategory.Other)]
    public void Vouchers_are_categorised_by_type(string type, LedgerCategory expected)
    {
        var r = New();
        Publish(r.Bus, J(T0.AddMinutes(1), "RedeemVoucher", $$""" "Type":"{{type}}", "Amount":37500, "BrokerPercentage":25.0 """));
        Assert.Equal(37500, Total(r, expected));
    }

    [Fact]
    public void Exploration_counts_what_was_paid_after_any_tariff()
    {
        var r = New();
        Publish(r.Bus, J(T0.AddMinutes(1), "MultiSellExplorationData", """ "Discovered":[], "BaseValue":1155381, "Bonus":33000, "TotalEarnings":1069544 """));
        Publish(r.Bus, J(T0.AddMinutes(2), "SellExplorationData", """ "Systems":[], "BaseValue":100, "Bonus":20 """));   // older shape: no TotalEarnings
        Assert.Equal(1069544 + 120, Total(r, LedgerCategory.Exploration));
    }

    [Fact]
    public void Exobiology_matches_the_exobiology_tracker()
    {
        var r = New();
        Publish(r.Bus, J(T0.AddMinutes(1), "SellOrganicData", """ "MarketID":1, "BioData":[ { "Species":"$A;", "Value":19010800, "Bonus":76043200 }, { "Species":"$B;", "Value":1000, "Bonus":0 } ] """));
        Publish(r.Bus, J(T0.AddMinutes(2), "SellOrganicData", """ "MarketID":1, "BioData":[ { "Species":"$C;", "Value":5, "Bonus":0 }, { "Bogus":true } ] """));

        Assert.Equal(r.Exobio.Session.SoldValue, Total(r, LedgerCategory.Exobiology));
        Assert.Equal(19010800 + 76043200 + 1000 + 5, Total(r, LedgerCategory.Exobiology));
    }

    [Fact]
    public void Other_earnings_running_costs_losses_and_investment_are_kept_apart()
    {
        var r = New();
        Publish(r.Bus, J(T0.AddMinutes(1), "SearchAndRescue", """ "MarketID":1, "Name":"occupiedcryopod", "Count":1, "Reward":27644 """));
        Publish(r.Bus, J(T0.AddMinutes(1), "CommunityGoalReward", """ "CGID":1, "Name":"X", "Reward":200000000 """));
        Publish(r.Bus, J(T0.AddMinutes(1), "SellDrones", """ "Type":"Drones", "Count":13, "SellPrice":95, "TotalSale":1235 """));
        Publish(r.Bus, J(T0.AddMinutes(1), "PowerplaySalary", """ "Power":"Aisling Duval", "Amount":5000 """));
        Publish(r.Bus, J(T0.AddMinutes(2), "RefuelAll", """ "Cost":223, "Amount":4.4 """));
        Publish(r.Bus, J(T0.AddMinutes(2), "Repair", """ "Items":["Hull"], "Cost":408 """));
        Publish(r.Bus, J(T0.AddMinutes(2), "BuyDrones", """ "Type":"Drones", "Count":82, "BuyPrice":95, "TotalCost":7790 """));
        Publish(r.Bus, J(T0.AddMinutes(2), "NpcCrewPaidWage", """ "NpcCrewName":"Mary", "NpcCrewId":1, "Amount":1000 """));
        Publish(r.Bus, J(T0.AddMinutes(3), "Resurrect", """ "Option":"rebuy", "Cost":44869, "Bankrupt":false """));
        Publish(r.Bus, J(T0.AddMinutes(3), "PayFines", """ "Amount":187, "AllFines":false """));
        Publish(r.Bus, J(T0.AddMinutes(4), "ModuleBuy", """ "Slot":"Slot08", "SellItem":"$a;", "SellPrice":5270, "BuyItem":"$b;", "BuyPrice":100000 """));
        Publish(r.Bus, J(T0.AddMinutes(4), "ShipyardBuy", """ "ShipType":"python", "ShipPrice":50000000 """));
        Publish(r.Bus, J(T0.AddMinutes(4), "EngineerContribution", """ "Engineer":"Felicity Farseer", "Type":"Credits", "Quantity":100000, "TotalQuantity":100000 """));
        Publish(r.Bus, J(T0.AddMinutes(4), "EngineerContribution", """ "Engineer":"Hera Tani", "Type":"Commodity", "Commodity":"kamitracigars", "Quantity":50 """));
        Publish(r.Bus, J(T0.AddMinutes(4), "BuyTradeData", """ "System":"Maikoro", "Cost":100 """));

        var l = r.Ledger.Snapshot;
        Assert.Equal(27644 + 200000000 + 1235 + 5000 + 5270, Total(r, LedgerCategory.Other));
        Assert.Equal(223 + 408 + 7790 + 1000, Total(r, LedgerCategory.RunningCosts));
        Assert.Equal(44869 + 187, Total(r, LedgerCategory.Losses));
        Assert.Equal(100000 + 50000000 + 100000 + 100, l.Invested);
        Assert.Equal(l.Earned - l.Spent, l.Net);   // investment stays out of the net
        Assert.Equal(200000000, l.BiggestPayout!.Amount);
        Assert.Equal(LedgerCategory.Other, l.TopActivity!.Category);
    }

    [Fact]
    public void Events_outside_a_session_are_not_counted_and_unknown_shapes_do_not_throw()
    {
        var r = New(open: false);
        Publish(r.Bus, J(T0, "MissionCompleted", """ "Reward":1000 """));
        Publish(r.Bus, LoadGame(T0.AddMinutes(1)));
        Publish(r.Bus, J(T0.AddMinutes(2), "MarketSell", """ "Type":null, "Count":"x", "TotalSale":[] """));
        Publish(r.Bus, J(T0.AddMinutes(2), "RedeemVoucher", """ "Amount":"lots" """));
        Publish(r.Bus, J(T0.AddMinutes(2), "SellOrganicData", """ "BioData":{} """));
        Publish(r.Bus, J(T0.AddMinutes(3), "Shutdown", "\"x\":1"));
        Publish(r.Bus, J(T0.AddMinutes(4), "MissionCompleted", """ "Reward":1000 """));

        Assert.Equal(0, Total(r, LedgerCategory.Missions));
    }

    [Fact]
    public void Per_hour_is_net_over_active_time()
    {
        var r = New();
        // Active an hour (six 10-minute steps), then an hour AFK which counts for only the threshold.
        for (var i = 1; i <= 6; i++) Publish(r.Bus, J(T0.AddMinutes(10 * i), "FSDJump", "\"StarSystem\":\"Sol\""));
        Publish(r.Bus, J(T0.AddMinutes(60), "MissionCompleted", """ "Reward":3000000 """));
        Publish(r.Bus, J(T0.AddMinutes(120), "RefuelAll", """ "Cost":10000 """));

        var l = r.Ledger.Snapshot;
        Assert.Equal(TimeSpan.FromMinutes(70), l.ActiveTime);
        Assert.Equal(2_990_000 / (70 / 60.0), l.NetPerHour!.Value, 3);
    }

    [Fact]
    public void Each_activity_has_its_own_rate_from_the_time_between_its_own_events()
    {
        var r = New();
        // Mining: 30 active minutes between the first refined unit and the sale.
        Publish(r.Bus, J(T0.AddMinutes(1), "ProspectedAsteroid", """ "Content":"$AsteroidMaterialContent_High;" """));
        for (var m = 5; m <= 25; m += 5) Publish(r.Bus, J(T0.AddMinutes(m), "MiningRefined", """ "Type":"$painite_name;" """));
        Publish(r.Bus, J(T0.AddMinutes(31), "MarketSell", """ "MarketID":2, "Type":"painite", "Count":5, "TotalSale":5000000, "AvgPricePaid":0 """));
        // Then one mission hand-in, alone: too little time for a rate of its own.
        Publish(r.Bus, J(T0.AddMinutes(32), "MissionCompleted", """ "Reward":100000 """));

        var mining = r.Ledger.Snapshot.For(LedgerCategory.Mining)!;
        Assert.Equal(TimeSpan.FromMinutes(30), mining.ActiveTime);
        Assert.Equal(10_000_000, mining.PerHour!.Value, 3);
        Assert.Null(r.Ledger.Snapshot.For(LedgerCategory.Missions)!.PerHour);
    }

    [Fact]
    public void Activity_events_a_stretch_apart_do_not_count_the_time_between()
    {
        var r = New();
        Publish(r.Bus, J(T0.AddMinutes(1), "Scan", "\"BodyName\":\"A\""));
        Publish(r.Bus, J(T0.AddMinutes(9), "Scan", "\"BodyName\":\"B\""));
        for (var m = 10; m <= 90; m += 5) Publish(r.Bus, J(T0.AddMinutes(m), "Music", "\"MusicTrack\":\"x\""));
        Publish(r.Bus, J(T0.AddMinutes(95), "MultiSellExplorationData", """ "TotalEarnings":1000000 """));

        Assert.Equal(TimeSpan.FromMinutes(8), r.Ledger.Snapshot.For(LedgerCategory.Exploration)!.ActiveTime);
    }

    [Fact]
    public void No_rate_under_the_minimum_active_time()
    {
        var r = New();
        Publish(r.Bus, J(T0.AddMinutes(2), "MissionCompleted", """ "Reward":100000 """));
        Assert.Null(r.Ledger.Snapshot.NetPerHour);
        Assert.Null(r.Ledger.InProgressNetPerHour);
    }

    [Fact]
    public void Shutdown_raises_a_live_summary_and_the_next_session_starts_from_zero()
    {
        var r = New();
        SessionSummary? summary = null;
        r.Ledger.SessionSummarised += s => summary = s;
        Publish(r.Bus, J(T0.AddMinutes(30), "MissionCompleted", """ "Reward":3000000, "LocalisedName":"Deliver" """));
        Publish(r.Bus, J(T0.AddMinutes(31), "Shutdown", "\"x\":1"));

        Assert.NotNull(summary);
        Assert.True(summary!.IsLive);
        Assert.Equal(3_000_000, summary.Ledger.Net);
        Assert.Equal(TimeSpan.FromMinutes(31), summary.Ledger.Session!.Duration);
        Assert.Same(summary, r.Ledger.LastSummary);
        // The ended session's ledger stays readable until the next one starts.
        Assert.Equal(3_000_000, r.Ledger.Snapshot.Net);

        Publish(r.Bus, LoadGame(T0.AddHours(10)));
        Assert.False(r.Ledger.Snapshot.HasLines);
        Assert.Equal(2, r.Ledger.Snapshot.Session!.Number);
    }

    [Fact]
    public void A_gap_ends_the_session_with_a_summary_too()
    {
        var r = New();
        SessionSummary? summary = null;
        r.Ledger.SessionSummarised += s => summary = s;
        Publish(r.Bus, J(T0.AddMinutes(30), "MissionCompleted", """ "Reward":1000 """));
        Publish(r.Bus, LoadGame(T0.AddHours(9)));

        Assert.Equal(SessionEndReason.Gap, summary!.Ledger.Session!.EndReason);
        Assert.Equal(1000, summary.Ledger.Net);
    }

    [Fact]
    public void Replayed_history_is_counted_once_and_is_not_a_live_summary()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        var exobio = new ExobiologyTracker(bus, state);
        var session = new PlaySession(bus);
        var ledger = new SessionLedger(bus, session, exobio, state);
        SessionSummary? summary = null;
        ledger.SessionSummarised += s => summary = s;

        Publish(bus, LoadGame(T0), historical: true);
        Publish(bus, J(T0.AddMinutes(5), "MissionCompleted", """ "Reward":1000 """), historical: true);
        Publish(bus, J(T0.AddMinutes(6), "Shutdown", "\"x\":1"), historical: true);

        Assert.False(summary!.IsLive);
        Assert.Equal(1000, ledger.Snapshot.Net);
        Assert.False(ledger.Snapshot.InProgress);
    }

    [Fact]
    public void The_summary_text_carries_every_headline_figure_in_the_current_culture()
    {
        var previous = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
            var r = New();
            for (var m = 1; m <= 30; m++) Publish(r.Bus, J(T0.AddMinutes(m), "Music", "\"MusicTrack\":\"x\""));
            Publish(r.Bus, J(T0.AddMinutes(30), "MissionCompleted", """ "Reward":12345678, "LocalisedName":"Deliver" """));

            var text = SessionFormat.SummaryText(r.Ledger.Snapshot);
            Assert.Contains("12.345.678 cr", text);                     // German group separator
            Assert.Contains("24,7M cr/h", text);                         // and decimal comma
            Assert.Contains(LedgerCategory.Missions.DisplayName(), text); // top activity
            Assert.Contains("Deliver", text);                            // biggest payout
        }
        finally
        {
            CultureInfo.CurrentCulture = previous.CurrentCulture;
            CultureInfo.CurrentUICulture = previous.CurrentUICulture;
        }
    }

    [Theory]
    [InlineData(950, "950")]
    [InlineData(12_400, "12.4k")]
    [InlineData(12_400_000, "12.4M")]
    [InlineData(-3_500_000, "-3.5M")]
    [InlineData(1_250_000_000, "1.25B")]
    public void Compact_figures(double credits, string expected)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Assert.Equal(expected, SessionFormat.Compact(credits));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Fact]
    public void Strings_come_from_resources()
    {
        Assert.Equal("Trade", SessionStrings.Category(LedgerCategory.Trade));
        Assert.Equal("Running costs", LedgerCategory.RunningCosts.DisplayName());
        foreach (var c in Enum.GetValues<LedgerCategory>())
            Assert.NotEqual("Category_" + c, SessionStrings.Category(c));   // every category has a string
    }
}

public class SessionSampleSourceTests
{
    [Fact]
    public void The_developer_mode_sample_plays_a_whole_session_through_the_ledger()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        var exobio = new ExobiologyTracker(bus, state);
        var session = new PlaySession(bus);
        var ledger = new SessionLedger(bus, session, exobio, state);
        SessionSummary? summary = null;
        ledger.SessionSummarised += s => summary = s;

        var dev = new EDNexus.Core.Dev.DeveloperMode();
        Assert.Contains(dev.Sources, s => s.CardKey == "session");
        dev.Randomize(bus, new Random(304), cardKey: "session");

        Assert.True(summary!.IsLive);
        var l = summary.Ledger;
        foreach (var c in new[] { LedgerCategory.Trade, LedgerCategory.Mining, LedgerCategory.Missions, LedgerCategory.Combat,
                                  LedgerCategory.Exploration, LedgerCategory.Exobiology, LedgerCategory.RunningCosts, LedgerCategory.Investment })
            Assert.NotNull(l.For(c));
        Assert.Equal(exobio.Session.SoldValue, l.For(LedgerCategory.Exobiology)!.Total);
        Assert.NotNull(l.NetPerHour);
        Assert.Equal(SessionEndReason.Shutdown, l.Session!.EndReason);
    }
}
