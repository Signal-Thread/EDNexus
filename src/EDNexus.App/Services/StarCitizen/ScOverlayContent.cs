using System.Globalization;
using EDNexus.Core.Overlay;
using StarCitizen.GameLog;
using StarCitizen.Telemetry;

namespace EDNexus.App.Services.StarCitizen;

/// <summary>
/// EXPERIMENTAL. Pure function that turns Star Citizen's live telemetry and Game.log session into the
/// overlay's <see cref="OverlayContent"/>, as a generic <see cref="OverlayPanel"/>, so Star Citizen mode
/// reuses the Elite overlay window, its focus rule and its change detection. Lives in the app because
/// EDNexus.Core does not reference the Star Citizen libraries.
/// </summary>
public static class ScOverlayContent
{
    /// <summary>Star Citizen's client process name (without <c>.exe</c>), for the overlay's "game in front" rule.</summary>
    public static readonly IReadOnlyList<string> GameProcessNames = ["StarCitizen"];

    /// <summary>The panel heading.</summary>
    public const string Title = "STAR CITIZEN";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <param name="snapshot">The latest telemetry, or null when telemetry is not running.</param>
    /// <param name="session">What Game.log has told us this session, or null when it is not followed.</param>
    /// <param name="alerts">Transient alert lines (newest first) to flash at the top, e.g. from <see cref="ScOverlayAlerts.Current"/>.</param>
    /// <param name="showNetwork">Add a ping and server FPS row (when the game sends its debug statistics).</param>
    public static OverlayContent Build(ScTelemetrySnapshot? snapshot, StarCitizenSession? session, IReadOnlyList<string>? alerts = null,
        bool showNetwork = false)
        => OverlayContent.Empty with { Panel = BuildPanel(snapshot, session, alerts, showNetwork) };

    /// <summary>The panel alone; see <see cref="Build"/>.</summary>
    public static OverlayPanel BuildPanel(ScTelemetrySnapshot? snapshot, StarCitizenSession? session, IReadOnlyList<string>? alerts = null,
        bool showNetwork = false)
    {
        var rows = new List<OverlayPanelRow>();
        var title = Title;

        foreach (var alert in alerts ?? [])
        {
            if (!string.IsNullOrWhiteSpace(alert)) rows.Add(new OverlayPanelRow(alert.Trim(), OverlayEmphasis.Alert));
        }

        if (snapshot?.Vehicle is { } vehicle)
        {
            var name = vehicle.Name is { Length: > 0 } n ? n : ScNames.Ship(vehicle.ClassName);
            if (!string.IsNullOrWhiteSpace(name)) title = $"{Title} · {name.ToUpperInvariant()}";
            AddShip(rows, vehicle, snapshot.Weapons);
        }
        else if (snapshot?.Actor is { } actor)
        {
            AddOnFoot(rows, actor);
        }
        else if (snapshot is null || snapshot.Frames == 0)
        {
            rows.Add(new OverlayPanelRow("Waiting for telemetry", OverlayEmphasis.Dim));
        }

        if (showNetwork && snapshot?.Game?.Debug is { } debug) AddNetwork(rows, debug);
        AddWhereabouts(rows, session);
        return new OverlayPanel(title, rows);
    }

    /// <summary>"Ping 42 ms · Server 28 fps": red under 10 server FPS, amber under 20 or at 200 ms ping and above.</summary>
    private static void AddNetwork(List<OverlayPanelRow> rows, ScDebugInfo d)
    {
        var parts = new List<string>(2);
        if (d.Network is { } n) parts.Add($"Ping {Finite(n.PingMs).ToString("0", Inv)} ms");
        if (d.Server is { } s) parts.Add($"Server {Finite(s.Fps).ToString("0", Inv)} fps");
        if (parts.Count == 0) return;
        var fps = d.Server?.Fps ?? 0;
        var emphasis = fps is > 0 and < 10 ? OverlayEmphasis.Bad
            : fps is > 0 and < 20 || d.Network?.PingMs >= 200 ? OverlayEmphasis.Warning
            : OverlayEmphasis.Normal;
        rows.Add(new OverlayPanelRow(string.Join(" · ", parts), emphasis));
    }

    private static void AddShip(List<OverlayPanelRow> rows, ScVehicle v, ScWeapons? weapons)
    {
        if (v.Health is { } hull) rows.Add(Gauge("HULL", hull));
        if (v.Shields is { } shields) rows.Add(Gauge("SHIELDS", shields));
        if (v.HydrogenFuel is { } h2) rows.Add(Gauge("H2", h2, warnBelow: 0.3, badBelow: 0.15));
        if (v.QuantumFuel is { } qt) rows.Add(Gauge("QT", qt, warnBelow: 0.3, badBelow: 0.15));

        var flight = new List<string>(3);
        flight.Add(v.IsLanded ? "Landed" : $"{Finite(v.Speed).ToString("N0", Inv)} m/s");
        if (v.MasterMode is { Length: > 0 } mode)
            flight.Add(v.MasterModeSpooled == true ? $"{mode.ToUpperInvariant()} (spooled)" : mode.ToUpperInvariant());
        rows.Add(new OverlayPanelRow(string.Join(" · ", flight)));

        // Major lights first and red; minor ones amber. Sorted so the line does not reshuffle between frames.
        var major = v.Warnings.Where(w => w.Value is ScWarning.Major or ScWarning.MajorFlashing)
            .Select(w => w.Key).Order(StringComparer.Ordinal).ToList();
        var minor = v.Warnings.Where(w => w.Value is ScWarning.Minor or ScWarning.MinorFlashing)
            .Select(w => w.Key).Order(StringComparer.Ordinal).ToList();
        if (major.Count > 0) rows.Add(new OverlayPanelRow("▲ " + string.Join("  ", major), OverlayEmphasis.Bad));
        if (minor.Count > 0) rows.Add(new OverlayPanelRow("△ " + string.Join("  ", minor), OverlayEmphasis.Warning));

        if (weapons is { } w && (w.Decoys is not null || w.Noise is not null))
        {
            var parts = new List<string>(2);
            if (w.Decoys is { } d) parts.Add($"Decoys {d.ToString(Inv)}");
            if (w.Noise is { } nz) parts.Add($"Noise {nz.ToString(Inv)}");
            var empty = w.Decoys == 0 || w.Noise == 0;
            rows.Add(new OverlayPanelRow(string.Join(" · ", parts), empty ? OverlayEmphasis.Warning : OverlayEmphasis.Normal));
        }
    }

    private static void AddOnFoot(List<OverlayPanelRow> rows, ScActor a)
    {
        if (a.Health?.Fraction is { } health) rows.Add(Gauge("HEALTH", health));
        if (a.Oxygen?.Fraction is { } oxygen) rows.Add(Gauge("O2", oxygen));
        // Which way hunger and thirst count is not documented, so they are drawn without a judgement.
        if (a.Hunger?.Fraction is { } hunger) rows.Add(Gauge("HUNGER", hunger, OverlayEmphasis.Normal));
        if (a.Thirst?.Fraction is { } thirst) rows.Add(Gauge("THIRST", thirst, OverlayEmphasis.Normal));
        if (a.BodyTemperature is { } bt && float.IsFinite(bt.Current))
            rows.Add(new OverlayPanelRow($"Body {bt.Current.ToString("0.#", Inv)} °C"));
        if (float.IsFinite(a.Radiation) && a.Radiation > 0)
            rows.Add(new OverlayPanelRow($"Radiation {a.Radiation.ToString("0.##", Inv)}", OverlayEmphasis.Warning));
    }

    private static void AddWhereabouts(List<OverlayPanelRow> rows, StarCitizenSession? s)
    {
        if (s is null) return;

        if (s.QuantumDestination is { Length: > 0 } dest)
            rows.Add(new OverlayPanelRow($"{Place(s.Location)} → {ScNames.Location(dest)}"));
        else if (s.Location is { Length: > 0 })
            rows.Add(new OverlayPanelRow(Place(s.Location)));

        var zone = new List<string>(3);
        if (s.Jurisdiction is { Length: > 0 } j) zone.Add(j);
        if (s.InArmistice == true) zone.Add("Armistice");
        if (s.InMonitoredSpace == false) zone.Add("Unmonitored");
        if (zone.Count > 0)
            rows.Add(new OverlayPanelRow(string.Join(" · ", zone), s.InArmistice == true ? OverlayEmphasis.Good : OverlayEmphasis.Normal));

        var count = s.ActiveContracts.Count;
        rows.Add(new OverlayPanelRow(count == 1 ? "1 active contract" : $"{count.ToString(Inv)} active contracts", OverlayEmphasis.Dim));
    }

    private static string Place(string? code) => ScNames.Location(code) is { Length: > 0 } p ? p : "—";

    /// <summary>A gauge coloured by how full it is: red at or below <paramref name="badBelow"/>, amber at or below <paramref name="warnBelow"/>.</summary>
    private static OverlayPanelRow Gauge(string label, double fraction, double warnBelow = 0.5, double badBelow = 0.25)
    {
        var f = Math.Clamp(Finite(fraction), 0, 1);
        var emphasis = f <= badBelow ? OverlayEmphasis.Bad : f <= warnBelow ? OverlayEmphasis.Warning : OverlayEmphasis.Good;
        return Gauge(label, f, emphasis);
    }

    private static OverlayPanelRow Gauge(string label, double fraction, OverlayEmphasis emphasis)
    {
        var f = Math.Clamp(Finite(fraction), 0, 1);
        // Rounded to the percent it shows, so the snapshot only changes when the HUD would.
        var pct = Math.Round(f * 100);
        return new OverlayPanelRow(label, emphasis, pct / 100, $"{pct.ToString("0", Inv)}%");
    }

    private static double Finite(double value) => double.IsFinite(value) ? value : 0;
}
