using VerseNexus.App.Services;
using EDNexus.Core.Discord;
using StarCitizen.GameLog;
using StarCitizen.Telemetry;

namespace VerseNexus.App.Tests;

public class ScDiscordPresenceMapperTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 20, 0, 0, TimeSpan.Zero);
    private static readonly DiscordPrivacyOptions All = DiscordPrivacyOptions.Default;
    private static readonly DiscordPrivacyOptions NoLocation = new(ShowSystem: false, ShowCommander: true);
    private static readonly DiscordPrivacyOptions NoCommander = new(ShowSystem: true, ShowCommander: false);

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
        Assert.Contains(DiscordPresenceMapper.GetEdNexusButton, shown.Buttons);

        var hidden = ScDiscordPresenceMapper.Map(null, Session(), NoCommander)!;
        Assert.Equal([DiscordPresenceMapper.GetEdNexusButton], hidden.Buttons);
    }

    [Fact]
    public void Hiding_the_commander_prefers_the_class_name_over_a_possibly_custom_vehicle_name()
    {
        var snap = Snapshot(Vehicle(name: "Mona Lisa", cls: "DRAK_Cutlass_Black"));

        Assert.Equal("Flying Mona Lisa", ScDiscordPresenceMapper.Map(snap, null, All)!.Details);
        Assert.Equal("Flying Drake Cutlass Black", ScDiscordPresenceMapper.Map(snap, null, NoCommander)!.Details);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_balance_is_never_shown_whatever_the_earnings_option(bool showEarnings)
    {
        var privacy = new DiscordPrivacyOptions(ShowSystem: true, ShowCommander: true, ShowEarnings: showEarnings);
        var p = ScDiscordPresenceMapper.Map(Snapshot(actor: Actor(balance: 1_234_567)), Session(), privacy)!;

        var text = $"{p.State} {p.Details} {p.LargeImageText} {p.SmallImageText}";
        Assert.DoesNotContain("1234567", text.Replace(",", "").Replace(" ", "").Replace(".", ""));
        Assert.DoesNotContain("aUEC", text);
    }

    [Fact]
    public void The_application_id_is_ednexus_own_until_a_star_citizen_one_exists()
    {
        Assert.Equal(DiscordPresenceService.DefaultApplicationId, ScDiscordPresenceMapper.ApplicationId);
        Assert.Equal(DiscordPresenceService.DefaultApplicationId, ScDiscordPresenceMapper.ResolveApplicationId(null));
        Assert.Equal("123456789012345678", ScDiscordPresenceMapper.ResolveApplicationId("123456789012345678"));
    }
}

/// <summary>#384: the Star Citizen presence is opt-in on top of the Discord switch and keeps its privacy toggles.</summary>
public class ScDiscordPresenceOptInTests
{
    [Fact]
    public void Defaults_keep_Star_Citizen_presence_off_even_with_Discord_on()
    {
        var sc = new EDNexus.Core.Settings.VerseNexusSettings();
        Assert.False(sc.DiscordPresence);

        var discord = new EDNexus.Core.Settings.DiscordSettings { Enabled = true };
        Assert.False(ScDiscordPresenceMapper.EffectiveSettings(discord, sc.DiscordPresence).Enabled);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    public void Runs_only_when_both_switches_are_on(bool discordOn, bool scOn, bool expected)
    {
        var discord = new EDNexus.Core.Settings.DiscordSettings { Enabled = discordOn };
        Assert.Equal(expected, ScDiscordPresenceMapper.EffectiveSettings(discord, scOn).Enabled);
    }

    [Fact]
    public void Privacy_toggles_and_application_id_are_carried_over_and_the_original_is_untouched()
    {
        var discord = new EDNexus.Core.Settings.DiscordSettings
        {
            Enabled = true, ShowSystem = false, ShowCommander = false, ShowSessionEarnings = true, ApplicationId = "123",
        };

        var effective = ScDiscordPresenceMapper.EffectiveSettings(discord, starCitizenPresence: false);

        Assert.False(effective.ShowSystem);
        Assert.False(effective.ShowCommander);
        Assert.True(effective.ShowSessionEarnings);
        Assert.Equal("123", effective.ApplicationId);
        Assert.True(discord.Enabled);   // the Elite presence's settings are not changed
    }

    [Fact]
    public void A_settings_file_saved_before_the_option_existed_reads_off()
    {
        var json = """{ "Discord": { "Enabled": true }, "StarCitizen": { "Enabled": true } }""";
        var settings = System.Text.Json.JsonSerializer.Deserialize<EDNexus.Core.Settings.AppSettings>(json)!;
        Assert.True(settings.Discord.Enabled);
        Assert.False(settings.StarCitizen.DiscordPresence);
    }
}
