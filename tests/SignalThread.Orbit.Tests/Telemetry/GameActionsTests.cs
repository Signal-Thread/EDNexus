using Sc.Game.Telemetry.V1;

namespace SignalThread.Orbit.Telemetry.Tests;

/// <summary>
/// <see cref="ScGameActions"/> against the fake game: the allowlist, every TriggerGameActionStatus, the passphrase
/// refusals, and the client-side guards (unlisted actions, the 200 ms repeat window, holds).
/// </summary>
public class GameActionsTests
{
    private const string Pass = "pilot-vanguard-missile";

    /// <summary>A clock the test moves by hand.</summary>
    private sealed class ManualClock : TimeProvider
    {
        private long _ticks = 1_000_000;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance(TimeSpan by) => _ticks += by.Ticks;
    }

    private static async Task<FakeTelemetryServer> Game(string? passphrase = Pass)
    {
        var server = await FakeTelemetryServer.StartAsync([], holdOpen: true, passphrase: passphrase);
        server.Actions.Add(new TriggerableAction { ActionName = "v_lights", Category = "vehicle", Holdable = false });
        server.Actions.Add(new TriggerableAction { ActionName = "v_invoke_ping", Category = "vehicle", Holdable = true });
        server.Actions.Add(new TriggerableAction { ActionName = "v_toggle_landing_system", Category = "vehicle" });
        return server;
    }

    private static ScGameActions Client(FakeTelemetryServer server, string? passphrase = Pass, TimeProvider? clock = null)
        => new("127.0.0.1", server.Port, () => ScTelemetryPassphrase.Parse(passphrase), clock);

    [Fact]
    public async Task List_returns_the_games_allowlist_and_sends_the_passphrase()
    {
        await using var server = await Game();
        using var actions = Client(server);

        var list = await actions.ListAsync(TestContext.Current.CancellationToken);

        Assert.Equal(ScActionOutcome.Ok, list.Outcome);
        Assert.Equal(["v_lights", "v_invoke_ping", "v_toggle_landing_system"], list.Actions.Select(a => a.Name));
        Assert.True(list.Actions.Single(a => a.Name == "v_invoke_ping").Holdable);
        Assert.Equal("Landing gear", list.Actions.Single(a => a.Name == "v_toggle_landing_system").DisplayName);
        Assert.Equal("Bearer " + Pass, server.LastAuthorization);
        Assert.Equal(3, actions.Allowed!.Count);
    }

    [Fact]
    public async Task Nothing_is_sent_for_an_action_the_game_did_not_list()
    {
        await using var server = await Game();
        using var actions = Client(server);
        var ct = TestContext.Current.CancellationToken;

        var before = await actions.TriggerAsync("v_lights", ct: ct); // no list yet
        await actions.ListAsync(ct);
        var unlisted = await actions.TriggerAsync("v_self_destruct", ct: ct);

        Assert.Equal(ScActionOutcome.NotListed, before.Outcome);
        Assert.Equal(ScActionOutcome.NotListed, unlisted.Outcome);
        Assert.Empty(server.Triggers);
    }

    [Theory]
    [InlineData(TriggerGameActionStatus.Ok, ScActionOutcome.Ok)]
    [InlineData(TriggerGameActionStatus.UnknownAction, ScActionOutcome.UnknownAction)]
    [InlineData(TriggerGameActionStatus.MapInactive, ScActionOutcome.MapInactive)]
    [InlineData(TriggerGameActionStatus.RateLimited, ScActionOutcome.RateLimited)]
    [InlineData(TriggerGameActionStatus.Failed, ScActionOutcome.Failed)]
    [InlineData(TriggerGameActionStatus.HoldNotAllowed, ScActionOutcome.HoldNotAllowed)]
    [InlineData(TriggerGameActionStatus.Filtered, ScActionOutcome.Filtered)]
    [InlineData(TriggerGameActionStatus.Unspecified, ScActionOutcome.Unspecified)]
    public async Task Every_trigger_status_maps_to_its_outcome(TriggerGameActionStatus status, ScActionOutcome expected)
    {
        await using var server = await Game();
        server.DefaultTriggerStatus = status;
        server.TriggerMessage = "from the game";
        using var actions = Client(server);
        var ct = TestContext.Current.CancellationToken;
        await actions.ListAsync(ct);

        var result = await actions.TriggerAsync("v_lights", ct: ct);

        Assert.Equal(expected, result.Outcome);
        Assert.Equal(expected == ScActionOutcome.Ok, result.Succeeded);
        Assert.Contains("from the game", result.Message);
        Assert.Equal("v_lights", Assert.Single(server.Triggers).ActionName);
        Assert.False(Assert.Single(server.Triggers).HasHoldMs);
    }

    [Fact]
    public async Task The_same_action_within_200_ms_is_refused_before_it_is_sent()
    {
        await using var server = await Game();
        var clock = new ManualClock();
        using var actions = Client(server, clock: clock);
        var ct = TestContext.Current.CancellationToken;
        await actions.ListAsync(ct);

        var first = await actions.TriggerAsync("v_lights", ct: ct);
        clock.Advance(TimeSpan.FromMilliseconds(150));
        var tooSoon = await actions.TriggerAsync("v_lights", ct: ct);
        var other = await actions.TriggerAsync("v_toggle_landing_system", ct: ct); // other actions are not held back
        clock.Advance(TimeSpan.FromMilliseconds(60));
        var later = await actions.TriggerAsync("v_lights", ct: ct);

        Assert.Equal(ScActionOutcome.Ok, first.Outcome);
        Assert.Equal(ScActionOutcome.RateLimited, tooSoon.Outcome);
        Assert.Equal(ScActionOutcome.Ok, other.Outcome);
        Assert.Equal(ScActionOutcome.Ok, later.Outcome);
        Assert.Equal(["v_lights", "v_toggle_landing_system", "v_lights"], server.Triggers.Select(t => t.ActionName));
    }

    [Fact]
    public async Task A_hold_is_clamped_blocks_repeats_until_released_and_is_refused_for_taps_only_actions()
    {
        await using var server = await Game();
        var clock = new ManualClock();
        using var actions = Client(server, clock: clock);
        var ct = TestContext.Current.CancellationToken;
        await actions.ListAsync(ct);

        var notHoldable = await actions.TriggerAsync("v_lights", holdMs: 500, ct: ct);
        var held = await actions.TriggerAsync("v_invoke_ping", holdMs: 60_000, ct: ct);
        clock.Advance(TimeSpan.FromSeconds(5));
        var stillHeld = await actions.TriggerAsync("v_invoke_ping", ct: ct);
        clock.Advance(TimeSpan.FromSeconds(5.1));
        var released = await actions.TriggerAsync("v_invoke_ping", holdMs: 0, ct: ct);

        Assert.Equal(ScActionOutcome.HoldNotAllowed, notHoldable.Outcome);
        Assert.Equal(ScActionOutcome.Ok, held.Outcome);
        Assert.Equal(ScActionOutcome.RateLimited, stillHeld.Outcome);
        Assert.Equal(ScActionOutcome.Ok, released.Outcome);
        Assert.Equal(2, server.Triggers.Count);
        Assert.Equal(ScGameActions.MaxHoldMs, server.Triggers[0].HoldMs);
        Assert.False(server.Triggers[1].HasHoldMs);
    }

    [Fact]
    public async Task A_hold_the_game_refused_does_not_block_the_next_press()
    {
        await using var server = await Game();
        var clock = new ManualClock();
        using var actions = Client(server, clock: clock);
        var ct = TestContext.Current.CancellationToken;
        await actions.ListAsync(ct);

        server.DefaultTriggerStatus = TriggerGameActionStatus.MapInactive;
        var refused = await actions.TriggerAsync("v_invoke_ping", holdMs: 10_000, ct: ct);
        server.DefaultTriggerStatus = TriggerGameActionStatus.Ok;
        clock.Advance(TimeSpan.FromMilliseconds(250));                   // past the repeat guard, well inside the hold
        var retry = await actions.TriggerAsync("v_invoke_ping", ct: ct);

        Assert.Equal(ScActionOutcome.MapInactive, refused.Outcome);
        Assert.Equal(ScActionOutcome.Ok, retry.Outcome);
    }

    [Fact]
    public async Task A_failed_list_forgets_the_last_one()
    {
        await using var server = await Game();
        using var actions = Client(server);
        var ct = TestContext.Current.CancellationToken;
        await actions.ListAsync(ct);
        await server.DisposeAsync();                                      // the game went away

        Assert.NotEqual(ScActionOutcome.Ok, (await actions.ListAsync(ct)).Outcome);
        Assert.Null(actions.Allowed);
        Assert.Equal(ScActionOutcome.NotListed, (await actions.TriggerAsync("v_lights", ct: ct)).Outcome);
    }

    [Fact]
    public async Task Actions_off_in_game_is_reported_as_such()
    {
        await using var server = await Game();
        server.TriggerFailure = 7; // PERMISSION_DENIED
        using var actions = Client(server);
        var ct = TestContext.Current.CancellationToken;
        await actions.ListAsync(ct);

        var result = await actions.TriggerAsync("v_lights", ct: ct);

        Assert.Equal(ScActionOutcome.ActionsDisabledInGame, result.Outcome);
        Assert.Contains("Game Telemetry Actions", result.Message);
    }

    [Fact]
    public async Task Passphrase_refusals_are_typed()
    {
        await using var server = await Game();
        var ct = TestContext.Current.CancellationToken;
        using (var good = Client(server)) Assert.Equal(ScActionOutcome.Ok, (await good.ListAsync(ct)).Outcome);

        using var wrong = Client(server, passphrase: "nope");
        var refused = await wrong.ListAsync(ct);
        Assert.Equal(ScActionOutcome.Unauthenticated, refused.Outcome);
        Assert.Empty(refused.Actions);
        Assert.Null(wrong.Allowed);

        using var none = Client(server, passphrase: null);
        Assert.Equal(ScActionOutcome.Unauthenticated, (await none.ListAsync(ct)).Outcome);

        server.LockedOut = true;
        using var locked = Client(server);
        Assert.Equal(ScActionOutcome.LockedOut, (await locked.ListAsync(ct)).Outcome);

        server.LockedOut = false;
        server.NoPassphraseInGame = true;
        using var noPass = Client(server);
        Assert.Equal(ScActionOutcome.NoPassphraseInGame, (await noPass.ListAsync(ct)).Outcome);
    }

    [Fact]
    public async Task A_refused_trigger_after_a_good_list_is_unauthenticated()
    {
        await using var server = await Game();
        using var actions = Client(server);
        var ct = TestContext.Current.CancellationToken;
        await actions.ListAsync(ct);

        server.Regenerate("a-new-passphrase");
        var result = await actions.TriggerAsync("v_lights", ct: ct);

        Assert.Equal(ScActionOutcome.Unauthenticated, result.Outcome);
        Assert.Empty(server.Triggers);
    }

    [Fact]
    public async Task No_game_is_unreachable_not_an_exception()
    {
        int port;
        await using (var server = await Game()) port = server.Port; // stopped: nothing listens there now
        using var actions = new ScGameActions("127.0.0.1", port);

        var list = await actions.ListAsync(TestContext.Current.CancellationToken);

        Assert.Equal(ScActionOutcome.Unreachable, list.Outcome);
        Assert.NotNull(list.Message);
    }

    [Fact]
    public void Labels_and_mirrored_state()
    {
        Assert.Equal("Lights", ScActionNames.Display("v_lights"));
        Assert.Equal("Ifcs toggle esp", ScActionNames.Display("v_ifcs_toggle_esp"));

        var vehicle = new ScVehicle("Cutlass", "DRAK_Cutlass_Black", "Drake", "Spaceship", 1, 1, 0, 1, 1, null, false,
            "Deployed", null, null, true, LightsOn: true)
        {
            GearState = ScDeployment.Deployed,
            DoorState = new ScDoors(ScDoorOpenState.Closed, ScDoorLockState.Locked),
            QuantumTravel = new ScQuantumTravel(ScQuantumState.Aligning, 0.5f, 0.2f, null, null, null),
        };
        var snap = ScTelemetrySnapshot.Empty with { Vehicle = vehicle };

        Assert.Equal(new ScActionState("On", true), ScActionMirror.For("v_lights", snap));
        Assert.Equal(new ScActionState("Deployed", true), ScActionMirror.For("v_toggle_landing_system", snap));
        Assert.Equal(new ScActionState("Closed", false), ScActionMirror.For("v_toggle_all_doors", snap));
        Assert.Equal(new ScActionState("Locked", true), ScActionMirror.For("v_toggle_all_doorlocks", snap));
        Assert.Equal("Aligning", ScActionMirror.For("v_toggle_quantum_mode", snap)?.Text);
        Assert.Null(ScActionMirror.For("v_ifcs_toggle_esp", snap));
        Assert.Null(ScActionMirror.For("v_lights", ScTelemetrySnapshot.Empty));
    }
}
