using SignalThread.Orbit.GameLog;

namespace SignalThread.Orbit.GameLog.Tests;

public class GameLogLineTests
{
    [Fact]
    public void Splits_timestamp_level_tag_and_body()
    {
        var l = GameLogLine.Parse("<2026-12-01T20:00:30.000Z> [Notice] <Join PU> address[1] shard[pub_x] [Team]");
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 20, 0, 30, TimeSpan.Zero), l.Timestamp);
        Assert.Equal("Notice", l.Level);
        Assert.Equal("Join PU", l.Tag);
        Assert.StartsWith("address[1]", l.Body);
    }

    [Theory]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("<not a date> [Notice] <x>")]
    [InlineData("<2026-12-01T20:00:30.000Z>")]
    public void Never_throws_on_odd_input(string raw)
    {
        var l = GameLogLine.Parse(raw);
        Assert.NotNull(l);
        Assert.Empty(new GameLogParser().Feed(raw).OfType<PlayerLoggedIn>());
    }
}

public class GameLogParserTests
{
    private static List<GameLogEvent> Fixture() => GameLogTailer.ReadAll(Path.Combine(AppContext.BaseDirectory, "Fixtures", "session.log")).ToList();

    [Fact]
    public void Reads_client_header()
    {
        var ev = Fixture();
        Assert.Single(ev.OfType<LogStarted>());
        Assert.Equal("4.10.193.11644", ev.OfType<GameVersionDetected>().Single().Version);
        Assert.Equal("LIVE", ev.OfType<ChannelDetected>().Single().Channel);
        Assert.All(ev.OfType<PlayerLoggedIn>(), e => Assert.Equal("TestPilot", e.Handle));
        Assert.Equal("pub_euw1b_12660092_100", ev.OfType<JoinedShard>().Single().Shard);
        Assert.Single(ev.OfType<EnteredUniverse>());
        Assert.Single(ev.OfType<PlayerSpawned>());
    }

    [Fact]
    public void Stitches_multi_line_notifications_and_skips_echoes()
    {
        var ev = Fixture();
        var party = ev.OfType<PartyMemberChanged>().ToList();
        Assert.Equal(2, party.Count);
        Assert.True(party[0].Connected);
        Assert.Equal("WingOne", party[0].Member);
        Assert.False(party[1].Connected);

        var funds = ev.OfType<FundsReceived>().Single();
        Assert.Equal("WingOne", funds.From);
        Assert.Equal(50_000, funds.Amount);

        // Echo lines ("   \"Entering Armistice...\" [1]") must not double-count.
        Assert.Equal(2, ev.OfType<ArmisticeChanged>().Count());
        Assert.DoesNotContain(ev.OfType<HudNotification>(), n => n.Text.Contains("Party"));
    }

    [Fact]
    public void Classifies_contracts_with_markup_stripped()
    {
        var ev = Fixture();
        var contracts = ev.OfType<ContractUpdated>().ToList();
        Assert.Equal(ContractChange.Accepted, contracts[0].Change);
        Assert.Equal("Hostile Takeover", contracts[0].Title);
        Assert.Equal("5e3a1c2d-0b7e-4f1a-9c3d-2a6b8e4f1d07", contracts[0].MissionId);
        Assert.Equal(ContractChange.Completed, contracts[1].Change);
        Assert.Equal("Demeco LMG", ev.OfType<BlueprintReceived>().Single().Blueprint);
    }

    [Fact]
    public void Reads_travel_lines()
    {
        var ev = Fixture();
        var qt = ev.OfType<QuantumTargetSelected>().Single();
        Assert.Equal("rs_ext_pyro2_l4", qt.Destination);
        Assert.Equal("DRAK_Cutlass_Black", qt.Ship);
        Assert.Single(ev.OfType<QuantumArrived>());
        var ctrl = ev.OfType<ShipControlChanged>().Single();
        Assert.False(ctrl.Boarded);
        Assert.Equal("RR_P3_LEO", ev.OfType<LocationChanged>().Single().Location);
        Assert.Equal("Rough & Ready", ev.OfType<JurisdictionEntered>().Single().Jurisdiction);
    }

    [Fact]
    public void Keeps_only_the_local_disconnect()
    {
        var ev = Fixture();
        var d = ev.OfType<Disconnected>().Single();
        Assert.Equal("30016", d.Cause);
        Assert.Equal("User closed the application", ev.OfType<GameQuit>().Single().Reason);
    }

    [Fact]
    public void Collapses_repeated_lines_from_the_live_log()
    {
        var p = new GameLogParser();
        var ev = new List<GameLogEvent>();
        ev.AddRange(p.Feed("<2026-12-15T05:51:23.000Z> FileVersion: 4.10.201.48085"));
        ev.AddRange(p.Feed("<2026-12-15T05:51:23.000Z> ProductVersion: 4.10.201.48085"));
        for (var i = 0; i < 6; i++)
            ev.AddRange(p.Feed("<2026-12-15T05:51:41.000Z> [Notice] <Expect Incoming Connection> nickname=\"demortes\" playerGEID=1 [Team_Network]"));
        ev.AddRange(p.Feed("<2026-12-15T05:51:57.000Z> [Notice] <Channel Disconnected> cause=30010 reason=\"Nub destroyed\" frame=1 isRemote=0 [Team_Network]"));
        ev.AddRange(p.Feed("<2026-12-15T05:51:57.000Z> [Notice] <Channel Disconnected> cause=30010 reason=\"Nub destroyed\" frame=1 isRemote=0 [Team_Network]"));
        Assert.Single(ev.OfType<GameVersionDetected>());
        Assert.Single(ev.OfType<PlayerLoggedIn>());
        Assert.Single(ev.OfType<Disconnected>());
    }

    [Fact]
    public void Reads_the_telemetry_service_announcement()
    {
        var p = new GameLogParser();
        var ev = p.Feed("<2026-12-15T05:51:31.006Z>    [sc.game.telemetry.v1.GameTelemetryService]: 127.0.0.1:2942 [Insecure]");
        Assert.Equal("127.0.0.1:2942", Assert.IsType<TelemetryServiceListening>(Assert.Single(ev)).Address);
    }

    [Theory]
    [InlineData("Entered Monitored Space", typeof(MonitoredSpaceChanged))]
    [InlineData("Contract Failed: Delivery Run", typeof(ContractUpdated))]
    [InlineData("Severe Injury Detected - Head - Tier 1 Treatment Required", typeof(InjuryDetected))]
    [InlineData("CrimeStat Rating Cleared", typeof(CrimeStatChanged))]
    [InlineData("Hangar Request Completed", typeof(HudNotification))]
    public void Classifies_notification_text(string text, Type expected)
        => Assert.IsType(expected, GameLogParser.Classify(text, DateTimeOffset.UnixEpoch, null));
}

public class StarCitizenSessionTests
{
    private static StarCitizenSession Replay()
    {
        var s = new StarCitizenSession();
        foreach (var e in GameLogTailer.ReadAll(Path.Combine(AppContext.BaseDirectory, "Fixtures", "session.log"))) s.Apply(e);
        return s;
    }

    [Fact]
    public void Builds_session_summary()
    {
        var s = Replay();
        Assert.Equal("TestPilot", s.Handle);
        Assert.Equal("LIVE", s.Channel);
        Assert.False(s.InUniverse); // quit at the end
        Assert.Equal("Rough & Ready", s.Jurisdiction);
        Assert.False(s.InArmistice);
        Assert.Equal(1, s.QuantumJumps);
        Assert.Equal("rs_ext_pyro2_l4", s.Location);
        Assert.Null(s.CurrentShip);
        Assert.Equal("DRAK_Cutlass_Black", s.LastShip);
        Assert.Empty(s.ActiveContracts);
        Assert.Equal(1, s.ContractsCompleted); // HUD + EndMission count once
        Assert.Equal(0, s.ContractsFailed);
        Assert.Equal(50_000, s.FundsReceived);
        Assert.Equal(1325m, s.ShopSpend);
        Assert.Equal(["Trespassing"], s.Crimes);
        Assert.Equal(1, s.CrimeStatDelta);
        Assert.Empty(s.Injuries); // treated by the med bed
        Assert.Equal(1, s.Deaths);
        Assert.Empty(s.Party);
    }

    [Fact]
    public void Tracks_objectives_against_the_active_contract()
    {
        var s = new StarCitizenSession();
        var t = DateTimeOffset.UnixEpoch;
        s.Apply(new ContractUpdated(t, ContractChange.Accepted, "Box Delivery", null));
        s.Apply(new ObjectiveUpdated(t, "Pick up box", false));
        s.Apply(new ObjectiveUpdated(t, "Pick up box", true));
        s.Apply(new ObjectiveUpdated(t, "Drop off box", false));
        var c = s.ActiveContracts["Box Delivery"];
        Assert.Equal([("Pick up box", true), ("Drop off box", false)], c.Objectives);
    }

    [Fact]
    public void Counts_only_the_players_own_deaths()
    {
        var s = new StarCitizenSession();
        var t = DateTimeOffset.UnixEpoch;
        s.Apply(new PlayerLoggedIn(t, "Me"));
        s.Apply(new PlayerDied(t, "SomeoneElse", null));
        s.Apply(new PlayerDied(t, "Me", null));
        Assert.Equal(1, s.Deaths);
    }
}

public class GameLogTailerTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("scgamelog").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Follows_appends_and_restarts_on_a_new_log()
    {
        var path = Path.Combine(_dir, "Game.log");
        File.WriteAllText(path, "<2026-12-01T20:00:00.000Z> Log started on X\n<2026-12-01T20:00:12.000Z> [Notice] <Legacy login response> User Login Success - Handle[A] - Time[1]\n");
        var t = new GameLogTailer(path);
        Assert.Equal(2, t.Poll().Count);
        Assert.Empty(t.Poll());

        // A half-written line is held until its newline arrives.
        File.AppendAllText(path, "<2026-12-01T20:00:30.000Z> [Notice] <Join PU> shard[pub_a_1_1]");
        Assert.Empty(t.Poll());
        File.AppendAllText(path, " [Team]\n");
        Assert.IsType<JoinedShard>(Assert.Single(t.Poll()));

        // The game rewrites Game.log on launch: shorter file → start over.
        File.WriteAllText(path, "<2026-12-02T20:00:00.000Z> Log started on Y\n");
        var restarted = t.Poll();
        Assert.True(t.SessionRestarted);
        Assert.IsType<LogStarted>(Assert.Single(restarted));
    }

    [Fact]
    public void A_log_that_cannot_be_opened_yields_nothing_and_says_why()
    {
        var path = Path.Combine(_dir, "nope.log");
        var t = new GameLogTailer(path);
        Assert.Empty(t.Poll());
        Assert.IsType<FileNotFoundException>(t.OpenError);

        File.WriteAllText(path, "");
        Assert.Empty(t.Poll());
        Assert.Null(t.OpenError);

        var folder = new GameLogTailer(_dir);
        Assert.Empty(folder.Poll());
        Assert.IsType<UnauthorizedAccessException>(folder.OpenError);
    }

    [Fact]
    public void Finds_install_roots_in_the_launcher_log()
    {
        var roots = GameLogPaths.ParseLauncherLog(
            "[info] Launching Star Citizen LIVE from (D:\\Games\\Roberts Space Industries\\StarCitizen\\LIVE)\n" +
            "{\"libraryFolder\":\"E:\\\\RSI\\\\StarCitizen\"}\n");
        Assert.Contains(@"D:\Games\Roberts Space Industries\StarCitizen", roots);
        Assert.Contains(@"E:\RSI\StarCitizen", roots);
    }
}

public class ScNamesTests
{
    [Theory]
    [InlineData("DRAK_Cutlass_Black", "Drake Cutlass Black")]
    [InlineData("DRAK_Cutlass_Black_850000000001", "Drake Cutlass Black")]
    [InlineData("@vehicle_NameDRAK_Cutlass_Red", "Drake Cutlass Red")]
    [InlineData("ANVL_Arrow", "Anvil Arrow")]
    [InlineData("Unknown_Thing", "Unknown Thing")]
    public void Ship_names(string cls, string expected) => Assert.Equal(expected, ScNames.Ship(cls));

    [Fact]
    public void Shard_region() => Assert.Equal("euw1b", ScNames.ShardRegion("pub_euw1b_12660092_100"));

    [Theory]
    [InlineData("KLWE_LaserRepeater_S3_1007071511588", "Laser Repeater S3 (Klaus & Werner)")]
    [InlineData("GATS_BallisticGatling_S3_1007071511576", "Ballistic Gatling S3 (Gallenson)")]
    [InlineData("ZZZZ_MassDriver_S2", "Mass Driver S2 (ZZZZ)")]
    [InlineData("LaserCannon", "Laser Cannon")]
    [InlineData("", "")]
    public void Weapon_names(string entity, string expected) => Assert.Equal(expected, ScNames.Weapon(entity));

    [Theory]
    [InlineData("DRAK_Cutlass_Seat_Pilot_1007071511551", "Pilot seat")]
    [InlineData("DRAK_Cutlass_Seat_CoPilot_1007071511552", "Co-pilot seat")]
    [InlineData("RSI_Constellation_Seat_Turret_Top_1007071511553", "Top turret")]
    [InlineData("Pilot seat", "Pilot seat")]
    [InlineData("", "")]
    public void Seat_names(string entity, string expected) => Assert.Equal(expected, ScNames.Seat(entity));
}
