using EDNexus.Core.Discord;
using EDNexus.Core.State;
using EDNexus.Core.Twitch;
using EDNexus.Tests.Discord;
using EDNexus.Tests.Twitch;
using SignalThread.Elite.Journal;
using Xunit;

namespace EDNexus.Tests.State;

/// <summary>What viewers and Discord friends see around a commander switch: one commander's picture or nothing.</summary>
public class CommanderSnapshotTests
{
    private static void Publish(JournalEventBus bus, string name, string fields)
    {
        Assert.True(JournalEntry.TryParse(
            $$"""{ "timestamp":"2026-12-01T10:00:00Z", "event":"{{name}}", {{fields}} }""", false, out var e));
        bus.Publish(e);
    }

    private static void Login(JournalEventBus bus, string fid, string name, string ship, string shipName)
    {
        Publish(bus, "Commander", $"\"FID\":\"{fid}\", \"Name\":\"{name}\"");
        Publish(bus, "LoadGame", $"\"FID\":\"{fid}\", \"Commander\":\"{name}\", \"Ship\":\"{ship}\", \"ShipName\":\"{shipName}\"");
    }

    [Fact]
    public async Task The_stream_card_waits_for_the_new_commanders_location()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        Login(bus, "F1", "Alpha", "python", "Old Faithful");
        Publish(bus, "Location", "\"StarSystem\":\"Deciat\", \"Docked\":false");

        var client = new FakeStreamStateApiClient();
        using var service = new TwitchStreamCardService(
            state, StreamCardSources.Empty, client, static () => "https://ebs.example.com/api/update-state", static () => "ebs-token",
            visibility: null, isSuppressed: () => !state.IsWarm, minInterval: TimeSpan.FromMilliseconds(1), clock: null);
        state.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(CommanderState.IsWarm) && state.IsWarm) service.NotifySourcesChanged(); };
        service.RequestPublish();
        Assert.True(await client.WaitForPublishAsync());

        Login(bus, "F2", "Bravo", "sidewinder", "Newcomer");
        Publish(bus, "Location", "\"StarSystem\":\"Sol\", \"Docked\":false");
        Assert.True(await client.WaitForPublishAsync());

        Assert.Equal(2, client.Snapshots.Count);   // nothing in between
        Assert.Equal(("Alpha", "Old Faithful", "Deciat"), Seen(client.Snapshots[0]));
        Assert.Equal(("Bravo", "Newcomer", "Sol"), Seen(client.Snapshots[1]));

        static (string?, string?, string?) Seen(StreamCardSnapshot s) => (s.Commander?.Name, s.Ship?.Name, s.Location?.System);
    }

    [Fact]
    public async Task A_card_being_built_when_the_commander_switches_is_not_sent()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        Login(bus, "F1", "Alpha", "python", "Old Faithful");
        Publish(bus, "Location", "\"StarSystem\":\"Deciat\", \"Docked\":false");

        var client = new FakeStreamStateApiClient();
        var switched = 0;
        var checkedAgain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var service = new TwitchStreamCardService(
            state, StreamCardSources.Empty, client, static () => "https://ebs.example.com/api/update-state", static () => "ebs-token",
            visibility: () =>
            {
                // After the first check, just before the card is put together.
                if (Interlocked.Exchange(ref switched, 1) == 0) Publish(bus, "Commander", "\"FID\":\"F2\", \"Name\":\"Bravo\"");
                return StreamCardVisibility.Default;
            },
            isSuppressed: () =>
            {
                if (state.IsWarm) return false;
                checkedAgain.TrySetResult();
                return true;
            },
            minInterval: TimeSpan.FromMilliseconds(1), clock: null);
        state.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(CommanderState.IsWarm) && state.IsWarm) service.NotifySourcesChanged(); };
        service.RequestPublish();
        // Awaited, not blocked on: the service's pump runs on the thread pool, which this test would hold a thread of.
        await checkedAgain.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Publish(bus, "Location", "\"StarSystem\":\"Sol\", \"Docked\":false");
        Assert.True(await client.WaitForPublishAsync());

        Assert.Equal("Sol", Assert.Single(client.Snapshots).Location?.System);
    }

    [Fact]
    public void Discord_shows_nothing_between_two_commanders()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        Login(bus, "F1", "Alpha", "python", "Old Faithful");
        Publish(bus, "Location", "\"StarSystem\":\"Deciat\", \"Docked\":false");

        var client = new FakeDiscordRpcClient();
        using var service = new DiscordPresenceService(state, client, TimeSpan.Zero, isSuppressed: () => !state.IsWarm);
        var before = client.Sent.Count;

        Login(bus, "F2", "Bravo", "sidewinder", "Newcomer");
        Assert.Equal(before, client.Sent.Count);
        Assert.True(client.ClearCalls >= 1);

        Publish(bus, "Location", "\"StarSystem\":\"Sol\", \"Docked\":false");
        Assert.True(client.Sent.Count > before);
        Assert.All(client.Sent.Skip(before), p => Assert.DoesNotContain("Deciat", p.ToString()));
        Assert.Contains("Sol", client.Sent[^1].ToString());
    }
}
