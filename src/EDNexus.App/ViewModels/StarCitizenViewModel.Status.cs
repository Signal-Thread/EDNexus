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
public sealed record ScStatusReadout(string Label, string Value, string Trend, bool IsWarn, bool IsBad, string Tip)
{
    /// <summary>A blank readout for a value the ship does not report.</summary>
    public static ScStatusReadout Empty(string label, string name) => new(label, Unknown, "", false, false, name + ": not reported");

    /// <summary>The ship does not report this value.</summary>
    public bool IsUnknown => Value == Unknown;

    private const string Unknown = "—";
}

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
    /// <summary>"Shield generators off" and the like; empty when the shield systems are powered.</summary>
    [ObservableProperty] private string _shieldPowerWarning = "";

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

        HullReadout = Readout("HULL", "Hull", v?.Health, _hullTrend, now);
        ShieldTotal = Readout("SHIELDS", "Shields", v?.Shields, _shieldTrend, now);

        switch (ShieldLayout)
        {
            case ScShieldLayout.Quadrant:
                ShieldFront = Readout("FRONT", "Front shield", faces[0], _faceTrends[0], now);
                ShieldBack = Readout("BACK", "Back shield", faces[1], _faceTrends[1], now);
                ShieldLeft = Readout("LEFT", "Left shield", faces[2], _faceTrends[2], now);
                ShieldRight = Readout("RIGHT", "Right shield", faces[3], _faceTrends[3], now);
                break;
            case ScShieldLayout.FrontBack:
                ShieldFront = Readout("FRONT", "Front shield", faces[0], _faceTrends[0], now);
                ShieldBack = Readout("BACK", "Back shield", faces[1], _faceTrends[1], now);
                break;
            case ScShieldLayout.Bubble:
                // One face, or a face count this display does not know: the overall level stands for the bubble.
                ShieldFront = Readout("SHIELD", "Shield", faces.Count == 1 ? faces[0] : v?.Shields, _faceTrends[0], now);
                break;
        }

        ShieldPowerWarning = v?.PowerGroups is { } p ? ShieldPower(p) : "";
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
    internal static ScStatusReadout Readout(string label, string name, double? fraction, ScTrendTracker trend, DateTimeOffset now)
    {
        var f = fraction is { } x && double.IsFinite(x) ? Math.Clamp(x, 0, 1) : (double?)null;
        var arrow = trend.Update(f, now);
        if (f is not { } value) return ScStatusReadout.Empty(label, name);
        var text = Pct(value);
        var bad = value <= 0.25;
        var warn = !bad && value <= 0.5;
        var trendWords = arrow switch { "▼" => ", taking damage", "▲" => ", recovering", _ => "" };
        return new ScStatusReadout(label, text, arrow, warn, bad, $"{name} {text}{trendWords}");
    }

    /// <summary>"Shield generators off", "Shield emitters off", both, or "" when both are on.</summary>
    internal static string ShieldPower(ScPowerGroups p) => (p.ShieldGenerators, p.ShieldEmitters) switch
    {
        (false, false) => "Shield generators and emitters off",
        (false, true) => "Shield generators off",
        (true, false) => "Shield emitters off",
        _ => "",
    };
}
