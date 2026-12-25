using OrbitOS.App.Services;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.Tests;

public class ScDiscordPresenceMapperTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 20, 0, 0, TimeSpan.Zero);
    private static readonly ScPresencePrivacy All = ScPresencePrivacy.Default;
    private static readonly ScPresencePrivacy NoLocation = new(ShowLocation: false, ShowHandle: true);
    private static readonly ScPresencePrivacy NoCommander = new(ShowLocation: true, ShowHandle: false);

    private static StarCitizenSession Session(params GameLogEvent[] events)
    {
        var s = new StarCitizenSession();
        s.Apply(new LogStarted(T0));
        s.Apply(new PlayerLoggedIn(T0, "Test_Pilot"));
        s.Apply(new EnteredUniverse(T0.AddMinutes(1)));
        foreach (var e in events) s.Apply(e);
        return s;
    }

    private static ScVehicle Vehicle(string name = "Cutlass Black", string cls = "DRAK_Cutlass_Black", bool landed = false) =>
        new(name, cls, "Drake", "Ship", 1, 1, 100, 1, 1, 0, landed, null, null, null, true, false);

    private static ScActor Actor(long balance = 0) =>
        new(null, null, null, null, null, 70, 1, "OnFoot", "", "", balance, 20, true);

    private static ScTelemetrySnapshot Snapshot(ScVehicle? vehicle = null, ScActor? actor = null, long frames = 10) =>
        new(vehicle, actor ?? Actor(), [], frames, T0);

    [Fact]
    public void No_live_telemetry_and_not_in_the_universe_shows_nothing()
    {
        Assert.Null(ScDiscordPresenceMapper.Map(null, null, All));
        Assert.Null(ScDiscordPresenceMapper.Map(ScTelemetrySnapshot.Empty, null, All));

        var closed = Session(new GameQuit(T0.AddHours(1), "quit"));
        Assert.Null(ScDiscordPresenceMapper.Map(null, closed, All));
    }

    [Fact]
    public void Piloting_from_the_log_shows_the_ship_and_the_session_start()
    {
        var s = Session(new ShipControlChanged(T0.AddMinutes(2), "DRAK_Cutlass_Black_123456789", Boarded: true));

        var p = ScDiscordPresenceMapper.Map(null, s, All)!;

        Assert.Equal("Flying Drake Cutlass Black", p.Details);
        Assert.Equal(T0, p.StartedAt);
        Assert.Equal("orbitos_logo", p.LargeImageKey);
        Assert.Equal("cruising", p.SmallImageKey);
        Assert.Equal(ScDiscordPresenceMapper.GameName, p.LargeImageText);
    }

    [Fact]
    public void Live_telemetry_vehicle_wins_and_landed_is_said()
    {
        var p = ScDiscordPresenceMapper.Map(Snapshot(Vehicle(landed: true)), Session(), All)!;

        Assert.Equal("Landed in Cutlass Black", p.Details);
    }

    [Fact]
    public void Telemetry_with_only_a_class_name_uses_the_tidied_class()
    {
        var p = ScDiscordPresenceMapper.Map(Snapshot(Vehicle(name: "", cls: "AEGS_Gladius")), null, All)!;

        Assert.Equal("Flying Aegis Gladius", p.Details);
        Assert.Null(p.StartedAt);   // no log, no session start
    }

    [Fact]
    public void Out_of_any_vehicle_is_on_foot()
    {
        var p = ScDiscordPresenceMapper.Map(Snapshot(), Session(), All)!;

        Assert.Equal(ScDiscordPresenceMapper.OnFoot, p.Details);
        Assert.Null(p.SmallImageKey);
    }

    [Fact]
    public void Quantum_travel_names_the_destination()
    {
        var s = Session(new QuantumTargetSelected(T0.AddMinutes(3), "Stanton1_Hurston", "DRAK_Cutlass_Black"));

        var p = ScDiscordPresenceMapper.Map(null, s, All)!;

        Assert.Equal("Quantum to Stanton1 Hurston", p.Details);
    }

    [Fact]
    public void State_carries_location_and_party_size()
    {
        var s = Session(
            new JurisdictionEntered(T0.AddMinutes(2), "microTech"),
            new PartyMemberChanged(T0.AddMinutes(2), "Friend_One", true),
            new PartyMemberChanged(T0.AddMinutes(2), "Friend_Two", true));

        var p = ScDiscordPresenceMapper.Map(null, s, All)!;

        Assert.Equal("microTech · 2 in party", p.State);
        Assert.DoesNotContain("Friend", p.State);   // party members are counted, never named
    }

    [Fact]
    public void A_known_location_is_preferred_over_the_jurisdiction()
    {
        var s = Session(new JurisdictionEntered(T0, "microTech"), new LocationChanged(T0, "New_Babbage"));

        Assert.Equal("New Babbage", ScDiscordPresenceMapper.Map(null, s, All)!.State);
    }

    [Fact]
    public void Nothing_known_reads_in_the_verse()
    {
        Assert.Equal(ScDiscordPresenceMapper.InTheVerse, ScDiscordPresenceMapper.Map(null, Session(), All)!.State);
    }

    [Fact]
    public void Hiding_the_location_drops_place_names_and_the_quantum_destination()
    {
        var s = Session(
            new JurisdictionEntered(T0, "microTech"),
            new LocationChanged(T0, "New_Babbage"),
            new PartyMemberChanged(T0, "Friend_One", true),
            new QuantumTargetSelected(T0, "Stanton1_Hurston", null));

        var p = ScDiscordPresenceMapper.Map(null, s, NoLocation)!;

        Assert.Equal(ScDiscordPresenceMapper.HiddenQuantum, p.Details);
        Assert.Equal("1 in party", p.State);
        var text = $"{p.State} {p.Details} {p.LargeImageText} {p.SmallImageText} {string.Join(' ', p.Buttons.Select(b => b.Url))}";
        Assert.DoesNotContain("microTech", text);
        Assert.DoesNotContain("Babbage", text);
        Assert.DoesNotContain("Hurston", text);
    }

    [Fact]
    public void Hiding_the_location_with_nothing_else_reads_in_the_verse()
    {
        var s = Session(new JurisdictionEntered(T0, "microTech"));

        Assert.Equal(ScDiscordPresenceMapper.InTheVerse, ScDiscordPresenceMapper.Map(null, s, NoLocation)!.State);
    }

    [Fact]
    public void The_handle_is_shown_only_as_an_rsi_profile_button_when_the_commander_is_shown()
    {
        var shown = ScDiscordPresenceMapper.Map(null, Session(), All)!;
        Assert.Contains(shown.Buttons, b => b.Url == "https://robertsspaceindustries.com/citizens/Test_Pilot");
        Assert.Contains(ScDiscordPresenceMapper.GetOrbitOSButton, shown.Buttons);

        var hidden = ScDiscordPresenceMapper.Map(null, Session(), NoCommander)!;
        Assert.Equal([ScDiscordPresenceMapper.GetOrbitOSButton], hidden.Buttons);
    }

    [Fact]
    public void Hiding_the_commander_prefers_the_class_name_over_a_possibly_custom_vehicle_name()
    {
        var snap = Snapshot(Vehicle(name: "Mona Lisa", cls: "DRAK_Cutlass_Black"));

        Assert.Equal("Flying Mona Lisa", ScDiscordPresenceMapper.Map(snap, null, All)!.Details);
        Assert.Equal("Flying Drake Cutlass Black", ScDiscordPresenceMapper.Map(snap, null, NoCommander)!.Details);
    }

    [Fact]
    public void The_balance_is_never_shown()
    {
        var p = ScDiscordPresenceMapper.Map(Snapshot(actor: Actor(balance: 1_234_567)), Session(), All)!;

        var text = $"{p.State} {p.Details} {p.LargeImageText} {p.SmallImageText}";
        Assert.DoesNotContain("1234567", text.Replace(",", "").Replace(" ", "").Replace(".", ""));
        Assert.DoesNotContain("aUEC", text);
    }

    [Fact]
    public void The_application_id_is_the_built_in_one_unless_overridden()
    {
        Assert.Equal("1585894937080365220", ScDiscordPresenceMapper.DefaultApplicationId);   // OrbitOS's own, not EDNexus's
        Assert.Equal(ScDiscordPresenceMapper.DefaultApplicationId, ScDiscordPresenceMapper.ResolveApplicationId(null));
        Assert.Equal(ScDiscordPresenceMapper.DefaultApplicationId, ScDiscordPresenceMapper.ResolveApplicationId("  "));
        Assert.Equal("123456789012345678", ScDiscordPresenceMapper.ResolveApplicationId("123456789012345678"));
    }
}

/// <summary>#384: the Star Citizen presence is opt-in (off by default) and keeps its privacy toggles.</summary>
public class ScDiscordPresenceOptInTests
{
    [Fact]
    public void Defaults_keep_the_presence_off()
    {
        var settings = new OrbitOS.App.Settings.OrbitOSSettings();
        Assert.False(settings.Discord.Enabled);
        Assert.True(settings.Discord.ShowLocation);
        Assert.True(settings.Discord.ShowHandle);
    }

    [Fact]
    public void Privacy_is_read_from_the_saved_choices()
    {
        var discord = new OrbitOS.App.Settings.OrbitOSDiscordSettings { Enabled = true, ShowLocation = false, ShowHandle = true };
        Assert.Equal(new ScPresencePrivacy(ShowLocation: false, ShowHandle: true), ScPresencePrivacy.From(discord));
    }

    [Fact]
    public void A_settings_file_without_a_Discord_section_reads_off()
    {
        var settings = System.Text.Json.JsonSerializer.Deserialize<OrbitOS.App.Settings.OrbitOSSettings>("""{ "Discord": null }""")!;
        Assert.False(settings.Discord.Enabled);
    }
}
