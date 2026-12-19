using Sc.Game.Telemetry.V1;

namespace StarCitizen.Telemetry.Tests;

/// <summary>The official 5.0 frames, replayed from the fixtures and built by hand, map onto the whole model.</summary>
public class FixtureTests
{
    [Fact]
    public void Every_fixture_parses_and_replays()
    {
        foreach (var name in TelemetryFixtures.Names)
        {
            var snaps = TelemetryFixtures.Replay(name);
            Assert.True(snaps.Count >= 20, name);
            Assert.All(snaps, s => Assert.NotNull(s.Header));
            Assert.Equal(snaps.Count, snaps[^1].Frames);
            // Sequence rises by one per frame.
            Assert.Equal(snaps.Count - 1, (int)(snaps[^1].Header!.Sequence - snaps[0].Header!.Sequence));
        }
    }

    [Fact]
    public void On_foot_loading_location_crime_and_debug()
    {
        var snaps = TelemetryFixtures.Replay("on_foot");
        Assert.Equal(ScGameState.Loading, snaps[0].Game!.State);
        Assert.True(snaps[0].Game!.IsLoadingOrMenu);
        Assert.Null(snaps[0].Actor);
        Assert.Null(snaps[0].Game!.Debug);

        var early = snaps[5];
        Assert.True(early.Actor!.Location!.ArmisticeZone);
        Assert.Equal(0u, early.Actor.CrimeStat);

        var last = snaps[^1];
        var a = last.Actor!;
        Assert.Equal(ScLocomotion.OnFoot, a.LocomotionState);
        Assert.Equal("On foot", a.Locomotion);
        Assert.Null(a.OperatorMode);
        Assert.Equal("Stanton", a.Location!.System!.Name);
        Assert.Equal("Lorville", a.Location.Local!.Name);
        Assert.Equal("Stanton › Hurston › Lorville", a.Location.Path);
        Assert.Equal("Hurston Dynamics", a.Location.Jurisdiction!.Name);
        Assert.False(a.Location.ArmisticeZone);
        Assert.Equal(1u, a.CrimeStat);
        Assert.Equal("DevPilot", a.PlayerName);
        Assert.Equal(1_834_500, a.KnownBalance);
        Assert.Equal(1013.25f, a.PressureHpa, 2);
        Assert.Null(last.Vehicle);
        Assert.Equal(ScTelemetryEventKind.Spawned, last.LastEvents.Single().Kind);

        var d = last.Game!.Debug!;
        Assert.Equal(ScGameState.InGame, last.Game.State);
        Assert.Equal("SC_Default", last.Game.GameMode);
        Assert.Equal(58.5f, d.Fps);
        Assert.Equal(14.2f, d.GpuMs);
        Assert.Equal(7120u, d.Vram!.UsedMb);
        Assert.Equal(0.2f, d.Network!.PacketLossPercent);
        Assert.Equal(2u, d.Server!.HitchCount);
        Assert.Equal("EU West 190", d.ShardName);
        Assert.Equal("pub_euw1b_11222333_190", d.ShardId);
        Assert.NotNull(d.UniverseTime);
        Assert.NotNull(last.Header!.GameTime);
    }

    [Fact]
    public void On_foot_contract_details_are_latched_per_revision()
    {
        var snaps = TelemetryFixtures.Replay("on_foot");
        // Details arrive with revision 3 in frame 2 only, and stay.
        foreach (var i in new[] { 2, 8, 14 })
        {
            var c = snaps[i].Actor!.TrackedContract!;
            Assert.Equal(3u, c.Revision);
            Assert.False(c.DetailsPending);
            Assert.Equal("Covalex Local Delivery", c.Details!.Title);
            Assert.Equal("Covalex Shipping", c.Details.GiverName);
            Assert.Equal("Deliver 1/3 boxes to Lorville", c.Details.CurrentObjective);
            Assert.Equal(1u, c.Details.ObjectivesCompleted);
            Assert.Equal(4u, c.Details.ObjectivesTotal);
            Assert.NotNull(c.Details.EndsAt);
        }
        // Revision 4 starts in frame 15 without details: pending until frame 16 brings them.
        Assert.True(snaps[15].Actor!.TrackedContract!.DetailsPending);
        Assert.Equal(4u, snaps[15].Actor!.TrackedContract!.Revision);
        Assert.Equal("Deliver 2/3 boxes to Lorville", snaps[^1].Actor!.TrackedContract!.Details!.CurrentObjective);
    }

    [Fact]
    public void Flight_instruments_settings_and_gear()
    {
        var snaps = TelemetryFixtures.Replay("flight");
        var first = snaps[0].Vehicle!;
        Assert.True(first.IsLanded);
        Assert.Equal(ScDeployment.Deployed, first.GearState);
        Assert.Equal("Deployed", first.Gear);
        Assert.Equal(ScDeployment.Retracting, snaps[4].Vehicle!.GearState);

        var v = snaps[^1].Vehicle!;
        Assert.Equal(ScDeployment.Retracted, v.GearState);
        Assert.Null(v.VtolState);
        Assert.Equal(ScVehicleType.Spaceship, v.VehicleType);
        Assert.Equal(ScMasterMode.Navigation, v.MasterModeKind);
        Assert.NotNull(v.Altitude);
        Assert.True(v.RadarAltitude > 0);
        Assert.True(v.AtmosphericDensity > 0);
        Assert.Equal(v.Speed * 3.6f, v.SpeedKmh);
        Assert.Equal(271.5f, v.Heading);
        Assert.True(v.Boost!.Engaged);
        Assert.Equal(v.Boost.Reserves, v.BoostReserve);
        Assert.Equal(v.GMeter!.Value.Current, v.GForce);
        Assert.Equal(ScDoorOpenState.Closed, v.DoorState!.Open);
        Assert.Equal(ScDoorLockState.Locked, v.DoorState.Lock);
        Assert.Equal("closed, locked", v.Doors);
        Assert.Equal(4, v.ShieldFaces.Count);

        var fs = v.FlightSettings!;
        Assert.Equal(ScAvailability.On, fs.Coupled);
        Assert.Equal(ScAvailability.Off, fs.Cruise);
        Assert.Equal(ScAvailability.Off, fs.WindCompensation);
        Assert.Equal(ScAvailability.NotInstalled, fs.CommandBehaviour);
        Assert.True(fs.CoursePrediction);
        Assert.Contains("Coupled", v.ActiveAssists);
        Assert.DoesNotContain("Cruise", v.ActiveAssists);
        Assert.Equal(ScOperatorMode.Flight, snaps[^1].Actor!.OperatorMode);
        Assert.Equal(ScCrewRole.Pilot, snaps[^1].Actor!.Role);
    }

    [Fact]
    public void Quantum_aligns_travels_and_cools_down()
    {
        var snaps = TelemetryFixtures.Replay("quantum");
        Assert.Equal(ScQuantumState.Idle, snaps[0].Vehicle!.QuantumTravel!.State);
        Assert.Null(snaps[0].Vehicle!.QuantumTravel!.Destination);

        var aligning = snaps[6].Vehicle!;
        Assert.Equal(ScQuantumState.Aligning, aligning.QuantumTravel!.State);
        Assert.InRange(aligning.QuantumTravel.SpoolRatio, 0.1f, 0.99f);
        Assert.Equal("Orison", aligning.QuantumTravel.Destination!.Name);
        Assert.Null(aligning.QuantumTravel.EtaSeconds);
        Assert.Equal(ScAnnunciatorState.MinorOn, aligning.Annunciators!.QuantumDrive);
        Assert.Equal(ScWarning.Minor, aligning.Warnings["QDRV"]);

        var travel = snaps[12].Vehicle!.QuantumTravel!;
        Assert.Equal(ScQuantumState.Traveling, travel.State);
        Assert.Equal(65f, travel.EtaSeconds);
        Assert.True(travel.RemainingDistanceMeters > 1e9);
        Assert.True(snaps[13].Vehicle!.QuantumTravel!.EtaSeconds < travel.EtaSeconds);
        Assert.Equal(ScOperatorMode.QuantumNavigation, snaps[12].Actor!.OperatorMode);

        Assert.Equal(ScQuantumState.Cooldown, snaps[^1].Vehicle!.QuantumTravel!.State);
        Assert.Equal(ScOperatorMode.Flight, snaps[^1].Actor!.OperatorMode);
    }

    [Fact]
    public void Mining_mode_location_and_warning_lights()
    {
        var snaps = TelemetryFixtures.Replay("mining");
        var last = snaps[^1];
        Assert.Equal(ScOperatorMode.Mining, last.Actor!.OperatorMode);
        Assert.Equal("Aberdeen", last.Actor.Location!.Local!.Name);
        Assert.Equal("MISC_Prospector", last.Vehicle!.ClassName);
        Assert.Equal(ScMasterMode.Scm, last.Vehicle.MasterModeKind);
        Assert.Equal("SCM", last.Vehicle.MasterMode);
        Assert.Equal(ScAnnunciatorState.MinorFlashing, last.Vehicle.Annunciators!.Cooling);
        Assert.Equal(ScAnnunciatorState.Nominal, last.Vehicle.Annunciators.Power);
        Assert.Equal(ScWarning.MinorFlashing, last.Vehicle.Warnings["COOL"]);
        Assert.Equal(10, last.Vehicle.Annunciators.All.Count);
        Assert.Null(last.Weapons);
        Assert.Equal(0.02f, last.Actor.Radiation);
    }

    [Fact]
    public void Combat_weapons_warnings_and_death()
    {
        var snaps = TelemetryFixtures.Replay("combat");
        var fight = snaps[8];
        var w = fight.Weapons!;
        Assert.Equal("All Weapons", w.Preset);
        Assert.Equal(0u, w.PresetIndex);
        Assert.Equal(3, w.Items.Count);
        Assert.Equal(3, w.Weapons.Count);
        Assert.False(w.Items[2].InPreset);
        Assert.True(w.Items[0].InPreset);
        Assert.True(w.Settings!.GimbalsLocked);
        Assert.True(w.Settings.LagPips);
        Assert.Equal(8u, w.Decoys);
        Assert.Equal(6u, w.Noise);
        Assert.Equal(ScWarning.MajorFlashing, fight.Vehicle!.Warnings["MISL"]);
        Assert.Equal(ScWarning.Major, fight.Vehicle.Warnings["HIT"]);
        Assert.Equal(2, fight.Vehicle.ShieldFaces.Count);
        Assert.Equal(ScOperatorMode.Combat, fight.Actor!.OperatorMode);

        var dead = snaps[22];
        Assert.Null(dead.Vehicle);
        Assert.Null(dead.Weapons);
        Assert.Equal(ScTelemetryEventKind.Died, dead.LastEvents[^1].Kind);
        Assert.Equal(ScLocomotion.Unknown, dead.Actor!.LocomotionState);
        Assert.Equal("", dead.Actor.Locomotion);
    }

    [Fact]
    public void Combat_alerts_fire_from_the_fixture()
    {
        var alerts = new ScAlertMonitor();
        var raised = TelemetryFixtures.Replay("combat").SelectMany(s => alerts.Update(s)).Select(a => a.Kind).ToList();
        Assert.Contains(ScAlertKind.MissileWarning, raised);
        Assert.Contains(ScAlertKind.ShieldsDown, raised);
    }
}

public class PresenceTests
{
    private static ScTelemetrySnapshot One(TelemetryStreamResponse f) => new ScTelemetryState().Apply(f, DateTimeOffset.Now);

    [Fact]
    public void Optional_vehicle_values_not_sent_are_null()
    {
        var s = One(new TelemetryStreamResponse
        {
            Header = new FrameHeader { Sequence = 1 },
            Vehicle = new VehicleFrame { State = new VehicleState { ClassName = "X", Flight = new VehicleFlight { State = new VehicleFlightState(), Instruments = new VehicleFlightInstruments { HydrogenFuel = 0.5f } } } },
        });
        var v = s.Vehicle!;
        Assert.Null(v.Health);
        Assert.Null(v.QuantumFuel);
        Assert.Null(v.Altitude);
        Assert.Null(v.Shields);
        Assert.Null(v.GearState);
        Assert.Null(v.Gear);
        Assert.Null(v.QuantumTravel);
        Assert.Null(v.MasterModeKind);
        Assert.Null(v.Annunciators);
        Assert.Null(v.DoorState);
        Assert.Null(v.GMeter);
        Assert.Equal(ScVehicleType.Unknown, v.VehicleType);
        Assert.Equal(0.5f, v.HydrogenFuel);
    }

    [Fact]
    public void Without_flight_instruments_fuel_and_radar_altitude_are_null()
    {
        var v = One(new TelemetryStreamResponse
        {
            Header = new FrameHeader { Sequence = 1 },
            Vehicle = new VehicleFrame { State = new VehicleState { ClassName = "X" } },
        }).Vehicle!;
        Assert.Null(v.HydrogenFuel);
        Assert.Null(v.RadarAltitude);
    }

    [Theory]
    [InlineData(float.MaxValue)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NaN)]
    [InlineData(1_000_000f)]
    [InlineData(-2_000_000f)]
    public void The_space_altitude_sentinel_reads_as_in_space(float sentinel)
    {
        var v = One(new TelemetryStreamResponse
        {
            Header = new FrameHeader { Sequence = 1 },
            Vehicle = new VehicleFrame { State = new VehicleState { ClassName = "X", Flight = new VehicleFlight
            {
                Instruments = new VehicleFlightInstruments { Altitude = sentinel, RadarAltitude = sentinel },
            } } },
        }).Vehicle!;
        Assert.Null(v.Altitude);
        Assert.Null(v.RadarAltitude);
    }

    [Fact]
    public void A_real_altitude_is_kept()
    {
        var v = One(new TelemetryStreamResponse
        {
            Header = new FrameHeader { Sequence = 1 },
            Vehicle = new VehicleFrame { State = new VehicleState { ClassName = "X", Flight = new VehicleFlight
            {
                Instruments = new VehicleFlightInstruments { Altitude = 999_999f, RadarAltitude = 0f },
            } } },
        }).Vehicle!;
        Assert.Equal(999_999f, v.Altitude);
        Assert.Equal(0f, v.RadarAltitude);
    }

    [Fact]
    public void Zero_sentinels_read_as_unknown()
    {
        var s = One(new TelemetryStreamResponse
        {
            Header = new FrameHeader { Sequence = 1 },
            Game = new GameFrame { Debug = new GameDebugInfo { Fps = 30 } },
            Actor = new ActorFrame
            {
                State = new ActorState { OperatorMode = ActorOperatorMode.Unspecified, Location = new ActorLocation() },
                Vitals = new ActorVitals { IntoxicationLevel = 9 },
            },
        });
        var a = s.Actor!;
        Assert.Null(a.OperatorMode);
        Assert.Null(a.PlayerName);
        Assert.Null(a.KnownBalance);
        Assert.Null(a.Location);
        Assert.Null(a.TrackedContract);
        Assert.Equal(ScIntoxication.Overdosed, a.IntoxicationLevel);
        Assert.Equal(ScGameState.Unknown, s.Game!.State);
        Assert.Null(s.Game.GameMode);
        Assert.Null(s.Game.Debug!.GpuMs);
        Assert.Null(s.Game.Debug.Vram);
        Assert.Null(s.Game.Debug.Network);
        Assert.Null(s.Game.Debug.Server);
        Assert.Null(s.Game.Debug.ShardId);
        Assert.Null(s.Game.Debug.UniverseTime);
        Assert.Null(s.Header!.GameTime);
    }

    [Fact]
    public void Official_frames_are_complete_legacy_frames_merge()
    {
        var vehicle = new VehicleFrame { State = new VehicleState { ClassName = "X" } };
        var official = new ScTelemetryState();
        official.Apply(new TelemetryStreamResponse { Header = new FrameHeader { Sequence = 1 }, Vehicle = vehicle, Turret = new TurretFrame { LightAmplification = true },
            Weapons = new WeaponsFrame(), ForceFeedback = new ForceFeedbackFrame { Gunfire = 0.5f } }, DateTimeOffset.Now);
        Assert.True(official.Current.Turret!.LightAmplification);
        Assert.Equal(0.5f, official.Current.ForceFeedback!.Gunfire);
        var next = official.Apply(new TelemetryStreamResponse { Header = new FrameHeader { Sequence = 2 }, Game = new GameFrame { State = GameState.InGame } }, DateTimeOffset.Now);
        Assert.Null(next.Vehicle);
        Assert.Null(next.Weapons);
        Assert.Null(next.Turret);
        Assert.Null(next.ForceFeedback);
        // The game frame is kept until replaced.
        Assert.Equal(ScGameState.InGame, official.Apply(new TelemetryStreamResponse { Header = new FrameHeader { Sequence = 3 } }, DateTimeOffset.Now).Game!.State);

        var legacy = new ScTelemetryState();
        legacy.Apply(new TelemetryStreamResponse { Vehicle = vehicle }, DateTimeOffset.Now);
        Assert.NotNull(legacy.Apply(new TelemetryStreamResponse(), DateTimeOffset.Now).Vehicle);
    }

    [Fact]
    public void Flight_setting_tri_state()
    {
        Assert.Equal(ScAvailability.NotInstalled, ScTelemetryMapper.Map((Availability?)null));
        Assert.Equal(ScAvailability.NotInstalled, ScTelemetryMapper.Map(new Availability { Active = true }));
        Assert.Equal(ScAvailability.Off, ScTelemetryMapper.Map(new Availability { Enabled = true }));
        Assert.Equal(ScAvailability.On, ScTelemetryMapper.Map(new Availability { Enabled = true, Active = true }));
    }
}

public class ContractLatchTests
{
    private static ActorContract C(uint revision, string? title = null)
        => title is null ? new ActorContract { Revision = revision } : new ActorContract { Revision = revision, Details = new ContractDetails { Title = title } };

    [Fact]
    public void Keeps_details_for_their_revision_and_clears_on_untrack()
    {
        var latch = new ScContractLatch();
        latch.Apply(C(1));
        Assert.True(latch.Current!.DetailsPending);
        latch.Apply(C(1, "Bounty"));
        Assert.Equal("Bounty", latch.Current!.Details!.Title);
        var kept = latch.Current;
        latch.Apply(C(1));
        Assert.Same(kept, latch.Current); // unchanged: no new record each frame
        latch.Apply(C(2));
        Assert.True(latch.Current!.DetailsPending);
        Assert.Equal(2u, latch.Current.Revision);
        latch.Apply(C(2, "Bounty II"));
        Assert.Equal("Bounty II", latch.Current!.Details!.Title);
        latch.Apply(C(0));
        Assert.Null(latch.Current);
        latch.Apply(C(3, "Delivery"));
        latch.Apply(null);
        Assert.Null(latch.Current);
        latch.Apply(C(3));
        Assert.True(latch.Current!.DetailsPending); // re-tracked: the game sends the details again
    }

    [Fact]
    public void An_actor_frame_without_state_keeps_the_contract()
    {
        var s = new ScTelemetryState();
        s.Apply(new TelemetryStreamResponse { Actor = new ActorFrame { State = new ActorState { TrackedContract = C(5, "Haul") } } }, DateTimeOffset.Now);
        var snap = s.Apply(new TelemetryStreamResponse { Actor = new ActorFrame { Vitals = new ActorVitals { HeartRate = 80 } } }, DateTimeOffset.Now);
        Assert.Equal("Haul", snap.Actor!.TrackedContract!.Details!.Title);
        Assert.Equal(80, snap.Actor.HeartRate);
    }
}

public class AlertPauseTests
{
    [Fact]
    public void Alerts_hold_while_loading()
    {
        var alerts = new ScAlertMonitor();
        var low = new ScActor(new ScGauge(5, 100), null, null, null, null, 0, 0, "", "", "", 0, 0, false);
        var loading = new ScTelemetrySnapshot(null, low, [], 1, DateTimeOffset.Now) { Game = new ScGameInfo(ScGameState.Loading, false, null) };
        Assert.Empty(alerts.Update(loading));
        Assert.Contains(alerts.Update(loading with { Game = new ScGameInfo(ScGameState.InGame, false, null) }), a => a.Kind == ScAlertKind.HealthLow);
    }
}
