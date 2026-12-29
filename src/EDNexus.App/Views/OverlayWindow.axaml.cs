using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using EDNexus.App.Resources;
using EDNexus.Core.Overlay;
using Nexus.UI.Overlay;

namespace EDNexus.App.Views;

/// <summary>
/// The in-game HUD overlay window: a small, always-on-top panel with no title bar, positioned in the
/// corner of the screen. <see cref="Services.Overlay.WindowsOverlay"/> owns the instance and makes it
/// click-through once the native handle exists.
/// </summary>
public partial class OverlayWindow : HudPanelWindow
{
    // Resolved once from the palette (Nexus.UI Themes/Palettes) rather than parsed from a literal on every update.
    private readonly IBrush? _fuelOkBrush;
    private readonly IBrush? _fuelLowBrush;
    private readonly IBrush? _cooldownBrush;

    public OverlayWindow()
    {
        InitializeComponent();
        Attach(PanelFrame);
        _fuelOkBrush = ThemeBrush("Ink");
        _fuelLowBrush = ThemeBrush("Bad");
        _cooldownBrush = SecondaryInk;
        ShortfallHeader.Foreground = SecondaryInk;
    }

    // Null when the theme dictionary is missing: the text then keeps its inherited foreground.
    private IBrush? ThemeBrush(string key)
        => this.TryFindResource(key, ActualThemeVariant, out var resource) && resource is IBrush brush
            ? brush
            : null;

    /// <summary>Push a fresh content snapshot onto the panel. Must be called on the UI thread.</summary>
    public void UpdateContent(OverlayContent content)
    {
        SystemLine.Text = "System: " + (content.StarSystem ?? "—");

        if (content.NextJumpSystem is { Length: > 0 } next)
        {
            NextJumpLine.Text = "Next jump: " + next;
            NextJumpLine.IsVisible = true;
        }
        else
        {
            NextJumpLine.IsVisible = false;
        }

        FuelLine.Text = content is { FuelMain: not null, FuelCapacity: > 0 }
            ? $"Fuel: {content.FuelMain:N1} / {content.FuelCapacity:N1} t ({content.FuelPercent:P0})"
            : "Fuel: —";
        FuelLine.Foreground = content.FuelLow ? _fuelLowBrush : _fuelOkBrush;

        AmmoLine.Text = content.Ammo is { } ammo ? AlertStrings.AmmoLine(ammo) : "";
        AmmoLine.Foreground = _fuelLowBrush;
        AmmoLine.IsVisible = content.Ammo is not null;

        UpdateCarrier(content.Carrier);

        // Opt-in (Settings → Overlay): the session's net per active hour, e.g. "+12.4M cr/h".
        RateLine.Text = EDNexus.Core.Session.SessionFormat.PerHour(content.CreditsPerHour, signed: true) ?? "";
        RateLine.IsVisible = content.CreditsPerHour is not null;

        // A sample run can be under way on a body the FSS never flagged, so the detail stands alone.
        var bioLines = new List<string>(2);
        if (content.HasBioSignals)
            bioLines.Add($"Bio signals: {content.BioSignalCount} — {content.BioSignalBody}");
        if (content.BioSignalDetail is { Length: > 0 } detail)
            bioLines.Add(detail);
        BioLine.Text = string.Join("\n", bioLines);
        BioLine.IsVisible = bioLines.Count > 0;

        if (content.HasColonisationShortfall)
        {
            ShortfallHeader.IsVisible = true;
            ShortfallList.IsVisible = true;
            ShortfallList.ItemsSource = content.ColonisationShortfalls
                .Select(l => $"{l.Name}: {l.Remaining}")
                .ToList();
        }
        else
        {
            ShortfallHeader.IsVisible = false;
            ShortfallList.IsVisible = false;
            ShortfallList.ItemsSource = null;
        }
    }

    /// <summary>The carrier's countdown to a booked jump, then its post-jump cooldown; hidden otherwise.</summary>
    private void UpdateCarrier(OverlayCarrierStatus? carrier)
    {
        switch (carrier)
        {
            case { Phase: OverlayCarrierPhase.JumpScheduled } c:
                CarrierLine.Text = c.Remaining is { } left
                    ? $"Carrier → {c.Destination} · jumps in {Clock(left)}"
                    : $"Carrier → {c.Destination}";
                CarrierLine.Foreground = _fuelOkBrush;
                CarrierLine.IsVisible = true;
                break;
            case { Phase: OverlayCarrierPhase.Cooldown, Remaining: { } cooldown }:
                CarrierLine.Text = $"Carrier cooldown: {Clock(cooldown)}";
                CarrierLine.Foreground = _cooldownBrush;
                CarrierLine.IsVisible = true;
                break;
            default:
                CarrierLine.IsVisible = false;
                break;
        }
    }

    private static string Clock(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
}
