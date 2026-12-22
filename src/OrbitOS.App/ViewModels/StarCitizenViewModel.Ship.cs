using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.ViewModels;

/// <summary>One light on the ship's warning panel, as the Flight card draws it.</summary>
/// <param name="Label">Panel label: PWR, WPN, THR, SHLD, COOL, QDRV, RADR, PROX, HIT, MISL.</param>
/// <param name="IsMajor">Lit red (major).</param>
/// <param name="IsMinor">Lit amber (minor).</param>
/// <param name="IsOff">Switched off (the system is off), drawn dim.</param>
/// <param name="IsFlashing">Flashing rather than steady.</param>
/// <param name="Tip">Tooltip and accessible name, e.g. "MISL: major, flashing".</param>
public sealed record ScAnnunciatorLamp(string Label, bool IsMajor, bool IsMinor, bool IsOff, bool IsFlashing, string Tip);

/// <summary>One installed flight-control switch, as the IFCS row draws it.</summary>
/// <param name="Name">Display name; coupled flight reads "Decoupled" when off.</param>
/// <param name="IsOn">The assist is active.</param>
/// <param name="NeedsAttention">An off state worth noticing (decoupled, G-safe off): drawn amber.</param>
public sealed record ScIfcsSwitch(string Name, bool IsOn, bool NeedsAttention);

// The ship view (#380): warning panel, IFCS switches, boost, g-meter, VTOL and doors on the Flight card, and the
// weapon summary and countermeasure warning on the Combat card. Filled from the latest telemetry snapshot on
// every Refresh; nothing here keeps state beyond the last frame.
public sealed partial class StarCitizenViewModel
{
    private string _lampsKey = "", _ifcsKey = "";

    /// <summary>Every warning light in panel order; empty when the ship sent no warning panel.</summary>
    public ObservableCollection<ScAnnunciatorLamp> AnnunciatorLamps { get; } = new();

    /// <summary>The flight-control switches the ship has installed, in the in-game order.</summary>
    public ObservableCollection<ScIfcsSwitch> IfcsSwitches { get; } = new();

    [ObservableProperty] private bool _hasAnnunciators;
    [ObservableProperty] private bool _hasIfcs;
    [ObservableProperty] private bool _hasBoost;
    [ObservableProperty] private string _boost = None;
    /// <summary>Boost reserves 0..1 for the bar.</summary>
    [ObservableProperty] private double _boostFraction;
    [ObservableProperty] private bool _boostCritical;
    [ObservableProperty] private string _gLoad = None;
    [ObservableProperty] private string _vtolAndDoors = None;

    // --- combat card additions
    [ObservableProperty] private string _weaponsReady = None;
    [ObservableProperty] private bool _countermeasuresLow;
    [ObservableProperty] private string _turret = "";

    private void ShowShip(ScTelemetrySnapshot? snap)
    {
        var v = snap?.Vehicle;
        var lamps = v?.Annunciators is { } panel ? Lamps(panel) : [];
        HasAnnunciators = lamps.Count > 0;
        Sync(AnnunciatorLamps, lamps, ref _lampsKey);

        var ifcs = v?.FlightSettings is { } fs ? Switches(fs) : [];
        HasIfcs = ifcs.Count > 0;
        Sync(IfcsSwitches, ifcs, ref _ifcsKey);

        if (v?.Boost is { } b)
        {
            HasBoost = true;
            BoostFraction = Math.Clamp(Finite(b.Reserves), 0, 1);
            BoostCritical = b.Critical;
            var state = b.Critical ? "critical" : b.Engaged ? $"engaged, {Pct(b.Output)} output" : "ready";
            Boost = $"{Pct(b.Reserves)} · {state}";
        }
        else
        {
            HasBoost = false;
            BoostFraction = 0;
            BoostCritical = false;
            Boost = None;
        }

        GLoad = v?.GMeter is { } g
            ? g.Max > 0 ? $"{G(g.Current)} (peak {G(g.Max)})" : G(g.Current)
            : None;
        VtolAndDoors = v is null ? None : VtolDoors(v);

        var w = snap?.Weapons;
        WeaponsReady = w is null ? None : ReadySummary(w);
        CountermeasuresLow = _alerts.Active.Any(a => a.Kind == ScAlertKind.CountermeasuresLow);
        Turret = snap?.Turret is { } t ? "Manning a turret" + (t.LightAmplification ? " · night vision on" : "") : "";
    }

    /// <summary>The ten lights in panel order; a light the game reports as unknown is left out.</summary>
    internal static List<ScAnnunciatorLamp> Lamps(ScAnnunciators panel)
    {
        var lamps = new List<ScAnnunciatorLamp>(10);
        foreach (var (label, state) in panel.All)
        {
            if (state == ScAnnunciatorState.Unknown) continue;
            var major = state is ScAnnunciatorState.MajorOn or ScAnnunciatorState.MajorFlashing;
            var minor = state is ScAnnunciatorState.MinorOn or ScAnnunciatorState.MinorFlashing;
            var flashing = state is ScAnnunciatorState.MajorFlashing or ScAnnunciatorState.MinorFlashing;
            var words = state switch
            {
                ScAnnunciatorState.Nominal => "nominal",
                ScAnnunciatorState.Off => "off",
                _ => (major ? "major" : "minor") + (flashing ? ", flashing" : ""),
            };
            lamps.Add(new ScAnnunciatorLamp(label, major, minor, state == ScAnnunciatorState.Off, flashing, $"{label}: {words}"));
        }
        return lamps;
    }

    /// <summary>The installed IFCS switches (enabled=false means not installed), in the in-game order.</summary>
    internal static List<ScIfcsSwitch> Switches(ScFlightSettings s)
    {
        var list = new List<ScIfcsSwitch>(12);
        void Add(string name, ScAvailability a, bool attentionWhenOff = false, string? offName = null)
        {
            if (a == ScAvailability.NotInstalled) return;
            var on = a == ScAvailability.On;
            list.Add(new ScIfcsSwitch(on ? name : offName ?? name, on, attentionWhenOff && !on));
        }
        Add("Coupled", s.Coupled, attentionWhenOff: true, offName: "Decoupled");
        Add("ESP", s.Esp);
        Add("Gravity comp", s.GravityCompensation);
        Add("G-safe", s.GSafe, attentionWhenOff: true);
        Add("Cruise", s.Cruise);
        Add("Speed limiter", s.SpeedLimiter);
        Add("Proximity assist", s.ProximityAssist);
        Add("Landing assist", s.ProximityAssistLanding);
        Add("Stability", s.Stability);
        Add("Core", s.Core);
        Add("Wind comp", s.WindCompensation);
        Add("Command", s.CommandBehaviour);
        return list;
    }

    /// <summary>"3 of 4 ready · 4 powered · 2 in group"; counts only, the per-weapon lines carry the names.</summary>
    internal static string ReadySummary(ScWeapons w)
    {
        var total = w.Weapons.Count;
        if (total == 0) return "No weapons reported";
        var ready = w.Weapons.Count(x => x.Ready);
        var powered = w.Weapons.Count(x => x.Powered);
        var parts = new List<string> { $"{ready.ToString(Inv)} of {total.ToString(Inv)} ready" };
        if (powered != ready) parts.Add($"{powered.ToString(Inv)} powered");
        var inGroup = w.Items.Count(x => x.InPreset);
        if (inGroup > 0 && inGroup != total) parts.Add($"{inGroup.ToString(Inv)} in group");
        return string.Join(" · ", parts);
    }

    private static string VtolDoors(ScVehicle v)
    {
        var parts = new List<string>(2);
        if (v.VtolState is { } vtol && vtol != ScDeployment.Unknown) parts.Add("VTOL " + vtol.ToString().ToLowerInvariant());
        if (v.DoorState is { } d)
        {
            var open = d.Open switch { ScDoorOpenState.Open => "Doors open", ScDoorOpenState.Closed => "Doors closed", _ => "Doors" };
            var locked = d.Lock switch { ScDoorLockState.Locked => ", locked", ScDoorLockState.Unlocked => ", unlocked", _ => "" };
            if (d.Open != ScDoorOpenState.Unknown || d.Lock != ScDoorLockState.Unknown) parts.Add(open + locked);
        }
        return parts.Count > 0 ? string.Join(" · ", parts) : None;
    }

    private static string G(float g) => $"{Finite(g).ToString("0.0", Inv)} G";

    private static double Finite(double v) => double.IsFinite(v) ? v : 0;

    /// <summary>Like <c>SyncLines</c>, for record rows: the collection is only rebuilt when a row changed.</summary>
    private static void Sync<T>(ObservableCollection<T> target, List<T> rows, ref string key) where T : notnull
    {
        var k = string.Join('\n', rows);
        if (k == key) return;
        key = k;
        target.Clear();
        foreach (var r in rows) target.Add(r);
    }
}
