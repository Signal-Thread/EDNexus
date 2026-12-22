namespace SignalThread.Orbit.Telemetry.Tests;

/// <summary>Quantum arrival, tracked contract, CrimeStat and armistice alerts (#376-#378).</summary>
public class JourneyAlertTests
{
    private static readonly DateTimeOffset T = new(2026, 12, 19, 6, 0, 0, TimeSpan.Zero);
    private static readonly ScLocationName Crusader = new("Stanton2", "Crusader");

    private static ScActor Actor(uint crimeStat = 0, bool armistice = false, string jurisdiction = "Hurston", ScTrackedContract? contract = null)
        => new(new ScGauge(100, 100), null, null, null, null, 60, 1, "On foot", "", "", 1_000, 20, true)
        {
            CrimeStat = crimeStat,
            Location = new ScLocation([new("Stanton", "Stanton"), new("Lorville", "Lorville")], new ScLocationName(jurisdiction, jurisdiction), armistice),
            TrackedContract = contract,
        };

    private static ScVehicle Ship(ScQuantumTravel? qt, float quantumFuel = 1)
        => new("Cutlass", "DRAK_Cutlass_Black", "Drake", "Spaceship", 1, 1, 0, 1, quantumFuel, null, false, null, "NAV", true, true, false)
        {
            QuantumTravel = qt,
        };

    private static ScTelemetrySnapshot Snap(ScActor? a = null, ScVehicle? v = null, DateTimeOffset? at = null) => new(v, a, [], 1, at ?? T);

    private static ScTrackedContract Contract(uint done, uint total = 3, DateTimeOffset? ends = null, uint revision = 1, string id = "c1")
        => new(revision, new ScContractDetails(id, "Delivery", "Covalex", "Deliver", done, total, ends));

    [Fact]
    public void Arrival_is_called_out_when_travel_ends_near_its_eta_but_not_when_interrupted()
    {
        var m = new ScAlertMonitor();
        m.Update(Snap(v: Ship(new(ScQuantumState.Traveling, 1, 1, Crusader, 120, 1e9))));
        m.Update(Snap(v: Ship(new(ScQuantumState.Traveling, 1, 1, Crusader, 3, 1e6))));
        var arrived = Assert.Single(m.Update(Snap(v: Ship(new(ScQuantumState.Cooldown, 0, 0, null, null, null)))));
        Assert.Equal(ScAlertKind.QuantumArrived, arrived.Kind);
        Assert.Equal("Arrived at Crusader", arrived.Text);
        Assert.Empty(m.Active);                                       // a notice, not a condition

        m.Update(Snap(v: Ship(new(ScQuantumState.Traveling, 1, 1, Crusader, 200, 1e9))));
        Assert.Empty(m.Update(Snap(v: Ship(new(ScQuantumState.Idle, 0, 0, null, null, null))))); // stopped far out
    }

    [Fact]
    public void The_jump_reserve_check_uses_the_drive_destination_over_the_log()
    {
        var m = new ScAlertMonitor();
        // The log still says a destination is pending, but the drive has none: no warning.
        Assert.DoesNotContain(m.Update(Snap(v: Ship(new(ScQuantumState.Idle, 0, 0, null, null, null), 0.2f)), "Stanton1_Hurston"),
            a => a.Kind == ScAlertKind.QuantumFuelLowForJump);
        var raised = m.Update(Snap(v: Ship(new(ScQuantumState.Aligning, 0.2f, 0, Crusader, null, null), 0.2f)), "Stanton1_Hurston");
        Assert.Contains(raised, a => a.Kind == ScAlertKind.QuantumFuelLowForJump);
        // Without quantum telemetry the log's destination still counts.
        var legacy = new ScAlertMonitor();
        Assert.Contains(legacy.Update(Snap(v: Ship(null, 0.2f)), "Stanton1_Hurston"), a => a.Kind == ScAlertKind.QuantumFuelLowForJump);
    }

    [Fact]
    public void Contract_objectives_and_deadlines_are_announced_once()
    {
        var m = new ScAlertMonitor();
        var ends = T.AddMinutes(8);
        Assert.Empty(m.Update(Snap(Actor(contract: Contract(1, ends: ends)))));   // newly tracked: nothing to say
        Assert.Equal("Objective complete, 2 of 3",
            Assert.Single(m.Update(Snap(Actor(contract: Contract(2, ends: ends, revision: 2))))).Text);
        Assert.Empty(m.Update(Snap(Actor(contract: new ScTrackedContract(3, null)))));  // details pending: keep the last

        var five = Assert.Single(m.Update(Snap(Actor(contract: Contract(2, ends: ends, revision: 3)), at: T.AddMinutes(3.5))));
        Assert.Equal(ScAlertKind.ContractFiveMinutes, five.Kind);
        Assert.Empty(m.Update(Snap(Actor(contract: Contract(2, ends: ends, revision: 3)), at: T.AddMinutes(4))));
        var one = Assert.Single(m.Update(Snap(Actor(contract: Contract(2, ends: ends, revision: 3)), at: T.AddMinutes(7.5))));
        Assert.Equal(ScAlertKind.ContractOneMinute, one.Kind);
        Assert.True(one.Critical);

        Assert.Equal("All contract objectives complete",
            Assert.Single(m.Update(Snap(Actor(contract: Contract(3, ends: ends, revision: 4)), at: T.AddMinutes(7.6)))).Text);
    }

    [Fact]
    public void A_contract_tracked_inside_the_last_minutes_gets_no_late_warning()
    {
        var m = new ScAlertMonitor();
        m.Update(Snap(Actor(contract: Contract(0, ends: T.AddMinutes(3)))));
        Assert.Empty(m.Update(Snap(Actor(contract: Contract(0, ends: T.AddMinutes(3))), at: T.AddMinutes(1))));
        Assert.Single(m.Update(Snap(Actor(contract: Contract(0, ends: T.AddMinutes(3))), at: T.AddMinutes(2.5))));  // the one-minute one still comes
    }

    [Fact]
    public void CrimeStat_is_a_condition_raised_again_when_it_rises_and_cleared_only_in_the_same_jurisdiction()
    {
        var m = new ScAlertMonitor();
        Assert.Empty(m.Update(Snap(Actor())));
        Assert.Equal("CrimeStat 1", Assert.Single(m.Update(Snap(Actor(crimeStat: 1)))).Text);
        Assert.Equal("CrimeStat 3", Assert.Single(m.Update(Snap(Actor(crimeStat: 3)))).Text);
        Assert.Empty(m.Update(Snap(Actor(crimeStat: 2))));
        Assert.Equal("CrimeStat 2", Assert.Single(m.Active).Text);
        Assert.Equal(ScAlertKind.CrimeStatCleared, Assert.Single(m.Update(Snap(Actor(crimeStat: 0)))).Kind);
        Assert.Empty(m.Active);

        m.Update(Snap(Actor(crimeStat: 2)));
        Assert.Empty(m.Update(Snap(Actor(crimeStat: 0, jurisdiction: "ArcCorp"))));   // a border, not a pardon
        Assert.Empty(m.Active);
    }

    [Fact]
    public void Armistice_changes_are_announced_but_the_first_reading_is_not()
    {
        var m = new ScAlertMonitor();
        Assert.Empty(m.Update(Snap(Actor(armistice: true))));
        Assert.Equal(ScAlertKind.ArmisticeLeft, Assert.Single(m.Update(Snap(Actor(armistice: false)))).Kind);
        Assert.Empty(m.Update(Snap(new ScActor(null, null, null, null, null, 0, 0, "", "", "", 0, 0, false))));  // location unknown
        Assert.Equal(ScAlertKind.ArmisticeEntered, Assert.Single(m.Update(Snap(Actor(armistice: true)))).Kind);

        m.Reset();
        Assert.Empty(m.Update(Snap(Actor(armistice: false))));
    }
}
