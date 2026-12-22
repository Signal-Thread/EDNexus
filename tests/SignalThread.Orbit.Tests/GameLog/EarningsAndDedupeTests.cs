using SignalThread.Orbit.GameLog;

namespace SignalThread.Orbit.GameLog.Tests;

/// <summary>Lines shaped like a real LIVE Game.log (ids and addresses replaced) that used to give duplicate events.</summary>
public class ParserDedupeTests
{
    private static List<GameLogEvent> Feed(params string[] lines)
    {
        var p = new GameLogParser();
        return lines.SelectMany(p.Feed).ToList();
    }

    [Fact]
    public void Handle_on_every_channel_line_is_one_login()
    {
        var ev = Feed(
            "<2026-12-15T05:51:39.564Z> [Notice] <Legacy login response> [CIG-net] User Login Success - Handle[Pilot] - Time[1] [Team_GameServices][Login]",
            "<2026-12-15T05:51:41.227Z> [Notice] <Expect Incoming Connection> session=abc node_id=0 nickname=\"Pilot\" playerGEID=1 [Team_Network]",
            "<2026-12-15T05:51:41.227Z> [Notice] <Channel Created> map=\"megamap\" session=abc nickname=\"Pilot\" playerGEID=1 [Team_Network]",
            "<2026-12-15T05:51:41.236Z> [Notice] <Channel Connection Complete> session=abc nickname=\"Pilot\" playerGEID=1 [Team_Network]");
        Assert.Single(ev.OfType<PlayerLoggedIn>());
    }

    [Fact]
    public void A_different_handle_is_still_reported()
    {
        var ev = Feed(
            "<2026-12-15T05:51:41.227Z> [Notice] <Channel Created> nickname=\"Pilot\" playerGEID=1 [Team_Network]",
            "<2026-12-15T05:51:42.227Z> [Notice] <Channel Created> nickname=\"Other\" playerGEID=2 [Team_Network]");
        Assert.Equal(["Pilot", "Other"], ev.OfType<PlayerLoggedIn>().Select(e => e.Handle));
    }

    [Fact]
    public void File_and_product_version_are_one_event()
    {
        var ev = Feed(
            "<2026-12-15T05:51:23.472Z> FileVersion: 4.10.201.48085",
            "<2026-12-15T05:51:23.472Z> ProductVersion: 4.10.201.48085");
        Assert.Equal("4.10.201.48085", ev.OfType<GameVersionDetected>().Single().Version);
    }

    [Fact]
    public void Front_end_loopback_teardown_is_not_a_disconnect()
    {
        var ev = Feed(
            "<2026-12-15T05:51:57.805Z> [Notice] <Channel Disconnected> cause=30010 reason=\"Nub destroyed\" frame=866 isRemote=0 viewState=eCVS_InGame map=\"megamap\" gamerules=\"SC_Frontend\" hostType=\"Replicant\" remoteAddr=<local>:12300 localAddr=<local>:16 [Team_Network]",
            "<2026-12-15T05:51:57.806Z> [Notice] <Channel Disconnected> cause=30010 reason=\"Nub destroyed\" frame=866 isRemote=0 viewState=eCVS_InGame map=\"megamap\" gamerules=\"SC_Frontend\" hostType=\"GameClient\" remoteAddr=<local>:16 localAddr=<local>:12300 [Team_Network]");
        Assert.Empty(ev.OfType<Disconnected>());
    }

    [Fact]
    public void A_server_disconnect_on_two_channels_is_one_event()
    {
        var ev = Feed(
            "<2026-12-15T07:00:00.000Z> [Notice] <Channel Disconnected> cause=30016 reason=\"x\" isRemote=0 hostType=\"Replicant\" remoteAddr=10.0.0.1:1 [Team_Network]",
            "<2026-12-15T07:00:00.010Z> [Notice] <Channel Disconnected> cause=30016 reason=\"x\" isRemote=0 hostType=\"GameClient\" remoteAddr=10.0.0.1:1 [Team_Network]");
        Assert.Single(ev.OfType<Disconnected>());
    }

    [Fact]
    public void A_new_log_reports_the_handle_again()
    {
        var p = new GameLogParser();
        var login = "<2026-12-15T05:51:41.227Z> [Notice] <Channel Created> nickname=\"Pilot\" playerGEID=1 [Team_Network]";
        var first = p.Feed(login).Concat(p.Feed("<2026-12-15T06:00:00.000Z> Log started on Tue Dec 15")).Concat(p.Feed(login));
        Assert.Equal(2, first.OfType<PlayerLoggedIn>().Count());
    }
}

public class EarningsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public void First_reading_is_the_start_and_nothing_is_earned_yet()
    {
        var e = new ScEarningsTracker();
        e.ObserveBalance(1_000_000, T0);
        Assert.Equal(1_000_000, e.StartBalance);
        Assert.Equal(0, e.Net);
        Assert.Null(e.PerHour);
        Assert.Empty(e.BySource);
    }

    [Fact]
    public void Contract_reward_after_completion_is_attributed_to_contracts()
    {
        var e = new ScEarningsTracker();
        e.ObserveBalance(1_000, T0);
        e.Apply(new ContractUpdated(T0.AddMinutes(10), ContractChange.Completed, "Deliver", null));
        e.ObserveBalance(26_000, T0.AddMinutes(10).AddSeconds(20));
        Assert.Equal(25_000, e.BySource[ScEarningsSource.Contracts]);
        Assert.Equal(25_000, e.Net);
        Assert.Equal(25_000, e.Earned);
    }

    [Fact]
    public void Hud_and_server_completion_of_one_contract_claim_one_reward()
    {
        var e = new ScEarningsTracker();
        e.ObserveBalance(0, T0);
        e.Apply(new ContractUpdated(T0.AddMinutes(1), ContractChange.Completed, "A", "id"));
        e.Apply(new MissionEnded(T0.AddMinutes(1).AddSeconds(1), "id", "Complete"));
        e.ObserveBalance(10_000, T0.AddMinutes(1).AddSeconds(5));
        e.ObserveBalance(12_000, T0.AddMinutes(1).AddSeconds(30)); // unrelated, e.g. an insurance refund
        Assert.Equal(10_000, e.BySource[ScEarningsSource.Contracts]);
        Assert.Equal(2_000, e.BySource[ScEarningsSource.Other]);
    }

    [Fact]
    public void Purchases_and_sales_by_sign()
    {
        var e = new ScEarningsTracker();
        e.ObserveBalance(100_000, T0);
        e.Apply(new ShopResult(T0.AddMinutes(1), "Shop", true, "Buying"));
        e.ObserveBalance(90_000, T0.AddMinutes(1).AddSeconds(1));
        e.Apply(new ShopResult(T0.AddMinutes(2), "Shop", true, "Selling"));
        e.ObserveBalance(150_000, T0.AddMinutes(2).AddSeconds(1));
        Assert.Equal(-10_000, e.BySource[ScEarningsSource.Purchases]);
        Assert.Equal(60_000, e.BySource[ScEarningsSource.Sales]);
        Assert.Equal(10_000, e.Spent);
        Assert.Equal(60_000, e.Earned);
    }

    [Fact]
    public void A_log_line_read_after_the_balance_moved_still_explains_it()
    {
        var e = new ScEarningsTracker();
        e.ObserveBalance(0, T0);
        e.ObserveBalance(5_000, T0.AddSeconds(30));
        Assert.Equal(5_000, e.BySource[ScEarningsSource.Other]);
        e.Apply(new FundsReceived(T0.AddSeconds(29), "Friend", 5_000));
        Assert.Equal(5_000, e.BySource[ScEarningsSource.PlayerTransfers]);
        Assert.False(e.BySource.ContainsKey(ScEarningsSource.Other));
    }

    [Fact]
    public void Stale_causes_do_not_claim_later_changes()
    {
        var e = new ScEarningsTracker();
        e.ObserveBalance(0, T0);
        e.Apply(new ShopResult(T0, "Shop", true, "Selling"));
        e.ObserveBalance(1_000, T0.AddMinutes(10));
        Assert.Equal(1_000, e.BySource[ScEarningsSource.Other]);
    }

    [Fact]
    public void Rate_per_hour_after_five_minutes()
    {
        var e = new ScEarningsTracker();
        e.ObserveBalance(0, T0);
        e.ObserveBalance(50_000, T0.AddMinutes(4));
        Assert.Null(e.PerHour);
        e.ObserveBalance(50_000, T0.AddMinutes(30));
        Assert.Equal(100_000, e.PerHour!.Value, 3);
        Assert.Equal(100_000, e.PerHourOf(ScEarningsSource.Other)!.Value, 3);
        Assert.Equal(0, e.PerHourOf(ScEarningsSource.Contracts)!.Value, 3);
    }

    [Fact]
    public void A_new_log_starts_over()
    {
        var e = new ScEarningsTracker();
        e.ObserveBalance(1, T0);
        e.ObserveBalance(2, T0.AddMinutes(1));
        e.Apply(new LogStarted(T0.AddHours(1)));
        Assert.Null(e.StartBalance);
        Assert.Equal(0, e.Net);
    }
}

public class SessionPartyTests
{
    [Fact]
    public void Party_keeps_join_and_leave_times()
    {
        var s = new StarCitizenSession();
        var t = new DateTimeOffset(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);
        s.Apply(new PartyMemberChanged(t, "Nova", true));
        Assert.Equal(t, s.PartyJoinedAt["Nova"]);
        s.Apply(new PartyMemberChanged(t.AddMinutes(5), "Nova", false));
        Assert.Empty(s.Party);
        Assert.False(s.PartyJoinedAt.ContainsKey("Nova"));
        Assert.Equal(t.AddMinutes(5), s.PartyLeftAt["Nova"]);
        s.Apply(new PartyMemberChanged(t.AddMinutes(6), "Nova", true));
        Assert.Empty(s.PartyLeftAt);
    }
}
