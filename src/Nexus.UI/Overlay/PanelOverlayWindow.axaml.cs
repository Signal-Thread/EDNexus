using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Nexus.Core.Overlay;

namespace Nexus.UI.Overlay;

/// <summary>
/// The in-game HUD window that draws one <see cref="OverlayPanel"/>: a small, always-on-top panel with no
/// title bar in the corner of the screen. <see cref="WindowsPanelOverlay"/> owns the instance and makes it
/// click-through once the native handle exists.
/// </summary>
public partial class PanelOverlayWindow : Window
{
    // Resolved once from the palette rather than looked up on every update.
    private readonly IBrush? _inkBrush;
    private readonly IBrush? _dimBrush;
    private readonly IBrush? _goodBrush;
    private readonly IBrush? _warningBrush;
    private readonly IBrush? _badBrush;
    private readonly IBrush? _accentBrush;
    private readonly IBrush? _trackBrush;

    /// <summary>Creates the window at the top-left corner, empty until the first <see cref="ShowPanel"/>.</summary>
    public PanelOverlayWindow()
    {
        InitializeComponent();
        Position = new PixelPoint(24, 24);
        _inkBrush = ThemeBrush("Ink");
        _dimBrush = ThemeBrush("InkDim");
        _goodBrush = ThemeBrush("Good");
        _warningBrush = ThemeBrush("Warning");
        _badBrush = ThemeBrush("Bad");
        _accentBrush = ThemeBrush("AmberBrush");
        _trackBrush = ThemeBrush("CardBorder");
    }

    // Null when the theme dictionary is missing: the text then keeps its inherited foreground.
    private IBrush? ThemeBrush(string key)
        => this.TryFindResource(key, ActualThemeVariant, out var resource) && resource is IBrush brush ? brush : null;

    /// <summary>Draw <paramref name="panel"/>. Must be called on the UI thread.</summary>
    public void ShowPanel(OverlayPanel panel)
    {
        ArgumentNullException.ThrowIfNull(panel);
        HeaderLine.Text = panel.Title;
        PanelRows.Children.Clear();
        foreach (var row in panel.Rows)
            PanelRows.Children.Add(row.IsGauge ? GaugeRow(row) : TextRow(row));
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

        grid.Children.Add(new TextBlock
        {
            Text = row.Text, FontSize = 12, Foreground = _dimBrush, VerticalAlignment = VerticalAlignment.Center,
        });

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
            Foreground = row.Emphasis is OverlayEmphasis.Bad or OverlayEmphasis.Warning ? EmphasisBrush(row.Emphasis) : _inkBrush,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(value, 2);
        grid.Children.Add(value);
        return grid;
    }

    private IBrush? EmphasisBrush(OverlayEmphasis emphasis) => emphasis switch
    {
        OverlayEmphasis.Dim => _dimBrush,
        OverlayEmphasis.Good => _goodBrush,
        OverlayEmphasis.Warning => _warningBrush,
        OverlayEmphasis.Bad => _badBrush,
        OverlayEmphasis.Alert => _accentBrush,
        _ => _inkBrush,
    };
}
