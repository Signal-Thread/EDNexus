namespace EDNexus.Core.Overlay.Widgets;

/// <summary>
/// Describes one kind of drawable overlay widget: its stable id (the key its settings are saved under),
/// the name shown in Settings, its unscaled size and where it sits until the commander moves it.
/// </summary>
/// <param name="Id">Stable id, saved in <c>settings.json</c>. Never rename one that has shipped.</param>
/// <param name="DisplayName">Shown in Settings → Overlay &amp; Voice.</param>
/// <param name="Description">One line for Settings: what it shows and when it appears.</param>
/// <param name="Width">Width at scale 1, in device-independent pixels.</param>
/// <param name="Height">Height at scale 1, in device-independent pixels.</param>
/// <param name="DefaultPlacement">Where on the primary screen it sits until the commander moves it.</param>
public sealed record OverlayWidgetDescriptor(
    string Id,
    string DisplayName,
    string Description,
    double Width,
    double Height,
    OverlayWidgetPlacement DefaultPlacement);

/// <summary>
/// Where a widget starts on the primary screen before the commander moves it. Screens differ in size, so
/// a default is an anchor, not a pixel position; once moved, the saved pixel position is used instead.
/// </summary>
public enum OverlayWidgetPlacement
{
    /// <summary>Centred horizontally, just below the top edge.</summary>
    TopCentre,

    /// <summary>Centred horizontally, just above the bottom edge.</summary>
    BottomCentre,
}

/// <summary>
/// Every drawable widget the overlay knows about. A widget is a small, fixed-size, click-through window of
/// its own beside the text panel, so each can be placed, scaled and turned off on its own without the text
/// panel (or any other widget) resizing.
/// </summary>
public static class OverlayWidgetCatalog
{
    /// <summary>Id of the heading compass strip.</summary>
    public const string CompassId = "compass";

    /// <summary>
    /// A heading strip fed by the surface position model: cardinal points and degree ticks scroll past a
    /// fixed centre mark, with markers for any position-aware target (sample sites, coordinates).
    /// </summary>
    public static OverlayWidgetDescriptor Compass { get; } = new(
        CompassId,
        "Heading compass",
        "A heading strip at the top of the screen while you are near or on a planet's surface, with markers for targets other tools set.",
        Width: 360,
        Height: 56,
        DefaultPlacement: OverlayWidgetPlacement.TopCentre);

    /// <summary>Id of the exobiology sampling radar.</summary>
    public const string SamplingRadarId = "sampling-radar";

    /// <summary>
    /// A top-down radar while a species is part-sampled: a ring of the genus's minimum distance around each
    /// earlier sample, and whether the commander is clear of all of them.
    /// </summary>
    public static OverlayWidgetDescriptor SamplingRadar { get; } = new(
        SamplingRadarId,
        "Exobiology sampling radar",
        "While you are part-way through sampling a species, rings show how far you must move from each earlier sample, and whether you are clear to take the next one.",
        Width: 200,
        Height: 232,
        DefaultPlacement: OverlayWidgetPlacement.BottomCentre);

    /// <summary>All widgets, in the order Settings lists them.</summary>
    public static IReadOnlyList<OverlayWidgetDescriptor> All { get; } = [Compass, SamplingRadar];

    /// <summary>The widget with this id, or null for an id this build does not know (an old or newer settings file).</summary>
    public static OverlayWidgetDescriptor? Find(string id)
        => All.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.Ordinal));
}
