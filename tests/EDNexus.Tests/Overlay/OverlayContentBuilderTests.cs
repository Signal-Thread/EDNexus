using System.Collections.Generic;
using EDNexus.Core.Carrier;
using EDNexus.Core.Colonisation;
using EDNexus.Core.Exobio;
using SignalThread.Elite.Journal;
using EDNexus.Core.Overlay;
using EDNexus.Core.Routes;
using EDNexus.Core.Settings;
using EDNexus.Core.State;
using Xunit;

namespace EDNexus.Tests.Overlay;

public class OverlayContentBuilderTests
{
    [Fact]
    public void Empty_state_produces_empty_content()
    {
        var state = new CommanderState();

        var content = OverlayContentBuilder.Build(state, currentBodySignals: null, activeSite: null, route: null);

        Assert.Null(content.StarSystem);
        Assert.Null(content.NextJumpSystem);
        Assert.Equal(0, content.FuelPercent);
        Assert.False(content.FuelLow);
        Assert.False(content.HasBioSignals);
        Assert.False(content.HasColonisationShortfall);
    }

    [Fact]
    public void Fuel_low_flips_once_capacity_and_main_are_known()
    {
        var state = new CommanderState { FuelCapacity = 32, FuelMain = 6, HasFuelReading = true };

        var content = OverlayContentBuilder.Build(state, null, null, null);

        Assert.True(content.FuelLow);
        Assert.Equal(6.0 / 32.0, content.FuelPercent, precision: 4);
    }

    [Fact]
    public void Fuel_the_game_has_not_reported_is_unknown_rather_than_low()
    {
        var content = OverlayContentBuilder.Build(new CommanderState { FuelCapacity = 32 }, null, null, null);

        Assert.Null(content.FuelMain);
        Assert.False(content.FuelLow);
    }

    [Fact]
    public void Fuel_above_threshold_is_not_low()
    {
        var state = new CommanderState { FuelCapacity = 32, FuelMain = 20, HasFuelReading = true };

        var content = OverlayContentBuilder.Build(state, null, null, null);

        Assert.False(content.FuelLow);
    }

    [Fact]
    public void Bio_signals_surface_only_when_current_body_has_any()
    {
        var state = new CommanderState();
        var noSignals = new BodyBioSignals(new BodyKey(1, 2), "Some Body", 0, System.Array.Empty<BioGenus>(), false);

        var content = OverlayContentBuilder.Build(state, noSignals, null, null);

        Assert.False(content.HasBioSignals);
        Assert.Null(content.BioSignalBody);

        var withSignals = new BodyBioSignals(new BodyKey(1, 2), "Some Body", 3, System.Array.Empty<BioGenus>(), true);
        var content2 = OverlayContentBuilder.Build(state, withSignals, null, null);

        Assert.True(content2.HasBioSignals);
        Assert.Equal("Some Body", content2.BioSignalBody);
        Assert.Equal(3, content2.BioSignalCount);
    }

    [Fact]
    public void Colonisation_shortfall_is_sorted_worst_first_and_capped()
    {
        var state = new CommanderState();
        var resources = new List<ColonisationResource>
        {
            new("Aluminium", "aluminium", Required: 100, Provided: 90, Payment: 100),   // 10 remaining
            new("Steel", "steel", Required: 200, Provided: 0, Payment: 100),            // 200 remaining
            new("Titanium", "titanium", Required: 50, Provided: 50, Payment: 100),      // complete — excluded
        };
        var site = new ColonisationSite { MarketId = 1, Resources = resources };

        var content = OverlayContentBuilder.Build(state, null, site, null);

        Assert.True(content.HasColonisationShortfall);
        Assert.Equal(2, content.ColonisationShortfalls.Count);
        Assert.Equal("Steel", content.ColonisationShortfalls[0].Name);      // biggest shortfall first
        Assert.Equal(200, content.ColonisationShortfalls[0].Remaining);
        Assert.Equal("Aluminium", content.ColonisationShortfalls[1].Name);
    }

    [Fact]
    public void Colonisation_shortfall_accounts_for_cargo_already_aboard()
    {
        var state = new CommanderState();
        state.Cargo["aluminium"] = 10;   // fully covers the 10-ton shortfall
        var resources = new List<ColonisationResource>
        {
            new("Aluminium", "aluminium", Required: 100, Provided: 90, Payment: 100),
        };
        var site = new ColonisationSite { MarketId = 1, Resources = resources };

        var content = OverlayContentBuilder.Build(state, null, site, null);

        Assert.False(content.HasColonisationShortfall);
    }

    [Fact]
    public void Next_jump_reads_the_saved_route_hop_at_step_index()
    {
        var state = new CommanderState();
        var route = new RouteSettings
        {
            StepIndex = 1,
            Hops = new List<SavedRouteHop>
            {
                new() { System = "Sol" },
                new() { System = "Deciat" },
                new() { System = "Maia" },
            },
        };

        var content = OverlayContentBuilder.Build(state, null, null, route);

        Assert.Equal("Deciat", content.NextJumpSystem);
    }

    [Fact]
    public void Next_jump_on_a_carrier_route_follows_the_carrier_not_the_route_stepper()
    {
        // The Route card's stepper is never moved by a carrier arriving, so on a fleet-carrier route
        // the overlay must point where the Carrier card does: the waypoint after the one reached.
        var bus = new JournalEventBus();
        var state = new CommanderState();
        var route = new RouteSettings
        {
            From = "Sol",
            To = "Maia",
            Mode = nameof(RouteMode.FleetCarrier),
            StepIndex = 1,
            Hops = new List<SavedRouteHop>
            {
                new() { System = "Sol" },
                new() { System = "Deciat" },
                new() { System = "Maia" },
            },
        };
        var progress = new CarrierRouteProgress(bus, state);
        progress.SetRoute(CarrierRouteProgress.FromSaved(route));
        progress.Arrived("Deciat");

        var content = OverlayContentBuilder.Build(state, null, null, route, carrierRoute: progress);
        Assert.Equal("Maia", content.NextJumpSystem);

        progress.Arrived("Maia");
        Assert.Null(OverlayContentBuilder.Build(state, null, null, route, carrierRoute: progress).NextJumpSystem);
    }

    [Fact]
    public void Next_jump_is_null_without_a_saved_route()
    {
        var state = new CommanderState();

        Assert.Null(OverlayContentBuilder.Build(state, null, null, null).NextJumpSystem);
        Assert.Null(OverlayContentBuilder.Build(state, null, null, new RouteSettings()).NextJumpSystem);
    }

    // --- Exobiology hint. ---

    private static BioSpecies Tectonicas => ExobiologyCatalog.Default.SpeciesByName("Stratum Tectonicas")!;

    [Fact]
    public void A_sample_run_in_progress_shows_how_far_to_move()
    {
        var scan = new OrganicScan(new BodyKey(1, 2), "Some Body", Tectonicas, "Stratum Tectonicas", "Stratum",
            Samples: 2, System.DateTimeOffset.UtcNow, SampleDistanceMeters: 500);

        var content = OverlayContentBuilder.Build(new CommanderState(), null, null, null, scan);

        Assert.Equal("Sampling Stratum Tectonicas 2/3 · move 500 m", content.BioSignalDetail);
        Assert.False(content.HasBioSignals);   // the hint stands on its own
    }

    [Fact]
    public void A_finished_run_gives_way_to_the_top_candidate_on_the_body()
    {
        var stratum = ExobiologyCatalog.Default.Genera.First(g => g.Name == "Stratum");
        var prediction = new BioPrediction(Tectonicas, stratum, 500, Tectonicas.Value, Tectonicas.FirstLoggedValue, IsFirstDiscovery: true);
        var body = new BodyBioSignals(new BodyKey(1, 2), "Some Body", 2, System.Array.Empty<BioGenus>(), false,
            new[] { prediction });
        var done = new OrganicScan(new BodyKey(1, 2), "Some Body", Tectonicas, "Stratum Tectonicas", "Stratum",
            Samples: 3, System.DateTimeOffset.UtcNow, SampleDistanceMeters: 500);

        var content = OverlayContentBuilder.Build(new CommanderState(), body, null, null, done);

        Assert.Equal("Top candidate: Stratum Tectonicas · 500 m · ~95.1M cr", content.BioSignalDetail);
    }

    [Fact]
    public void A_mapped_body_without_physics_names_its_richest_genus()
    {
        var genera = ExobiologyCatalog.Default.Genera.Where(g => g.Name is "Bacterium" or "Tubus").ToList();
        var body = new BodyBioSignals(new BodyKey(1, 2), "Some Body", 2, genera, true);

        var content = OverlayContentBuilder.Build(new CommanderState(), body, null, null);

        Assert.Equal("Richest genus: Tubus · 800 m", content.BioSignalDetail);
    }

    [Fact]
    public void No_hint_without_a_run_or_anything_known_about_the_body()
    {
        var body = new BodyBioSignals(new BodyKey(1, 2), "Some Body", 3, System.Array.Empty<BioGenus>(), false);

        Assert.Null(OverlayContentBuilder.Build(new CommanderState(), body, null, null).BioSignalDetail);
        Assert.Null(OverlayContentBuilder.Build(new CommanderState(), null, null, null).BioSignalDetail);
    }

    private static readonly DateTimeOffset Departure = new(2026, 12, 5, 21, 9, 10, TimeSpan.Zero);

    [Fact]
    public void Booked_carrier_jump_counts_down_to_departure_in_whole_seconds()
    {
        var state = new CommanderState { CarrierPendingSystem = "Ga Gu", CarrierPendingDeparture = Departure };

        var carrier = OverlayContentBuilder.Build(state, null, null, null, now: Departure.AddSeconds(-192.4)).Carrier;

        Assert.Equal(new OverlayCarrierStatus(OverlayCarrierPhase.JumpScheduled, "Ga Gu", TimeSpan.FromSeconds(193)), carrier);
    }

    [Fact]
    public void Cooldown_starts_at_departure_even_before_the_journal_confirms_the_jump()
    {
        var state = new CommanderState { CarrierPendingSystem = "Ga Gu", CarrierPendingDeparture = Departure };

        var carrier = OverlayContentBuilder.Build(state, null, null, null, now: Departure.AddSeconds(30)).Carrier;

        Assert.Equal(new OverlayCarrierStatus(OverlayCarrierPhase.Cooldown, null, TimeSpan.FromSeconds(270)), carrier);
    }

    [Fact]
    public void Cooldown_runs_five_minutes_from_the_last_jump_then_clears()
    {
        var state = new CommanderState { CarrierLastJumpTime = Departure };

        var during = OverlayContentBuilder.Build(state, null, null, null, now: Departure.AddMinutes(4)).Carrier;
        var after = OverlayContentBuilder.Build(state, null, null, null, now: Departure.Add(OverlayContentBuilder.CarrierCooldown)).Carrier;

        Assert.Equal(new OverlayCarrierStatus(OverlayCarrierPhase.Cooldown, null, TimeSpan.FromMinutes(1)), during);
        Assert.Null(after);
    }

    [Fact]
    public void No_carrier_line_without_a_booking_or_recent_jump()
    {
        Assert.Null(OverlayContentBuilder.Build(new CommanderState(), null, null, null).Carrier);
    }

    [Fact]
    public void A_ticking_carrier_countdown_is_a_changed_snapshot()
    {
        var state = new CommanderState { CarrierPendingSystem = "Ga Gu", CarrierPendingDeparture = Departure };

        var a = OverlayContentBuilder.Build(state, null, null, null, now: Departure.AddSeconds(-10));
        var b = OverlayContentBuilder.Build(state, null, null, null, now: Departure.AddSeconds(-9));
        var c = OverlayContentBuilder.Build(state, null, null, null, now: Departure.AddSeconds(-8.5));

        Assert.False(a.SameAs(b));
        Assert.True(b.SameAs(c));
    }

    [Fact]
    public void A_low_ammo_warning_is_news_and_changes_the_snapshot()
    {
        var before = OverlayContentBuilder.Build(new CommanderState(), null, null, null);
        var after = OverlayContentBuilder.Build(new CommanderState(), null, null, null, ammo: new EDNexus.Core.Ship.AmmoWarning(true, "missiles empty", true));

        Assert.Contains("ammo:missiles empty", after.Cues());
        Assert.False(after.SameAs(before));
    }

    [Fact]
    public void Cues_change_with_the_news_and_not_with_running_figures()
    {
        var content = OverlayContent.Empty with
        {
            StarSystem = "Sol", FuelMain = 30, FuelCapacity = 32, CreditsPerHour = 1,
            Carrier = new OverlayCarrierStatus(OverlayCarrierPhase.JumpScheduled, "Achenar", System.TimeSpan.FromMinutes(9)),
        };
        var ticking = content with
        {
            FuelMain = 20, CreditsPerHour = 2, Carrier = content.Carrier! with { Remaining = System.TimeSpan.FromMinutes(1) },
        };
        Assert.Equal(content.Cues(), ticking.Cues());

        Assert.Contains("fuel-low", (content with { FuelMain = 5 }).Cues());
        Assert.Contains("system:Achenar", (content with { StarSystem = "Achenar" }).Cues());
        Assert.Empty(OverlayContent.Empty.Cues());
    }
}
