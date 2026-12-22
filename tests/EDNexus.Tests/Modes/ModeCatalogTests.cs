using System.Linq;
using System.Text.Json;
using EDNexus.Core.Modes;
using EDNexus.Core.Settings;
using Xunit;

namespace EDNexus.Tests.Modes;

public class ModeCatalogTests
{
    [Fact]
    public void All_modes_have_unique_ids_and_priorities()
    {
        Assert.Equal(8, ModeCatalog.All.Count);
        Assert.Equal(ModeCatalog.All.Count, ModeCatalog.All.Select(m => m.Id).Distinct().Count());
        Assert.Equal(ModeCatalog.All.Count, ModeCatalog.All.Select(m => m.Priority).Distinct().Count());
        Assert.True(ModeCatalog.Find(ModeIds.Combat)!.Priority > ModeCatalog.Find(ModeIds.OnFoot)!.Priority);
        Assert.True(ModeCatalog.Find(ModeIds.Trading)!.Priority > ModeCatalog.Find(ModeIds.Exploration)!.Priority);
        Assert.Null(ModeCatalog.Find("nope"));
    }

    [Fact]
    public void Default_cards_match_spec()
    {
        Assert.Equal(new[] { "ship", "bounties", "missions" }, ModeCatalog.Find(ModeIds.Combat)!.DefaultCards);
        Assert.Equal(new[] { "market", "trade", "cargo" }, ModeCatalog.Find(ModeIds.Trading)!.DefaultCards);
        Assert.Equal(new[] { "colonisation", "shopping", "cargo" }, ModeCatalog.Find(ModeIds.Hauling)!.DefaultCards);
        Assert.Equal(new[] { "exploration-session", "survey", "route" }, ModeCatalog.Find(ModeIds.Exploration)!.DefaultCards);
        Assert.Equal(new[] { "mining", "cargo", "market" }, ModeCatalog.Find(ModeIds.Mining)!.DefaultCards);
        Assert.Equal(new[] { "exobio", "exploration-session", "ground-targets" }, ModeCatalog.Find(ModeIds.Exobio)!.DefaultCards);
        Assert.Equal(new[] { "onfoot-materials", "missions", "site-surveys" }, ModeCatalog.Find(ModeIds.OnFoot)!.DefaultCards);
        Assert.Equal(new[] { "carrier", "cargo", "market" }, ModeCatalog.Find(ModeIds.Carrier)!.DefaultCards);
    }

    [Fact]
    public void Every_mode_starts_with_at_most_three_cards()
    {
        Assert.All(ModeCatalog.All, m => Assert.InRange(m.DefaultCards.Count, 1, 3));
    }

    [Fact]
    public void Settings_default_off_with_sixty_second_delay()
    {
        var s = new ModeSettings();
        Assert.False(s.Enabled);
        Assert.True(s.AutoSwitch);
        Assert.Equal(60, s.ReturnDelaySeconds);
        Assert.True(s.IsModeOn(ModeIds.Combat));
        s.DisabledModes.Add(ModeIds.Combat);
        Assert.False(s.IsModeOn(ModeIds.Combat));
    }

    [Fact]
    public void Settings_roundtrip_through_json()
    {
        var settings = new AppSettings();
        settings.Modes.Enabled = true;
        settings.Modes.DisabledModes.Add(ModeIds.Mining);

        var back = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;

        Assert.True(back.Modes.Enabled);
        Assert.Equal(new[] { ModeIds.Mining }, back.Modes.DisabledModes);
    }

    [Fact]
    public void Missing_modes_section_gets_defaults()
    {
        var back = JsonSerializer.Deserialize<AppSettings>("{}")!;
        Assert.NotNull(back.Modes);
        Assert.False(back.Modes.Enabled);
    }
}
