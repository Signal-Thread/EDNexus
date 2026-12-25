using Nexus.Core.Settings;

namespace Nexus.Core.Overlay;

/// <summary>
/// An in-game HUD overlay that draws one <see cref="OverlayPanel"/>: a transparent, click-through,
/// always-on-top window over the game. Implementations that cannot render one (an unsupported OS, no
/// windowing) report <see cref="IsSupported"/> as false and treat every other call as a no-op.
/// Every member may be called from any thread.
/// </summary>
public interface IPanelOverlay
{
    /// <summary>Whether this platform can render an overlay window at all.</summary>
    bool IsSupported { get; }

    /// <summary>
    /// Show the overlay (subject to the focus rule). Calling it again keeps it shown, but brings a temporary
    /// panel up once more. A no-op when unsupported.
    /// </summary>
    void Show();

    /// <summary>Hide the overlay without disposing it. Idempotent; a no-op when unsupported.</summary>
    void Hide();

    /// <summary>
    /// Push the panel to draw. An unchanged panel (<see cref="OverlayPanel.SameAs"/>) touches nothing.
    /// A no-op while unsupported.
    /// </summary>
    void Update(OverlayPanel panel);

    /// <summary>
    /// Apply the player's choices: only while the game is in front (<see cref="OverlayFocusRule"/>), temporary
    /// or always on screen (<see cref="OverlayPresence"/>), background and position. Takes effect immediately.
    /// </summary>
    void Configure(OverlaySettings settings);

    /// <summary>
    /// Arrange mode: the panel stays on screen and can be dragged (it is not click-through while this is on).
    /// <paramref name="moved"/> gets its new top-left screen position after each drag, on the UI thread.
    /// </summary>
    void SetArrangeMode(bool enabled, Action<int, int>? moved = null);
}

/// <summary>An overlay for platforms without one: every call does nothing.</summary>
public sealed class NullPanelOverlay : IPanelOverlay
{
    /// <summary>The one instance.</summary>
    public static NullPanelOverlay Instance { get; } = new();

    private NullPanelOverlay() { }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public void Show() { }

    /// <inheritdoc />
    public void Hide() { }

    /// <inheritdoc />
    public void Update(OverlayPanel panel) { }

    /// <inheritdoc />
    public void Configure(OverlaySettings settings) { }

    /// <inheritdoc />
    public void SetArrangeMode(bool enabled, Action<int, int>? moved = null) { }
}
