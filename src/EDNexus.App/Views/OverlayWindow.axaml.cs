using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using EDNexus.Core.Overlay;
using Nexus.Core.Overlay;

namespace EDNexus.App.Views;

/// <summary>
/// The in-game HUD overlay window: a small, always-on-top panel with no title bar, positioned in the
/// corner of the screen. <see cref="Services.Overlay.WindowsOverlay"/> owns the instance and makes it
/// click-through once the native handle exists.
/// </summary>
public partial class OverlayWindow : Window
{
    // Resolved once from the palette (Nexus.UI Themes/Palettes) rather than parsed from a literal on every update.
    private readonly IBrush? _fuelOkBrush;
    private readonly IBrush? _fuelLowBrush;
    private readonly IBrush? _cooldownBrush;
    private readonly IBrush? _goodBrush;
    private readonly IBrush? _warningBrush;
    private readonly IBrush? _accentBrush;
    private readonly IBrush? _trackBrush;

    public OverlayWindow()
    {
        InitializeComponent();
        Position = new Avalonia.PixelPoint(24, 24);
        _fuelOkBrush = ThemeBrush("Ink");
        _fuelLowBrush = ThemeBrush("Bad");
        _cooldownBrush = ThemeBrush("InkDim");
        _goodBrush = ThemeBrush("Good");
        _warningBrush = ThemeBrush("Warning");
        _accentBrush = ThemeBrush("AmberBrush");
        _trackBrush = ThemeBrush("CardBorder");
    }

    // Null when the theme dictionary is missing: the text then keeps its inherited foreground.
    private IBrush? ThemeBrush(string key)
        => this.TryFindResource(key, ActualThemeVariant, out var resource) && resource is IBrush brush
            ? brush
            : null;

    /// <summary>Push a fresh content snapshot onto the panel. Must be called on the UI thread.</summary>
    public void UpdateContent(OverlayContent content)
    {
        if (content.Panel is { } panel)
        {
            ShowPanel(panel);
            return;
        }

        HeaderLine.Text = "EDNEXUS";
        PanelRows.IsVisible = false;
        PanelRows.Children.Clear();
        EliteLines.IsVisible = true;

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

        FuelLine.Text = content.FuelCapacity > 0
            ? $"Fuel: {content.FuelMain:N1} / {content.FuelCapacity:N1} t ({content.FuelPercent:P0})"
            : "Fuel: —";
        FuelLine.Foreground = content.FuelLow ? _fuelLowBrush : _fuelOkBrush;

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

    /// <summary>Draws a generic panel (Star Citizen mode) in place of the Elite lines.</summary>
    private void ShowPanel(OverlayPanel panel)
    {
        HeaderLine.Text = panel.Title;
        EliteLines.IsVisible = false;
        PanelRows.Children.Clear();
        foreach (var row in panel.Rows)
            PanelRows.Children.Add(row.IsGauge ? GaugeRow(row) : TextRow(row));
        PanelRows.IsVisible = true;
    }

    private TextBlock TextRow(OverlayPanelRow row) => new()
    {
        Text = row.Text,
        FontSize = row.Emphasis == OverlayEmphasis.Alert ? 14 : 13,
        FontWeight = row.Emphasis is OverlayEmphasis.Alert or OverlayEmphasis.Bad ? FontWeight.Bold : FontWeight.Normal,
        Foreground = EmphasisBrush(row.Emphasis),
        TextWrapping = TextWrapping.Wrap,
        MaxWidth = 320,
    };

    /// <summary>"LABEL [=====-----] 72%": a fixed-width label, a bar that fills by the fraction, and the reading.</summary>
    private Grid GaugeRow(OverlayPanelRow row)
    {
        var fraction = Math.Clamp(row.Fraction ?? 0, 0, 1);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("64,160,Auto") };

        var label = new TextBlock
        {
            Text = row.Text, FontSize = 12, Foreground = _cooldownBrush, VerticalAlignment = VerticalAlignment.Center,
        };
        grid.Children.Add(label);

        var bar = new Grid
        {
            Height = 6,
            VerticalAlignment = VerticalAlignment.Center,
            ColumnDefinitions =
            {
                new ColumnDefinition(fraction, GridUnitType.Star),
                new ColumnDefinition(1 - fraction, GridUnitType.Star),
            },
        };
        var track = new Border { Background = _trackBrush, CornerRadius = new CornerRadius(3) };
        Grid.SetColumnSpan(track, 2);
        bar.Children.Add(track);
        if (fraction > 0)
            bar.Children.Add(new Border { Background = EmphasisBrush(row.Emphasis), CornerRadius = new CornerRadius(3) });
        Grid.SetColumn(bar, 1);
        grid.Children.Add(bar);

        var value = new TextBlock
        {
            Text = row.Value ?? "",
            FontSize = 12,
            Margin = new Thickness(8, 0, 0, 0),
            Foreground = row.Emphasis is OverlayEmphasis.Bad or OverlayEmphasis.Warning ? EmphasisBrush(row.Emphasis) : _fuelOkBrush,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(value, 2);
        grid.Children.Add(value);
        return grid;
    }

    private IBrush? EmphasisBrush(OverlayEmphasis emphasis) => emphasis switch
    {
        OverlayEmphasis.Dim => _cooldownBrush,
        OverlayEmphasis.Good => _goodBrush,
        OverlayEmphasis.Warning => _warningBrush,
        OverlayEmphasis.Bad => _fuelLowBrush,
        OverlayEmphasis.Alert => _accentBrush,
        _ => _fuelOkBrush,
    };

    private static string Clock(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
}
