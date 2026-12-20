using CommunityToolkit.Mvvm.ComponentModel;
using StarCitizen.Telemetry;

namespace EDNexus.App.ViewModels;

/// <summary>How the ship's shield is split, as the telemetry reports it.</summary>
public enum ScShieldLayout
{
    /// <summary>No vehicle telemetry (e.g. the ship is only known from Game.log): shields unknown.</summary>
    Unknown,
    /// <summary>No shield controller.</summary>
    None,
    /// <summary>One face covering the whole ship.</summary>
    Bubble,
    /// <summary>Front and back faces.</summary>
    FrontBack,
    /// <summary>Front, back, left and right faces.</summary>
    Quadrant,
}

/// <summary>One number on the ship status display: a shield face or the hull.</summary>
/// <param name="Label">Short caption, e.g. "FRONT" or "HULL".</param>
/// <param name="Value">"87%", or "—" when unknown.</param>
/// <param name="Trend">"▼" taking damage, "▲" recovering, "" steady.</param>
/// <param name="IsWarn">At or below half: drawn amber.</param>
/// <param name="IsBad">At or below a quarter: drawn red.</param>
/// <param name="Tip">Tooltip and accessible name, e.g. "Front shield 87%, recovering".</param>
/// <param name="Detail">Hit points under the percentage, e.g. "≈ 1,240 / 5,600 HP"; "" when the ship's pool is unknown.</param>
public sealed record ScStatusReadout(string Label, string Value, string Trend, bool IsWarn, bool IsBad, string Tip, string Detail = "")
{
    /// <summary>There are hit points to show under the percentage.</summary>
    public bool HasDetail => Detail.Length > 0;

    /// <summary>A blank readout for a value the ship does not report.</summary>
    public static ScStatusReadout Empty(string label, string name) => new(label, Unknown, "", false, false, name + ": not reported");

    /// <summary>The ship does not report this value.</summary>
    public bool IsUnknown => Value == Unknown;

    private const string Unknown = "—";
}

/// <summary>One label / value row in the middle column of the combat console.</summary>
/// <param name="Label">Row caption, e.g. "IR signature".</param>
/// <param name="Value">The value, e.g. "9,200 (stock)".</param>
/// <param name="IsWarn">Drawn amber.</param>
public sealed record ScConsoleRow(string Label, string Value, bool IsWarn = false);

/// <summary>
/// Remembers when a value last fell or rose, so a readout can show "taking damage" or "recovering" for a moment
/// after the change instead of flickering with every frame.
/// </summary>
internal sealed class ScTrendTracker
{
    /// <summary>How long a fall or rise keeps its arrow.</summary>
    internal static readonly TimeSpan Hold = TimeSpan.FromSeconds(3);

    /// <summary>Changes smaller than this (a fraction of the whole) are noise.</summary>
    private const double Step = 0.002;

    private double? _last;
    private DateTimeOffset _fellAt = DateTimeOffset.MinValue, _roseAt = DateTimeOffset.MinValue;

    /// <summary>Record a reading (0..1, or null when unknown) and return the arrow to show.</summary>
    public string Update(double? value, DateTimeOffset now)
    {
        if (value is not { } v || !double.IsFinite(v))
        {
            _last = null;
            return "";
        }
        if (_last is { } last)
        {
            if (v <= last - Step) _fellAt = now;
            else if (v >= last + Step) _roseAt = now;
        }
        _last = v;
        // A fall wins over a rise in the same window: being hit matters more than the regeneration between hits.
        if (now - _fellAt < Hold) return "▼";
        if (now - _roseAt < Hold) return "▲";
        return "";
    }

    /// <summary>Forget the history (new vehicle, new connection).</summary>
    public void Reset()
    {
        _last = null;
        _fellAt = _roseAt = DateTimeOffset.MinValue;
    }
}

// The ship status display: the player's own ship drawn as an outline, with each shield face's percentage on its
// side and the hull percentage in the middle, like the top-left of the in-game HUD but numbers first. CIG's
// telemetry (SDK sc-5.0.4) reports per-face shields (1, 2 or 4 faces) and one overall health value; it has no
// per-section hull or armour and nothing about the target, so the display shows exactly that and says so.
public sealed partial class StarCitizenViewModel
{
    /// <summary>Shown where a target panel would be: the telemetry does not report targets.</summary>
    public const string TargetUnavailable = "Target data isn't in the game's telemetry yet. It will show here if CIG adds it.";

    private string _consoleKey = "";

    /// <summary>The console's middle column: live state first, then the ship's stock figures from the wiki.</summary>
    public System.Collections.ObjectModel.ObservableCollection<ScConsoleRow> ConsoleRows { get; } = new();

    private readonly ScTrendTracker[] _faceTrends = [new(), new(), new(), new()];
    private readonly ScTrendTracker _hullTrend = new(), _shieldTrend = new();
    private string? _statusShip;
    private long _statusFrames;

    [ObservableProperty] private ScShieldLayout _shieldLayout;
    [ObservableProperty] private ScStatusReadout _shieldFront = ScStatusReadout.Empty("FRONT", "Front shield");
    [ObservableProperty] private ScStatusReadout _shieldBack = ScStatusReadout.Empty("BACK", "Back shield");
    [ObservableProperty] private ScStatusReadout _shieldLeft = ScStatusReadout.Empty("LEFT", "Left shield");
    [ObservableProperty] private ScStatusReadout _shieldRight = ScStatusReadout.Empty("RIGHT", "Right shield");
    [ObservableProperty] private ScStatusReadout _hullReadout = ScStatusReadout.Empty("HULL", "Hull");
    [ObservableProperty] private ScStatusReadout _shieldTotal = ScStatusReadout.Empty("SHIELDS", "Shields");
    /// <summary>Why no hit points are shown (online lookups off); "" when they are, or when there is nothing to say.</summary>
    [ObservableProperty] private string _hpHint = "";
    /// <summary>Shield handling advice from the per-face readings (turn a stronger face toward the fire); "" when none.</summary>
    [ObservableProperty] private string _shieldAdvice = "";
    /// <summary>"Shield generators off" and the like; empty when the shield systems are powered.</summary>
    [ObservableProperty] private string _shieldPowerWarning = "";

    /// <summary>
    /// A red line when a combat power group is switched off, so the ship is not using all its power. The telemetry
    /// reports each group as on or off only, not how many pips each one has, so a partly filled group is not seen.
    /// </summary>
    [ObservableProperty] private string _powerWarning = "";

    /// <summary>The front readout has something to show (any shield layout).</summary>
    public bool ShowsFrontFace => ShieldLayout is ScShieldLayout.Bubble or ScShieldLayout.FrontBack or ScShieldLayout.Quadrant;
    /// <summary>The back readout has something to show (front/back or quadrant shields).</summary>
    public bool ShowsBackFace => ShieldLayout is ScShieldLayout.FrontBack or ScShieldLayout.Quadrant;
    /// <summary>The side readouts have something to show (quadrant shields).</summary>
    public bool ShowsSideFaces => ShieldLayout == ScShieldLayout.Quadrant;
    /// <summary>The ship has no shield controller.</summary>
    public bool HasNoShields => ShieldLayout == ScShieldLayout.None;
    /// <summary>No vehicle telemetry, so the shields are unknown (not absent).</summary>
    public bool ShieldsUnknown => ShieldLayout == ScShieldLayout.Unknown;
    /// <summary>Draw the shield as one ring.</summary>
    public bool IsBubbleShield => ShieldLayout == ScShieldLayout.Bubble;
    /// <summary>Draw the shield as two halves.</summary>
    public bool IsFrontBackShield => ShieldLayout == ScShieldLayout.FrontBack;
    /// <summary>Draw the shield as four quarters.</summary>
    public bool IsQuadrantShield => ShieldLayout == ScShieldLayout.Quadrant;

    partial void OnShieldLayoutChanged(ScShieldLayout value)
    {
        OnPropertyChanged(nameof(ShowsFrontFace));
        OnPropertyChanged(nameof(ShowsBackFace));
        OnPropertyChanged(nameof(ShowsSideFaces));
        OnPropertyChanged(nameof(HasNoShields));
        OnPropertyChanged(nameof(ShieldsUnknown));
        OnPropertyChanged(nameof(IsBubbleShield));
        OnPropertyChanged(nameof(IsFrontBackShield));
        OnPropertyChanged(nameof(IsQuadrantShield));
    }

    /// <summary>Per refresh: fill the ship status display from the latest snapshot.</summary>
    private void ShowShipStatus(ScTelemetrySnapshot? snap) => ShowShipStatus(snap, Clock());

    /// <inheritdoc cref="ShowShipStatus(ScTelemetrySnapshot?)"/>
    internal void ShowShipStatus(ScTelemetrySnapshot? snap, DateTimeOffset now)
    {
        var v = snap?.Vehicle;
        var ship = v is null ? null : v.ClassName + "|" + v.Name;
        var frames = snap?.Frames ?? 0;
        // Another ship (or none), a new connection (the frame count starts again) or a stalled stream: the last
        // reading says nothing about the next, so no arrows across the gap.
        var gap = ship != _statusShip || frames < _statusFrames || snap?.IsStale == true;
        _statusFrames = frames;
        if (gap)
        {
            _statusShip = ship;
            foreach (var t in _faceTrends) t.Reset();
            _hullTrend.Reset();
            _shieldTrend.Reset();
        }

        var faces = v?.ShieldFaces ?? [];
        ShieldLayout = v is null ? ScShieldLayout.Unknown : LayoutOf(v.Shields, faces.Count);

        // Hit points from the community wiki's specs for this ship class (only when online lookups are on). The
        // telemetry gives ratios only; the shield pool is assumed to split evenly across the faces.
        var specs = v is not null && string.Equals(_specsFor, SpecLookupKey(v.ClassName, null), StringComparison.Ordinal) ? _specs : null;
        double? shieldPool = specs?.ShieldHp is > 0 ? specs.ShieldHp : null;
        double? hullPool = specs?.HullHp is > 0 ? specs.HullHp : null;
        var faceCount = ShieldLayout switch { ScShieldLayout.Quadrant => 4, ScShieldLayout.FrontBack => 2, _ => 1 };
        var facePool = shieldPool / faceCount;
        HpHint = v is not null && specs is null && !_settings().UseCommunityData
            ? "Turn on online lookups in Settings to see shield and hull hit points."
            : "";

        HullReadout = Readout("HULL", "Hull", v?.Health, _hullTrend, now, hullPool);
        ShieldTotal = Readout("SHIELDS", "Shields", v?.Shields, _shieldTrend, now, shieldPool);

        switch (ShieldLayout)
        {
            case ScShieldLayout.Quadrant:
                ShieldFront = Readout("FRONT", "Front shield", faces[0], _faceTrends[0], now, facePool);
                ShieldBack = Readout("BACK", "Back shield", faces[1], _faceTrends[1], now, facePool);
                ShieldLeft = Readout("LEFT", "Left shield", faces[2], _faceTrends[2], now, facePool);
                ShieldRight = Readout("RIGHT", "Right shield", faces[3], _faceTrends[3], now, facePool);
                break;
            case ScShieldLayout.FrontBack:
                ShieldFront = Readout("FRONT", "Front shield", faces[0], _faceTrends[0], now, facePool);
                ShieldBack = Readout("BACK", "Back shield", faces[1], _faceTrends[1], now, facePool);
                break;
            case ScShieldLayout.Bubble:
                // One face, or a face count this display does not know: the overall level stands for the bubble.
                ShieldFront = Readout("SHIELD", "Shield", faces.Count == 1 ? faces[0] : v?.Shields, _faceTrends[0], now, shieldPool);
                break;
        }

        ShieldPowerWarning = v?.PowerGroups is { } p ? ShieldPower(p) : "";
        PowerWarning = v?.PowerGroups is { } pg ? UnusedPower(pg) : "";
        ShieldAdvice = !_settings().ShieldAdvice ? "" : ShieldLayout switch
        {
            ScShieldLayout.Quadrant => Advice([ShieldFront, ShieldBack, ShieldLeft, ShieldRight], faces),
            ScShieldLayout.FrontBack => Advice([ShieldFront, ShieldBack], faces),
            _ => "",
        };
        Sync(ConsoleRows, v is null ? [] : ConsoleRowsFor(v, snap?.Weapons, specs, ShieldPowerWarning), ref _consoleKey);
    }

    /// <summary>
    /// The middle column: master mode, shield and hull totals, weapons and countermeasures from the telemetry, then
    /// armour, signatures and cross section from the wiki's specs. Those are the ship's stock figures, not live
    /// readings: the telemetry reports no signatures, and components change them in game.
    /// </summary>
    internal static List<ScConsoleRow> ConsoleRowsFor(ScVehicle v, ScWeapons? w, StarCitizen.Community.Wiki.ScShipSpecs? specs, string shieldPower)
    {
        var rows = new List<ScConsoleRow>();
        if (v.MasterMode is { } mode) rows.Add(new("Master mode", v.MasterModeSpooled == false ? mode + " (spooling)" : mode));
        if (v.Shields is { } sh)
            rows.Add(new("Shields", Pct(sh) + (specs?.ShieldHp is > 0 and var shp ? $"  ≈ {Hp(sh * shp)} / {Hp(shp)} HP" : ""), shieldPower.Length > 0));
        if (v.Health is { } h)
            rows.Add(new("Hull", Pct(h) + (specs?.HullHp is > 0 and var hhp ? $"  ≈ {Hp(h * hhp)} / {Hp(hhp)} HP" : ""), h <= 0.5));
        if (w is not null)
        {
            rows.Add(new("Weapons", ReadySummary(w)));
            if (w.Decoys is not null || w.Noise is not null)
                rows.Add(new("Countermeasures", $"{Count(w.Decoys)} decoy · {Count(w.Noise)} noise"));
        }
        if (specs is null) return rows;
        if (specs.ArmorHp is > 0 and var armor) rows.Add(new("Armour (stock)", $"{Hp(armor)} HP"));
        if (specs.IrEmission is > 0 and var ir) rows.Add(new("IR signature (stock)", Hp(ir)));
        if (specs.EmIdle is > 0 || specs.EmMax is > 0)
            rows.Add(new("EM signature (stock)", specs.EmIdle is { } idle && specs.EmMax is { } max ? $"{Hp(idle)} idle · {Hp(max)} max" : Hp((specs.EmIdle ?? specs.EmMax)!.Value)));
        if (specs.CrossSection is > 0 and var cs) rows.Add(new("Cross section (stock)", Hp(cs)));
        return rows;
    }

    /// <summary>The layout for a face count: 4 quadrant, 2 front/back, anything else with a shield is one bubble.</summary>
    internal static ScShieldLayout LayoutOf(float? overall, int faceCount) => faceCount switch
    {
        >= 4 => ScShieldLayout.Quadrant,
        2 => ScShieldLayout.FrontBack,
        _ when faceCount > 0 || overall is not null => ScShieldLayout.Bubble,
        _ => ScShieldLayout.None,
    };

    /// <summary>One readout: the percentage, its arrow and its colour band.</summary>
    internal static ScStatusReadout Readout(string label, string name, double? fraction, ScTrendTracker trend, DateTimeOffset now,
        double? maxHp = null)
    {
        var f = fraction is { } x && double.IsFinite(x) ? Math.Clamp(x, 0, 1) : (double?)null;
        var arrow = trend.Update(f, now);
        if (f is not { } value) return ScStatusReadout.Empty(label, name);
        var text = Pct(value);
        var bad = value <= 0.25;
        var warn = !bad && value <= 0.5;
        var trendWords = arrow switch { "▼" => ", taking damage", "▲" => ", recovering", _ => "" };
        var detail = maxHp is { } max && double.IsFinite(max) && max > 0 ? $"≈ {Hp(value * max)} / {Hp(max)} HP" : "";
        var hpWords = detail.Length > 0 ? $" ({detail})" : "";
        return new ScStatusReadout(label, text, arrow, warn, bad, $"{name} {text}{hpWords}{trendWords}", detail);
    }

    /// <summary>Hit points for display: whole numbers with thousands separators.</summary>
    private static string Hp(double hp) => Math.Round(hp).ToString("N0", Inv);



    /// <summary>
    /// Advice from the face readings: when every face is at or below a quarter, break off so they can recharge; when a
    /// face at or below half is taking fire (falling) and another face is at least 25 points stronger, turn the stronger
    /// face toward the attacker. The telemetry has no enemy positions or face power allocation, so the advice is about
    /// manoeuvring only. Faces are in telemetry order, the readouts in the same order.
    /// </summary>
    internal static string Advice(IReadOnlyList<ScStatusReadout> readouts, IReadOnlyList<float> faces)
    {
        var n = Math.Min(readouts.Count, faces.Count);
        if (n < 2) return "";
        var values = Enumerable.Range(0, n).Select(i => double.IsFinite(faces[i]) ? Math.Clamp(faces[i], 0, 1) : 0).ToArray();
        if (values.All(x => x <= 0.25)) return "Every shield face is at or below 25%. Break off and let them recharge.";
        var hit = Enumerable.Range(0, n).Where(i => readouts[i].Trend == "▼" && values[i] <= 0.5).OrderBy(i => values[i]).ToList();
        if (hit.Count == 0) return "";
        var weak = hit[0];
        var strong = Enumerable.Range(0, n).OrderByDescending(i => values[i]).First();
        if (values[strong] - values[weak] < 0.25) return "";
        return $"{Title(readouts[weak].Label)} is taking fire at {readouts[weak].Value}. Turn to put {Title(readouts[strong].Label)} " +
               $"({readouts[strong].Value}) toward the attacker.";
    }

    private static string Title(string label) => label.Length == 0 ? label : label[0] + label[1..].ToLowerInvariant();

    /// <summary>"Shield generators off", "Shield emitters off", both, or "" when both are on.</summary>
    /// <summary>
    /// "Not using all your power: Weapons, Coolers off" when a group that matters in a fight is off. Life support
    /// and gravity are left out: players switch those off on purpose to free power for the rest.
    /// </summary>
    internal static string UnusedPower(ScPowerGroups p)
    {
        var off = p.Off().Where(g => g is not ("Life support" or "Gravity")).ToList();
        // Every group off means the frame carried no power state (or the ship is powered down): say nothing.
        if (off.Count == 0 || p.Off().Count == 9) return "";
        return $"Not using all your power: {string.Join(", ", off)} off";
    }

    internal static string ShieldPower(ScPowerGroups p) => (p.ShieldGenerators, p.ShieldEmitters) switch
    {
        (false, false) => "Shield generators and emitters off",
        (false, true) => "Shield generators off",
        (true, false) => "Shield emitters off",
        _ => "",
    };
}
