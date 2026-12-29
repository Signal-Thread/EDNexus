using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using EDNexus.Core.Colonisation;
using SignalThread.Elite.Journal;
using EDNexus.Core.Settings;
using EDNexus.Core.State;
using SignalThread.Elite.RavenColonial;
using Xunit;

namespace EDNexus.Tests.Colonisation;

/// <summary>
/// The opt-in sharing of the commander's own fleet carrier cargo. Everything runs against a fake
/// tracker or a fake HTTP handler: nothing here may ever reach Raven Colonial.
/// </summary>
public class RavenCarrierCargoSyncTests
{
    private const long Mine = 3711552256;
    private const long Other = 3700009999;

    private sealed record Patched(long MarketId, string ApiKey, IReadOnlyDictionary<string, int> Deltas);

    /// <summary>An honest tracker: it holds cargo, applies what it is sent, and says what it now holds.</summary>
    private sealed class FakeCarrier : ISharedCarrierCargo
    {
        public SharedCarrierLookup Lookup { get; set; } = new(true, new Dictionary<string, int> { ["steel"] = 1000 });
        public Dictionary<string, int> Server { get; } = new() { ["steel"] = 1000 };
        public string? PatchError { get; set; }
        public bool KeyRejected { get; set; }
        public Exception? ThrowOnPatch { get; set; }
        public Action? OnFind { get; set; }
        public Func<CancellationToken, Task>? FindGate { get; set; }
        public Func<CancellationToken, Task>? PatchGate { get; set; }
        public int FindCalls;
        public List<string> FoundFor { get; } = new();
        public List<Patched> Patches { get; } = new();

        /// <summary>Another tool reporting the same movement: applied to the server on top of ours.</summary>
        public bool SecondReporter { get; set; }

        public async Task<SharedCarrierLookup> FindAsync(string commander, long marketId, CancellationToken ct = default)
        {
            Interlocked.Increment(ref FindCalls);
            lock (FoundFor) FoundFor.Add(commander);
            OnFind?.Invoke();
            if (FindGate is { } gate) await gate(ct);
            return Lookup;
        }

        public async Task<SharedCarrierWrite> PatchAsync(long marketId, string apiKey, IReadOnlyDictionary<string, int> deltas, CancellationToken ct = default)
        {
            if (ThrowOnPatch is not null) throw ThrowOnPatch;
            lock (Patches) Patches.Add(new Patched(marketId, apiKey, new Dictionary<string, int>(deltas)));
            if (PatchGate is { } gate) await gate(ct);
            if (KeyRejected) return new SharedCarrierWrite(new Dictionary<string, int>(), "HTTP 401", KeyRejected: true);
            if (PatchError is not null) return new SharedCarrierWrite(new Dictionary<string, int>(), PatchError);

            foreach (var (name, units) in deltas)
                Server[name] = Math.Max(0, Server.GetValueOrDefault(name) + units * (SecondReporter ? 2 : 1));
            return new SharedCarrierWrite(Server.Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key, kv => kv.Value));
        }
    }

    private sealed class MovableClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public void Advance(TimeSpan by) => _now += by;
        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class Rig : IDisposable
    {
        public JournalEventBus Bus { get; } = new();
        public CommanderState State { get; } = new() { Name = "Jane Doe", CarrierId = Mine, MarketId = Mine };
        public FakeCarrier Carrier { get; } = new();
        public ColonisationSettings Settings { get; } = new() { ShareCarrierCargo = true, RavenApiKey = "key-a" };
        public bool Enabled { get => Settings.ShareCarrierCargo; set => Settings.ShareCarrierCargo = value; }
        public bool Suppressed { get; set; }
        public List<CarrierShareFault> Faults { get; } = new();
        public MovableClock Clock { get; } = new(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero));
        public RavenCarrierCargoSync Sync { get; }
        public List<Exception> HandlerErrors { get; } = new();

        public Rig()
        {
            // The sync, not the callback, retires the precise failing sharing choice.
            Sync = new RavenCarrierCargoSync(Bus, State, Carrier, Settings,
                fault => Faults.Add(fault), () => Suppressed, Clock);
            Bus.HandlerError += (_, ex) => HandlerErrors.Add(ex);
        }

        public async Task PublishAsync(string json, bool historical = false)
        {
            Assert.True(JournalEntry.TryParse(json, historical, out var entry), "sample JSON failed to parse");
            Bus.Publish(entry);
            await Sync.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }

        /// <summary>Hands an event over without waiting for it to be sent.</summary>
        public void Publish(string json)
        {
            Assert.True(JournalEntry.TryParse(json, false, out var entry), "sample JSON failed to parse");
            Bus.Publish(entry);
        }

        public Task IdleAsync() => Sync.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(10));

        public void Dispose() => Sync.Dispose();
    }

    /// <summary>Holds the first call until released (or cancelled); later ones pass.</summary>
    private sealed class Gate
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _open = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken Token { get; private set; }
        public Task Reached => _reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
        public void Open() => _open.TrySetResult();

        public Task WaitAsync(CancellationToken ct)
        {
            if (!_reached.Task.IsCompleted) Token = ct;
            _reached.TrySetResult();
            return _open.Task.WaitAsync(ct);
        }

        /// <summary>As above, but like a server that answers all the same: cancelling does not end the wait.</summary>
        public Task IgnoreCancelAsync(CancellationToken ct)
        {
            _ = WaitAsync(ct);
            return _open.Task;
        }
    }

    private static string Transfer(string type = "steel", int count = 100, string direction = "tocarrier", string timestamp = "2026-11-02T04:05:52Z") => $$"""
    { "timestamp":"{{timestamp}}", "event":"CargoTransfer", "Transfers":[ { "Type":"{{type}}", "Count":{{count}}, "Direction":"{{direction}}" } ] }
    """;

    private static string Sell(long marketId = Mine, string type = "steel", int count = 100, string timestamp = "2026-11-02T04:10:00Z") => $$"""
    { "timestamp":"{{timestamp}}", "event":"MarketSell", "MarketID":{{marketId}}, "Type":"{{type}}", "Count":{{count}}, "SellPrice":1, "TotalSale":1, "AvgPricePaid":1 }
    """;

    private static string Buy(long marketId = Mine, string type = "steel", int count = 100, string timestamp = "2026-11-02T04:11:00Z") => $$"""
    { "timestamp":"{{timestamp}}", "event":"MarketBuy", "MarketID":{{marketId}}, "Type":"{{type}}", "Count":{{count}}, "BuyPrice":1, "TotalCost":1 }
    """;

    // --- When it sends ---

    [Fact]
    public async Task A_live_transfer_to_my_carrier_is_sent_once_as_a_signed_delta()
    {
        using var rig = new Rig();

        await rig.PublishAsync(Transfer("steel", 841, "tocarrier"));

        var patch = Assert.Single(rig.Carrier.Patches);
        Assert.Equal(Mine, patch.MarketId);
        Assert.Equal(841, patch.Deltas["steel"]);
        Assert.Empty(rig.HandlerErrors);
        Assert.Empty(rig.Faults);
    }

    [Fact]
    public async Task Taking_cargo_off_the_carrier_is_a_negative_delta()
    {
        using var rig = new Rig();

        await rig.PublishAsync(Transfer("steel", 276, "toship"));

        Assert.Equal(-276, Assert.Single(rig.Carrier.Patches).Deltas["steel"]);
    }

    [Fact]
    public async Task Trades_at_my_carriers_market_are_sent_in_the_right_direction()
    {
        using var rig = new Rig();

        await rig.PublishAsync(Sell(count: 1276, type: "superconductors"));
        await rig.PublishAsync(Buy(count: 300, type: "steel"));

        Assert.Equal(1276, rig.Carrier.Patches[0].Deltas["superconductors"]);
        Assert.Equal(-300, rig.Carrier.Patches[1].Deltas["steel"]);
    }

    [Fact]
    public async Task Commodities_are_sent_in_ravens_spelling()
    {
        using var rig = new Rig();

        await rig.PublishAsync(Sell(type: "$CMMComposite_name;", count: 5));

        Assert.Equal(5, Assert.Single(rig.Carrier.Patches).Deltas["cmmcomposite"]);
    }

    [Fact]
    public async Task One_event_with_several_commodities_is_one_patch_and_repeats_add_up()
    {
        using var rig = new Rig();

        await rig.PublishAsync("""
        { "timestamp":"2026-11-02T04:05:52Z", "event":"CargoTransfer", "Transfers":[
            { "Type":"steel", "Count":100, "Direction":"tocarrier" },
            { "Type":"steel", "Count":40, "Direction":"toship" },
            { "Type":"titanium", "Count":7, "Direction":"tocarrier" } ] }
        """);

        var patch = Assert.Single(rig.Carrier.Patches);
        Assert.Equal(60, patch.Deltas["steel"]);
        Assert.Equal(7, patch.Deltas["titanium"]);
    }

    [Fact]
    public async Task Movements_that_cancel_out_send_nothing()
    {
        using var rig = new Rig();

        await rig.PublishAsync("""
        { "timestamp":"2026-11-02T04:05:52Z", "event":"CargoTransfer", "Transfers":[
            { "Type":"steel", "Count":50, "Direction":"tocarrier" },
            { "Type":"steel", "Count":50, "Direction":"toship" } ] }
        """);

        Assert.Empty(rig.Carrier.Patches);
    }

    // --- Own carrier only ---

    [Fact]
    public async Task A_transfer_at_a_carrier_that_is_not_mine_sends_nothing()
    {
        using var rig = new Rig();
        rig.State.MarketId = Other;      // docked at a squadron carrier

        await rig.PublishAsync(Transfer());

        Assert.Empty(rig.Carrier.Patches);
        Assert.Equal(0, rig.Carrier.FindCalls);
    }

    [Fact]
    public async Task A_trade_at_any_other_market_sends_nothing()
    {
        using var rig = new Rig();

        await rig.PublishAsync(Sell(marketId: 128666762));

        Assert.Empty(rig.Carrier.Patches);
    }

    [Fact]
    public async Task Nothing_is_sent_until_the_own_carrier_is_known()
    {
        using var rig = new Rig();
        rig.State.CarrierId = null;

        await rig.PublishAsync(Transfer());
        await rig.PublishAsync(Sell());

        Assert.Empty(rig.Carrier.Patches);
    }

    [Fact]
    public async Task A_transfer_with_no_known_dock_sends_nothing()
    {
        using var rig = new Rig();
        rig.State.MarketId = null;

        await rig.PublishAsync(Transfer());

        Assert.Empty(rig.Carrier.Patches);
    }

    // --- Registered carriers only ---

    [Fact]
    public async Task The_registry_is_asked_about_the_current_commander()
    {
        using var rig = new Rig();

        await rig.PublishAsync(Transfer());

        Assert.Equal("Jane Doe", Assert.Single(rig.Carrier.FoundFor));
    }

    [Fact]
    public async Task Nothing_is_sent_without_a_commander_name()
    {
        using var rig = new Rig();
        rig.State.Name = null;

        await rig.PublishAsync(Transfer());

        Assert.Empty(rig.Carrier.Patches);
        Assert.Equal(0, rig.Carrier.FindCalls);
    }

    [Fact]
    public async Task A_carrier_not_registered_to_this_commander_is_skipped_quietly()
    {
        using var rig = new Rig();
        rig.Carrier.Lookup = new SharedCarrierLookup(false, new Dictionary<string, int>());

        await rig.PublishAsync(Transfer());

        Assert.Empty(rig.Carrier.Patches);
        Assert.Empty(rig.Faults);
    }

    [Fact]
    public async Task Switching_commander_asks_the_registry_again_for_the_new_one()
    {
        using var rig = new Rig();
        await rig.PublishAsync(Transfer(timestamp: "2026-11-02T04:05:52Z"));

        rig.State.Name = "Bob";
        await rig.PublishAsync(Transfer(timestamp: "2026-11-02T04:06:52Z"));

        Assert.Equal(new[] { "Jane Doe", "Bob" }, rig.Carrier.FoundFor);
    }

    // --- Gates ---

    [Fact]
    public async Task Nothing_is_sent_while_sharing_is_off()
    {
        using var rig = new Rig { Enabled = false };

        await rig.PublishAsync(Transfer());

        Assert.Empty(rig.Carrier.Patches);
        Assert.Equal(0, rig.Carrier.FindCalls);
    }

    [Fact]
    public async Task Replayed_history_is_never_sent()
    {
        using var rig = new Rig();

        await rig.PublishAsync(Transfer(), historical: true);

        Assert.Empty(rig.Carrier.Patches);
    }

    [Fact]
    public async Task Developer_mode_events_never_leave_the_machine()
    {
        using var rig = new Rig { Suppressed = true };

        await rig.PublishAsync(Transfer());

        Assert.Empty(rig.Carrier.Patches);
    }

    [Fact]
    public async Task A_toggle_switched_off_while_a_movement_waits_is_honoured()
    {
        using var rig = new Rig();
        // The commander turns sharing off after the movement was accepted but before it is sent.
        rig.Carrier.OnFind = () => rig.Enabled = false;

        await rig.PublishAsync(Transfer());

        Assert.Empty(rig.Carrier.Patches);
        Assert.Empty(rig.Faults);
    }

    [Fact]
    public async Task The_same_journal_line_twice_is_sent_once()
    {
        using var rig = new Rig();

        await rig.PublishAsync(Transfer());
        await rig.PublishAsync(Transfer());

        Assert.Single(rig.Carrier.Patches);
    }

    [Fact]
    public async Task Two_genuinely_separate_movements_are_both_sent()
    {
        using var rig = new Rig();

        await rig.PublishAsync(Transfer(timestamp: "2026-11-02T04:05:52Z"));
        await rig.PublishAsync(Transfer(timestamp: "2026-11-02T04:06:52Z"));

        Assert.Equal(2, rig.Carrier.Patches.Count);
    }

    // --- Unknown carriers just skip ---

    [Fact]
    public async Task A_carrier_raven_does_not_know_is_skipped_quietly_and_remembered()
    {
        using var rig = new Rig();
        rig.Carrier.Lookup = new SharedCarrierLookup(false, new Dictionary<string, int>());

        await rig.PublishAsync(Transfer(timestamp: "2026-11-02T04:05:52Z"));
        await rig.PublishAsync(Transfer(timestamp: "2026-11-02T04:06:52Z"));

        Assert.Empty(rig.Carrier.Patches);
        Assert.Empty(rig.Faults);                       // not an error: it simply is not registered to this commander there
        Assert.Equal(1, rig.Carrier.FindCalls);         // asked once, then trusted for a while
    }

    [Fact]
    public async Task An_unknown_carrier_is_asked_about_again_after_a_short_while()
    {
        using var rig = new Rig();
        rig.Carrier.Lookup = new SharedCarrierLookup(false, new Dictionary<string, int>());
        await rig.PublishAsync(Transfer(timestamp: "2026-11-02T04:05:52Z"));

        // The commander links the carrier on Raven Colonial.
        rig.Carrier.Lookup = new SharedCarrierLookup(true, new Dictionary<string, int> { ["steel"] = 1000 });
        rig.Clock.Advance(RavenCarrierCargoSync.UnknownTtl + TimeSpan.FromSeconds(1));
        await rig.PublishAsync(Transfer(timestamp: "2026-11-02T04:06:52Z"));

        Assert.Single(rig.Carrier.Patches);
        Assert.Equal(2, rig.Carrier.FindCalls);
    }

    [Fact]
    public async Task A_failed_lookup_sends_nothing_and_is_not_remembered()
    {
        using var rig = new Rig();
        rig.Carrier.Lookup = new SharedCarrierLookup(false, new Dictionary<string, int>(), "HTTP 503");
        await rig.PublishAsync(Transfer(timestamp: "2026-11-02T04:05:52Z"));

        rig.Carrier.Lookup = new SharedCarrierLookup(true, new Dictionary<string, int> { ["steel"] = 1000 });
        await rig.PublishAsync(Transfer(timestamp: "2026-11-02T04:06:52Z"));

        Assert.Single(rig.Carrier.Patches);              // the second movement; the first was not queued for later
        Assert.Empty(rig.Faults);
    }

    // --- Failures ---

    [Fact]
    public async Task A_failed_write_is_not_retried_and_does_not_raise_a_fault()
    {
        using var rig = new Rig();
        rig.Carrier.PatchError = "HTTP 500";

        await rig.PublishAsync(Transfer());

        Assert.Single(rig.Carrier.Patches);             // a re-send could double count what Raven did receive
        Assert.Empty(rig.Faults);
        Assert.True(rig.Enabled);
    }

    [Fact]
    public async Task A_thrown_exception_does_not_stop_later_movements()
    {
        using var rig = new Rig();
        rig.Carrier.ThrowOnPatch = new InvalidOperationException("boom");
        await rig.PublishAsync(Transfer(timestamp: "2026-11-02T04:05:52Z"));

        rig.Carrier.ThrowOnPatch = null;
        await rig.PublishAsync(Transfer(timestamp: "2026-11-02T04:06:52Z"));

        Assert.Single(rig.Carrier.Patches);
        Assert.Empty(rig.HandlerErrors);
    }

    [Fact]
    public async Task A_rejected_key_raises_a_fault_once_and_stops_sending()
    {
        using var rig = new Rig();
        rig.Carrier.KeyRejected = true;

        await rig.PublishAsync(Transfer(timestamp: "2026-11-02T04:05:52Z"));
        await rig.PublishAsync(Transfer(timestamp: "2026-11-02T04:06:52Z"));

        var fault = Assert.Single(rig.Faults);
        Assert.Equal(CarrierShareFaultKind.KeyRejected, fault.Kind);
        Assert.Contains("API key", fault.Message);
        Assert.False(rig.Enabled);                      // switched off before the fault callback
        Assert.Single(rig.Carrier.Patches);             // and nothing was tried after it
    }

    // --- Drift: a second reporter ---

    [Fact]
    public async Task A_second_reporter_doubling_every_movement_switches_sharing_off_with_a_fault()
    {
        using var rig = new Rig();
        rig.Carrier.SecondReporter = true;

        await rig.PublishAsync(Transfer("steel", 100, timestamp: "2026-11-02T04:05:52Z"));

        var fault = Assert.Single(rig.Faults);
        Assert.Equal(CarrierShareFaultKind.Drift, fault.Kind);
        Assert.Contains("another tool", fault.Message);
        Assert.False(rig.Enabled);
    }

    [Fact]
    public async Task Nothing_further_is_sent_after_drift()
    {
        using var rig = new Rig();
        rig.Carrier.SecondReporter = true;
        await rig.PublishAsync(Transfer(timestamp: "2026-11-02T04:05:52Z"));

        await rig.PublishAsync(Transfer(timestamp: "2026-11-02T04:06:52Z"));
        await rig.PublishAsync(Transfer(timestamp: "2026-11-02T04:07:52Z"));

        Assert.Single(rig.Carrier.Patches);
        Assert.Single(rig.Faults);
    }

    [Fact]
    public async Task An_honest_tracker_over_many_movements_never_raises_drift()
    {
        using var rig = new Rig();

        for (var i = 0; i < 12; i++)
            await rig.PublishAsync(i % 3 == 0
                ? Buy(count: 10 + i, timestamp: $"2026-11-02T05:{i:00}:00Z")
                : Sell(count: 25 + i, timestamp: $"2026-11-02T05:{i:00}:30Z"));

        Assert.Equal(12, rig.Carrier.Patches.Count);
        Assert.Empty(rig.Faults);
        Assert.True(rig.Enabled);
    }

    [Fact]
    public async Task Switching_it_back_on_after_a_fault_starts_from_a_fresh_baseline()
    {
        using var rig = new Rig();
        rig.Carrier.SecondReporter = true;
        await rig.PublishAsync(Transfer(timestamp: "2026-11-02T04:05:52Z"));
        Assert.Single(rig.Faults);

        // The commander removes the other reporter and re-enables sharing.
        rig.Carrier.SecondReporter = false;
        rig.Enabled = true;
        rig.Carrier.Lookup = new SharedCarrierLookup(true, new Dictionary<string, int>(rig.Carrier.Server));
        rig.Clock.Advance(RavenCarrierCargoSync.KnownTtl + TimeSpan.FromSeconds(1));
        await rig.PublishAsync(Transfer("steel", 50, timestamp: "2026-11-02T04:09:52Z"));

        Assert.Equal(2, rig.Carrier.Patches.Count);
        Assert.Single(rig.Faults);                      // no new fault
        Assert.True(rig.Enabled);
    }

    [Fact]
    public async Task A_different_carrier_starts_from_its_own_baseline_not_the_previous_ones()
    {
        using var rig = new Rig();
        await rig.PublishAsync(Transfer("steel", 100, timestamp: "2026-11-02T04:05:52Z"));   // baseline 1000 -> 1100

        // The commander's carrier changes (a new one registered, or another account loaded). Its steel is
        // 1150, which with +50 is 1200: exactly what the old carrier's books would call a duplicate.
        rig.State.CarrierId = Other;
        rig.State.MarketId = Other;
        rig.Carrier.Server["steel"] = 1150;
        rig.Carrier.Lookup = new SharedCarrierLookup(true, new Dictionary<string, int> { ["steel"] = 1150 });
        await rig.PublishAsync(Transfer("steel", 50, timestamp: "2026-11-02T04:06:52Z"));

        Assert.Equal(2, rig.Carrier.Patches.Count);
        Assert.Empty(rig.Faults);
        Assert.True(rig.Enabled);
    }

    [Fact]
    public async Task A_different_commander_starts_from_a_fresh_baseline_too()
    {
        using var rig = new Rig();
        await rig.PublishAsync(Transfer("steel", 100, timestamp: "2026-11-02T04:05:52Z"));

        rig.State.Name = "Bob";
        rig.Carrier.Server["steel"] = 1150;
        rig.Carrier.Lookup = new SharedCarrierLookup(true, new Dictionary<string, int> { ["steel"] = 1150 });
        await rig.PublishAsync(Transfer("steel", 50, timestamp: "2026-11-02T04:06:52Z"));

        Assert.Empty(rig.Faults);
    }

    // --- Lifetime ---

    [Fact]
    public async Task A_disposed_sync_sends_nothing_and_does_not_throw()
    {
        var rig = new Rig();
        rig.Dispose();

        await rig.PublishAsync(Transfer());

        Assert.Empty(rig.Carrier.Patches);
        Assert.Empty(rig.HandlerErrors);
    }

    // --- What a movement was captured under (#494) ---

    public static TheoryData<string> Interruptions => ["key", "key and back", "off", "off and on", "commander", "commander and back"];

    private static void Interrupt(Rig rig, string how)
    {
        var s = rig.Settings;
        switch (how)
        {
            case "key": s.RavenApiKey = "key-b"; break;
            case "key and back": s.RavenApiKey = "key-b"; s.RavenApiKey = "key-a"; break;
            case "off": s.ShareCarrierCargo = false; break;
            case "off and on": s.ShareCarrierCargo = false; s.ShareCarrierCargo = true; break;
            case "commander": rig.State.Epoch = rig.State.Epoch with { Number = 1 }; break;
            case "commander and back": rig.State.Epoch = rig.State.Epoch with { Number = 2 }; break;
            default: throw new ArgumentOutOfRangeException(nameof(how));
        }
    }

    [Theory]
    [MemberData(nameof(Interruptions))]
    public async Task Movements_captured_before_a_change_are_dropped(string how)
    {
        using var rig = new Rig();
        var gate = new Gate();
        rig.Carrier.FindGate = gate.WaitAsync;
        rig.Publish(Transfer(count: 1));            // held in its lookup
        await gate.Reached;
        rig.Publish(Sell(count: 2));                // waiting behind it

        Interrupt(rig, how);
        gate.Open();
        await rig.IdleAsync();

        Assert.Empty(rig.Carrier.Patches);
        Assert.Empty(rig.Faults);

        // What happens from now on goes out, under what holds now.
        if (how == "off") return;
        await rig.PublishAsync(Buy(count: 3));
        var patch = Assert.Single(rig.Carrier.Patches);
        Assert.Equal((-3, how == "key" ? "key-b" : "key-a"), (patch.Deltas["steel"], patch.ApiKey));
    }

    [Theory]
    [InlineData("key")]
    [InlineData("off")]
    [InlineData("off and on")]
    public async Task Withdrawing_cancels_a_request_under_way_and_never_repeats_it(string how)
    {
        using var rig = new Rig();
        var gate = new Gate();
        rig.Carrier.PatchGate = gate.WaitAsync;
        rig.Publish(Transfer(count: 5));
        await gate.Reached;

        Interrupt(rig, how);

        Assert.True(gate.Token.IsCancellationRequested);
        await rig.IdleAsync();
        gate.Open();
        rig.Enabled = true;
        await rig.PublishAsync(Sell(count: 7));
        Assert.Equal([5, 7], rig.Carrier.Patches.Select(p => p.Deltas["steel"]));
        Assert.Empty(rig.Faults);
    }

    [Fact]
    public async Task A_commander_switch_does_not_cut_off_the_previous_commanders_own_request()
    {
        using var rig = new Rig();
        var gate = new Gate();
        rig.Carrier.PatchGate = gate.WaitAsync;
        rig.Publish(Transfer(count: 5));
        await gate.Reached;

        Interrupt(rig, "commander");

        Assert.False(gate.Token.IsCancellationRequested);
        gate.Open();
        await rig.IdleAsync();
        Assert.Equal("key-a", Assert.Single(rig.Carrier.Patches).ApiKey);
    }

    [Fact]
    public async Task A_previous_session_response_does_not_reuse_its_baseline_when_the_commander_returns()
    {
        using var rig = new Rig();
        await rig.PublishAsync(Transfer(count: 5));
        var gate = new Gate();
        rig.Carrier.PatchGate = gate.WaitAsync;
        rig.Publish(Sell(count: 400));
        await gate.Reached;
        Interrupt(rig, "commander and back");
        gate.Open();                                  // server counted it in the old session
        await rig.IdleAsync();
        rig.Carrier.PatchGate = null;
        rig.Carrier.Lookup = new(true, new Dictionary<string, int>(rig.Carrier.Server));

        await rig.PublishAsync(Buy(count: 3));

        Assert.Equal(2, rig.Carrier.FindCalls);
        Assert.Empty(rig.Faults);
        Assert.True(rig.Enabled);
    }

    [Fact]
    public async Task A_cancelled_change_that_arrived_after_all_is_not_taken_for_a_second_reporter()
    {
        using var rig = new Rig();
        await rig.PublishAsync(Transfer(count: 5));   // a baseline is known
        var gate = new Gate();
        rig.Carrier.PatchGate = gate.WaitAsync;
        rig.Publish(Sell(count: 400));
        await gate.Reached;
        Interrupt(rig, "off and on");
        await rig.IdleAsync();
        rig.Carrier.PatchGate = null;
        rig.Carrier.Server["steel"] += 400;           // the tracker had taken it
        rig.Carrier.Lookup = new(true, new Dictionary<string, int>(rig.Carrier.Server));

        await rig.PublishAsync(Buy(count: 3));

        Assert.Equal(2, rig.Carrier.FindCalls);       // asked again rather than trusting what it knew
        Assert.Empty(rig.Faults);
        Assert.True(rig.Enabled);
    }

    [Fact]
    public async Task A_refusal_of_the_old_key_does_not_switch_off_sharing_under_the_new_one()
    {
        using var rig = new Rig();
        var gate = new Gate();
        rig.Carrier.PatchGate = gate.IgnoreCancelAsync;
        rig.Carrier.KeyRejected = true;
        rig.Publish(Transfer());
        await gate.Reached;

        Interrupt(rig, "key");
        gate.Open();
        await rig.IdleAsync();

        Assert.Empty(rig.Faults);
        Assert.True(rig.Enabled);
    }

    [Theory]
    [InlineData("key")]
    [InlineData("key and back")]
    [InlineData("off and on")]
    public void Fault_cannot_disable_a_choice_changed_after_the_response_guard(string how)
    {
        using var rig = new Rig();
        // Model the exact interval between validating the response and taking the conditional
        // action. Even changing back to the same values is a different generation.
        var checkedRevision = rig.Settings.CarrierChoice.Revision;
        Interrupt(rig, how);

        Assert.False(rig.Settings.TryStopCarrierSharing(checkedRevision, out _));
        Assert.True(rig.Enabled);
        Assert.Equal(how == "key" ? "key-b" : "key-a", rig.Settings.RavenApiKey);
    }

    [Theory]
    [InlineData("key")]
    [InlineData("key and back")]
    [InlineData("off and on")]
    public async Task A_fault_waiting_for_the_UI_is_stale_after_a_new_choice(string how)
    {
        using var rig = new Rig();
        rig.Carrier.KeyRejected = true;
        await rig.PublishAsync(Transfer());

        var fault = Assert.Single(rig.Faults);
        Assert.False(rig.Enabled);
        Assert.True(fault.StillAppliesTo(rig.Settings));

        // The UI message is still queued when the commander changes settings.
        Interrupt(rig, how);
        rig.Enabled = true;
        Assert.False(fault.StillAppliesTo(rig.Settings));
        Assert.True(rig.Enabled);
        Assert.Equal(how == "key" ? "key-b" : "key-a", rig.Settings.RavenApiKey);

        rig.Carrier.KeyRejected = false;
        await rig.PublishAsync(Buy(timestamp: "2026-11-02T04:06:52Z"));
        Assert.Equal(2, rig.Carrier.Patches.Count);
        Assert.Single(rig.Faults);
    }

    // --- The adapter over the real client, against a fake handler ---

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url, string? Key)> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var key = request.Headers.TryGetValues("rcc-key", out var values) ? values.Single() : null;
            lock (Requests) Requests.Add((request.Method, request.RequestUri!.AbsoluteUri, key));
            return Task.FromResult(respond(request));
        }
    }

    private static (RavenColonialCarrierCargo adapter, FakeHandler handler) NewAdapter(
        Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new FakeHandler(respond);
        var client = new RavenColonialClient(
            new RavenColonialClientOptions { SoftwareName = "T", SoftwareVersion = "1", BaseUrl = "https://raven.test" },
            new HttpClient(handler));
        return (new RavenColonialCarrierCargo(client), handler);
    }

    private static HttpResponseMessage Reply(HttpStatusCode status, string body = "{}")
        => new(status) { Content = new StringContent(body) };

    [Fact]
    public async Task The_adapter_sends_the_key_it_is_given()
    {
        var (adapter, handler) = NewAdapter(_ => Reply(HttpStatusCode.OK, """{ "steel": 5 }"""));
        var deltas = new Dictionary<string, int> { ["steel"] = 5 };

        await adapter.PatchAsync(Mine, "first-key", deltas, TestContext.Current.CancellationToken);
        await adapter.PatchAsync(Mine, "second-key", deltas, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { "first-key", "second-key" }, handler.Requests.Select(r => r.Key));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task The_adapter_maps_a_refused_key_to_KeyRejected(HttpStatusCode status)
    {
        var (adapter, _) = NewAdapter(_ => Reply(status));

        var write = await adapter.PatchAsync(Mine, "k", new Dictionary<string, int> { ["steel"] = 5 }, TestContext.Current.CancellationToken);

        Assert.True(write.KeyRejected);
    }

    [Fact]
    public async Task The_adapter_treats_a_server_error_as_a_plain_failure_not_a_rejected_key()
    {
        var (adapter, _) = NewAdapter(_ => Reply(HttpStatusCode.InternalServerError));

        var write = await adapter.PatchAsync(Mine, "k", new Dictionary<string, int> { ["steel"] = 5 }, TestContext.Current.CancellationToken);

        Assert.False(write.KeyRejected);
        Assert.NotNull(write.Error);
    }

    [Fact]
    public async Task The_adapter_with_no_key_does_not_call_out()
    {
        var (adapter, handler) = NewAdapter(_ => Reply(HttpStatusCode.OK));

        var write = await adapter.PatchAsync(Mine, "  ", new Dictionary<string, int> { ["steel"] = 5 }, TestContext.Current.CancellationToken);

        Assert.NotNull(write.Error);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task The_adapter_reports_a_carrier_missing_from_the_commanders_list_as_not_registered()
    {
        var (adapter, _) = NewAdapter(_ => Reply(HttpStatusCode.OK, """[ { "marketId": 3700009999, "name": "SQD-1AA", "cargo": {} } ]"""));

        var lookup = await adapter.FindAsync("Jane Doe", Mine, TestContext.Current.CancellationToken);

        Assert.False(lookup.Known);
        Assert.Null(lookup.Error);
    }

    [Fact]
    public async Task The_adapter_reports_an_unknown_commander_as_not_registered()
    {
        var (adapter, _) = NewAdapter(_ => Reply(HttpStatusCode.OK, "[]"));

        var lookup = await adapter.FindAsync("Nobody", Mine, TestContext.Current.CancellationToken);

        Assert.False(lookup.Known);
        Assert.Null(lookup.Error);
    }

    [Fact]
    public async Task The_adapter_hands_back_a_registered_carriers_cargo_as_the_baseline()
    {
        var (adapter, handler) = NewAdapter(_ => Reply(HttpStatusCode.OK, """
            [ { "marketId": 3700009999, "name": "SQD-1AA", "cargo": { "Gold": 7 } },
              { "marketId": 3711552256, "name": "X8J-LVZ", "cargo": { "Steel": 1276 } } ]
            """));

        var lookup = await adapter.FindAsync("Jane Doe", Mine, TestContext.Current.CancellationToken);

        Assert.True(lookup.Known);
        Assert.Equal(1276, lookup.Cargo["steel"]);
        Assert.DoesNotContain("gold", lookup.Cargo.Keys);                     // only this carrier's cargo
        Assert.Contains("/api/cmdr/Jane%20Doe/fc/all", Assert.Single(handler.Requests).Url);
    }

    [Fact]
    public async Task The_adapter_reports_a_failed_registry_lookup_as_an_error_not_as_unregistered()
    {
        var (adapter, _) = NewAdapter(_ => Reply(HttpStatusCode.InternalServerError, ""));

        var lookup = await adapter.FindAsync("Jane Doe", Mine, TestContext.Current.CancellationToken);

        Assert.False(lookup.Known);
        Assert.NotNull(lookup.Error);
    }
}
