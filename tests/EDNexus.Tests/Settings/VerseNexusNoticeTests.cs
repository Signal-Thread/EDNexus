using System.Text.Json;
using EDNexus.Core.Settings;

namespace EDNexus.Tests.Settings;

/// <summary>
/// The one-time "Star Citizen moved to VerseNexus" notice: only for commanders who had Star Citizen mode on,
/// and only until they dismiss it. The legacy section itself is never changed (VerseNexus imports it).
/// </summary>
public class VerseNexusNoticeTests
{
    private static AppSettings Load(string json) => JsonSerializer.Deserialize<AppSettings>(json)!;

    [Fact]
    public void Shown_when_Star_Citizen_mode_was_on()
        => Assert.True(Load("""{ "StarCitizen": { "Enabled": true, "Handle": "x" } }""").ShouldShowVerseNexusNotice());

    [Theory]
    [InlineData("""{ }""")]
    [InlineData("""{ "StarCitizen": { "Enabled": false } }""")]
    [InlineData("""{ "StarCitizen": { "Handle": "x" } }""")]
    [InlineData("""{ "StarCitizen": { "Enabled": "yes" } }""")]
    [InlineData("""{ "StarCitizen": null }""")]
    [InlineData("""{ "StarCitizen": [] }""")]
    [InlineData("""{ "StarCitizen": { "Enabled": true }, "VerseNexusNoticeDismissed": true }""")]
    public void Not_shown_otherwise(string json) => Assert.False(Load(json).ShouldShowVerseNexusNotice());

    [Fact]
    public void Dismissing_keeps_the_legacy_section_verbatim_and_is_saved()
    {
        var settings = Load("""{ "StarCitizen": { "Enabled": true, "Handle": "x" } }""");
        settings.VerseNexusNoticeDismissed = true;

        var saved = JsonSerializer.SerializeToNode(settings)!.AsObject();

        Assert.True(saved["VerseNexusNoticeDismissed"]!.GetValue<bool>());
        Assert.Equal("""{"Enabled":true,"Handle":"x"}""", saved["StarCitizen"]!.ToJsonString());
        Assert.False(Load(saved.ToJsonString()).ShouldShowVerseNexusNotice());
    }

    [Fact]
    public void Not_written_until_dismissed()
        => Assert.False(JsonSerializer.SerializeToNode(new AppSettings())!.AsObject().ContainsKey("VerseNexusNoticeDismissed"));
}
