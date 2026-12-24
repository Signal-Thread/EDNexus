using System.Globalization;
using Nexus.UI.Dashboard;
using OrbitOS.App.Resources;
using OrbitOS.App.Settings;
using OrbitOS.App.ViewModels;
using Sc.Game.Telemetry.V1;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.Tests;

public class ScCardAlertTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 20, 6, 0, 0, TimeSpan.Zero);

    private static ScTelemetrySnapshot Frame(ScTelemetryState state, ulong sequence, VehicleState vehicle, GameState game = GameState.InGame)
        => state.Apply(new TelemetryStreamResponse
        {
            Header = new FrameHeader { Sequence = sequence, GameTimeUnixMs = T0.ToUnixTimeMilliseconds() },
            Game = new GameFrame { State = game },
            Vehicle = new VehicleFrame { State = vehicle },
        }, T0);

    private static StarCitizenViewModel NewViewModel()
        => new(() => new OrbitOSSettings { UseCommunityData = false }) { Clock = () => T0 };

    [Theory]
    [InlineData(ScTelemetryStatus.Connecting, false)] // the game was closed
    [InlineData(ScTelemetryStatus.Connected, true)]   // the stream is open, but the game has stalled
    public void Alerts_go_out_when_telemetry_stops_and_return_with_it(ScTelemetryStatus status, bool stale)
    {
        using var vm = NewViewModel();
        var damaged = Frame(new(), 1, new VehicleState { Name = "Gladius", Health = 0.1f });
        vm.ShowLiveSnapshot(damaged);
        Assert.True(vm.IsAlertCritical);
        Assert.True(vm.HullAlert);

        var last = damaged with { IsStale = stale };
        vm.ShowStatus(status, last);
        vm.ShowTelemetry(last, live: status == ScTelemetryStatus.Connected);
        // What is left is that no Game.log exists here, and only while telemetry says the game runs.
        Assert.False(vm.IsAlertCritical || vm.HullAlert);
        Assert.Equal(stale ? ["• " + StarCitizenStrings.ProblemNoGameLog] : [], vm.AlertLines);

        // Back again: nothing until a new frame says so, as the client still holds the last one from before.
        vm.ShowStatus(ScTelemetryStatus.Connected, damaged);
        vm.ShowTelemetry(damaged, live: true);
        Assert.Equal(stale, vm.IsAlertCritical);

        vm.ShowLiveSnapshot(damaged with { ReceivedAt = T0.AddSeconds(1) });
        Assert.True(vm.IsAlertCritical);
    }

    [Theory]
    [InlineData(VehicleMasterMode.Scm, true)]
    [InlineData(VehicleMasterMode.Navigation, false)]
    public void Shields_at_zero_turn_everything_red_except_in_nav_mode(VehicleMasterMode mode, bool critical)
    {
        using var vm = NewViewModel();
        var state = new ScTelemetryState();
        VehicleState Ship(float shields) => new()
        {
            Name = "Gladius", Health = 1, Shields = new VehicleShields { Level = shields },
            MasterMode = new VehicleMasterModeState { Mode = mode },
        };
        vm.ShowLiveSnapshot(Frame(state, 1, Ship(1)));
        vm.ShowLiveSnapshot(Frame(state, 2, Ship(0)));

        Assert.Equal(critical, vm.IsAlertCritical);
        Assert.True(vm.ShieldAlert);
        Assert.Equal("SHIELDS DOWN", vm.AlertText);
    }

    [Theory]
    [InlineData(ScAlertKind.MissileWarning)]
    [InlineData(ScAlertKind.CollisionWarning)]
    [InlineData(ScAlertKind.HitWarning)]
    public void The_header_puts_an_incoming_threat_before_damage_already_done(ScAlertKind threat)
    {
        ScAlert[] active = [new(ScAlertKind.HealthLow, "health", true), new(ScAlertKind.HullLow, "hull", true),
            new(ScAlertKind.ShieldsDown, "shields", true), new(threat, "threat", false)];
        Assert.Equal(threat, StarCitizenViewModel.MostUrgent(active, shieldsMayBeOff: false)?.Kind);
    }

    [Fact]
    public void A_feed_problem_is_a_warning_line_that_lights_no_card_and_clears_itself()
    {
        using var vm = NewViewModel();
        var snap = Frame(new(), 1, new VehicleState { Name = "Gladius", Health = 1 });
        vm.ShowStatus(ScTelemetryStatus.NoPassphraseInGame, snap);
        vm.ShowTelemetry(snap, live: false);

        Assert.Equal(["• " + StarCitizenStrings.ProblemTelemetryOff, "• " + StarCitizenStrings.ProblemNoGameLog], vm.AlertLines);
        Assert.Equal(CardAlert.Warning, vm.AlertLevel);
        Assert.Equal(StarCitizenStrings.ProblemTelemetryOff.ToUpper(CultureInfo.CurrentCulture), vm.AlertText);
        Assert.All(vm.Cards, card => Assert.Equal(CardAlert.None, card.Alert));

        vm.ShowStatus(ScTelemetryStatus.Connecting, snap);
        vm.ShowTelemetry(snap, live: false);
        Assert.False(vm.HasAlerts);
        Assert.Empty(vm.AlertText);
    }

    [Fact]
    public void Feed_problems_are_what_the_player_can_act_on()
    {
        static IReadOnlyList<string> Read(ScTelemetryStatus status,
            bool hasPassphrase = true, bool hasLog = true, bool logFailing = false)
            => StarCitizenViewModel.FeedProblems(status, hasPassphrase, hasLog, logFailing);

        Assert.Empty(Read(ScTelemetryStatus.Connected));
        Assert.Empty(Read(ScTelemetryStatus.Connecting, hasPassphrase: false, hasLog: false)); // the game is not running

        Assert.Equal([StarCitizenStrings.ProblemNeedsPassphrase], Read(ScTelemetryStatus.Unauthenticated, hasPassphrase: false));
        Assert.Equal([StarCitizenStrings.ProblemPassphraseRefused], Read(ScTelemetryStatus.Unauthenticated));
        Assert.Equal([StarCitizenStrings.ProblemTelemetryOff], Read(ScTelemetryStatus.NoPassphraseInGame));
        Assert.Equal([StarCitizenStrings.ProblemNoGameLog], Read(ScTelemetryStatus.Connected, hasLog: false));
        // The game answered, so it runs; the telemetry problem stays first.
        Assert.Equal([StarCitizenStrings.ProblemPassphraseRefused, StarCitizenStrings.ProblemNoGameLog],
            Read(ScTelemetryStatus.Unauthenticated, hasLog: false));
        Assert.Equal([StarCitizenStrings.ProblemTelemetryOff, StarCitizenStrings.ProblemNoGameLog],
            Read(ScTelemetryStatus.NoPassphraseInGame, hasLog: false));
        Assert.Equal([StarCitizenStrings.ProblemGameLogUnreadable], Read(ScTelemetryStatus.Connecting, logFailing: true));
    }

    [Fact]
    public void Game_log_problems_follow_what_each_poll_found()
    {
        var dir = Directory.CreateTempSubdirectory("orbitos-log-");
        try
        {
            using var vm = NewViewModel();
            var snap = Frame(new(), 1, new VehicleState { Name = "Gladius", Health = 1 });
            IReadOnlyList<string> LinesAfterPoll(GameLogTailer tailer)
            {
                vm.PollGameLog(tailer);
                vm.ShowStatus(ScTelemetryStatus.Connected, snap);
                vm.ShowTelemetry(snap, live: true);
                return [.. vm.AlertLines];
            }

            // A path set in Settings whose file does not exist, then appears (empty), then goes away.
            var path = Path.Combine(dir.FullName, "Game.log");
            var log = new GameLogTailer(path);
            Assert.Equal(["• " + StarCitizenStrings.ProblemNoGameLog], LinesAfterPoll(log));
            File.WriteAllText(path, "");
            Assert.Empty(LinesAfterPoll(log));
            File.Delete(path);
            Assert.Equal(["• " + StarCitizenStrings.ProblemNoGameLog], LinesAfterPoll(log));

            // Something is there that cannot be opened (a folder, here): a problem from the third time in a row.
            var unreadable = new GameLogTailer(dir.FullName);
            Assert.Empty(LinesAfterPoll(unreadable));
            Assert.Empty(LinesAfterPoll(unreadable));
            Assert.Equal(["• " + StarCitizenStrings.ProblemGameLogUnreadable], LinesAfterPoll(unreadable));

            File.WriteAllText(path, "");
            Assert.Empty(LinesAfterPoll(log));
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void Alerts_go_out_in_the_main_menu()
    {
        using var vm = NewViewModel();
        var state = new ScTelemetryState();
        var ship = new VehicleState { Name = "Gladius", Health = 0.1f };
        vm.ShowLiveSnapshot(Frame(state, 1, ship));
        Assert.True(vm.IsAlertCritical);

        vm.ShowLiveSnapshot(Frame(state, 2, ship, GameState.FrontEnd));
        Assert.False(vm.IsAlertCritical || vm.HasAlerts);
    }

    [Fact]
    public void Shields_down_when_they_may_be_off_light_only_its_card()
    {
        Assert.True(StarCitizenViewModel.LightsEveryFrame(ScAlertKind.ShieldsDown));
        Assert.False(StarCitizenViewModel.LightsEveryFrame(ScAlertKind.ShieldsDown, shieldsMayBeOff: true));
        Assert.True(StarCitizenViewModel.LightsEveryFrame(ScAlertKind.HullLow, shieldsMayBeOff: true));
    }

    [Fact]
    public void Every_alert_that_lights_all_frames_names_the_card_it_is_about()
        => Assert.All(Enum.GetValues<ScAlertKind>().Where(kind => StarCitizenViewModel.LightsEveryFrame(kind)),
            kind => Assert.NotNull(StarCitizenViewModel.CardFor(kind)));

    [Theory]
    [InlineData(ScAlertKind.AirNotBreathable)] // any walk outside in a suit
    [InlineData(ScAlertKind.CrimeStatRaised)]  // lasts for hours
    [InlineData(ScAlertKind.HydrogenLow)]
    public void Long_lasting_conditions_light_one_card(ScAlertKind kind)
    {
        Assert.False(StarCitizenViewModel.LightsEveryFrame(kind));
        Assert.NotNull(StarCitizenViewModel.CardFor(kind));
    }
}
