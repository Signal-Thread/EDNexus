using EDNexus.Core.Overlay.Widgets;
using EDNexus.Core.Settings;
using Xunit;
using Nexus.Core.Settings;

namespace EDNexus.Tests.Settings;

public class OverlayWidgetSettingsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ednexus-widgets-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Theory]
    [InlineData(0.1, OverlayWidgetSettings.MinScale)]
    [InlineData(9, OverlayWidgetSettings.MaxScale)]
    [InlineData(double.NaN, 1.0)]
    [InlineData(1.5, 1.5)]
    public void Scale_is_clamped(double value, double expected)
        => Assert.Equal(expected, new OverlayWidgetSettings { Scale = value }.Scale);

    [Fact]
    public void A_widget_with_no_entry_gets_the_defaults()
    {
        var overlay = new OverlaySettings();

        var w = overlay.Widget(OverlayWidgetCatalog.CompassId);

        Assert.True(w.Enabled);
        Assert.Equal(1.0, w.Scale);
        Assert.False(w.HasPosition);
        Assert.Same(w, overlay.Widget(OverlayWidgetCatalog.CompassId));
    }

    [Fact]
    public void Widget_choices_round_trip_through_the_settings_file()
    {
        var path = Path.Combine(_root, "settings.json");
        var store = new SettingsStore(path);
        var settings = store.Load();
        var compass = settings.Overlay.Widget(OverlayWidgetCatalog.CompassId);
        compass.Enabled = false;
        compass.Scale = 1.75;
        compass.X = -1200;
        compass.Y = 40;
        settings.Overlay.Widgets["from-a-newer-build"] = new OverlayWidgetSettings { Scale = 2 };
        store.Save(settings);

        var loaded = new SettingsStore(path).Load().Overlay;

        var c = loaded.Widget(OverlayWidgetCatalog.CompassId);
        Assert.False(c.Enabled);
        Assert.Equal(1.75, c.Scale);
        Assert.Equal((-1200, 40), (c.X, c.Y));
        Assert.Equal(2, loaded.Widgets["from-a-newer-build"].Scale);
    }

    [Fact]
    public void An_old_settings_file_without_widgets_loads()
    {
        var path = Path.Combine(_root, "settings.json");
        File.WriteAllText(path, """{ "Overlay": { "Enabled": true } }""");

        var overlay = new SettingsStore(path).Load().Overlay;

        Assert.True(overlay.Enabled);
        Assert.True(overlay.Widget(OverlayWidgetCatalog.CompassId).Enabled);
    }
}
