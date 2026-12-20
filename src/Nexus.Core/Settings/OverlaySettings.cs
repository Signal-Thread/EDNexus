namespace Nexus.Core.Settings;

/// <summary>
/// Settings for the in-game HUD overlay (a transparent, click-through, always-on-top window drawn
/// over the game). Windows-only today; a no-op elsewhere regardless of this flag.
/// </summary>
public sealed class OverlaySettings
{
    /// <summary>When true, the overlay window is shown over the game. Default off.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// When true (the default), the overlay is shown only while the game (or the app itself) is the
    /// app in front, instead of sitting on top of every other window, including other overlays such as
    /// EDCopilot's. Turn off to keep it always on top.
    /// </summary>
    public bool OnlyWhenGameFocused { get; set; } = true;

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
