namespace Nexus.Core.Settings;

/// <summary>
/// One drawable overlay widget's choices: whether it is shown, where, and how large. Positions are screen
/// pixels of the widget's top-left corner; null until the commander moves it, so the default anchor (which
/// depends on the screen size) is used until then.
/// </summary>
public sealed class OverlayWidgetSettings
{
    /// <summary>Smallest scale the widget can be set to.</summary>
    public const double MinScale = 0.5;

    /// <summary>Largest scale the widget can be set to.</summary>
    public const double MaxScale = 3.0;

    private double _scale = 1.0;

    /// <summary>Whether the widget is shown when it has something to show. Default on.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Left edge in screen pixels, or null for the widget's default placement.</summary>
    public int? X { get; set; }

    /// <summary>Top edge in screen pixels, or null for the widget's default placement.</summary>
    public int? Y { get; set; }

    /// <summary>Size multiplier, clamped to [<see cref="MinScale"/>, <see cref="MaxScale"/>]. Default 1.</summary>
    public double Scale
    {
        get => _scale;
        set => _scale = double.IsFinite(value) ? Math.Clamp(value, MinScale, MaxScale) : 1.0;
    }

    /// <summary>Whether the commander has placed the widget themselves.</summary>
    public bool HasPosition => X is not null && Y is not null;
}
