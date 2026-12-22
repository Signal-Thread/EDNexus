using System;
using System.IO;
using System.Linq;
using EDNexus.Core.Crime;
using SignalThread.Elite.Journal;
using EDNexus.Core.Session;
using Xunit;

namespace EDNexus.Tests.Crime;

public class CrimeTrackerTests
{
    private const string Blue = "HR 1139 Blue Society";

    private static (JournalEventBus Bus, CrimeTracker Tracker) NewTracker()
    {
        var bus = new JournalEventBus();
        return (bus, new CrimeTracker(bus));
    }

    private static void Publish(JournalEventBus bus, string json, bool historical = false)
    {
        Assert.True(JournalEntry.TryParse(json, historical, out var entry), "sample JSON failed to parse");
        bus.Publish(entry);
    }

    // Shapes copied from a real update 4.5 journal (names of the victims changed).
    private static string Commit(string faction, string amountField, long amount, bool confirmed, int second = 0) => $$"""
        { "timestamp":"2026-12-10T01:45:{{second:00}}Z", "event":"CommitCrime", "CrimeType":"onFoot_assault", "Victim":"Someone {{second}}",
          "Jurisdictions":[ { "Type":"Faction", "Name":"{{faction}}", "FactionID":72057676953019572,
                              "{{amountField}}":{{amount}}, "Confirmed":{{(confirmed ? "true" : "false")}}, "Hostile":true } ] }
        """;

    [Fact]
    public void Confirmed_bounties_and_fines_add_up_per_faction()
    {
        var (bus, tracker) = NewTracker();

        Publish(bus, Commit(Blue, "Bounty", 3000, confirmed: true, second: 1));
        Publish(bus, Commit(Blue, "Bounty", 50000, confirmed: true, second: 2));
        Publish(bus, Commit(Blue, "Fine", 2000, confirmed: true, second: 3));

        var row = Assert.Single(tracker.Jurisdictions);
        Assert.Equal(Blue, row.Faction);
        Assert.Equal(53000, row.Bounty);
        Assert.Equal(2000, row.Fine);
        Assert.Equal(0, row.UnconfirmedBounty + row.UnconfirmedFine);
        Assert.Equal(53000, tracker.TotalBounty);
        Assert.Equal(2000, tracker.TotalFines);
    }

    [Fact]
    public void An_unconfirmed_crime_counts_but_is_marked_until_crime_confirm_arrives()
    {
        var (bus, tracker) = NewTracker();

        Publish(bus, Commit(Blue, "Fine", 1000, confirmed: false, second: 1));
        var before = Assert.Single(tracker.Jurisdictions);
        Assert.Equal(1000, before.Fine);
        Assert.Equal(1000, before.UnconfirmedFine);
        Assert.True(before.HasUnconfirmed);

        Publish(bus, """
            { "timestamp":"2026-12-10T01:45:14Z", "event":"CrimeConfirm",
              "Jurisdictions":[ { "Type":"Faction", "Name":"HR 1139 Blue Society", "FactionID":72057676953019572,
                                  "ConfirmedBounty":0, "ConfirmedFine":1000 } ] }
            """);

        var after = Assert.Single(tracker.Jurisdictions);
        Assert.Equal(1000, after.Fine);
        Assert.Equal(0, after.UnconfirmedFine);
        Assert.False(after.HasUnconfirmed);
    }

    [Fact]
    public void A_bounty_payoff_clears_what_it_paid()
    {
        var (bus, tracker) = NewTracker();
        Publish(bus, Commit(Blue, "Bounty", 413000, confirmed: true, second: 1));
        Publish(bus, Commit(Blue, "Fine", 3000, confirmed: true, second: 2));
        Publish(bus, Commit("Other Faction", "Bounty", 500, confirmed: true, second: 3));

        Publish(bus, """
            { "timestamp":"2026-12-10T01:57:53Z", "event":"CrimeBountyPayoff", "WasGlobalPayoff":0,
              "Jurisdictions":[ { "Type":"Faction", "Name":"HR 1139 Blue Society", "FactionID":72057676953019572,
                                  "CrimeTier":2, "Bounty":413000, "Fine":3000 } ] }
            """);

        var left = Assert.Single(tracker.Jurisdictions);
        Assert.Equal("Other Faction", left.Faction);
        Assert.Equal(500, tracker.TotalBounty);
    }

    [Fact]
    public void A_global_payoff_clears_every_faction()
    {
        var (bus, tracker) = NewTracker();
        Publish(bus, Commit(Blue, "Bounty", 1000, confirmed: true, second: 1));
        Publish(bus, Commit("Other Faction", "Fine", 500, confirmed: true, second: 2));

        Publish(bus, """{ "timestamp":"2026-12-10T02:00:00Z", "event":"CrimeBountyPayoff", "WasGlobalPayoff":1, "Jurisdictions":[ ] }""");

        Assert.Empty(tracker.Jurisdictions);
        Assert.False(tracker.HasRecord);
    }

    [Fact]
    public void Respawning_after_death_clears_the_record()
    {
        var (bus, tracker) = NewTracker();
        Publish(bus, """{ "timestamp":"2026-11-07T00:01:32Z", "event":"CommitCrime", "CrimeType":"assault", "Faction":"Exphiay Blue Transport Corp", "Bounty":400 }""");
        Publish(bus, """{ "timestamp":"2026-11-07T00:02:29Z", "event":"CommitCrime", "CrimeType":"murder", "Faction":"Exphiay Blue Transport Corp", "Bounty":5000 }""");

        // The hand-in cost is exactly the bounty held.
        Publish(bus, """{ "timestamp":"2026-11-07T00:25:21Z", "event":"Resurrect", "Option":"handin", "Cost":5400, "Bankrupt":false }""");

        Assert.False(tracker.HasRecord);
    }

    [Fact]
    public void A_power_jurisdiction_is_tallied_alongside_the_faction()
    {
        var (bus, tracker) = NewTracker();
        Publish(bus, """
            { "timestamp":"2026-12-10T02:11:07Z", "event":"CommitCrime", "CrimeType":"piracy", "Victim":"Someone",
              "Jurisdictions":[ { "Type":"Faction", "Name":"HIP 12837 Crimson Creative Serv", "FactionID":36029357268896099, "Bounty":20000, "Confirmed":false, "Hostile":false },
                                { "Type":"Power", "Name":"Denton Patreus", "PowerID":200050, "Bounty":5000, "Confirmed":false, "Hostile":false } ] }
            """);

        Assert.Equal(new[] { "HIP 12837 Crimson Creative Serv", "Denton Patreus" }, tracker.Jurisdictions.Select(j => j.Faction));
        Assert.Equal(25000, tracker.TotalBounty);
        Assert.Equal(1, tracker.SessionCrimes);
    }

    [Fact]
    public void Top_lists_the_biggest_factions_first_and_stops_at_the_limit()
    {
        var (bus, tracker) = NewTracker();
        for (var i = 1; i <= 7; i++)
            Publish(bus, Commit($"Faction {i}", "Bounty", i * 1000, confirmed: true, second: i));

        var top = tracker.Top(5);

        Assert.Equal(5, top.Count);
        Assert.Equal(new[] { "Faction 7", "Faction 6", "Faction 5", "Faction 4", "Faction 3" }, top.Select(t => t.Faction));
        Assert.Equal(7, tracker.Jurisdictions.Count);
    }

    [Fact]
    public void Pre_4_5_commit_crime_with_a_top_level_faction_is_still_read()
    {
        var (bus, tracker) = NewTracker();

        Publish(bus, """{ "timestamp":"2025-01-01T00:00:00Z", "event":"CommitCrime", "CrimeType":"murder", "Faction":"Old Faction", "Victim":"x", "Bounty":12000 }""");
        Publish(bus, """{ "timestamp":"2025-01-01T00:00:01Z", "event":"CommitCrime", "CrimeType":"collidedAtSpeedInNoFireZone", "Faction":"Old Faction", "Fine":400 }""");

        var row = Assert.Single(tracker.Jurisdictions);
        Assert.Equal(12000, row.Bounty);
        Assert.Equal(400, row.Fine);
    }

    [Fact]
    public void Legacy_pay_bounties_and_pay_fines_clear_their_faction()
    {
        var (bus, tracker) = NewTracker();
        Publish(bus, Commit(Blue, "Bounty", 9000, confirmed: true, second: 1));
        Publish(bus, Commit(Blue, "Fine", 300, confirmed: true, second: 2));
        Publish(bus, Commit("Other Faction", "Fine", 700, confirmed: true, second: 3));

        Publish(bus, """{ "timestamp":"2026-12-10T02:00:00Z", "event":"PayBounties", "Amount":9000, "Faction":"HR 1139 Blue Society", "ShipID":44, "BrokerPercentage":0 }""");
        Assert.Equal(0, tracker.TotalBounty);
        Assert.Equal(1000, tracker.TotalFines);

        Publish(bus, """{ "timestamp":"2026-12-10T02:00:01Z", "event":"PayFines", "Amount":1000, "AllFines":true, "ShipID":44 }""");
        Assert.Empty(tracker.Jurisdictions);
    }

    [Fact]
    public void Malformed_crime_events_do_not_throw_or_record_anything()
    {
        var (bus, tracker) = NewTracker();

        Publish(bus, """{ "timestamp":"2026-12-10T00:00:00Z", "event":"CommitCrime" }""");
        Publish(bus, """{ "timestamp":"2026-12-10T00:00:01Z", "event":"CommitCrime", "Jurisdictions":"nope" }""");
        Publish(bus, """{ "timestamp":"2026-12-10T00:00:02Z", "event":"CommitCrime", "Jurisdictions":[ 5, { "Bounty":10 } ] }""");
        Publish(bus, """{ "timestamp":"2026-12-10T00:00:03Z", "event":"CrimeConfirm", "Jurisdictions":[ { "Name":"Nobody", "ConfirmedBounty":"x" } ] }""");
        Publish(bus, """{ "timestamp":"2026-12-10T00:00:04Z", "event":"CrimeBountyPayoff" }""");

        Assert.Empty(tracker.Jurisdictions);
    }

    [Fact]
    public void Session_tally_counts_only_live_crimes()
    {
        var (bus, tracker) = NewTracker();

        Publish(bus, Commit(Blue, "Bounty", 5000, confirmed: true, second: 1), historical: true);
        Publish(bus, Commit(Blue, "Bounty", 6000, confirmed: true, second: 2));
        Publish(bus, Commit(Blue, "Fine", 100, confirmed: true, second: 3));

        Assert.Equal(11000, tracker.TotalBounty);
        Assert.Equal(6000, tracker.SessionBounty);
        Assert.Equal(100, tracker.SessionFines);
        Assert.Equal(2, tracker.SessionCrimes);
    }

    [Fact]
    public void Each_commander_keeps_their_own_record()
    {
        var (bus, tracker) = NewTracker();

        Publish(bus, """{ "timestamp":"2026-12-10T00:00:00Z", "event":"Commander", "FID":"F1", "Name":"Alpha" }""");
        Publish(bus, Commit(Blue, "Bounty", 5000, confirmed: true, second: 1));
        Publish(bus, """{ "timestamp":"2026-12-10T01:00:00Z", "event":"Commander", "FID":"F2", "Name":"Beta" }""");

        Assert.Empty(tracker.Jurisdictions);

        Publish(bus, """{ "timestamp":"2026-12-10T02:00:00Z", "event":"Commander", "FID":"F1", "Name":"Alpha" }""");
        Assert.Equal(5000, tracker.TotalBounty);
    }

    [Fact]
    public void Loading_older_journals_first_then_replaying_the_newest_does_not_double_count()
    {
        var dir = Directory.CreateTempSubdirectory("ednx-crime-");
        try
        {
            var older = Commit(Blue, "Bounty", 1000, confirmed: true, second: 1);
            var newer = Commit(Blue, "Bounty", 2000, confirmed: true, second: 2);
            File.WriteAllText(Path.Combine(dir.FullName, "Journal.2026-12-08T100000.01.log"), Flat(older) + "\n");
            File.WriteAllText(Path.Combine(dir.FullName, "Journal.2026-12-09T100000.01.log"), Flat(newer) + "\n");

            var (bus, tracker) = NewTracker();
            tracker.LoadHistory(dir.FullName);
            Assert.Equal(3000, tracker.TotalBounty);

            // The start-up replay then reads the newest journal again.
            Publish(bus, newer, historical: true);
            Assert.Equal(3000, tracker.TotalBounty);
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void Two_identical_crimes_in_the_same_second_both_count()
    {
        var (bus, tracker) = NewTracker();
        var crime = Commit(Blue, "Bounty", 6000, confirmed: true, second: 5);

        Publish(bus, crime);
        Publish(bus, crime);

        Assert.Equal(12000, tracker.TotalBounty);
        Assert.Equal(2, tracker.SessionCrimes);
    }

    [Fact]
    public void Identical_lines_in_the_newest_journal_count_once_each_across_history_and_replay()
    {
        var dir = Directory.CreateTempSubdirectory("ednx-crime-");
        try
        {
            var crime = Commit(Blue, "Bounty", 6000, confirmed: true, second: 5);
            File.WriteAllText(Path.Combine(dir.FullName, "Journal.2026-12-09T100000.01.log"),
                Flat(crime) + "\n" + Flat(crime) + "\n");

            var (bus, tracker) = NewTracker();
            tracker.LoadHistory(dir.FullName);
            Assert.Equal(12000, tracker.TotalBounty);

            // The replay delivers both lines again; both are recognised and skipped.
            Publish(bus, crime, historical: true);
            Publish(bus, crime, historical: true);
            Assert.Equal(12000, tracker.TotalBounty);

            // A live crime with the same content after the replay is a new crime.
            Publish(bus, crime);
            Assert.Equal(18000, tracker.TotalBounty);
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void A_new_play_session_resets_the_session_tally_but_keeps_what_is_owed()
    {
        var bus = new JournalEventBus();
        var session = new PlaySession(bus);
        var tracker = new CrimeTracker(bus, session);

        Publish(bus, LoadGame("2026-12-10T00:00:00Z"));
        Publish(bus, Commit(Blue, "Bounty", 6000, confirmed: true, second: 1));
        Assert.Equal(1, tracker.SessionCrimes);

        Publish(bus, """{ "timestamp":"2026-12-10T03:00:00Z", "event":"Shutdown" }""");
        Publish(bus, LoadGame("2026-12-10T20:00:00Z"));

        Assert.Equal(0, tracker.SessionCrimes);
        Assert.Equal(0, tracker.SessionBounty);
        Assert.Equal(6000, tracker.TotalBounty);
    }

    private static string LoadGame(string at) =>
        $$"""{ "timestamp":"{{at}}", "event":"LoadGame", "Commander":"Alpha", "Ship":"mediumsmuggler01", "ShipID":44, "GameMode":"Solo", "Credits":1000 }""";

    [Fact]
    public void Load_history_on_a_missing_folder_does_nothing()
    {
        var (_, tracker) = NewTracker();
        tracker.LoadHistory(Path.Combine(Path.GetTempPath(), "ednx-no-such-folder-" + Guid.NewGuid()));
        Assert.Empty(tracker.Jurisdictions);
    }

    private static string Flat(string json) => string.Join(" ", json.Split('\n').Select(l => l.Trim()));
}
