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

    /// <summary>Show the overlay (subject to the focus rule). Idempotent; a no-op when unsupported.</summary>
    void Show();

    /// <summary>Hide the overlay without disposing it. Idempotent; a no-op when unsupported.</summary>
    void Hide();

    /// <summary>
    /// Push the panel to draw. An unchanged panel (<see cref="OverlayPanel.SameAs"/>) touches nothing.
    /// A no-op while unsupported.
    /// </summary>
    void Update(OverlayPanel panel);

    /// <summary>
    /// Whether the overlay is on screen only while the game (or the app itself) is in front
    /// (<see cref="OverlayFocusRule"/>). Takes effect immediately.
    /// </summary>
    void SetOnlyWhenGameFocused(bool value);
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
    public void SetOnlyWhenGameFocused(bool value) { }
}
