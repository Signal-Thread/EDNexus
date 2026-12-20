using VerseNexus.App.Services;
using EDNexus.Core.Discord;
using StarCitizen.GameLog;
using StarCitizen.Telemetry;

namespace VerseNexus.App.Tests;

/// <summary>The Star Citizen presence takes location, quantum destination and handle from telemetry first (#376).</summary>
public sealed class ScDiscordPresenceTelemetryTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 19, 20, 0, 0, TimeSpan.Zero);
    private static readonly DiscordPrivacyOptions NoLocation = new(ShowSystem: false, ShowCommander: true);

    private static StarCitizenSession Session(params GameLogEvent[] events)
    {
        var s = new StarCitizenSession();
        s.Apply(new LogStarted(T0));
        s.Apply(new PlayerLoggedIn(T0, "Log_Name"));
        s.Apply(new EnteredUniverse(T0));
        foreach (var e in events) s.Apply(e);
        return s;
    }

    private static ScActor Actor() =>
        new ScActor(null, null, null, null, null, 70, 1, "Seated", "Pilot", "", 0, 20, true)
        {
            PlayerName = "Telemetry_Name",
            Location = new ScLocation([new("Stanton", "Stanton"), new("Stanton4", "microTech"), new("NB", "New Babbage")],
                new ScLocationName("microTech", "microTech"), true),
        };

    private static ScVehicle Ship(ScQuantumTravel? qt) =>
        new("Cutlass Black", "DRAK_Cutlass_Black", "Drake", "Ship", 1, 1, 100, 1, 1, null, false, null, null, null, true, false)
        {
            QuantumTravel = qt,
        };

    private static ScTelemetrySnapshot Snap(ScQuantumTravel? qt = null) => new(Ship(qt), Actor(), [], 10, T0);

    [Fact]
    public void Location_destination_and_handle_come_from_telemetry_before_the_log()
    {
        var session = Session(new LocationChanged(T0, "Area18"), new QuantumTargetSelected(T0, "Stanton1_Hurston", null));
        var qt = new ScQuantumTravel(ScQuantumState.Traveling, 1, 1, new ScLocationName("Stanton2", "Crusader"), 30, 1e9);

        var p = ScDiscordPresenceMapper.Map(Snap(qt), session, DiscordPrivacyOptions.Default)!;

        Assert.Equal("Quantum to Crusader", p.Details);
        Assert.StartsWith("New Babbage", p.State);
        Assert.Contains(p.Buttons, b => b.Url.EndsWith("/Telemetry_Name", StringComparison.Ordinal));
    }

    [Fact]
    public void An_idle_drive_means_no_destination_even_when_the_log_still_has_one()
    {
        var session = Session(new QuantumTargetSelected(T0, "Stanton1_Hurston", null));
        var p = ScDiscordPresenceMapper.Map(Snap(new ScQuantumTravel(ScQuantumState.Idle, 0, 0, null, null, null)), session, DiscordPrivacyOptions.Default)!;
        Assert.Equal("Flying Cutlass Black", p.Details);
    }

    [Fact]
    public void Hiding_the_location_still_hides_telemetry_places()
    {
        var qt = new ScQuantumTravel(ScQuantumState.Traveling, 1, 1, new ScLocationName("Stanton2", "Crusader"), 30, 1e9);
        var p = ScDiscordPresenceMapper.Map(Snap(qt), Session(), NoLocation)!;

        Assert.Equal(ScDiscordPresenceMapper.HiddenQuantum, p.Details);
        var text = $"{p.State} {p.Details}";
        Assert.DoesNotContain("Babbage", text);
        Assert.DoesNotContain("microTech", text);
        Assert.DoesNotContain("Crusader", text);
    }
}
