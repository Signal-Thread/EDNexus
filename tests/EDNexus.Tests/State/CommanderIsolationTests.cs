using EDNexus.Core.Colonisation;
using EDNexus.Core.CommunityGoals;
using EDNexus.Core.Exobio;
using EDNexus.Core.Exploration;
using EDNexus.Core.Missions;
using EDNexus.Core.RamTah;
using EDNexus.Core.Ranks;
using EDNexus.Core.Session;
using EDNexus.Core.State;
using EDNexus.Core.Statistics;
using EDNexus.Core.Surface;
using SignalThread.Elite.Journal;
using Xunit;

namespace EDNexus.Tests.State;

/// <summary>What one commander did must not show under, or be lost to, another. Synthetic events only.</summary>
public sealed class CommanderIsolationTests : IDisposable
{
    private readonly JournalEventBus _bus = new();
    private readonly CommanderState _state = new();
    private readonly string _dir = Directory.CreateTempSubdirectory("ednexus-isolation-").FullName;
    private DateTimeOffset _now = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    public CommanderIsolationTests() => _ = new StateTracker(_bus, _state);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    private void Publish(string name, string fields = "")
    {
        _now = _now.AddSeconds(1);
        var json = $$"""{ "timestamp":"{{_now:yyyy-MM-ddTHH:mm:ssZ}}", "event":"{{name}}"{{(fields.Length > 0 ? ", " + fields : "")}} }""";
        Assert.True(JournalEntry.TryParse(json, historical: false, out var entry), json);
        _bus.Publish(entry);
    }

    private void Login(string fid, string name, string loadGame = "")
    {
        Publish("Commander", $"\"FID\":\"{fid}\", \"Name\":\"{name}\"");
        Publish("LoadGame", $"\"FID\":\"{fid}\", \"Commander\":\"{name}\"{loadGame}");
    }

    private void Massacre(long id) => Publish("MissionAccepted",
        $"\"Faction\":\"Giver\", \"Name\":\"Mission_Massacre\", \"TargetFaction\":\"Pirates\", \"KillCount\":9, \"Reward\":1000, \"MissionID\":{id}");

    [Fact]
    public void A_login_that_leaves_fields_out_does_not_show_the_previous_commanders()
    {
        Login("F1", "Alpha", ", \"Ship\":\"python\", \"ShipName\":\"Old Faithful\", \"ShipIdent\":\"AL-01\", \"Credits\":5000, \"FuelLevel\":10, \"FuelCapacity\":32");
        Publish("Location", "\"StarSystem\":\"Deciat\", \"Docked\":true, \"StationName\":\"Garay\", \"MarketID\":7, \"Body\":\"Deciat 6\", \"BodyID\":6");
        _state.Cargo["gold"] = 4;

        Login("F2", "Bravo");

        Assert.Equal("Bravo", _state.Name);
        Assert.Null(_state.Ship);
        Assert.Null(_state.ShipName);
        Assert.Null(_state.ShipIdent);
        Assert.Equal(0, _state.Balance);
        Assert.Null(_state.StarSystem);
        Assert.Null(_state.StationName);
        Assert.False(_state.Docked);
        Assert.Empty(_state.Cargo);
    }

    [Fact]
    public void A_renamed_commander_keeps_everything()
    {
        Login("F1", "Alpha", ", \"Ship\":\"python\"");
        Publish("CarrierStats", "\"CarrierID\":1, \"Name\":\"Home\", \"Callsign\":\"AAA-000\", \"FuelLevel\":10");
        Login("F1", "Alpha Two");

        Assert.Equal("Alpha Two", _state.Name);
        Assert.Equal("python", _state.Ship, ignoreCase: true);
        Assert.Equal("Home", _state.CarrierName);
    }

    [Fact]
    public void Two_commanders_of_the_same_name_are_told_apart_by_their_id()
    {
        Login("F1", "Alpha", ", \"Credits\":5000");
        Login("F2", "Alpha");
        Assert.Equal(0, _state.Balance);
    }

    [Fact]
    public void Missions_and_bounty_progress_stay_with_their_commander_and_come_back_with_them()
    {
        var missions = new MissionTracker(_bus);
        Login("F1", "Alpha");
        Massacre(1);
        Publish("Bounty", "\"VictimFaction\":\"Pirates\", \"TotalReward\":100");

        Login("F2", "Bravo");
        Assert.Empty(missions.Active);
        Assert.Equal(0, missions.KillsLoggedFor("Pirates"));
        Massacre(2);

        Login("F1", "Alpha");
        Assert.Equal(1, Assert.Single(missions.Active).MissionId);
        Assert.Equal(1, missions.KillsLoggedFor("Pirates"));
    }

    [Fact]
    public void A_relog_keeps_missions_and_bounty_progress()
    {
        var missions = new MissionTracker(_bus);
        Login("F1", "Alpha");
        Massacre(1);
        Publish("Bounty", "\"VictimFaction\":\"Pirates\", \"TotalReward\":100");
        Login("F1", "Alpha");
        Assert.Single(missions.Active);
        Assert.Equal(1, missions.KillsLoggedFor("Pirates"));
    }

    [Fact]
    public void Another_commanders_mission_snapshot_does_not_end_Ram_Tah_missions()
    {
        var ramTah = new RamTahTracker(_bus, _state);
        Login("F1", "Alpha");
        Publish("MissionAccepted", """
            "Faction":"Ram Tah", "Name":"Mission_Synthetic", "LocalisedName":"Ram Tah: obelisk data",
            "Commodity":"$ancientlanguagedata_Name;", "Count":10, "Reward":100, "MissionID":5
            """);
        Login("F2", "Bravo");
        Assert.Empty(ramTah.Active);
        Publish("Missions", "\"Active\":[], \"Failed\":[], \"Complete\":[]");
        Assert.Empty(ramTah.Ended);

        Login("F1", "Alpha");
        Assert.Equal(5, Assert.Single(ramTah.Active).MissionId);
    }

    [Fact]
    public void Ranks_and_lifetime_statistics_are_not_inherited()
    {
        var ranks = new RankTracker(_bus);
        var statistics = new StatisticsTracker(_bus);
        Login("F1", "Alpha");
        Publish("Rank", "\"Combat\":5, \"Trade\":6, \"Explore\":7");
        Publish("Statistics", "\"Bank_Account\":{ \"Current_Wealth\":123 }");
        Assert.True(ranks.HasData);
        Assert.NotNull(statistics.Latest);

        Login("F2", "Bravo");
        Assert.False(ranks.HasData);
        Assert.Null(statistics.Latest);
    }

    [Fact]
    public void Community_goal_contributions_and_carrier_stock_stay_with_their_commander()
    {
        var goals = new CommunityGoalTracker(_bus);
        var carrier = new CarrierCargoTracker(_bus, _state);
        Login("F1", "Alpha");
        Publish("CommunityGoal", """
            "CurrentGoals":[{ "CGID":3, "Title":"Deliver", "SystemName":"Sol", "MarketName":"Abraham Lincoln",
              "Expiry":"2027-12-31T00:00:00Z", "IsComplete":false, "CurrentTotal":10, "PlayerContribution":9, "NumContributors":2, "PlayerPercentileBand":50 }]
            """);
        Publish("CargoTransfer", "\"Transfers\":[{ \"Type\":\"gold\", \"Count\":4, \"Direction\":\"tocarrier\" }]");
        var goalsBefore = goals.Active.Count;
        var stockBefore = carrier.Stock.Count;
        Assert.Equal((1, 1), (goalsBefore, stockBefore));

        Login("F2", "Bravo");
        Assert.Empty(goals.Active);
        Assert.Empty(carrier.Stock);
    }

    [Fact]
    public void Unsold_samples_stay_with_their_commander_and_each_sale_is_credited_once_to_its_session()
    {
        var exobio = new ExobiologyTracker(_bus, _state);
        var session = new PlaySession(_bus, PlaySessionOptions.Default, new ManualTimeProvider(_now));
        var ledger = new SessionLedger(_bus, session, exobio, _state);
        void Sell(int value) => Publish("SellOrganicData",
            $"\"MarketID\":1, \"BioData\":[{{ \"Genus\":\"$Codex_Ent_Stratum_Genus_Name;\", \"Species\":\"$Codex_Ent_Stratum_07_Name;\", \"Value\":{value}, \"Bonus\":0 }}]");

        Login("F1", "Alpha");
        Publish("ScanOrganic", """
            "ScanType":"Analyse", "Genus":"$Codex_Ent_Bacterial_Genus_Name;", "Species":"$Codex_Ent_Bacterial_01_Name;", "SystemAddress":9, "Body":2
            """);
        Sell(1000);
        Assert.Equal(1000, exobio.Session.SoldValue);
        Assert.NotEmpty(exobio.Scans);

        Login("F2", "Bravo");
        Assert.Empty(exobio.Scans);
        Assert.Equal(0, exobio.Session.SoldValue);
        Sell(300);
        Assert.Equal(300, ledger.Snapshot.For(LedgerCategory.Exobiology)?.Total);

        Login("F1", "Alpha");
        Assert.NotEmpty(exobio.Scans);
        Sell(50);
        Assert.Equal(50, ledger.Snapshot.For(LedgerCategory.Exobiology)?.Total);
    }

    [Fact]
    public void The_system_survey_does_not_show_what_the_previous_commander_scanned()
    {
        var survey = new SystemSurveyTracker(_bus);
        Login("F1", "Alpha");
        Publish("FSDJump", "\"StarSystem\":\"Deciat\", \"SystemAddress\":9, \"StarPos\":[1,2,3]");
        Assert.NotNull(survey.Current);
        Login("F2", "Bravo");
        Assert.Null(survey.Current);
    }

    [Fact]
    public void A_session_ends_for_a_commander_known_only_by_name_and_goes_on_once_the_id_is_known()
    {
        var session = new PlaySession(_bus, PlaySessionOptions.Default, new ManualTimeProvider(_now));
        var log = new List<string>();
        session.Started += _ => log.Add("start");
        session.Ended += e => log.Add("end:" + e.Session.EndReason);

        Publish("LoadGame", "\"Commander\":\"Alpha\"");
        Publish("LoadGame", "\"FID\":\"F1\", \"Commander\":\"Alpha\"");   // the same commander, now with an id
        Assert.Equal(["start"], log);

        Publish("LoadGame", "\"Commander\":\"Bravo\"");
        Assert.Equal(["start", "end:CommanderChanged", "start"], log);
    }

    [Fact]
    public void Saved_sampling_positions_switch_with_the_commander_and_are_not_wiped()
    {
        _state.Body = "Testia 7 e";
        var store = new SampleSiteStore(_dir);
        void Sample()
        {
            _state.Body = "Testia 7 e";
            _state.Position = new SurfacePosition(1, 2, 0, 0, 1_000_000, "Testia 7 e");
            Publish("ScanOrganic", """
                "ScanType":"Log", "Genus":"$Codex_Ent_Bacterial_Genus_Name;", "Species":"$Codex_Ent_Bacterial_01_Name;", "SystemAddress":9, "Body":2
                """);
        }

        var time = new ManualTimeProvider(_now);
        var sites = new SampleSiteTracker(_bus, _state, store, null, time);
        Login("F1", "Alpha");
        Sample();
        Assert.Single(sites.Sites);

        Login("F2", "Bravo");
        Assert.Empty(sites.Sites);
        Sample();
        Publish("Died");   // Bravo's loss, not Alpha's
        Assert.Empty(sites.Sites);

        Login("F1", "Alpha");
        Assert.Single(sites.Sites);
        Assert.Single(new SampleSiteTracker(_bus, _state, store, null, time).Sites);   // and after a restart
    }

    [Fact]
    public void Colonisation_projects_follow_a_rename_and_switch_with_the_commander()
    {
        var store = new ColonisationProjectStore(_dir);
        var tracker = new ColonisationTracker(_bus, _state);
        using var persistence = new ColonisationProjectPersistence(_bus, _state, tracker, store);
        Login("F1", "Alpha");
        Publish("ColonisationConstructionDepot", """
            "MarketID":11, "ConstructionProgress":0.5, "ConstructionComplete":false, "ConstructionFailed":false,
            "ResourcesRequired":[{ "Name":"$steel_name;", "Name_Localised":"Steel", "RequiredAmount":100, "ProvidedAmount":0, "Payment":1 }]
            """);
        Assert.Single(tracker.Sites);

        Login("F1", "Alpha Two");
        Assert.Single(tracker.Sites);
        persistence.Flush();
        Assert.Single(store.Load("Alpha Two").ToSites());

        Login("F2", "Bravo");
        Assert.Empty(tracker.Sites);
        persistence.Flush();
        Assert.Empty(store.Load("Bravo").ToSites());
        Login("F1", "Alpha Two");
        Assert.Single(tracker.Sites);
    }
}
