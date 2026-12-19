using EDNexus.App.Services.StarCitizen;
using EDNexus.App.ViewModels;
using EDNexus.Core.Overlay;
using EDNexus.Core.Settings;
using StarCitizen.Telemetry;

namespace EDNexus.App.Tests;

/// <summary>The ship view, vitals/environment and session/performance parts of the Star Citizen dashboard.</summary>
public class StarCitizenShipVitalsPerformanceTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 19, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Annunciator_lamps_keep_panel_order_and_classify_states()
    {
        var panel = new ScAnnunciators(ScAnnunciatorState.Nominal, ScAnnunciatorState.Off, ScAnnunciatorState.MinorOn,
            ScAnnunciatorState.MinorFlashing, ScAnnunciatorState.Nominal, ScAnnunciatorState.Unknown, ScAnnunciatorState.Nominal,
            ScAnnunciatorState.MajorOn, ScAnnunciatorState.Nominal, ScAnnunciatorState.MajorFlashing);

        var lamps = StarCitizenViewModel.Lamps(panel);

        Assert.Equal(["PWR", "WPN", "THR", "SHLD", "COOL", "RADR", "PROX", "HIT", "MISL"], lamps.Select(l => l.Label)); // QDRV unknown: left out
        Assert.True(lamps[1].IsOff);
        Assert.True(lamps[2].IsMinor && !lamps[2].IsFlashing);
        Assert.True(lamps[3].IsMinor && lamps[3].IsFlashing);
        Assert.True(lamps[6].IsMajor);
        Assert.Equal("MISL: major, flashing", lamps[^1].Tip);
        Assert.False(lamps[0].IsMajor || lamps[0].IsMinor || lamps[0].IsOff);
    }

    [Fact]
    public void Ifcs_row_lists_only_installed_switches_and_flags_decoupled_and_gsafe_off()
    {
        var s = new ScFlightSettings
        {
            Coupled = ScAvailability.Off,
            Esp = ScAvailability.On,
            GSafe = ScAvailability.Off,
            Cruise = ScAvailability.NotInstalled,
            Stability = ScAvailability.On,
        };

        var row = StarCitizenViewModel.Switches(s);

        Assert.Equal(["Decoupled", "ESP", "G-safe", "Stability"], row.Select(x => x.Name));
        Assert.True(row[0].NeedsAttention);
        Assert.False(row[1].NeedsAttention);
        Assert.True(row[1].IsOn);
        Assert.True(row[2].NeedsAttention);
    }

    [Fact]
    public void Weapons_summary_counts_ready_powered_and_grouped()
    {
        var w = new ScWeapons("Guns", [("A", true, true), ("B", true, false), ("C", false, false)], 4, 4)
        {
            Items = [new("A", true, true, true), new("B", true, false, true), new("C", false, false, false)],
        };
        Assert.Equal("1 of 3 ready · 2 powered · 2 in group", StarCitizenViewModel.ReadySummary(w));
        Assert.Equal("No weapons reported", StarCitizenViewModel.ReadySummary(new ScWeapons("G", [], null, null)));
    }

    [Fact]
    public void Vitals_follow_the_field_catalog_units()
    {
        Assert.Equal("1013 hPa (1.00 atm)", StarCitizenViewModel.PressureText(1f));
        Assert.Equal("—", StarCitizenViewModel.PressureText(0));
        Assert.Equal("None", StarCitizenViewModel.RadiationText(0));
        Assert.Equal("0.120 · low", StarCitizenViewModel.RadiationText(0.12f));
        Assert.Equal("0.800 · dangerous", StarCitizenViewModel.RadiationText(0.8f));
        Assert.Equal("Overdosed", StarCitizenViewModel.IntoxicationText(ScIntoxication.Overdosed));
    }

    [Fact]
    public void Server_hint_and_sparkline()
    {
        Assert.Equal("", StarCitizenViewModel.ServerHintFor(null));
        Assert.Equal("", StarCitizenViewModel.ServerHintFor(new ScServerPerformance(30, 10, 40, 0)));
        Assert.Equal("Server slow", StarCitizenViewModel.ServerHintFor(new ScServerPerformance(15, 10, 90, 2)));
        Assert.StartsWith("Server struggling", StarCitizenViewModel.ServerHintFor(new ScServerPerformance(6, 10, 400, 9)));
        Assert.Equal("▁█▁", StarCitizenViewModel.Sparkline([10, 20, 10]));
        Assert.Equal("▁▁", StarCitizenViewModel.Sparkline([7, 7]));
        Assert.Equal("", StarCitizenViewModel.Sparkline([]));
    }

    [Fact]
    public void Sample_feed_fills_the_ship_vitals_and_performance_cards()
    {
        using var vm = new StarCitizenViewModel(() => new StarCitizenSettings(), () => true);
        vm.Start();
        bool ship = false, foot = false;
        for (var i = 0; i < 40 && !(ship && foot); i++)
        {
            vm.ShuffleCommand.Execute(null);
            vm.Refresh();
            Assert.True(vm.HasDebugInfo);                   // the sample always sends debug statistics
            Assert.Equal("", vm.DebugHint);
            Assert.NotEqual("—", vm.Ping);
            Assert.NotEqual("—", vm.ClientFps);
            Assert.NotEqual("—", vm.SessionShard);
            Assert.NotEqual("—", vm.Intoxication);
            if (vm.HasShip)
            {
                ship = true;
                Assert.True(vm.HasAnnunciators);
                Assert.Equal(10, vm.AnnunciatorLamps.Count);
                Assert.True(vm.HasIfcs);
                Assert.NotEqual("—", vm.GLoad);
            }
            else foot = true;
        }
        Assert.True(ship && foot);
        Assert.NotEmpty(vm.FrameTimeSparkline);
    }

    [Fact]
    public void Overlay_network_option_is_saved_in_the_settings()
    {
        var settings = new StarCitizenSettings();
        var saves = 0;
        using var vm = new StarCitizenViewModel(() => settings, saveSettings: () => saves++);
        vm.OverlayShowsNetwork = true;
        Assert.True(settings.OverlayShowsNetwork);
        Assert.Equal(1, saves);
        vm.OverlayShowsNetwork = true;
        Assert.Equal(1, saves);
    }

    [Fact]
    public void Overlay_adds_ping_and_server_fps_only_when_asked_and_known()
    {
        var debug = new ScDebugInfo(60, 16.6f, 10, 8, 12, null, new ScNetworkStats(42, 0, 1, 1), new ScServerPerformance(8, 30, 300, 4),
            null, "shard-1", "EUW 042");
        var snap = new ScTelemetrySnapshot(null, null, [], 10, T0) { Game = new ScGameInfo(ScGameState.InGame, false, null) { Debug = debug } };

        Assert.DoesNotContain(ScOverlayContent.BuildPanel(snap, null).Rows, r => r.Text.StartsWith("Ping", StringComparison.Ordinal));
        var row = Assert.Single(ScOverlayContent.BuildPanel(snap, null, showNetwork: true).Rows, r => r.Text.StartsWith("Ping", StringComparison.Ordinal));
        Assert.Equal("Ping 42 ms · Server 8 fps", row.Text);
        Assert.Equal(OverlayEmphasis.Bad, row.Emphasis);

        var noDebug = snap with { Game = new ScGameInfo(ScGameState.InGame, false, null) };
        Assert.DoesNotContain(ScOverlayContent.BuildPanel(noDebug, null, showNetwork: true).Rows, r => r.Text.StartsWith("Ping", StringComparison.Ordinal));
    }
}
