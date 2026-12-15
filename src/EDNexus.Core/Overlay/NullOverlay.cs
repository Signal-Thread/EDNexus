using EDNexus.Core.Overlay.Widgets;
using EDNexus.Core.Settings;

namespace EDNexus.Core.Overlay;

/// <summary>
/// No-op <see cref="IOverlay"/> for platforms without a native overlay implementation (Linux, macOS)
/// and for the CLI harness, which has no windowing at all.
/// </summary>
public sealed class NullOverlay : IOverlay
{
    public bool IsSupported => false;
    public bool IsVisible => false;
    public void Show() { }
    public void Hide() { }
    public void Update(OverlayContent content) { }
    public void SetOnlyWhenGameFocused(bool value) { }
    public void SetGameProcessNames(IReadOnlyList<string>? processNames) { }
    public void UpdateWidgets(OverlayWidgetFrame frame) { }
    public void ConfigureWidgets(IReadOnlyDictionary<string, OverlayWidgetSettings> widgets) { }
    public void SetArrangeMode(bool enabled, Action<string, int, int>? moved = null) { }
}
