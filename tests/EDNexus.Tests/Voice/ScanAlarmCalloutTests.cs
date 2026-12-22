using System.Collections.Generic;
using EDNexus.Core.Colonisation;
using EDNexus.Core.Exobio;
using SignalThread.Elite.Journal;
using EDNexus.Core.State;
using EDNexus.Core.Voice;
using Xunit;

namespace EDNexus.Tests.Voice;

/// <summary>The alarm for being scanned while stolen cargo is aboard.</summary>
public class ScanAlarmCalloutTests
{
    private static (JournalEventBus Bus, List<VoiceCallout> Raised) NewTracker()
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        _ = new StateTracker(bus, state);
        var voice = new VoiceCalloutTracker(bus, state, new ExobiologyTracker(bus, state), new ColonisationTracker(bus, state));
        var raised = new List<VoiceCallout>();
        voice.CalloutRaised += raised.Add;
        return (bus, raised);
    }

    private static void Publish(JournalEventBus bus, string json, bool historical = false)
    {
        Assert.True(JournalEntry.TryParse(json, historical, out var entry), "sample JSON failed to parse");
        bus.Publish(entry);
    }

    private static string Hold(int gold, int stolenGold, string vessel = "Ship") => $$"""
        { "timestamp":"2026-12-10T02:00:00Z", "event":"Cargo", "Vessel":"{{vessel}}", "Count":{{gold}},
          "Inventory":[ { "Name":"gold", "Name_Localised":"Gold", "Count":{{gold}}, "Stolen":{{stolenGold}} },
                        { "Name":"tea", "Count":4, "Stolen":0 } ] }
        """;

    private static string Scanned(string type = "Cargo") =>
        $$"""{ "timestamp":"2026-12-10T02:01:00Z", "event":"Scanned", "ScanType":"{{type}}" }""";

    [Fact]
    public void A_cargo_scan_with_stolen_goods_aboard_raises_the_alarm()
    {
        var (bus, raised) = NewTracker();

        Publish(bus, Hold(gold: 12, stolenGold: 7));
        Publish(bus, Scanned());

        var callout = Assert.Single(raised);
        Assert.Equal(VoiceCalloutKind.ScannedWithStolenCargo, callout.Kind);
        Assert.Contains("7", callout.Text);
    }

    [Theory]
    [InlineData("Crime")]
    [InlineData("Unknown")]   // the 4.5 journal writes this type
    public void Other_authority_scans_also_raise_it(string type)
    {
        var (bus, raised) = NewTracker();
        Publish(bus, Hold(gold: 5, stolenGold: 5));
        Publish(bus, Scanned(type));
        Assert.Single(raised);
    }

    [Fact]
    public void A_scan_with_a_clean_hold_stays_quiet()
    {
        var (bus, raised) = NewTracker();
        Publish(bus, Hold(gold: 12, stolenGold: 0));
        Publish(bus, Scanned());
        Assert.Empty(raised);
    }

    [Fact]
    public void Once_the_stolen_goods_are_gone_a_scan_stays_quiet()
    {
        var (bus, raised) = NewTracker();
        Publish(bus, Hold(gold: 12, stolenGold: 7));
        Publish(bus, Hold(gold: 5, stolenGold: 0));
        Publish(bus, Scanned());
        Assert.Empty(raised);
    }

    [Fact]
    public void A_cargo_event_without_inventory_keeps_the_last_known_hold()
    {
        var (bus, raised) = NewTracker();
        Publish(bus, Hold(gold: 3, stolenGold: 3));
        Publish(bus, """{ "timestamp":"2026-12-10T02:00:30Z", "event":"Cargo", "Vessel":"Ship", "Count":3 }""");
        Publish(bus, Scanned());
        Assert.Single(raised);
    }

    [Fact]
    public void The_srv_hold_does_not_count_as_the_ship()
    {
        var (bus, raised) = NewTracker();
        Publish(bus, Hold(gold: 3, stolenGold: 0));
        Publish(bus, Hold(gold: 2, stolenGold: 2, vessel: "SRV"));
        Publish(bus, Scanned());
        Assert.Empty(raised);
    }

    [Theory]
    [InlineData("Cabin")]
    [InlineData("Data")]
    public void Cabin_and_data_scans_do_not_look_at_cargo(string type)
    {
        var (bus, raised) = NewTracker();
        Publish(bus, Hold(gold: 5, stolenGold: 5));
        Publish(bus, Scanned(type));
        Assert.Empty(raised);
    }

    [Fact]
    public void A_replayed_scan_never_sounds()
    {
        var (bus, raised) = NewTracker();
        Publish(bus, Hold(gold: 5, stolenGold: 5), historical: true);
        Publish(bus, Scanned(), historical: true);
        Assert.Empty(raised);
    }
}
