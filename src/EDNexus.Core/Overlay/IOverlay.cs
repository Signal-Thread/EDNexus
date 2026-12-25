using EDNexus.Core.Overlay.Widgets;
using Nexus.Core.Settings;

namespace EDNexus.Core.Overlay;

/// <summary>
/// Platform abstraction for the in-game HUD overlay: a transparent, click-through, always-on-top
/// window drawn over Elite Dangerous showing next-jump, fuel, bio-signal and colonisation-shortfall
/// information. Implementations that can't render one (an unsupported OS, or no windowing available)
/// report <see cref="IsSupported"/> as false and treat every other call as a no-op — see
/// <see cref="NullOverlay"/>.
/// </summary>
public interface IOverlay
{
    /// <summary>The id arrange mode reports the text panel's moves under. Not a widget id.</summary>
    const string PanelId = "panel";

    /// <summary>Whether this platform can actually render an overlay window at all.</summary>
    bool IsSupported { get; }

    /// <summary>Whether the overlay window is currently shown.</summary>
    bool IsVisible { get; }

    /// <summary>
    /// Show the overlay window. Calling it again keeps it shown, but brings a temporary panel up once more.
    /// A no-op when unsupported.
    /// </summary>
    void Show();

    /// <summary>Hide the overlay window without disposing it. Idempotent; a no-op when unsupported.</summary>
    void Hide();

    /// <summary>Push a fresh content snapshot to the overlay. A no-op while hidden or unsupported.</summary>
    void Update(OverlayContent content);

    /// <summary>
    /// Apply the commander's choices: only while Elite Dangerous (or EDNexus) is in front (see
    /// <see cref="OverlayVisibilityPolicy"/>), a temporary or permanent text panel, how solid the background
    /// is, and where the panel sits. Takes effect immediately; a no-op when unsupported.
    /// </summary>
    void Configure(OverlaySettings settings);

    /// <summary>
    /// Push the drawable widgets' content for this tick. A widget missing from the frame, or turned off in
    /// its settings, is hidden. A no-op while the overlay is hidden or unsupported.
    /// </summary>
    void UpdateWidgets(OverlayWidgetFrame frame);

    /// <summary>
    /// Apply the commander's per-widget choices (on/off, position, scale). The overlay keeps the reference
    /// and reads it again on each update, so pass the live settings dictionary.
    /// </summary>
    void ConfigureWidgets(IReadOnlyDictionary<string, OverlayWidgetSettings> widgets);

    /// <summary>
    /// Arrange mode: the text panel (<see cref="PanelId"/>) and every enabled widget are shown and can be dragged into place (it is
    /// no longer click-through while this is on). <paramref name="moved"/> is called on the UI thread with
    /// its id and its new top-left screen position after each drag. A no-op when unsupported.
    /// </summary>
    void SetArrangeMode(bool enabled, Action<string, int, int>? moved = null);
}
