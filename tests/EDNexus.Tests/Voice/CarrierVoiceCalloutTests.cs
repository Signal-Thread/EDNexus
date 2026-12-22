using System.Collections.Generic;
using System.Linq;
using EDNexus.Core.Carrier;
using EDNexus.Core.Colonisation;
using EDNexus.Core.Exobio;
using SignalThread.Elite.Journal;
using EDNexus.Core.State;
using EDNexus.Core.Voice;
using Xunit;

namespace EDNexus.Tests.Voice;

public class CarrierVoiceCalloutTests
{
    private const long Own = 3700005632;
    private static readonly DateTimeOffset Departure = new(2026, 12, 6, 1, 6, 10, TimeSpan.Zero);

    private static (JournalEventBus Bus, VoiceCalloutTracker Voice, List<VoiceCallout> Raised) New(double lowWeeks = 4)
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        var finance = new CarrierFinanceTracker(bus, state);
        var voice = new VoiceCalloutTracker(bus, state, new ExobiologyTracker(bus, state), new ColonisationTracker(bus, state));
        voice.AttachCarrierFinance(finance, () => lowWeeks);
        var raised = new List<VoiceCallout>();
        voice.CalloutRaised += raised.Add;
        return (bus, voice, raised);
    }

    private static void Publish(JournalEventBus bus, string json, bool historical = false)
    {
        Assert.True(JournalEntry.TryParse(json, historical, out var e), "sample JSON failed to parse");
        bus.Publish(e);
    }

    private static void Book(JournalEventBus bus)
        => Publish(bus, $$"""{ "timestamp":"2026-12-06T00:50:37Z", "event":"CarrierJumpRequest", "CarrierType":"FleetCarrier", "CarrierID":{{Own}}, "SystemName":"Ga Gu", "DepartureTime":"2026-12-06T01:06:10Z" }""");

    // Services that cost 5M core + 1.5M refuel = 6.5M a week.
    private static string Stats(long balance) => $$"""
        { "timestamp":"2026-12-06T00:00:00Z", "event":"CarrierStats", "CarrierID":{{Own}}, "CarrierType":"FleetCarrier", "Callsign":"K7Q-B3L", "Name":"NOMAD",
          "Finance":{ "CarrierBalance":{{balance}}, "ReserveBalance":0, "AvailableBalance":{{balance}}, "ReservePercent":0 },
          "Crew":[ { "CrewRole":"Captain", "Activated":true, "Enabled":true }, { "CrewRole":"Refuel", "Activated":true, "Enabled":true } ] }
        """;

    [Fact]
    public void The_jump_locking_in_is_called_out_once()
    {
        var (bus, voice, raised) = New();
        Book(bus);

        voice.Tick(Departure.AddMinutes(-4));                       // not yet
        Assert.Empty(raised);

        voice.Tick(Departure.AddSeconds(-199));                     // inside the 3:20 lockdown
        voice.Tick(Departure.AddSeconds(-100));                     // still the same jump: no repeat

        var callout = Assert.Single(raised);
        Assert.Equal(VoiceCalloutKind.CarrierJumpLocked, callout.Kind);
        Assert.Contains("Ga Gu", callout.Text);
    }

    [Fact]
    public void The_cooldown_ending_is_called_out_once_after_the_jump()
    {
        var (bus, voice, raised) = New();
        Book(bus);
        Publish(bus, $$"""{ "timestamp":"2026-12-06T01:06:10Z", "event":"CarrierLocation", "CarrierType":"FleetCarrier", "CarrierID":{{Own}}, "StarSystem":"Ga Gu" }""");

        voice.Tick(Departure.AddMinutes(4));
        Assert.Empty(raised);

        voice.Tick(Departure.AddMinutes(5).AddSeconds(1));
        voice.Tick(Departure.AddMinutes(5).AddSeconds(30));

        Assert.Equal(VoiceCalloutKind.CarrierCooldownOver, Assert.Single(raised).Kind);
    }

    [Fact]
    public void A_cooldown_that_ended_long_ago_stays_quiet()
    {
        var (bus, voice, raised) = New();
        Book(bus);
        Publish(bus, $$"""{ "timestamp":"2026-12-06T01:06:10Z", "event":"CarrierLocation", "CarrierType":"FleetCarrier", "CarrierID":{{Own}}, "StarSystem":"Ga Gu" }""");

        voice.Tick(Departure.AddHours(2));

        Assert.Empty(raised);
    }

    [Fact]
    public void Low_balance_is_called_out_when_it_drops_below_the_threshold()
    {
        var (bus, _, raised) = New(lowWeeks: 4);
        Publish(bus, Stats(65_000_000));                           // 10 weeks
        Assert.Empty(raised);

        Publish(bus, $$"""{ "timestamp":"2026-12-06T01:00:00Z", "event":"CarrierBankTransfer", "CarrierID":{{Own}}, "Withdraw":45000000, "CarrierBalance":20000000 }""");
        Publish(bus, $$"""{ "timestamp":"2026-12-06T01:01:00Z", "event":"CarrierBankTransfer", "CarrierID":{{Own}}, "Withdraw":1000000, "CarrierBalance":19000000 }""");

        var callout = Assert.Single(raised);
        Assert.Equal(VoiceCalloutKind.CarrierLowBalance, callout.Kind);
    }

    [Fact]
    public void A_replayed_low_balance_is_not_called_out()
    {
        var (bus, _, raised) = New(lowWeeks: 4);
        Publish(bus, Stats(6_500_000), historical: true);

        Assert.Empty(raised);
    }
}
