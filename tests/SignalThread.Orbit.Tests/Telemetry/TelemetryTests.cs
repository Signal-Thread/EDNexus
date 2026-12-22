using System.Net;
using System.Net.Sockets;
using Sc.Game.Telemetry.V1;

namespace SignalThread.Orbit.Telemetry.Tests;

public class ProbeTests
{
    private static TelemetryStreamResponse ShipFrame() => new()
    {
        Vehicle = new VehicleFrame
        {
            State = new VehicleState
            {
                Name = "Cutlass Black", ClassName = "DRAK_Cutlass_Black", Manufacturer = "Drake",
                Type = VehicleType.Spaceship, Health = 0.82f,
                Shields = new VehicleShields { Level = 0.5f },
                Flight = new VehicleFlight
                {
                    State = new VehicleFlightState { IsLanded = true, Gear = VehicleComponentDeploymentState.Deployed },
                    Instruments = new VehicleFlightInstruments { Speed = 0, HydrogenFuel = 0.9f, QuantumFuel = 0.75f },
                },
                MasterMode = new VehicleMasterModeState { Mode = VehicleMasterMode.Scm },
                Power = new VehiclePowerState { Powerplants = true },
            },
        },
        Actor = new ActorFrame
        {
            Vitals = new ActorVitals { Health = new Gauge { Current = 80, Max = 100 }, Oxygen = new Gauge { Current = 1, Max = 1 } },
            State = new ActorState { Locomotion = ActorLocomotionState.Seated, CrewRole = ActorCrewRole.Pilot, UecBalance = 1_234_567 },
        },
    };

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    [Fact]
    public async Task Nothing_listening()
        => Assert.Equal(ScProbeResult.NotListening,
            await ScTelemetryProbe.ProbeAsync("127.0.0.1", FreePort(), TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));

    [Fact]
    public async Task Recognises_the_game_streaming_frames()
    {
        await using var server = await FakeTelemetryServer.StartAsync([ShipFrame()], holdOpen: true);
        Assert.Equal(ScProbeResult.StarCitizen,
            await ScTelemetryProbe.ProbeAsync("127.0.0.1", server.Port, TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Recognises_the_game_before_spawn()
    {
        await using var server = await FakeTelemetryServer.StartAsync([], holdOpen: true);
        Assert.Equal(ScProbeResult.StarCitizen,
            await ScTelemetryProbe.ProbeAsync("127.0.0.1", server.Port, TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Another_http2_server_is_not_the_game()
    {
        await using var server = await FakeTelemetryServer.StartAsync([], serveTelemetry: false);
        Assert.Equal(ScProbeResult.NotStarCitizen,
            await ScTelemetryProbe.ProbeAsync("127.0.0.1", server.Port, TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_plain_tcp_listener_is_not_the_game()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        try
        {
            var port = ((IPEndPoint)l.LocalEndpoint).Port;
            // Answers every connection like an HTTP/1.1 server would to an HTTP/2 preface.
            var accept = Task.Run(async () =>
            {
                while (true)
                {
                    using var c = await l.AcceptTcpClientAsync(TestContext.Current.CancellationToken);
                    await c.GetStream().WriteAsync("HTTP/1.1 400 Bad Request\r\n\r\n"u8.ToArray(), TestContext.Current.CancellationToken);
                }
            }, TestContext.Current.CancellationToken);
            Assert.Equal(ScProbeResult.NotStarCitizen,
                await ScTelemetryProbe.ProbeAsync("127.0.0.1", port, TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        }
        finally { l.Stop(); }
    }

    [Fact]
    public async Task A_silent_tcp_listener_is_not_the_game()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start(); // accepts (backlog) but never speaks
        try
        {
            Assert.Equal(ScProbeResult.NotStarCitizen,
                await ScTelemetryProbe.ProbeAsync("127.0.0.1", ((IPEndPoint)l.LocalEndpoint).Port, TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));
        }
        finally { l.Stop(); }
    }

    [Fact]
    public async Task Client_streams_and_merges_frames()
    {
        // Every frame is complete, so the second one carries the ship again; the actor's health is not resent.
        var seated = new TelemetryStreamResponse
        {
            Vehicle = ShipFrame().Vehicle,
            Actor = new ActorFrame { State = new ActorState { Locomotion = ActorLocomotionState.Seated, UecBalance = 2_000_000 } },
            Events = new EventsFrame { Events = { new GameEvent { Type = GameEvent.Types.GameEventType.ActorEnterSeat } } },
        };
        await using var server = await FakeTelemetryServer.StartAsync([ShipFrame(), seated], holdOpen: true);
        var client = new ScTelemetryClient("127.0.0.1", server.Port);
        var got = new TaskCompletionSource<ScTelemetrySnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.SnapshotChanged += s => { if (s.Frames >= 2) got.TrySetResult(s); };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var run = client.RunAsync(cts.Token);
        var snap = await got.Task.WaitAsync(cts.Token);
        Assert.Equal(ScTelemetryStatus.Connected, client.Status);
        cts.Cancel();
        await run;

        Assert.Equal("Cutlass Black", snap.Vehicle!.Name);
        Assert.Equal("SCM", snap.Vehicle.MasterMode);
        Assert.Equal("Deployed", snap.Vehicle.Gear);
        Assert.True(snap.Vehicle.IsLanded);
        Assert.Equal(0.75f, snap.Vehicle.QuantumFuel);
        Assert.Equal(2_000_000, snap.Actor!.Balance);
        Assert.Equal(0.8, snap.Actor.Health!.Value.Fraction!.Value, 3); // kept from frame 1
        Assert.Equal("Seated", snap.Actor.Locomotion);
        Assert.Equal([ScTelemetryEventKind.EnteredSeat], snap.LastEvents.Select(e => e.Kind));
        Assert.Equal(ScTelemetryStatus.Stopped, client.Status);
    }
}

public class StateTests
{
    [Fact]
    public void Empty_vehicle_state_means_on_foot()
    {
        var s = new ScTelemetryState();
        s.Apply(new TelemetryStreamResponse { Vehicle = new VehicleFrame { State = new VehicleState { ClassName = "X" } } }, DateTimeOffset.Now);
        Assert.NotNull(s.Current.Vehicle);
        s.Apply(new TelemetryStreamResponse { Vehicle = new VehicleFrame() }, DateTimeOffset.Now);
        Assert.Null(s.Current.Vehicle);
    }

    [Fact]
    public void A_repeated_sequence_is_the_same_frame_and_is_not_merged_again()
    {
        var s = new ScTelemetryState();
        var t = DateTimeOffset.Now;
        var frame = TelemetryFixtures.Frame(7);
        frame.Events = new EventsFrame { Events = { new GameEvent { Type = GameEvent.Types.GameEventType.ActorSpawn } } };
        var first = s.Apply(frame, t);
        var again = s.Apply(frame.Clone(), t.AddMilliseconds(50));
        Assert.Same(first, again);
        Assert.Equal(1, again.Frames);
        Assert.Equal(1, again.EventCount);
        Assert.Single(again.LastEvents);
        var next = s.Apply(TelemetryFixtures.Frame(8), t.AddMilliseconds(100));
        Assert.Equal(2, next.Frames);
        Assert.Equal(1, next.EventCount);
    }

    [Fact]
    public void Death_clears_the_vehicle_and_events_are_bounded()
    {
        var s = new ScTelemetryState();
        s.Apply(new TelemetryStreamResponse { Vehicle = new VehicleFrame { State = new VehicleState { ClassName = "X" } } }, DateTimeOffset.Now);
        var dead = new TelemetryStreamResponse { Events = new EventsFrame() };
        for (var i = 0; i < 30; i++) dead.Events.Events.Add(new GameEvent { Type = GameEvent.Types.GameEventType.ActorDead });
        s.Apply(dead, DateTimeOffset.Now);
        Assert.Null(s.Current.Vehicle);
        Assert.Equal(20, s.Current.LastEvents.Count);
    }

    [Fact]
    public void Maps_warnings_weapons_assists_and_vitals()
    {
        var s = new ScTelemetryState();
        var f = new TelemetryStreamResponse
        {
            Vehicle = new VehicleFrame { State = new VehicleState
            {
                ClassName = "X",
                Annunciators = new VehicleAnnunciator { Misl = VehicleAnnunciator.Types.AnnunciatorState.MajorFlashing, Pwr = VehicleAnnunciator.Types.AnnunciatorState.Nominal },
                Power = new VehiclePowerState { Powerplants = true, Engines = true, Weapons = true, Coolers = true, LifeSupport = true, Sensors = true },
                Flight = new VehicleFlight
                {
                    Settings = new VehicleFlightSettings { IfcsCoupled = new Availability { Enabled = true, Active = true }, IfcsEsp = new Availability { Enabled = true } },
                    Instruments = new VehicleFlightInstruments { Boost = new VehicleThrusterBoost { Reserves = 0.4f } },
                },
            } },
            Weapons = new WeaponsFrame { PresetIndex = 1, Weapons = { new WeaponState { Name = "Laser", IsPowered = true, ReadyToFire = true } },
                Countermeasures = { new Countermeasures { Type = Countermeasures.Types.CountermeasureType.Decoy, Amount = 12 } } },
            Actor = new ActorFrame { Vitals = new ActorVitals { Pressure = 1, IntoxicationLevel = 2 }, Environment = new ActorEnvironment { AmbientRadiationRate = 0.3f } },
            Events = new EventsFrame { Events = { new GameEvent { Type = GameEvent.Types.GameEventType.ActorEnterSeat } } },
        };
        var snap = s.Apply(f, DateTimeOffset.Now);
        Assert.Equal(ScWarning.MajorFlashing, snap.Vehicle!.Warnings["MISL"]);
        Assert.False(snap.Vehicle.Warnings.ContainsKey("PWR"));
        Assert.Equal(["shields"], snap.Vehicle.UnpoweredSystems);
        Assert.Equal(["Coupled"], snap.Vehicle.ActiveAssists);
        Assert.Equal(0.4f, snap.Vehicle.BoostReserve);
        Assert.Equal("Group 2", snap.Weapons!.Preset);
        Assert.Equal(12u, snap.Weapons.Decoys);
        Assert.Equal(2, snap.Actor!.Intoxication);
        Assert.Equal(0.3f, snap.Actor.Radiation);
        Assert.Equal([ScTelemetryEventKind.EnteredSeat], snap.EventsSince(0).Select(e => e.Kind));
        Assert.Empty(s.Apply(new TelemetryStreamResponse(), DateTimeOffset.Now).EventsSince(snap.EventCount));
    }

    [Fact]
    public void Gauge_fraction() => Assert.Null(new ScGauge(5, 0).Fraction);
}
