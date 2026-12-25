namespace Nexus.Core.Settings;

/// <summary>
/// Settings for the in-game HUD overlay (a transparent, click-through, always-on-top window drawn
/// over the game). Windows-only today; a no-op elsewhere regardless of this flag.
/// </summary>
public sealed class OverlaySettings
{
    /// <summary>How long the panel stays up by default, in seconds.</summary>
    public const int DefaultShowSeconds = 8;

    /// <summary>The shortest time the panel can be set to stay up, in seconds.</summary>
    public const int MinShowSeconds = 3;

    /// <summary>The longest time the panel can be set to stay up, in seconds.</summary>
    public const int MaxShowSeconds = 60;

    /// <summary>How solid the background is by default, 0..1.</summary>
    public const double DefaultBackgroundOpacity = 0.45;

    private int _showSeconds = DefaultShowSeconds;
    private double _backgroundOpacity = DefaultBackgroundOpacity;

    /// <summary>When true, the overlay window is shown over the game. Default off.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// When true (the default), the overlay is shown only while the game (or the app itself) is the
    /// app in front, instead of sitting on top of every other window, including other overlays such as
    /// EDCopilot's. Turn off to keep it always on top.
    /// </summary>
    public bool OnlyWhenGameFocused { get; set; } = true;

    /// <summary>
    /// When true, the text panel stays on screen. Off by default: it comes up for <see cref="ShowSeconds"/>
    /// when something worth a glance changes, then goes away (<see cref="Nexus.Core.Overlay.OverlayPresence"/>).
    /// </summary>
    public bool AlwaysVisible { get; set; }

    /// <summary>
    /// Seconds the text panel stays up each time, clamped to [<see cref="MinShowSeconds"/>, <see cref="MaxShowSeconds"/>].
    /// </summary>
    public int ShowSeconds
    {
        get => _showSeconds;
        set => _showSeconds = Math.Clamp(value, MinShowSeconds, MaxShowSeconds);
    }

    /// <summary>
    /// How solid the background of the panel and widgets is, from 0 (clear) to 1 (solid). Text and gauges
    /// are not affected, so they stay readable.
    /// </summary>
    public double BackgroundOpacity
    {
        get => _backgroundOpacity;
        set => _backgroundOpacity = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : DefaultBackgroundOpacity;
    }

    /// <summary>Left edge of the text panel in screen pixels, or null for the default place (top left).</summary>
    public int? X { get; set; }

    /// <summary>Top edge of the text panel in screen pixels, or null for the default place (top left).</summary>
    public int? Y { get; set; }

    /// <summary>Show this session's credits per hour ("+12.4M cr/h") on the overlay. Off by default.</summary>
    public bool ShowCreditsPerHour { get; set; }

    /// <summary>
    /// Per-widget choices for the drawable overlay widgets (compass and so on), keyed by
    /// the widget descriptor id (<c>OverlayWidgetDescriptor.Id</c>). A widget with no entry uses the defaults of
    /// <see cref="OverlayWidgetSettings"/>; an entry for an id this build does not know is kept as-is.
    /// </summary>
    public Dictionary<string, OverlayWidgetSettings> Widgets { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The settings for one widget, created with the defaults (and stored) when there are none yet.</summary>
    public OverlayWidgetSettings Widget(string id)
    {
        // An old settings file deserialises the dictionary without the ordinal comparer, or as null.
        Widgets ??= new(StringComparer.Ordinal);
        if (!Widgets.TryGetValue(id, out var w) || w is null)
        {
            w = new OverlayWidgetSettings();
            Widgets[id] = w;
        }

        return w;
    }
}
