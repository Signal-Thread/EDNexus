using EDNexus.Core.Discord;
using EDNexus.Core.Settings;
using EDNexus.Core.State;
using Xunit;
using Nexus.Core.Discord;

namespace EDNexus.Tests.Discord;

/// <summary>
/// The payload-source seam on <see cref="DiscordPresenceService"/> / <see cref="DiscordPresenceController"/>
/// (another game's presence, e.g. Star Citizen mode) and the controller's pause predicate.
/// </summary>
public class DiscordPresencePayloadSourceTests
{
    private static DiscordPresencePayload Payload(string details, string? state = null) =>
        new(state, details, "ednexus_logo", null, null, null, null, [DiscordPresenceMapper.GetEdNexusButton]);

    [Fact]
    public void Construction_initialises_and_pushes_the_source_payload()
    {
        var client = new FakeDiscordRpcClient();
        using var service = new DiscordPresenceService(_ => Payload("Flying"), client, TimeSpan.FromMinutes(5));

        Assert.Equal(1, client.InitializeCalls);
        Assert.Equal("Flying", Assert.Single(client.Sent).Details);
    }

    [Fact]
    public void Refresh_recomputes_and_unchanged_payloads_are_not_resent()
    {
        var details = "Flying";
        var client = new FakeDiscordRpcClient();
        using var service = new DiscordPresenceService(_ => Payload(details), client, TimeSpan.Zero);

        service.Refresh();
        service.Refresh();
        Assert.Single(client.Sent);

        details = "On foot";
        service.Refresh();

        Assert.Equal(["Flying", "On foot"], client.Sent.Select(p => p.Details));
    }

    [Fact]
    public async Task Changes_inside_the_throttle_window_are_coalesced_into_one_trailing_send()
    {
        // A manual clock keeps both changes inside the window however slow the machine is.
        var time = new ManualTimeProvider();
        var details = "A";
        var client = new FakeDiscordRpcClient();
        using var service = new DiscordPresenceService(_ => Payload(details), client, TimeSpan.FromSeconds(15), time: time);

        details = "B"; service.Refresh();
        details = "C"; service.Refresh();
        Assert.Single(client.Sent);

        var pending = service.PendingSend;
        var deadline = Environment.TickCount64 + 10_000;
        while (!pending.IsCompleted && Environment.TickCount64 < deadline)
        {
            time.Advance(TimeSpan.FromMinutes(1));   // fires the trailing send's wait once its timer exists
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.True(pending.IsCompleted);
        Assert.Equal(["A", "C"], client.Sent.Select(p => p.Details));
    }

    [Fact]
    public void The_source_receives_the_current_privacy_and_a_change_is_pushed_immediately()
    {
        var client = new FakeDiscordRpcClient();
        using var service = new DiscordPresenceService(
            p => Payload(p.ShowSystem ? "Quantum to Hurston" : "In quantum travel"), client, TimeSpan.FromMinutes(5));

        service.UpdatePrivacy(new DiscordPrivacyOptions(ShowSystem: false, ShowCommander: true));

        Assert.Equal(["Quantum to Hurston", "In quantum travel"], client.Sent.Select(p => p.Details));
    }

    [Fact]
    public void A_null_payload_clears_once_and_the_next_payload_is_pushed_again()
    {
        DiscordPresencePayload? next = Payload("Flying");
        var client = new FakeDiscordRpcClient();
        using var service = new DiscordPresenceService(_ => next, client, TimeSpan.Zero);

        next = null;
        service.Refresh();
        service.Refresh();
        Assert.Equal(1, client.ClearCalls);

        next = Payload("Flying");
        service.Refresh();
        Assert.Equal(2, client.Sent.Count);
    }

    [Fact]
    public void A_null_payload_before_anything_was_shown_sends_nothing()
    {
        var client = new FakeDiscordRpcClient();
        using var service = new DiscordPresenceService(_ => null, client, TimeSpan.Zero);

        service.Refresh();

        Assert.Empty(client.Sent);
        Assert.Equal(0, client.ClearCalls);
    }

    [Fact]
    public void A_throwing_source_keeps_the_last_presence()
    {
        var fail = false;
        var client = new FakeDiscordRpcClient();
        using var service = new DiscordPresenceService(
            _ => fail ? throw new InvalidOperationException("boom") : Payload("Flying"), client, TimeSpan.Zero);

        fail = true;
        service.Refresh();

        Assert.Single(client.Sent);
        Assert.Equal(0, client.ClearCalls);
    }

    [Fact]
    public void A_suppressed_source_service_never_sends()
    {
        var client = new FakeDiscordRpcClient();
        using var service = new DiscordPresenceService(_ => Payload("Flying"), client, TimeSpan.Zero, isSuppressed: () => true);

        service.Refresh();

        Assert.Empty(client.Sent);
    }

    private sealed class Harness : IDisposable
    {
        public List<FakeDiscordRpcClient> Clients { get; } = new();
        public bool Paused { get; set; }
        public DiscordPresenceController Controller { get; }

        public Harness(bool sourceBased)
        {
            Func<IDiscordRpcClient> factory = () =>
            {
                var client = new FakeDiscordRpcClient();
                Clients.Add(client);
                return client;
            };
            Controller = sourceBased
                ? new DiscordPresenceController(_ => Payload("Flying"), factory, null, TimeSpan.FromMinutes(5), () => Paused)
                : new DiscordPresenceController(new CommanderState { StarSystem = "Sol" }, factory, null, TimeSpan.FromMinutes(5), isPaused: () => Paused);
        }

        public void Dispose() => Controller.Dispose();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Enabled_but_paused_never_connects(bool sourceBased)
    {
        using var h = new Harness(sourceBased) { Paused = true };

        h.Controller.Apply(new DiscordSettings { Enabled = true });
        h.Controller.Refresh();

        Assert.False(h.Controller.IsActive);
        Assert.Empty(h.Clients);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pausing_clears_and_disconnects_and_resuming_reconnects_fresh(bool sourceBased)
    {
        using var h = new Harness(sourceBased);
        h.Controller.Apply(new DiscordSettings { Enabled = true });

        h.Paused = true;
        h.Controller.Refresh();

        Assert.False(h.Controller.IsActive);
        var first = Assert.Single(h.Clients);
        Assert.Equal(1, first.ClearCalls);
        Assert.Equal(1, first.DisposeCalls);

        h.Paused = false;
        h.Controller.Refresh();

        Assert.True(h.Controller.IsActive);
        Assert.Equal(2, h.Clients.Count);
        Assert.Single(h.Clients[1].Sent);
    }

    [Fact]
    public void Resuming_keeps_privacy_applied_while_paused()
    {
        var seen = new List<DiscordPrivacyOptions>();
        var paused = true;
        using var controller = new DiscordPresenceController(p => { seen.Add(p); return Payload("x"); },
            () => new FakeDiscordRpcClient(), null, TimeSpan.FromMinutes(5), () => paused);
        controller.Apply(new DiscordSettings { Enabled = true, ShowSystem = false });

        paused = false;
        controller.Refresh();

        Assert.False(Assert.Single(seen).ShowSystem);
        Assert.False(controller.Privacy!.Value.ShowSystem);
    }

    [Fact]
    public void Disabled_settings_stay_off_when_unpaused()
    {
        using var h = new Harness(sourceBased: true) { Paused = true };
        h.Controller.Apply(new DiscordSettings { Enabled = false });

        h.Paused = false;
        h.Controller.Refresh();

        Assert.False(h.Controller.IsActive);
        Assert.Empty(h.Clients);
    }

    [Fact]
    public void A_throwing_pause_predicate_counts_as_not_paused()
    {
        var clients = 0;
        using var controller = new DiscordPresenceController(_ => Payload("x"),
            () => { clients++; return new FakeDiscordRpcClient(); }, null, TimeSpan.FromMinutes(5),
            () => throw new InvalidOperationException("boom"));

        controller.Apply(new DiscordSettings { Enabled = true });

        Assert.True(controller.IsActive);
        Assert.Equal(1, clients);
    }
}
