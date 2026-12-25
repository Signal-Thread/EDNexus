using Avalonia.Controls;
using EDNexus.Core.Overlay.Widgets;

namespace EDNexus.App.Views.Overlay;

/// <summary>A control that draws one kind of overlay widget from its snapshots.</summary>
internal interface IOverlayWidgetView
{
    /// <summary>The control itself, hosted in an <see cref="OverlayWidgetWindow"/>.</summary>
    Control View { get; }

    /// <summary>Draw this snapshot next. Called on the UI thread, only when it differs from the last one.</summary>
    void Show(OverlayWidgetState state);

    /// <summary>The size multiplier, applied to the widget's unscaled layout.</summary>
    double Scale { get; set; }

    /// <summary>How solid the background and frame are, 0..1.</summary>
    double BackgroundOpacity { get; set; }
}

/// <summary>Creates the view for a widget id.</summary>
internal static class OverlayWidgetViews
{
    /// <summary>The view for <paramref name="descriptor"/>, or null for a widget this build cannot draw.</summary>
    public static IOverlayWidgetView? Create(OverlayWidgetDescriptor descriptor) => descriptor.Id switch
    {
        OverlayWidgetCatalog.CompassId => new CompassWidgetView(descriptor),
        OverlayWidgetCatalog.SamplingRadarId => new SamplingRadarView(descriptor),
        _ => null,
    };
}
