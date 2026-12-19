using EDNexus.App.Services.StarCitizen;

namespace EDNexus.App.Tests;

public sealed class ScActivityLedgerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 19, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Time_goes_to_the_previous_activity_and_balance_changes_to_the_current_one()
    {
        var ledger = new ScActivityLedger();
        ledger.Observe("mining", 1_000, T0);
        ledger.Observe("mining", 1_000, T0.AddSeconds(20));
        ledger.Observe("ship", 1_000, T0.AddSeconds(40));       // 20 s more mining
        ledger.Observe("foot", 5_000, T0.AddSeconds(50));       // 10 s flying, then a sale on foot

        Assert.Equal(TimeSpan.FromSeconds(40), ledger.Totals["mining"].Time);
        Assert.Equal(TimeSpan.FromSeconds(10), ledger.Totals["ship"].Time);
        Assert.Equal(4_000, ledger.Totals["foot"].Net);
    }

    [Fact]
    public void Gaps_and_unknown_activities_are_not_counted()
    {
        var ledger = new ScActivityLedger();
        ledger.Observe("salvage", null, T0);
        ledger.Observe("salvage", null, T0.AddMinutes(10));    // frames stopped: not time spent
        ledger.Observe(null, 2_000, T0.AddMinutes(10).AddSeconds(5));
        ledger.Observe(null, 3_000, T0.AddMinutes(10).AddSeconds(6));

        Assert.Equal(TimeSpan.FromSeconds(5), ledger.Totals["salvage"].Time);
        Assert.Single(ledger.Totals);

        ledger.Reset();
        Assert.Empty(ledger.Totals);
    }
}
