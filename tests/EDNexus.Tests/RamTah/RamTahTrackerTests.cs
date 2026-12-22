using System.IO;
using System.Linq;
using SignalThread.Elite.Journal;
using EDNexus.Core.RamTah;
using EDNexus.Core.State;
using Xunit;

namespace EDNexus.Tests.RamTah;

/// <summary>Synthetic journal lines only; no real journal data.</summary>
public class RamTahTrackerTests
{
    private static (JournalEventBus Bus, CommanderState State, RamTahTracker Tracker) NewTracker()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        return (bus, state, new RamTahTracker(bus, state));
    }

    private static void Publish(JournalEventBus bus, string json, bool historical = false)
    {
        Assert.True(JournalEntry.TryParse(json, historical, out var entry));
        bus.Publish(entry);
    }

    private static string Accepted(long id, string commodity = "$ancientlanguagedata_Name;", string? localised = null,
        int count = 10, string faction = "Ram Tah", string title = "Ram Tah: obelisk data") =>
        $$"""
        { "timestamp": "2026-12-01T12:00:00Z", "event": "MissionAccepted", "Faction": "{{faction}}",
          "Name": "Mission_Synthetic", "LocalisedName": "{{title}}", "Commodity": "{{commodity}}"
          {{(localised is null ? "" : $", \"Commodity_Localised\": \"{localised}\"")}},
          "Count": {{count}}, "Expiry": "2026-12-08T12:00:00Z", "Reward": 100000, "MissionID": {{id}} }
        """;

    private static string Ended(string evt, long id) =>
        $$"""{ "timestamp": "2026-12-02T12:00:00Z", "event": "{{evt}}", "Name": "Mission_Synthetic_name", "MissionID": {{id}} }""";

    [Fact]
    public void An_accepted_Ram_Tah_mission_is_active_with_its_requirement()
    {
        var (bus, _, tracker) = NewTracker();
        Publish(bus, Accepted(1));

        var m = Assert.Single(tracker.Active);
        Assert.Equal(RamTahMissionStatus.Active, m.Status);
        var r = Assert.Single(m.Requirements);
        Assert.Equal("ancientlanguagedata", r.Symbol);
        Assert.Equal("Pattern Delta Obelisk Data", r.DisplayName);   // from the catalogue when no _Localised
        Assert.Equal(10, r.Required);
    }

    [Fact]
    public void Other_missions_are_ignored()
    {
        var (bus, _, tracker) = NewTracker();
        Publish(bus, Accepted(1, "$Silver_Name;", "Silver", faction: "Far Systems Protectorate", title: "Industry needs 882 units of Silver"));
        Assert.Empty(tracker.Active);
        Assert.Empty(tracker.Ended);
    }

    [Fact]
    public void A_mission_accepted_while_docked_at_Ram_Tahs_base_counts()
    {
        var (bus, _, tracker) = NewTracker();
        Publish(bus, """{ "timestamp": "2026-12-01T11:00:00Z", "event": "Docked", "StationName": "Phoenix Base", "StarSystem": "Meene" }""");
        Publish(bus, Accepted(7, faction: "Some Local Faction", title: "Deliver data"));
        Assert.Single(tracker.Active);
    }

    [Theory]
    [InlineData("MissionCompleted", RamTahMissionStatus.Completed)]
    [InlineData("MissionFailed", RamTahMissionStatus.Failed)]
    [InlineData("MissionAbandoned", RamTahMissionStatus.Abandoned)]
    public void An_ended_mission_moves_to_the_ended_list_with_how_it_ended(string evt, RamTahMissionStatus expected)
    {
        var (bus, state, tracker) = NewTracker();
        Publish(bus, Accepted(1));
        Publish(bus, Ended(evt, 1));

        Assert.Empty(tracker.Active);
        Assert.Equal(expected, Assert.Single(tracker.Ended).Status);
        Assert.Empty(tracker.Snapshot(state).Needs);   // ended missions no longer need anything
    }

    [Fact]
    public void An_end_event_for_an_unseen_Ram_Tah_mission_is_still_recorded()
    {
        var (bus, _, tracker) = NewTracker();
        Publish(bus, """{ "timestamp": "2026-12-02T12:00:00Z", "event": "MissionCompleted", "Faction": "Ram Tah", "LocalisedName": "Ram Tah: survey", "MissionID": 5, "Reward": 42 }""");
        var m = Assert.Single(tracker.Ended);
        Assert.Equal(RamTahMissionStatus.Completed, m.Status);
        Assert.Equal(42, m.Reward);
    }

    [Fact]
    public void A_startup_snapshot_ends_missions_the_game_no_longer_holds()
    {
        var (bus, _, tracker) = NewTracker();
        Publish(bus, Accepted(1));
        Publish(bus, Accepted(2));
        Publish(bus, Accepted(3));
        Publish(bus, """{ "timestamp": "2026-12-03T12:00:00Z", "event": "Missions", "Active": [ { "MissionID": 1 } ], "Failed": [ { "MissionID": 2 } ], "Complete": [] }""");

        Assert.Equal(1, Assert.Single(tracker.Active).MissionId);
        Assert.Equal(RamTahMissionStatus.Failed, tracker.Ended.Single(m => m.MissionId == 2).Status);
        Assert.Equal(RamTahMissionStatus.Gone, tracker.Ended.Single(m => m.MissionId == 3).Status);
    }

    [Fact]
    public void Held_counts_follow_materials_and_cargo_changes()
    {
        var (bus, state, tracker) = NewTracker();
        Publish(bus, Accepted(1, count: 10));
        Publish(bus, Accepted(2, "$AncientRelic_Name;", "Ancient Relic", count: 3));

        var needs = tracker.Snapshot(state).Needs;
        Assert.All(needs, n => Assert.Equal(0, n.Held));
        Assert.Equal(10, needs.Single(n => n.Symbol == "ancientlanguagedata").Missing);

        Publish(bus, """{ "timestamp": "2026-12-01T12:05:00Z", "event": "MaterialCollected", "Category": "Encoded", "Name": "ancientlanguagedata", "Count": 4 }""");
        Publish(bus, """{ "timestamp": "2026-12-01T12:06:00Z", "event": "Cargo", "Vessel": "Ship", "Count": 3, "Inventory": [ { "Name": "ancientrelic", "Name_Localised": "Ancient Relic", "Count": 3, "Stolen": 0 } ] }""");

        needs = tracker.Snapshot(state).Needs;
        var data = needs.Single(n => n.Symbol == "ancientlanguagedata");
        Assert.Equal(4, data.Held);
        Assert.Equal(6, data.Missing);
        Assert.Equal(RamTahItemSource.Materials, data.Source);
        var relic = needs.Single(n => n.Symbol == "ancientrelic");
        Assert.True(relic.IsMet);
        Assert.Equal(RamTahItemSource.Cargo, relic.Source);
        Assert.False(needs[0].IsMet);   // still-short items first
    }

    [Fact]
    public void The_same_item_across_missions_is_added_up()
    {
        var (bus, state, tracker) = NewTracker();
        Publish(bus, Accepted(1, count: 10));
        Publish(bus, Accepted(2, count: 5));
        Assert.Equal(15, Assert.Single(tracker.Snapshot(state).Needs).Required);
    }

    [Fact]
    public void Ship_locker_items_count_as_held()
    {
        var state = new CommanderState();
        state.OnFoot.Data["guardiandata"] = 2;
        var (held, source) = RamTahRules.Held(state, "$GuardianData_Name;", null);
        Assert.Equal(2, held);
        Assert.Equal(RamTahItemSource.ShipLocker, source);
    }

    [Fact]
    public void Partial_and_malformed_events_do_not_throw_or_invent_missions()
    {
        var (bus, state, tracker) = NewTracker();
        Publish(bus, """{ "timestamp": "2026-12-01T12:00:00Z", "event": "MissionAccepted", "Faction": "Ram Tah" }""");
        Publish(bus, """{ "timestamp": "2026-12-01T12:00:00Z", "event": "MissionAccepted", "Faction": "Ram Tah", "MissionID": "x" }""");
        Publish(bus, """{ "timestamp": "2026-12-01T12:00:00Z", "event": "Missions" }""");
        Publish(bus, """{ "timestamp": "2026-12-01T12:00:00Z", "event": "ApproachSettlement", "Name": "$Ancient:#index=1;" }""");
        Assert.Empty(tracker.Active);
        Assert.Empty(tracker.Sites);

        // A Ram Tah mission that does not say what it needs is held with no requirements.
        Publish(bus, """{ "timestamp": "2026-12-01T12:00:00Z", "event": "MissionAccepted", "Faction": "Ram Tah", "MissionID": 9 }""");
        var m = Assert.Single(tracker.Active);
        Assert.Empty(m.Requirements);
        Assert.Empty(tracker.Snapshot(state).Needs);
    }

    [Fact]
    public void Guardian_site_approaches_are_recorded_with_their_coordinates()
    {
        var (bus, _, tracker) = NewTracker();
        Publish(bus, """{ "timestamp": "2026-12-01T10:00:00Z", "event": "Location", "StarSystem": "Synth Sys", "Docked": false }""");
        Publish(bus, """{ "timestamp": "2026-12-01T12:00:00Z", "event": "ApproachSettlement", "Name": "$Ancient:#index=1;", "Name_Localised": "Guardian Ruins", "BodyName": "Synth Sys A 1", "Latitude": -12.5, "Longitude": 40.25 }""");
        Publish(bus, """{ "timestamp": "2026-12-01T12:10:00Z", "event": "ApproachSettlement", "Name": "$Ancient:#index=1;", "Name_Localised": "Guardian Ruins", "BodyName": "Synth Sys A 1", "Latitude": -12.5, "Longitude": 40.25 }""");
        Publish(bus, """{ "timestamp": "2026-12-01T12:20:00Z", "event": "ApproachSettlement", "Name": "Some Outpost", "BodyName": "Synth Sys A 1", "Latitude": 1, "Longitude": 2 }""");

        var site = Assert.Single(tracker.Sites);
        Assert.Equal("Guardian Ruins", site.Name);
        Assert.Equal("Synth Sys", site.System);
        Assert.Equal(-12.5, site.Latitude);
    }

    [Fact]
    public void Live_obelisk_data_pickups_record_the_surface_position_but_replayed_ones_do_not()
    {
        var (bus, _, tracker) = NewTracker();
        const string status = """{ "timestamp": "2026-12-01T12:00:00Z", "event": "Status", "Flags": 18874368, "BodyName": "Synth Sys A 1", "Latitude": 3.25, "Longitude": -7.5, "PlanetRadius": 1500000 }""";
        Publish(bus, status);
        Publish(bus, """{ "timestamp": "2026-12-01T12:01:00Z", "event": "MaterialCollected", "Category": "Encoded", "Name": "ancientculturaldata", "Count": 1 }""", historical: true);
        Assert.Empty(tracker.Scans);

        Publish(bus, """{ "timestamp": "2026-12-01T12:02:00Z", "event": "MaterialCollected", "Category": "Encoded", "Name": "ancientculturaldata", "Count": 1 }""");
        Publish(bus, """{ "timestamp": "2026-12-01T12:03:00Z", "event": "MaterialCollected", "Category": "Encoded", "Name": "shieldcyclerecordings", "Count": 1 }""");

        var scan = Assert.Single(tracker.Scans);
        Assert.Equal("ancientculturaldata", scan.Material);
        Assert.Equal("Synth Sys A 1", scan.Body);
        Assert.Equal(3.25, scan.Latitude);
        Assert.Equal(-7.5, scan.Longitude);
    }

    [Fact]
    public void History_then_replay_of_the_newest_file_gives_the_same_picture()
    {
        var dir = Directory.CreateTempSubdirectory("ednexus-ramtah-").FullName;
        try
        {
            File.WriteAllLines(Path.Combine(dir, "Journal.2026-11-01T100000.01.log"), new[]
            {
                Accepted(1).ReplaceLineEndings(" "),
                Accepted(2).ReplaceLineEndings(" "),
                Ended("MissionCompleted", 2),
            });
            var newest = new[]
            {
                """{ "timestamp": "2026-12-03T12:00:00Z", "event": "Missions", "Active": [ { "MissionID": 1 } ], "Failed": [], "Complete": [] }""",
                Accepted(3).ReplaceLineEndings(" "),
                Ended("MissionAbandoned", 3),
            };
            File.WriteAllLines(Path.Combine(dir, "Journal.2026-12-03T120000.01.log"), newest);

            var (bus, _, tracker) = NewTracker();
            Assert.True(tracker.LoadHistory(dir, TestContext.Current.CancellationToken) > 0);
            foreach (var line in newest) Publish(bus, line, historical: true);   // the replay re-delivers the newest file

            Assert.Equal(1, Assert.Single(tracker.Active).MissionId);
            Assert.Equal(RamTahMissionStatus.Completed, tracker.Ended.Single(m => m.MissionId == 2).Status);
            Assert.Equal(RamTahMissionStatus.Abandoned, tracker.Ended.Single(m => m.MissionId == 3).Status);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Theory]
    [InlineData("$AncientRelic_Name;", "ancientrelic")]
    [InlineData("ancientlanguagedata", "ancientlanguagedata")]
    [InlineData("  ", "")]
    [InlineData(null, "")]
    public void Symbols_are_normalised(string? raw, string expected)
        => Assert.Equal(expected, RamTahRules.NormaliseSymbol(raw));

    [Fact]
    public void Ram_Tah_base_matching_respects_the_system_when_known()
    {
        Assert.True(RamTahRules.IsRamTahBase("Phoenix Base", "Meene"));
        Assert.True(RamTahRules.IsRamTahBase("phoenix base", null));
        Assert.False(RamTahRules.IsRamTahBase("Phoenix Base", "Sol"));
        Assert.False(RamTahRules.IsRamTahBase(null, "Meene"));
    }

    [Fact]
    public void The_developer_sample_fills_every_part_of_the_card()
    {
        var (bus, state, tracker) = NewTracker();
        new EDNexus.Core.Dev.DeveloperMode().Randomize(bus, new System.Random(189), "ramtah");

        var snap = tracker.Snapshot(state);
        Assert.Equal(2, snap.Active.Count);
        Assert.Equal(3, snap.Ended.Count);
        Assert.Contains(snap.Ended, m => m.Status == RamTahMissionStatus.Completed);
        Assert.Contains(snap.Ended, m => m.Status == RamTahMissionStatus.Failed);
        Assert.Contains(snap.Ended, m => m.Status == RamTahMissionStatus.Abandoned);
        Assert.Equal(2, snap.Needs.Count);
        Assert.Contains(snap.Needs, n => n.Held > 0);   // the obelisk data the sample picked up
        Assert.Single(snap.Sites);
        Assert.NotEmpty(snap.Scans);
    }
}
